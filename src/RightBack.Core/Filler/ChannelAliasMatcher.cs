using System;
using System.Collections.Generic;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// Maps a requested channel/network name (e.g. "nbc", "wnbc", "fox") to the channel keys that
    /// actually exist in the filler index (e.g. "ny_wnbc").
    /// Order: exact normalized match, then suffix/token match, then network/call-sign aliases.
    /// When a market is given, channels with that market prefix (e.g. "ny_") are preferred.
    /// </summary>
    public static class ChannelAliasMatcher
    {
        // network -> call signs (classic and current affiliates)
        private static readonly Dictionary<string, string[]> Networks = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "nbc", new[] { "wnbc", "knbc", "wmaq", "wcau", "wbts", "kxas", "wrc", "wxia", "kprc", "kntv" } },
            { "cbs", new[] { "wcbs", "kcbs", "wbbm", "kyw", "wbz", "ktvt", "wusa", "wgcl", "khou", "kpix" } },
            { "abc", new[] { "wabc", "kabc", "wls", "wpvi", "wcvb", "wfaa", "wjla", "wsb", "ktrk", "kgo" } },
            { "fox", new[] { "wnyw", "wnew", "kttv", "wfld", "wtxf", "wfxt", "kdfw", "wttg", "waga", "kriv", "ktvu" } },
            { "pbs", new[] { "wnet", "wliw", "kcet", "wttw", "whyy", "wgbh", "wgbx", "kera", "weta", "kuht", "kqed", "wybe", "wgtv" } },
            { "cw", new[] { "wpix", "ktla", "wgn", "wwor" } },
            { "ind", new[] { "wpix", "wwor", "wor", "wgn", "kcal", "wsbk", "whdh", "wpch", "wnew" } },
        };

        // call sign aliases that refer to the same station
        private static readonly Dictionary<string, string[]> CallSignAliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "wwor", new[] { "wor" } },
            { "wor", new[] { "wwor" } },
            { "wnyw", new[] { "wnew" } },
            { "wnew", new[] { "wnyw" } },
        };

        private static readonly Dictionary<string, string[]> MarketPrefixes = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "nyc", new[] { "ny" } }, { "newyork", new[] { "ny" } }, { "new_york", new[] { "ny" } }, { "ny", new[] { "ny" } },
            { "la", new[] { "la" } }, { "losangeles", new[] { "la" } },
            { "chicago", new[] { "chi", "chicago" } },
            { "philadelphia", new[] { "phl", "philly" } }, { "philly", new[] { "phl", "philly" } },
            { "boston", new[] { "bos", "boston" } },
            { "dallas", new[] { "dal", "dfw" } },
            { "houston", new[] { "hou" } },
            { "atlanta", new[] { "atl" } },
            { "dc", new[] { "dc", "was" } }, { "washington", new[] { "dc", "was" } },
            { "sanfrancisco", new[] { "sf" } },
        };

        public static string Normalize(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return null;
            }
            return s.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
        }

        /// <summary>
        /// Returns the indexed channel keys that match the request, best first. Empty when none match.
        /// </summary>
        public static List<string> Resolve(string requested, IEnumerable<string> indexedChannels, string market = null)
        {
            var result = new List<string>();
            var req = Normalize(requested);
            if (req == null || indexedChannels == null)
            {
                return result;
            }

            var indexed = new List<string>();
            foreach (var c in indexedChannels)
            {
                var n = Normalize(c);
                if (n != null && !indexed.Contains(n))
                {
                    indexed.Add(n);
                }
            }
            indexed.Sort(StringComparer.Ordinal);

            // 1. exact
            if (indexed.Contains(req))
            {
                result.Add(req);
                return result;
            }

            // 2. suffix / token match: "wnbc" -> "ny_wnbc"
            var direct = new List<string>();
            foreach (var c in indexed)
            {
                if (TokenMatch(c, req))
                {
                    direct.Add(c);
                }
            }

            // call-sign aliases, e.g. wwor <-> wor
            string[] aliases;
            if (CallSignAliases.TryGetValue(req, out aliases))
            {
                foreach (var a in aliases)
                {
                    foreach (var c in indexed)
                    {
                        if ((c == a || TokenMatch(c, a)) && !direct.Contains(c))
                        {
                            direct.Add(c);
                        }
                    }
                }
            }

            // 3. network -> call signs
            if (direct.Count == 0)
            {
                string[] signs;
                if (Networks.TryGetValue(req, out signs))
                {
                    foreach (var sign in signs)
                    {
                        foreach (var c in indexed)
                        {
                            if ((c == sign || TokenMatch(c, sign)) && !direct.Contains(c))
                            {
                                direct.Add(c);
                            }
                        }
                    }
                }
                else
                {
                    // request is a call sign: find its network, then other affiliates of that network
                    foreach (var kv in Networks)
                    {
                        if (Array.IndexOf(kv.Value, req) < 0)
                        {
                            continue;
                        }
                        foreach (var sign in kv.Value)
                        {
                            foreach (var c in indexed)
                            {
                                if ((c == sign || TokenMatch(c, sign)) && !direct.Contains(c))
                                {
                                    direct.Add(c);
                                }
                            }
                        }
                    }
                }
            }

            return PreferMarket(direct, market);
        }

        private static bool TokenMatch(string channel, string token)
        {
            if (channel.Length <= token.Length)
            {
                return false;
            }
            if (!channel.EndsWith(token, StringComparison.Ordinal))
            {
                return false;
            }
            char before = channel[channel.Length - token.Length - 1];
            return before == '_' || before == '.';
        }

        private static List<string> PreferMarket(List<string> matches, string market)
        {
            var m = Normalize(market);
            if (m == null || matches.Count < 2)
            {
                return matches;
            }
            string[] prefixes;
            if (!MarketPrefixes.TryGetValue(m, out prefixes))
            {
                prefixes = new[] { m };
            }
            var preferred = new List<string>();
            foreach (var c in matches)
            {
                foreach (var p in prefixes)
                {
                    if (c.StartsWith(p + "_", StringComparison.Ordinal))
                    {
                        preferred.Add(c);
                        break;
                    }
                }
            }
            return preferred.Count > 0 ? preferred : matches;
        }
    }
}
