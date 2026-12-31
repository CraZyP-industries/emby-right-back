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

        /// <summary>Parses the major part of "4", "4.1", "4-1", "9A" or "9A.1". Returns false for blank or other text.</summary>
        public static bool TryParseMajor(string number, out int major)
        {
            int subchannel;
            char letter;
            return TryParseParts(number, out major, out subchannel, out letter);
        }

        /// <summary>Parses a channel number into its major digits and optional letter suffix.</summary>
        public static bool TryParse(string number, out int major, out char letter)
        {
            int subchannel;
            return TryParseParts(number, out major, out subchannel, out letter);
        }

        /// <summary>
        /// Parses major and subchannel. "9.1" and "9-1" are channel 9, subchannel 1.
        /// A legacy letter maps to the same subchannel: A=1, B=2, C=3. "9.10" is not "9.1".
        /// </summary>
        public static bool TryParseParts(string number, out int major, out int subchannel, out char letter)
        {
            major = 0;
            subchannel = 0;
            letter = '\0';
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
            if (!int.TryParse(s.Substring(0, end), NumberStyles.None, CultureInfo.InvariantCulture, out major))
            {
                return false;
            }
            if (end < s.Length && IsLetter(s[end]))
            {
                letter = char.ToUpperInvariant(s[end]);
                subchannel = letter - 'A' + 1;
                end++;
            }
            if (end < s.Length && (s[end] == '.' || s[end] == '-'))
            {
                end++;
                int subStart = end;
                while (end < s.Length && s[end] >= '0' && s[end] <= '9')
                {
                    end++;
                }
                if (end == subStart || end - subStart > 4)
                {
                    return false;
                }
                if (!int.TryParse(s.Substring(subStart, end - subStart), NumberStyles.None, CultureInfo.InvariantCulture, out subchannel))
                {
                    return false;
                }
            }
            return end == s.Length;
        }

        /// <summary>Turns a shipped lettered number into channel.subchannel text. "9A" becomes "9.1". Other text is unchanged.</summary>
        public static string ToDecimal(string number)
        {
            int major;
            int subchannel;
            char letter;
            if (!TryParseParts(number, out major, out subchannel, out letter) || letter == '\0')
            {
                return number;
            }
            return major.ToString(CultureInfo.InvariantCulture) + "." + subchannel.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>True when two channel numbers name the same slot, including a legacy letter and its decimal.</summary>
        public static bool SameNumber(string left, string right)
        {
            if (string.Equals((left ?? string.Empty).Trim(), (right ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            var a = ToDecimal(left);
            var b = ToDecimal(right);
            return !string.IsNullOrWhiteSpace(a)
                && string.Equals(a.Trim(), (b ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Number written to tvg-chno. The saved number is already the published number.
        /// A leftover lettered number is written as its decimal so Emby keeps it.
        /// </summary>
        public static string M3uChannelNumber(string number)
        {
            var published = ToDecimal(number);
            return string.IsNullOrWhiteSpace(published) ? number : published.Trim();
        }

        /// <summary>M3U display name. The channel number is carried in tvg-chno, so the name is left unchanged.</summary>
        public static string M3uChannelName(string number, string name)
        {
            return name;
        }

        /// <summary>Orders 9, then 9.1, 9.2, 9.10, then 10. Unparsed numbers sort after parsed ones.</summary>
        public static int Compare(string left, string right)
        {
            int leftMajor, rightMajor, leftSub, rightSub;
            char leftLetter, rightLetter;
            bool leftOk = TryParseParts(left, out leftMajor, out leftSub, out leftLetter);
            bool rightOk = TryParseParts(right, out rightMajor, out rightSub, out rightLetter);
            if (leftOk && rightOk)
            {
                if (leftMajor != rightMajor)
                {
                    return leftMajor.CompareTo(rightMajor);
                }
                int sub = leftSub.CompareTo(rightSub);
                if (sub != 0)
                {
                    return sub;
                }
            }
            else if (leftOk != rightOk)
            {
                return leftOk ? -1 : 1;
            }
            return string.Compare(left ?? string.Empty, right ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Sorts channels by number: 9, 9.1, 9.2, 9.10, 10.</summary>
        public static void Sort(List<VirtualChannelDefinition> channels)
        {
            if (channels == null || channels.Count < 2)
            {
                return;
            }
            channels.Sort((a, b) => Compare(a != null ? a.Number : null, b != null ? b.Number : null));
        }

        /// <summary>Finds a channel by id first, then by current or legacy channel number.</summary>
        public static VirtualChannelDefinition FindByIdOrNumber(IEnumerable<VirtualChannelDefinition> channels, string idOrNumber)
        {
            if (channels == null || string.IsNullOrWhiteSpace(idOrNumber))
            {
                return null;
            }
            var key = idOrNumber.Trim();
            VirtualChannelDefinition exact = null;
            VirtualChannelDefinition legacy = null;
            foreach (var channel in channels)
            {
                if (channel == null)
                {
                    continue;
                }
                if (string.Equals(channel.Id, key, StringComparison.OrdinalIgnoreCase))
                {
                    return channel;
                }
                if (exact == null && string.Equals((channel.Number ?? string.Empty).Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    exact = channel;
                }
                else if (legacy == null && SameNumber(channel.Number, key))
                {
                    legacy = channel;
                }
            }
            return exact ?? legacy;
        }

        private static bool IsLetter(char ch)
        {
            return (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z');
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
                var published = M3uChannelNumber(n);
                if (keep && !string.IsNullOrWhiteSpace(published) && seen.Add(published))
                {
                    result.Add(published);
                }
            }
            return result;
        }
    }
}
