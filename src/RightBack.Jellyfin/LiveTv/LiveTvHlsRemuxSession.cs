using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>
    /// One HLS remux of an upstream MPEG-TS URL. ffmpeg copies the streams into 2-second segments.
    /// If copy cannot start, the session retries once with a source-size encode and never upscales.
    /// </summary>
    public sealed class LiveTvHlsRemuxSession : IDisposable
    {
        private readonly string _ffmpeg;
        private readonly string _input;
        private readonly int _startNumber;
        private readonly Action _onDisposed;
        private readonly RollingDebugLog _log;
        private readonly object _disposeSync = new object();
        private Process _process;
        private long _lastAccessTicks;
        private bool _disposed;
        private bool _transcode;
        private readonly object _errorSync = new object();
        private string _lastPackagerError;

        public LiveTvHlsRemuxSession(string channelId, string workDirectory, string ffmpegPath, string input, int startNumber, Action onDisposed, RollingDebugLog log)
        {
            ChannelId = channelId;
            WorkDirectory = workDirectory;
            _ffmpeg = ffmpegPath;
            _input = input;
            _startNumber = startNumber;
            _onDisposed = onDisposed;
            _log = log;
            Touch();
        }

        public string ChannelId { get; }

        public string SessionKey => ChannelId;

        public string WorkDirectory { get; }

        public DateTime CreatedUtc { get; } = DateTime.UtcNow;

        public string PlaylistPath => Path.Combine(WorkDirectory, LiveTvHls.PlaylistFileName);

        public DateTime LastAccessUtc => new DateTime(Interlocked.Read(ref _lastAccessTicks), DateTimeKind.Utc);

        public TimeSpan IdleTimeout => LiveTvHlsSessionManager.IdleTimeout;

        public bool UsedTranscode => _transcode;

        public string LastPackagerError
        {
            get
            {
                lock (_errorSync)
                {
                    return _lastPackagerError;
                }
            }
        }

        public void Touch()
        {
            Interlocked.Exchange(ref _lastAccessTicks, DateTime.UtcNow.Ticks);
        }

        public bool IsAlive
        {
            get
            {
                if (_disposed)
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
            StartPackager(false);
        }

        /// <summary>If copy died before a playlist appeared, retry once with a source-size encode.</summary>
        public void EnsureRunning()
        {
            if (_disposed || IsAlive || _transcode)
            {
                return;
            }
            if (File.Exists(PlaylistPath))
            {
                return;
            }
            _log?.Warn("livetv-hls-remux", "Copy remux on " + ChannelId + " did not start; encoding at the source size");
            StartPackager(true);
        }

        public string ReadServedPlaylist(string ffmpegPlaylist)
        {
            return ffmpegPlaylist;
        }

        public void PruneTimeshift()
        {
        }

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

        private void StartPackager(bool transcode)
        {
            Directory.CreateDirectory(WorkDirectory);
            _transcode = transcode;
            lock (_errorSync)
            {
                _lastPackagerError = null;
            }
            var pattern = Path.Combine(WorkDirectory, "seg_%05d.ts");
            var args = LiveTvFfmpegArgs.BuildHlsRemuxArguments(_input, PlaylistPath, pattern, transcode, LiveTvFfmpegArgs.DefaultHlsSegmentSeconds, LiveTvFfmpegArgs.DefaultHlsListSize, _startNumber);
            var psi = new ProcessStartInfo
            {
                FileName = _ffmpeg,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            var p = new Process { StartInfo = psi };
            p.Start();
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
            _process = p;
            StderrDrain.StartLines(p.StandardError, ChannelId, line =>
            {
                NotePackagerError(line);
                if (!_disposed)
                {
                    _log?.Warn("livetv-hls-remux", "HLS remux on " + ChannelId + " said: " + Trim(DiagnosticsRedactor.Redact(line), 400));
                }
            });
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
            if (!LiveTvTimeshift.DeleteWorkDirectory(WorkDirectory))
            {
                _log?.Warn("livetv-hls-remux", "Could not delete HLS remux temp folder " + WorkDirectory);
            }
            try { _onDisposed?.Invoke(); } catch (Exception) { }
        }

        private void NotePackagerError(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }
            lock (_errorSync)
            {
                if (string.IsNullOrEmpty(_lastPackagerError))
                {
                    _lastPackagerError = line;
                }
                else
                {
                    _lastPackagerError = _lastPackagerError + " " + line;
                }
                if (_lastPackagerError.Length > 800)
                {
                    _lastPackagerError = _lastPackagerError.Substring(_lastPackagerError.Length - 800);
                }
            }
        }

        private static string Trim(string s, int max)
        {
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max);
        }
    }
}
