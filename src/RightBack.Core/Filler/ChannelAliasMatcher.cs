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
            { "cbs", new[] { "wcbs", "kcbs", "wbbm", "kyw", "wbz", "ktvt", "wusa", "khou", "kpix" } },
            { "abc", new[] { "wabc", "kabc", "wls", "wpvi", "wcvb", "wfaa", "wjla", "wsb", "ktrk", "kgo" } },
            { "fox", new[] { "wnyw", "wnew", "kttv", "wfld", "wtxf", "wfxt", "kdfw", "wttg", "waga", "kriv", "ktvu" } },
            { "pbs", new[] { "wnet", "wliw", "kcet", "wttw", "whyy", "wgbh", "wgbx", "kera", "weta", "kuht", "kqed", "wybe", "wgtv" } },
            { "cw", new[] { "wpix", "ktla", "wgn", "wwor", "wphl", "kron", "wpch", "wbfs" } },
            { "ind", new[] { "wpix", "wwor", "wor", "wgn", "kcal", "wsbk", "whdh", "wpch", "wnew", "wplg", "wmyd", "wgcl" } },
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

        // cable / basic-cable station names a filler clip may be named after (lower case, underscores)
        private static readonly HashSet<string> CableStations = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mtv", "vh1", "nickelodeon", "nick", "nick_at_nite", "cartoon_network", "disney_channel", "comedy_central", "usa_network",
            "tnt", "tbs", "syfy", "sci_fi", "discovery", "espn", "hbo", "tv_land", "tvland", "cnn", "a_e", "amc", "fx"
        };

        // station name variants -> the name used by the cable presets (StationAlias)
        private static readonly Dictionary<string, string> Synonyms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "nick", "nickelodeon" }, { "nick_at_nite", "nickelodeon" }, { "cn", "cartoon_network" }, { "cartoonnetwork", "cartoon_network" },
            { "cartoon", "cartoon_network" }, { "usa", "usa_network" }, { "usanetwork", "usa_network" }, { "comedycentral", "comedy_central" },
            { "disney", "disney_channel" }, { "disneychannel", "disney_channel" }, { "scifi", "syfy" }, { "sci_fi", "syfy" }, { "tvland", "tv_land" },
            { "mtv2", "mtv" }
        };

        /// <summary>Folds a station name to its preset name: "Nick" -> "nickelodeon", "Cartoon-Network" -> "cartoon_network". Null when blank.</summary>
        public static string Canonical(string s)
        {
            var n = Normalize(s);
            if (n == null)
            {
                return null;
            }
            string mapped;
            return Synonyms.TryGetValue(n, out mapped) ? mapped : n;
        }

        /// <summary>True when the (normalized) token is a network, call sign or well-known cable station name.</summary>
        public static bool IsKnownStation(string token)
        {
            var n = Normalize(token);
            if (n == null)
            {
                return false;
            }
            if (Networks.ContainsKey(n) || CableStations.Contains(n) || Synonyms.ContainsKey(n))
            {
                return true;
            }
            foreach (var kv in Networks)
            {
                if (Array.IndexOf(kv.Value, n) >= 0)
                {
                    return true;
                }
            }
            foreach (var call in RightBack.Core.Lineup.StationHistoryCatalog.Default.AllCallSigns())
            {
                if (string.Equals(call, n, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(call, n.Replace("_", string.Empty), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The broadcast network of a call sign ("wcbs" -> "cbs"), or null when unknown / the independent group.</summary>
        public static string NetworkOf(string callSign)
        {
            var n = Normalize(callSign);
            if (n == null)
            {
                return null;
            }
            foreach (var kv in Networks)
            {
                if (kv.Key == "ind" || kv.Key == "cw")
                {
                    continue;
                }
                if (Array.IndexOf(kv.Value, n) >= 0)
                {
                    return kv.Key;
                }
            }
            return null;
        }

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
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in indexedChannels)
            {
                // The index passes the station of every clip, so most are repeats.
                if (c == null || !seen.Add(c))
                {
                    continue;
                }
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

            // call-sign aliases, e.g. wwor <-> wor, plus historical pairs from the station catalog
            foreach (var a in AliasList(req))
            {
                foreach (var c in indexed)
                {
                    if ((c == a || TokenMatch(c, a)) && !direct.Contains(c))
                    {
                        direct.Add(c);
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

        private static List<string> AliasList(string req)
        {
            var list = new List<string>();
            string[] aliases;
            if (CallSignAliases.TryGetValue(req, out aliases))
            {
                foreach (var a in aliases)
                {
                    if (!list.Contains(a))
                    {
                        list.Add(a);
                    }
                }
            }
            var compact = req.Replace("_", string.Empty);
            foreach (var a in RightBack.Core.Lineup.StationHistoryCatalog.Default.AliasesFor(compact))
            {
                var n = Normalize(a);
                if (n != null && !list.Contains(n))
                {
                    list.Add(n);
                }
            }
            return list;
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
