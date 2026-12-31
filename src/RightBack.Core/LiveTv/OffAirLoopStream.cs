using System;
using System.IO;
using System.Threading;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Repeats a pre-rendered stand-by MPEG-TS file. The first seconds go out immediately,
    /// then the PCR clock paces the rest. No encoder runs for the viewer.
    /// </summary>
    public sealed class OffAirLoopStream : Stream
    {
        private readonly string _path;
        private readonly CancellationToken _token;
        private readonly MpegTsPacer _pacer;
        private FileStream _file;
        private readonly byte[] _buffer = new byte[188 * 32];

        public OffAirLoopStream(string path, CancellationToken token)
        {
            _path = path;
            _token = token;
            _pacer = new MpegTsPacer(LiveTvFfmpegArgs.DefaultBurstSeconds);
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (_token.IsCancellationRequested)
            {
                return 0;
            }
            int want = Math.Min(count, _buffer.Length);
            int read = _file.Read(_buffer, 0, want);
            if (read <= 0)
            {
                _file.Dispose();
                _file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
                read = _file.Read(_buffer, 0, want);
                if (read <= 0)
                {
                    return 0;
                }
            }
            Buffer.BlockCopy(_buffer, 0, buffer, offset, read);
            var wait = _pacer.Observe(buffer, offset, read);
            if (wait > TimeSpan.Zero)
            {
                _token.WaitHandle.WaitOne(wait);
            }
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && _file != null)
            {
                _file.Dispose();
                _file = null;
            }
            base.Dispose(disposing);
        }
    }
}
