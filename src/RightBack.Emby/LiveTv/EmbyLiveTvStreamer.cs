using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;
using RightBack.Core.LiveTv;

namespace RightBack.Emby.LiveTv
{
    /// <summary>
    /// A read-only stream that plays a live playback plan as continuous MPEG-TS.
    /// One ffmpeg process per segment, real-time paced (-re), output timestamps offset so they
    /// keep increasing across segments. ffmpeg is killed as soon as the client disconnects
    /// (stream disposed) or the token is cancelled.
    /// </summary>
    public sealed class LiveTvMpegTsStream : Stream
    {
        private readonly List<BroadcastSegment> _queue;
        private readonly double _firstSeek;
        private readonly double _firstRemaining;
        private readonly string _ffmpeg;
        private readonly CancellationToken _token;
        private readonly Action _onClose;
        private readonly RollingDebugLog _log;

        private int _index;
        private Process _process;
        private Stream _stdout;
        private Task _stderrDrain;
        private double _timeline;
        private bool _closed;
        private int _failedInARow;
        private bool _segmentProducedOutput;

        public LiveTvMpegTsStream(LivePlaybackPlan plan, string ffmpegPath, CancellationToken token, Action onClose, RollingDebugLog log)
        {
            _queue = plan.Queue ?? new List<BroadcastSegment>();
            _firstSeek = plan.SeekSeconds;
            _firstRemaining = plan.CurrentSegmentRemainingSeconds;
            _ffmpeg = ffmpegPath;
            _token = token;
            _onClose = onClose;
            _log = log;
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
                try
                {
                    n = _stdout.Read(buffer, offset, count);
                }
                catch (Exception)
                {
                    n = 0;
                }
                if (n > 0)
                {
                    _segmentProducedOutput = true;
                    return n;
                }
                if (!_segmentProducedOutput)
                {
                    _failedInARow++;
                }
                StopProcess();
                if (_failedInARow > 10)
                {
                    return 0;
                }
            }
            return 0;
        }

        private bool StartNextSegment()
        {
            while (_index < _queue.Count)
            {
                int i = _index++;
                var seg = _queue[i];
                if (seg == null || string.IsNullOrEmpty(seg.MediaPath) || !File.Exists(seg.MediaPath))
                {
                    _failedInARow++;
                    continue;
                }
                double seek = i == 0 ? _firstSeek : seg.StartOffsetSeconds;
                double duration = i == 0 ? _firstRemaining : seg.DurationSeconds;
                if (duration < 0.2)
                {
                    continue;
                }
                if (StartProcess(seg, seek, duration))
                {
                    _timeline += duration;
                    return true;
                }
                _failedInARow++;
                if (_failedInARow > 10)
                {
                    return false;
                }
            }
            return false;
        }

        private bool StartProcess(BroadcastSegment seg, double seek, double duration)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -nostats -loglevel error -re");
            if (seek > 0.05)
            {
                sb.Append(" -ss ").Append(seek.ToString("0.###", ci));
            }
            sb.Append(" -i ").Append(FillerFormatAuditor.Quote(seg.MediaPath));
            sb.Append(" -t ").Append(duration.ToString("0.###", ci));
            sb.Append(" -map 0:v:0 -map 0:a:0? -threads 2");
            sb.Append(" -c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p -g 50 -sc_threshold 0");
            sb.Append(" -c:a aac -b:a 160k -ac 2 -ar 48000");
            if (_timeline > 0)
            {
                sb.Append(" -output_ts_offset ").Append(_timeline.ToString("0.###", ci));
            }
            sb.Append(" -muxdelay 0 -muxpreload 0 -f mpegts pipe:1");

            var psi = new ProcessStartInfo
            {
                FileName = _ffmpeg,
                Arguments = sb.ToString(),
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
                var err = p.StandardError;
                _stderrDrain = Task.Run(() =>
                {
                    try { err.ReadToEnd(); } catch (Exception) { }
                });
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

        private void StopProcess()
        {
            var p = _process;
            _process = null;
            _stdout = null;
            if (p == null)
            {
                return;
            }
            try
            {
                if (!p.HasExited)
                {
                    p.Kill();
                }
                p.WaitForExit(3000);
            }
            catch (Exception)
            {
            }
            try { p.Dispose(); } catch (Exception) { }
        }

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                _closed = true;
                StopProcess();
                try { _onClose?.Invoke(); } catch (Exception) { }
            }
            base.Dispose(disposing);
        }
    }
}
