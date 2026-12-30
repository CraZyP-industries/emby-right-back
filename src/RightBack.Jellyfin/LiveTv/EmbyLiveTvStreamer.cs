using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;
using RightBack.Core.LiveTv;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>
    /// A read-only stream that plays a live playback plan as continuous MPEG-TS.
    /// One ffmpeg process per segment, output timestamps offset so they keep increasing across segments.
    /// Real-time pacing is done here, from the PCR clock in the stream (see MpegTsPacer), not with ffmpeg's
    /// -re. That works on every ffmpeg version, lets the first few seconds go out at once so Emby's probe
    /// finishes fast, and the OS pipe backpressure stops ffmpeg from encoding far ahead.
    /// ffmpeg is killed as soon as the client disconnects (stream disposed) or the token is cancelled.
    /// </summary>
    public sealed class LiveTvMpegTsStream : Stream
    {
        private List<BroadcastSegment> _queue;
        private readonly string _channelId;
        private double _firstSeek;
        private double _firstRemaining;
        private readonly Func<DateTime, LivePlaybackPlan> _refillPlan;
        private readonly LiveTvQueueRefiller _queueRefiller;
        private readonly string _ffmpeg;
        private readonly CancellationToken _token;
        private readonly Action _onClose;
        private readonly RollingDebugLog _log;
        private readonly MpegTsPacer _pacer;
        private readonly LiveTvStreamProfile _profile;
        private readonly ChannelBugConfig _bug;
        private readonly HdCrtSettings _hdCrt;
        private readonly FillerLoudnessSettings _fillerLoudness;
        private readonly LiveTvTrackOptions _trackOptions;

        private readonly MpegTsContinuity _continuity = new MpegTsContinuity();
        private readonly LoudnessProbe _loudnessProbe;

        /// <summary>How long a join may wait for a loudness measurement. Well inside the seconds the viewer has buffered.</summary>
        private static readonly TimeSpan MaxLoudnessWait = TimeSpan.FromSeconds(1.5);

        private HardwareAccelResolution _hwAccel;
        private int _leveledIndex = -1;
        private FillerLevel _level;
        private double? _previousLufs;
        private int _index;
        private Process _process;
        private Stream _stdout;
        private double _timeline;
        private double _lastSegmentDuration;
        private bool _closed;
        private int _failedInARow;
        private const long MinHealthySegmentBytes = 64 * 1024;
        private bool _segmentProducedOutput;
        private long _segmentBytesRead;

        public LiveTvMpegTsStream(
            LivePlaybackPlan plan,
            string ffmpegPath,
            CancellationToken token,
            Action onClose,
            RollingDebugLog log,
            LiveTvStreamProfile profile = LiveTvStreamProfile.Default,
            HardwareAccelResolution hwAccel = null,
            ChannelBugConfig bug = null,
            HdCrtSettings hdCrt = null,
            FillerLoudnessSettings fillerLoudness = null,
            LiveTvTrackOptions trackOptions = null,
            double burstSeconds = LiveTvFfmpegArgs.DefaultBurstSeconds,
            Func<DateTime, LivePlaybackPlan> refillPlan = null)
        {
            _profile = profile;
            _hdCrt = hdCrt ?? HdCrtSettings.Default;
            _fillerLoudness = fillerLoudness ?? FillerLoudnessSettings.Default;
            _trackOptions = trackOptions ?? LiveTvTrackOptions.Default;
            _hwAccel = hwAccel ?? HardwareAccelResolution.SoftwareDefault;
            _bug = bug;
            _queue = plan.Queue ?? new List<BroadcastSegment>();
            _channelId = plan.ChannelId ?? "";
            _firstSeek = plan.SeekSeconds;
            _firstRemaining = plan.CurrentSegmentRemainingSeconds;
            _refillPlan = refillPlan;
            _queueRefiller = new LiveTvQueueRefiller(plan);
            _ffmpeg = ffmpegPath;
            _token = token;
            _onClose = onClose;
            _log = log;
            _pacer = new MpegTsPacer(burstSeconds);
            if (_fillerLoudness.EnableFillerLoudnessNormalization && _fillerLoudness.LevelingMode == FillerLevelingMode.CapJumps)
            {
                _loudnessProbe = new LoudnessProbe(_ffmpeg, _trackOptions, TimeSpan.FromSeconds(_firstRemaining > 30 ? 5 : 0));
            }
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            while (!_closed && !_token.IsCancellationRequested)
            {
                if (_stdout == null && !StartNextSegment())
                {
                    return 0; // queue finished
                }
                int n;
                var diag = StallDiag.Enabled ? StallDiag.Current.Value : null;
                try
                {
                    if (diag != null)
                    {
                        diag.StdoutReadEnterUtc = DateTime.UtcNow;
                        diag.StdoutReadBlocked = true;
                    }
                    n = _stdout.Read(buffer, offset, count);
                }
                catch (Exception ex)
                {
                    if (diag != null) diag.LastError = ex.GetType().Name + ": " + ex.Message;
                    n = 0;
                }
                finally
                {
                    if (diag != null) diag.StdoutReadBlocked = false;
                }
                if (n > 0)
                {
                    if (diag != null)
                    {
                        diag.StdoutReads++;
                        diag.StdoutBytes += n;
                        if (!diag.FirstStdoutByteUtc.HasValue) diag.FirstStdoutByteUtc = DateTime.UtcNow;
                    }
                    _segmentProducedOutput = true;
                    _segmentBytesRead += n;
                    _continuity.Rewrite(buffer, offset, n);
                    if (!WaitForPace(_pacer.Observe(buffer, offset, n)))
                    {
                        return 0;
                    }
                    return n;
                }
                int? exitCode = StopProcess(waitForNaturalExit: true);
                if (_segmentProducedOutput && (exitCode == 0 || _segmentBytesRead >= MinHealthySegmentBytes))
                {
                    _failedInARow = 0;
                    _queueRefiller.NoteOutput();
                }
                else if (!_segmentProducedOutput)
                {
                    // v1.7.0: if GPU decode is on, first retry the segment with software decode and the same GPU encoder.
                    if (_hwAccel != null && _hwAccel.EnableHardwareDecode)
                    {
                        _log?.Warn("livetv", "Hardware decode with " + HardwareAccelPlanner.FormatMode(_hwAccel.EffectiveMode) + " produced no output; retrying with software decode.");
                        _hwAccel = _hwAccel.WithHardwareDecode(false);
                        if (_index > 0)
                        {
                            _index--;
                            _timeline = Math.Max(0, _timeline - _lastSegmentDuration);
                        }
                        continue;
                    }
                    // Runtime safety net: if hardware encoding produced 0 bytes, fall back cleanly to Software and retry this segment once.
                    if (_hwAccel != null && _hwAccel.EffectiveMode != HardwareAccelMode.Software)
                    {
                        _log?.Warn("livetv", "Hardware encoder " + HardwareAccelPlanner.FormatMode(_hwAccel.EffectiveMode) + " produced no output; falling back to Software (libx264) for this stream.");
                        _hwAccel = HardwareAccelResolution.SoftwareDefault;
                        if (_index > 0)
                        {
                            _index--;
                            _timeline = Math.Max(0, _timeline - _lastSegmentDuration);
                        }
                        continue;
                    }
                    _failedInARow++;
                }
                else
                {
                    // Segment wrote partial output (e.g. header) and exited non-zero: treat as a failure.
                    _failedInARow++;
                }
                if (_failedInARow > 10)
                {
                    return 0;
                }
            }
            return 0;
        }

        /// <summary>Sleeps until the chunk is due. Returns false when the stream was closed or cancelled meanwhile.</summary>
        private bool WaitForPace(TimeSpan wait)
        {
            var until = DateTime.UtcNow + wait;
            while (!_closed && !_token.IsCancellationRequested)
            {
                var left = until - DateTime.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    return true;
                }
                var slice = left > TimeSpan.FromMilliseconds(250) ? TimeSpan.FromMilliseconds(250) : left;
                _token.WaitHandle.WaitOne(slice);
            }
            return false;
        }

        private bool TryRefillQueue()
        {
            if (_closed || _token.IsCancellationRequested || _refillPlan == null)
            {
                return false;
            }
            LivePlaybackPlan nextPlan;
            Exception error;
            if (!_queueRefiller.TryRefill(_refillPlan, _token, out nextPlan, out error))
            {
                if (error != null)
                {
                    _log?.Warn("livetv", "Could not extend live stream queue for channel " + _channelId + ": " + error.Message);
                }
                return false;
            }
            _queue = nextPlan.Queue;
            _index = 0;
            _leveledIndex = -1;
            _failedInARow = 0;
            _firstSeek = nextPlan.SeekSeconds;
            _firstRemaining = nextPlan.CurrentSegmentRemainingSeconds;
            _log?.Info("livetv", "Extended live stream queue for channel " + _channelId + " with " + _queue.Count + " segment(s).");
            return true;
        }

        private bool StartNextSegment()
        {
            while (true)
            {
                if (_index >= _queue.Count)
                {
                    if (!TryRefillQueue())
                    {
                        return false;
                    }
                    continue;
                }
                int i = _index++;
                var seg = _queue[i];
                if (seg == null || (!seg.IsSynthetic && (string.IsNullOrEmpty(seg.MediaPath) || !File.Exists(seg.MediaPath))))
                {
                    _failedInARow++;
                    var reason = seg == null ? "segment was missing"
                        : string.IsNullOrEmpty(seg.MediaPath) ? "media path was empty"
                        : "file could not be opened";
                    _log?.Warn("livetv", "Skipping to the next item on channel " + _channelId + ": \"" + (seg?.Title ?? "") + "\" id " + (seg?.ItemId ?? "") + " (" + reason + (seg != null && !string.IsNullOrEmpty(seg.MediaPath) ? ": " + seg.MediaPath : "") + ")");
                    continue;
                }
                double seek = i == 0 ? _firstSeek : seg.StartOffsetSeconds;
                double duration = i == 0 ? _firstRemaining : seg.DurationSeconds;
                if (duration < 0.2)
                {
                    continue;
                }
                if (i != _leveledIndex)
                {
                    // Once per queue entry: a retry of the same clip keeps its level.
                    _leveledIndex = i;
                    _level = PlanLevel(seg, i);
                }
                if (StartProcess(seg, seek, duration, FillerJoinFades.For(_queue, i, _timeline > 0)))
                {
                    _loudnessProbe?.Want(FillerLevelPlanner.Upcoming(_queue, i));
                    _lastSegmentDuration = duration;
                    _timeline += duration;
                    return true;
                }
                _failedInARow++;
                if (_failedInARow > 10)
                {
                    return false;
                }
            }
        }

        /// <summary>Level of a filler clip next to the show and the clip before it, or null for shows and when jumps are not capped.</summary>
        private FillerLevel PlanLevel(BroadcastSegment seg, int index)
        {
            if (_loudnessProbe == null || seg.Kind != SegmentKind.Filler || seg.IsSynthetic)
            {
                _previousLufs = null;
                return null;
            }
            // A cold start never waits; if the clip is new, loudnorm levels it instead.
            var deadline = DateTime.UtcNow + (_timeline > 0 ? MaxLoudnessWait : TimeSpan.Zero);
            var show = _loudnessProbe.Get(FillerLevelPlanner.ShowWindow(_queue, index), deadline);
            var clip = _loudnessProbe.Get(FillerLevelPlanner.ClipWindow(seg), deadline);
            var level = FillerLevelPlanner.Plan(_fillerLoudness, clip, show, _previousLufs);
            _previousLufs = level.OutputLufs ?? _previousLufs;
            return level;
        }

        private bool StartProcess(BroadcastSegment seg, double seek, double duration, FillerJoinFades fades)
        {
            var args = seg.IsSynthetic
                ? seg.SyntheticFfmpegArgs
                : LiveTvFfmpegArgs.BuildSegmentArguments(
                    seg.MediaPath,
                    seek,
                    duration,
                    _timeline,
                    _profile,
                    _hwAccel,
                    _bug,
                    seg.Kind,
                    File.Exists,
                    _hdCrt,
                    _fillerLoudness,
                    _trackOptions,
                    fades,
                    _level);

            var psi = new ProcessStartInfo
            {
                FileName = _ffmpeg,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            try
            {
                var p = new Process { StartInfo = psi };
                p.Start();
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
                _process = p;
                _stdout = p.StandardOutput.BaseStream;
                _segmentProducedOutput = false;
                _segmentBytesRead = 0;
                _continuity.StartSegment();
                var diag = StallDiag.Enabled ? StallDiag.Current.Value : null;
                if (diag != null)
                {
                    diag.FfmpegStartUtc = DateTime.UtcNow;
                    diag.FfmpegPid = p.Id;
                    diag.FfmpegPath = _ffmpeg;
                    try { diag.FfmpegProcessName = p.ProcessName; } catch (Exception) { }
                    var err = p.StandardError;
                    var thread = new Thread(() =>
                    {
                        try
                        {
                            string line;
                            while ((line = err.ReadLine()) != null)
                            {
                                lock (diag.Stderr) diag.Stderr.AppendLine(line);
                            }
                        }
                        catch (Exception) { }
                    }) { IsBackground = true, Name = "wbrb-stall-diag-stderr" };
                    thread.Start();
                }
                else
                {
                    StderrDrain.Start(p.StandardError, "encoder");
                }
                return true;
            }
            catch (Exception ex)
            {
                _log?.Warn("livetv", "Could not start ffmpeg: " + ex.Message);
                _process = null;
                _stdout = null;
                return false;
            }
        }

        private int? StopProcess(bool waitForNaturalExit = false)
        {
            var p = _process;
            _process = null;
            _stdout = null;
            if (p == null)
            {
                return null;
            }
            int? exitCode = null;
            try
            {
                if (waitForNaturalExit && !p.HasExited)
                {
                    p.WaitForExit(1000);
                }
                if (!p.HasExited)
                {
                    p.Kill();
                }
                p.WaitForExit(3000);
                if (p.HasExited)
                {
                    exitCode = p.ExitCode;
                }
            }
            catch (Exception)
            {
            }
            try { p.Dispose(); } catch (Exception) { }
            return exitCode;
        }

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                _closed = true;
                StopProcess();
                _loudnessProbe?.Dispose();
                try { _onClose?.Invoke(); } catch (Exception) { }
            }
            base.Dispose(disposing);
        }
    }
}
