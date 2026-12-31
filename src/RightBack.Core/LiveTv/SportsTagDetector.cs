using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Detects sports channels and sports programmes from group, name, and XMLTV categories.
    /// Conservative: a single sports token is enough, but generic words such as "game" are ignored.
    /// </summary>
    public static class SportsTagDetector
    {
        public const string XmltvCategory = "Sports";
        public const string M3uTypeValue = "sports";

        private static readonly string[] Tokens =
        {
            "sport", "sports", "espn", "nfl", "nba", "mlb", "nhl", "mls",
            "soccer", "football", "fifa", "ufc", "mma", "golf", "tennis",
            "nascar", "olympic", "olympics", "boxing", "hockey", "baseball",
            "basketball", "cricket", "rugby", "f1", "formula 1", "motogp"
        };

        public static bool IsSportsChannel(string groupTitle, string channelName, IEnumerable<string> xmltvCategories = null)
        {
            if (ContainsSportsToken(groupTitle) || ContainsSportsToken(channelName))
            {
                return true;
            }
            if (xmltvCategories == null)
            {
                return false;
            }
            foreach (var category in xmltvCategories)
            {
                if (ContainsSportsToken(category))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsSportsProgramme(string title, string subTitle, IEnumerable<string> xmltvCategories)
        {
            if (ContainsSportsToken(title) || ContainsSportsToken(subTitle))
            {
                return true;
            }
            if (xmltvCategories == null)
            {
                return false;
            }
            foreach (var category in xmltvCategories)
            {
                if (ContainsSportsToken(category))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool ContainsSportsToken(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }
            string s = value.Trim().ToLowerInvariant();
            for (int i = 0; i < Tokens.Length; i++)
            {
                if (ContainsWord(s, Tokens[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsWord(string haystack, string token)
        {
            int start = 0;
            while (start <= haystack.Length - token.Length)
            {
                int at = haystack.IndexOf(token, start, StringComparison.Ordinal);
                if (at < 0)
                {
                    return false;
                }
                bool leftOk = at == 0 || !char.IsLetterOrDigit(haystack[at - 1]);
                int end = at + token.Length;
                bool rightOk = end >= haystack.Length || !char.IsLetterOrDigit(haystack[end]);
                if (leftOk && rightOk)
                {
                    return true;
                }
                start = at + 1;
            }
            return false;
        }
    }
}
