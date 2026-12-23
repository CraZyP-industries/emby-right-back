using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Keeps the MPEG-TS continuity counters running across segments. Each segment comes from its own ffmpeg, which starts them at 0
    /// again; a reader takes that for lost packets and marks the last picture before every join as corrupt. Only the 4-bit counters
    /// are changed.
    /// </summary>
    public sealed class MpegTsContinuity
    {
        private const int NullPid = 0x1FFF;

        private readonly Dictionary<int, int> _last = new Dictionary<int, int>();
        private int _packetPos;
        private int _pid;
        private bool _inSync = true;

        /// <summary>Call when a new ffmpeg takes over: its first byte starts a packet.</summary>
        public void StartSegment()
        {
            _packetPos = 0;
            _inSync = true;
        }

        public void Rewrite(byte[] buffer, int offset, int count)
        {
            int end = offset + count;
            for (int i = offset; i < end && _inSync;)
            {
                switch (_packetPos)
                {
                    case 0:
                        _inSync = buffer[i] == 0x47;
                        break;
                    case 1:
                        _pid = (buffer[i] & 0x1F) << 8;
                        break;
                    case 2:
                        _pid |= buffer[i];
                        break;
                    case 3:
                        buffer[i] = Renumber(buffer[i]);
                        break;
                }
                int step = _packetPos < 4 ? 1 : Math.Min(MpegTsPacer.PacketSize - _packetPos, end - i);
                i += step;
                _packetPos = (_packetPos + step) % MpegTsPacer.PacketSize;
            }
        }

        private byte Renumber(byte header)
        {
            if (_pid == NullPid)
            {
                return header;
            }
            int last;
            int counter = header & 0x0F;
            if (_last.TryGetValue(_pid, out last))
            {
                bool hasPayload = (header & 0x10) != 0;
                counter = hasPayload ? (last + 1) & 0x0F : last;
            }
            _last[_pid] = counter;
            return (byte)((header & 0xF0) | counter);
        }
    }
}
