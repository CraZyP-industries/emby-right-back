using System;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Real-time pacing for a live MPEG-TS byte stream, driven by the PCR clock inside the stream.
    /// This replaces ffmpeg's -re, so it behaves the same on every ffmpeg version, and it lets the first
    /// few seconds go out immediately (a burst) so Emby's ffprobe and players can lock on at once.
    ///
    /// Call <see cref="Observe"/> with each chunk read from ffmpeg. It returns how long the caller should
    /// wait before handing that chunk to the client. While the caller waits it stops reading ffmpeg's
    /// stdout, the OS pipe fills, and ffmpeg blocks, so no CPU is wasted encoding far ahead.
    /// </summary>
    public sealed class MpegTsPacer
    {
        public const int PacketSize = 188;
        private const int HeaderBytes = 12;
        private const double PcrHz = 27000000.0;
        private const double MaxContinuousJumpSeconds = 10;

        private readonly double _leadSeconds;
        private readonly Func<DateTime> _clock;
        private readonly byte[] _header = new byte[HeaderBytes];
        private int _packetPos;
        private bool _started;
        private DateTime _startWall;
        private double _basePcr;
        private double _lastPcr;
        private double _lastPlayoutSeconds;

        public MpegTsPacer(double leadSeconds = LiveTvFfmpegArgs.DefaultBurstSeconds, Func<DateTime> clock = null)
        {
            _leadSeconds = Math.Max(0, leadSeconds);
            _clock = clock ?? (() => DateTime.UtcNow);
        }

        /// <summary>Playout position (seconds of stream time) of the last PCR seen.</summary>
        public double PlayoutSeconds => _lastPlayoutSeconds;

        /// <summary>Number of PCR samples seen so far.</summary>
        public long PcrCount { get; private set; }

        /// <summary>Reads PCR values out of the chunk and returns how long to wait before releasing it (zero when on time).</summary>
        public TimeSpan Observe(byte[] buffer, int offset, int count)
        {
            var wait = TimeSpan.Zero;
            int end = offset + count;
            int i = offset;
            while (i < end)
            {
                if (_packetPos < HeaderBytes)
                {
                    int take = Math.Min(HeaderBytes - _packetPos, end - i);
                    Buffer.BlockCopy(buffer, i, _header, _packetPos, take);
                    _packetPos += take;
                    i += take;
                    if (_packetPos == HeaderBytes)
                    {
                        var w = ProcessHeader();
                        if (w > wait)
                        {
                            wait = w;
                        }
                    }
                }
                else
                {
                    int skip = Math.Min(PacketSize - _packetPos, end - i);
                    _packetPos += skip;
                    i += skip;
                    if (_packetPos >= PacketSize)
                    {
                        _packetPos = 0;
                    }
                }
            }
            return wait;
        }

        /// <summary>Forget the PCR base. Call when the stream restarts on a new timeline.</summary>
        public void Reset()
        {
            _started = false;
            _packetPos = 0;
            _lastPlayoutSeconds = 0;
        }

        private TimeSpan ProcessHeader()
        {
            // Sync byte, adaptation field present (bit 0x20 of byte 3), adaptation length > 6, PCR flag (0x10 of byte 5).
            if (_header[0] != 0x47 || (_header[3] & 0x20) == 0 || _header[4] < 7 || (_header[5] & 0x10) == 0)
            {
                return TimeSpan.Zero;
            }
            double bas = ((double)_header[6] * 33554432.0)
                       + ((double)_header[7] * 131072.0)
                       + ((double)_header[8] * 512.0)
                       + ((double)_header[9] * 2.0)
                       + (_header[10] >> 7);
            int ext = ((_header[10] & 0x01) << 8) | _header[11];
            double pcr = bas * 300.0 + ext;
            PcrCount++;

            var now = _clock();
            if (!_started)
            {
                _started = true;
                _startWall = now;
                _basePcr = pcr;
                _lastPcr = pcr;
                _lastPlayoutSeconds = 0;
                return TimeSpan.Zero;
            }

            double deltaSeconds = (pcr - _lastPcr) / PcrHz;
            if (deltaSeconds < 0 || deltaSeconds > MaxContinuousJumpSeconds)
            {
                // Timestamp jump (new ffmpeg process, wrap-around). Keep the playout clock moving forward.
                _basePcr = pcr - _lastPlayoutSeconds * PcrHz;
            }
            _lastPcr = pcr;
            _lastPlayoutSeconds = (pcr - _basePcr) / PcrHz;

            double elapsed = (now - _startWall).TotalSeconds;
            double ahead = _lastPlayoutSeconds - _leadSeconds - elapsed;
            return ahead > 0 ? TimeSpan.FromSeconds(ahead) : TimeSpan.Zero;
        }
    }
}
