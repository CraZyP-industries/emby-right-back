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
            char letter;
            return TryParse(number, out major, out letter);
        }

        /// <summary>Parses a channel number into its major digits and optional letter suffix.</summary>
        public static bool TryParse(string number, out int major, out char letter)
        {
            major = 0;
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
            if (end < s.Length && IsLetter(s[end]))
            {
                letter = char.ToUpperInvariant(s[end]);
                end++;
            }
            if (end < s.Length && s[end] != '.' && s[end] != '-')
            {
                return false;
            }
            return int.TryParse(s.Substring(0, letter == '\0' ? end : end - 1), NumberStyles.None, CultureInfo.InvariantCulture, out major);
        }

        /// <summary>
        /// Number written to tvg-chno. Emby's M3U parser keeps a channel number only when it parses as a number,
        /// so a lettered number such as 9A is published as 9.1. The saved number and the client lineup stay 9A.
        /// </summary>
        public static string M3uChannelNumber(string number)
        {
            int major;
            char letter;
            if (!TryParse(number, out major, out letter) || letter == '\0')
            {
                return number;
            }
            return major.ToString(CultureInfo.InvariantCulture) + "." + LetterRank(letter).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Emby channel name that still shows the lettered number, for example "9A My9".</summary>
        public static string M3uChannelName(string number, string name)
        {
            int major;
            char letter;
            if (!TryParse(number, out major, out letter) || letter == '\0')
            {
                return name;
            }
            var label = (number ?? string.Empty).Trim().ToUpperInvariant();
            var title = name ?? string.Empty;
            if (title.StartsWith(label + " ", StringComparison.OrdinalIgnoreCase) || string.Equals(title, label, StringComparison.OrdinalIgnoreCase))
            {
                return title;
            }
            return string.IsNullOrWhiteSpace(title) ? label : label + " " + title;
        }

        /// <summary>Orders 9, then 9A, 9B, 9C, then 10. Unparsed numbers sort after parsed ones.</summary>
        public static int Compare(string left, string right)
        {
            int leftMajor, rightMajor;
            char leftLetter, rightLetter;
            bool leftOk = TryParse(left, out leftMajor, out leftLetter);
            bool rightOk = TryParse(right, out rightMajor, out rightLetter);
            if (leftOk && rightOk)
            {
                if (leftMajor != rightMajor)
                {
                    return leftMajor.CompareTo(rightMajor);
                }
                int letter = LetterRank(leftLetter).CompareTo(LetterRank(rightLetter));
                if (letter != 0)
                {
                    return letter;
                }
            }
            else if (leftOk != rightOk)
            {
                return leftOk ? -1 : 1;
            }
            return string.Compare(left ?? string.Empty, right ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Sorts channels by number: 9, 9A, 9B, 10.</summary>
        public static void Sort(List<VirtualChannelDefinition> channels)
        {
            if (channels == null || channels.Count < 2)
            {
                return;
            }
            channels.Sort((a, b) => Compare(a != null ? a.Number : null, b != null ? b.Number : null));
        }

        private static bool IsLetter(char ch)
        {
            return (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z');
        }

        private static int LetterRank(char letter)
        {
            return letter == '\0' ? 0 : letter - 'A' + 1;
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
