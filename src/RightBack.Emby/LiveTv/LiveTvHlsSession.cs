using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;

namespace RightBack.Emby.LiveTv
{
    /// <summary>
    /// One rolling HLS session for one virtual channel. The continuous MPEG-TS from LiveTvMpegTsStream
    /// (shows, breaks and slices, with rising timestamps) is piped into a single ffmpeg "-c copy -f hls"
    /// packager, so the playlist keeps going across show and break boundaries and nothing is encoded twice.
    /// </summary>
    public sealed class LiveTvHlsSession : IDisposable
    {
        private readonly string _ffmpeg;
        private readonly LivePlaybackPlan _plan;
        private readonly int _startNumber;
        private readonly bool _discontinuityAtStart;
        private readonly Action _onDisposed;
        private readonly RollingDebugLog _log;
        private readonly HardwareAccelResolution _hwAccel;
        private readonly ChannelBugConfig _bug;
        private readonly LiveTvStreamProfile _profile;
        private readonly HdCrtSettings _hdCrt;
        private readonly FillerLoudnessSettings _fillerLoudness;
        private readonly LiveTvTrackOptions _trackOptions;
        private readonly LiveTvOverlaySettings _overlaySettings;
        private readonly GpuOverlayResolution _overlayGpu;
        private readonly RightBack.Core.Weather.LocalWeatherSnapshot _weather;
        private readonly string _weatherZip;
        private readonly int _weatherRefreshMinutes;
        private readonly LiveTvTimeshiftSettings _timeshift;
        private readonly Func<DateTime, LivePlaybackPlan> _refillPlan;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly object _disposeSync = new object();
        private readonly object _playlistSync = new object();
        private readonly Dictionary<int, HlsTimeshiftSegment> _segmentMeta = new Dictionary<int, HlsTimeshiftSegment>();
        private int _highestPublished = -1;

        private Process _process;
        private LiveTvMpegTsStream _source;
        private Thread _pump;
        private long _lastAccessTicks;
        private bool _disposed;
        private volatile bool _sourceEnded;

        public LiveTvHlsSession(string channelId, string workDirectory, string ffmpegPath, LivePlaybackPlan plan, int startNumber, bool discontinuityAtStart, Action onDisposed, RollingDebugLog log, HardwareAccelResolution hwAccel = null, ChannelBugConfig bug = null, LiveTvStreamProfile profile = LiveTvStreamProfile.Default, HdCrtSettings hdCrt = null, FillerLoudnessSettings fillerLoudness = null, LiveTvTrackOptions trackOptions = null, LiveTvOverlaySettings overlaySettings = null, GpuOverlayResolution overlayGpu = null, RightBack.Core.Weather.LocalWeatherSnapshot weather = null, string weatherZip = null, int weatherRefreshMinutes = 30, LiveTvTimeshiftSettings timeshift = null, Func<DateTime, LivePlaybackPlan> refillPlan = null)
        {
            ChannelId = channelId;
            _profile = profile;
            _hdCrt = hdCrt;
            _fillerLoudness = fillerLoudness;
            _trackOptions = trackOptions;
            _overlaySettings = overlaySettings;
            _overlayGpu = overlayGpu;
            _weather = weather;
            _weatherZip = weatherZip;
            _weatherRefreshMinutes = weatherRefreshMinutes;
            _timeshift = timeshift ?? LiveTvTimeshiftSettings.Disabled();
            _refillPlan = refillPlan;
            WorkDirectory = workDirectory;
            _ffmpeg = ffmpegPath;
            _plan = plan;
            _startNumber = startNumber;
            _discontinuityAtStart = discontinuityAtStart;
            _onDisposed = onDisposed;
            _log = log;
            _hwAccel = hwAccel;
            _bug = bug;
            Touch();
        }

        public string ChannelId { get; }

        public LiveTvStreamProfile Profile => _profile;

        /// <summary>Key in the session manager: the channel id, plus the profile for CRT / HD CRT sessions.</summary>
        public string SessionKey => LiveTvHlsSessionManager.SessionKey(ChannelId, _profile);

        public string WorkDirectory { get; }

        public DateTime CreatedUtc { get; } = DateTime.UtcNow;

        public string PlaylistPath => Path.Combine(WorkDirectory, LiveTvHls.PlaylistFileName);

        public DateTime LastAccessUtc => new DateTime(Interlocked.Read(ref _lastAccessTicks), DateTimeKind.Utc);

        public LiveTvTimeshiftSettings Timeshift => _timeshift;

        public bool TimeshiftEnabled => _timeshift != null && _timeshift.Enabled;

        public TimeSpan IdleTimeout => LiveTvTimeshift.IdleTimeout(_timeshift, LiveTvHlsSessionManager.IdleTimeout);

        public void Touch()
        {
            Interlocked.Exchange(ref _lastAccessTicks, DateTime.UtcNow.Ticks);
        }

        /// <summary>True while the packager is running and the source has not run dry.</summary>
        public bool IsAlive
        {
            get
            {
                if (_disposed || _sourceEnded)
                {
                    return false;
                }
                try
                {
                    return _process != null && !_process.HasExited;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        public void Start()
        {
            Directory.CreateDirectory(WorkDirectory);
            var pattern = Path.Combine(WorkDirectory, "seg_%05d.ts");
            var args = LiveTvFfmpegArgs.BuildHlsMuxerArguments(
                PlaylistPath,
                pattern,
                LiveTvFfmpegArgs.DefaultHlsSegmentSeconds,
                LiveTvTimeshift.PlaylistListSize(_timeshift),
                _startNumber,
                _discontinuityAtStart,
                TimeshiftEnabled);
            // No WorkingDirectory: the ffmpeg in Emby's 4.9 and 4.10 .deb names its loader by a path relative to Emby's own folder, and does not start from another one.
            var psi = new ProcessStartInfo
            {
                FileName = _ffmpeg,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true
            };
            var p = new Process { StartInfo = psi };
            p.Start();
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
            _process = p;
            StderrDrain.Start(p.StandardError, ChannelId, text =>
            {
                if (!_disposed)
                {
                    _log?.Warn("livetv-hls", "HLS packager on " + ChannelId + " said: " + Trim(text, 400));
                }
            });

            _source = new LiveTvMpegTsStream(_plan, _ffmpeg, _cts.Token, null, _log, _profile, _hwAccel, _bug, _hdCrt, _fillerLoudness, _trackOptions, LiveTvFfmpegArgs.HlsBurstSeconds, _overlaySettings, _overlayGpu, _weather, Path.Combine(WorkDirectory, "overlays"), _weatherZip, _weatherRefreshMinutes, _refillPlan);
            _pump = new Thread(Pump) { IsBackground = true, Name = "wbrb-hls-" + ChannelId };
            _pump.Start();
        }

        private void Pump()
        {
            var buffer = new byte[64 * 1024];
            try
            {
                var stdin = _process.StandardInput.BaseStream;
                int n;
                while (!_cts.IsCancellationRequested && (n = _source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    stdin.Write(buffer, 0, n);
                    stdin.Flush();
                }
                try { stdin.Dispose(); } catch (Exception) { }
            }
            catch (Exception ex)
            {
                if (!_disposed && !(ex is OperationCanceledException))
                {
                    DiagnosticsHost.Record("livetv-hls", ex, "/RightBack/LiveTv/hls/{channelId}/live.m3u8");
                    _log?.Warn("livetv-hls", "HLS feed for " + ChannelId + " stopped: " + ex.Message);
                }
            }
            finally
            {
                _sourceEnded = true;
            }
        }

        /// <summary>
        /// Playlist text for a viewer. With timeshift off this is ffmpeg's live.m3u8.
        /// With timeshift on, older segments are pruned to the window and disk cap and a seekable sliding playlist is built.
        /// </summary>
        public string ReadServedPlaylist(string ffmpegPlaylist)
        {
            if (!TimeshiftEnabled)
            {
                return ffmpegPlaylist;
            }
            lock (_playlistSync)
            {
                RememberPlaylistMetadata(ffmpegPlaylist);
                var published = LiveTvTimeshift.PublishedOnDisk(LiveTvTimeshift.ListSegmentFiles(WorkDirectory), _highestPublished);
                var known = new List<HlsTimeshiftSegment>(_segmentMeta.Values);
                var merged = LiveTvTimeshift.MergePlaylistMetadata(published, known);
                var retained = LiveTvTimeshift.SelectRetained(merged, _timeshift);
                var doomed = LiveTvTimeshift.FilesToDelete(LiveTvTimeshift.ListSegmentFiles(WorkDirectory), retained, _highestPublished);
                for (int i = 0; i < doomed.Count; i++)
                {
                    try
                    {
                        var path = Path.Combine(WorkDirectory, doomed[i]);
                        if (File.Exists(path))
                        {
                            File.Delete(path);
                        }
                    }
                    catch (Exception)
                    {
                    }
                    int number;
                    if (LiveTvTimeshift.TryParseSegmentNumber(doomed[i], out number))
                    {
                        _segmentMeta.Remove(number);
                    }
                }
                return LiveTvTimeshift.BuildPlaylist(retained, _discontinuityAtStart, _startNumber);
            }
        }

        /// <summary>Drops retained segments that fell out of the window or disk cap. Safe to call from the idle sweep.</summary>
        public void PruneTimeshift()
        {
            if (!TimeshiftEnabled || _disposed)
            {
                return;
            }
            try
            {
                ReadServedPlaylist(TryReadPlaylistFile());
            }
            catch (Exception)
            {
            }
        }

        private void RememberPlaylistMetadata(string playlist)
        {
            var parsed = LiveTvTimeshift.ParsePlaylistSegments(playlist);
            int published = LiveTvTimeshift.HighestPublishedNumber(parsed);
            if (published > _highestPublished)
            {
                _highestPublished = published;
            }
            for (int i = 0; i < parsed.Count; i++)
            {
                var item = parsed[i];
                HlsTimeshiftSegment previous;
                if (_segmentMeta.TryGetValue(item.Number, out previous) && previous != null && previous.DiscontinuityBefore)
                {
                    item.DiscontinuityBefore = true;
                }
                if (_discontinuityAtStart && item.Number == _startNumber)
                {
                    item.DiscontinuityBefore = true;
                }
                _segmentMeta[item.Number] = item;
            }
        }

        private string TryReadPlaylistFile()
        {
            try
            {
                if (!File.Exists(PlaylistPath))
                {
                    return null;
                }
                using (var fs = new FileStream(PlaylistPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Highest segment number written so far, or startNumber - 1 when none.</summary>
        public int HighestSegmentNumber()
        {
            int best = _startNumber - 1;
            try
            {
                foreach (var f in Directory.GetFiles(WorkDirectory, "seg_*.ts"))
                {
                    var name = Path.GetFileNameWithoutExtension(f);
                    int v;
                    if (name.Length > 4 && int.TryParse(name.Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v > best)
                    {
                        best = v;
                    }
                }
            }
            catch (Exception)
            {
            }
            return best;
        }

        public void Dispose()
        {
            lock (_disposeSync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
            }
            try { _cts.Cancel(); } catch (Exception) { }
            try { _source?.Dispose(); } catch (Exception) { }
            var p = _process;
            if (p != null)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill();
                    }
                    p.WaitForExit(3000);
                }
                catch (Exception) { }
                try { p.Dispose(); } catch (Exception) { }
            }
            try { _pump?.Join(3000); } catch (Exception) { }
            if (!LiveTvTimeshift.DeleteWorkDirectory(WorkDirectory))
            {
                _log?.Warn("livetv-hls", "Could not delete HLS temp folder " + WorkDirectory);
            }
            lock (_playlistSync)
            {
                _segmentMeta.Clear();
            }
            try { _onDisposed?.Invoke(); } catch (Exception) { }
            try { _cts.Dispose(); } catch (Exception) { }
        }

        private static string Trim(string s, int max)
        {
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max);
        }
    }
}
