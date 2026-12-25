using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>Inclusive channel-number range reserved for locals, tuners, or third-party blocks.</summary>
    public sealed class ChannelNumberRange
    {
        public ChannelNumberRange()
        {
        }

        public ChannelNumberRange(int start, int end)
        {
            Start = start;
            End = end;
        }

        public int Start { get; set; }

        public int End { get; set; }

        public bool Contains(int number)
        {
            int lo = Math.Min(Start, End);
            int hi = Math.Max(Start, End);
            return number >= lo && number <= hi;
        }
    }

    /// <summary>
    /// Allocates open contiguous channel numbers without colliding with existing channels
    /// or reserved ranges such as local 1-99 slots and Pluto / tuner blocks.
    /// </summary>
    public static class ChannelNumberAllocator
    {
        public const int DefaultStart = 401;

        /// <summary>Local / synthetic slots (1-99) and a common third-party tuner block (5000-5999).</summary>
        public static List<ChannelNumberRange> DefaultReservedRanges()
        {
            return new List<ChannelNumberRange>
            {
                new ChannelNumberRange(1, 99),
                new ChannelNumberRange(5000, 5999)
            };
        }

        public static List<string> AllocateContiguous(
            int count,
            IEnumerable<string> usedNumbers,
            IEnumerable<ChannelNumberRange> reservedRanges = null,
            int startAt = DefaultStart)
        {
            var result = new List<string>();
            if (count <= 0)
            {
                return result;
            }

            var blocked = new HashSet<int>();
            if (usedNumbers != null)
            {
                foreach (var raw in usedNumbers)
                {
                    int major;
                    if (VirtualChannelNumbering.TryParseMajor(raw, out major))
                    {
                        blocked.Add(major);
                    }
                }
            }

            var ranges = reservedRanges ?? DefaultReservedRanges();
            int start = Math.Max(1, startAt);
            int candidate = start;
            int guard = 0;
            while (guard++ < 100000)
            {
                if (BlockFits(candidate, count, blocked, ranges))
                {
                    for (int i = 0; i < count; i++)
                    {
                        result.Add((candidate + i).ToString(CultureInfo.InvariantCulture));
                    }
                    return result;
                }
                candidate++;
            }
            return result;
        }

        public static bool IsAvailable(int number, IEnumerable<string> usedNumbers, IEnumerable<ChannelNumberRange> reservedRanges = null)
        {
            if (number < 1)
            {
                return false;
            }
            var ranges = reservedRanges ?? DefaultReservedRanges();
            foreach (var range in ranges)
            {
                if (range != null && range.Contains(number))
                {
                    return false;
                }
            }
            if (usedNumbers == null)
            {
                return true;
            }
            foreach (var raw in usedNumbers)
            {
                int major;
                if (VirtualChannelNumbering.TryParseMajor(raw, out major) && major == number)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool BlockFits(int start, int count, HashSet<int> blocked, IEnumerable<ChannelNumberRange> ranges)
        {
            for (int i = 0; i < count; i++)
            {
                int n = start + i;
                if (blocked.Contains(n))
                {
                    return false;
                }
                if (ranges != null)
                {
                    foreach (var range in ranges)
                    {
                        if (range != null && range.Contains(n))
                        {
                            return false;
                        }
                    }
                }
            }
            return true;
        }
    }
}
