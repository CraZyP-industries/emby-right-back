using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>Channel number helpers shared by the cable presets and the M3U proxy collision protection.</summary>
    public static class VirtualChannelNumbering
    {
        /// <summary>Trims and de-duplicates numbers (case-insensitive), keeping first-seen order and dropping blanks.</summary>
        public static List<string> DistinctNumbers(IEnumerable<string> numbers)
        {
            var result = new List<string>();
            if (numbers == null)
            {
                return result;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in numbers)
            {
                if (string.IsNullOrWhiteSpace(n))
                {
                    continue;
                }
                var t = n.Trim();
                if (seen.Add(t))
                {
                    result.Add(t);
                }
            }
            return result;
        }

        /// <summary>Parses the major part of "4", "4.1" or "4-1". Returns false for blank or non-numeric text.</summary>
        public static bool TryParseMajor(string number, out int major)
        {
            major = 0;
            if (string.IsNullOrWhiteSpace(number))
            {
                return false;
            }
            var s = number.Trim();
            int end = 0;
            while (end < s.Length && s[end] >= '0' && s[end] <= '9')
            {
                end++;
            }
            if (end == 0 || end > 6)
            {
                return false;
            }
            if (end < s.Length && s[end] != '.' && s[end] != '-')
            {
                return false;
            }
            return int.TryParse(s.Substring(0, end), NumberStyles.None, CultureInfo.InvariantCulture, out major);
        }

        /// <summary>
        /// Numbers the M3U proxy must keep FAST / IPTV channels away from: every enabled WBRB virtual channel
        /// (locals 1-99, 101/102, cable presets such as 201-214 or user-adjusted numbers, custom channels), plus
        /// the numbers of disabled cable-tier channels, so switching a cable channel back on later can never collide
        /// with a proxied channel that moved in while it was off.
        /// </summary>
        public static List<string> ActiveNumbers(IEnumerable<VirtualChannelDefinition> channels)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (channels == null)
            {
                return result;
            }
            foreach (var c in channels)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Number))
                {
                    continue;
                }
                bool keep = c.Enabled || c.EffectiveTier == "cable";
                var n = c.Number.Trim();
                if (keep && seen.Add(n))
                {
                    result.Add(n);
                }
            }
            return result;
        }
    }
}
