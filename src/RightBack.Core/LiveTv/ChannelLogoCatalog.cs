using System;
using System.Collections.Generic;
using RightBack.Core.Lineup;
using RightBack.Core.Weather;

namespace RightBack.Core.LiveTv
{
    /// <summary>Visual style for one built-in channel logo.</summary>
    public sealed class ChannelLogoStyle
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string Mark { get; set; }
        public byte BgR { get; set; }
        public byte BgG { get; set; }
        public byte BgB { get; set; }
        public byte FgR { get; set; }
        public byte FgG { get; set; }
        public byte FgB { get; set; }
        public byte AccentR { get; set; }
        public byte AccentG { get; set; }
        public byte AccentB { get; set; }
        public bool IsLocal { get; set; }
        public string CallSign { get; set; }
        public string ChannelNumber { get; set; }
        public string Network { get; set; }
    }

    /// <summary>
    /// Built-in logo keys for every market affiliate, every cable preset, default virtual channels,
    /// synthetic TV Guide / Weather channels, and well-known cable aliases.
    /// </summary>
    public static class ChannelLogoCatalog
    {
        public const int LogoWidth = 320;
        public const int LogoHeight = 180;
        public const string PathPrefix = "/RightBack/Logos/";

        private static readonly Dictionary<string, ChannelLogoStyle> Styles = Build();
        private static readonly Dictionary<string, string> Aliases = BuildAliases();
        private static readonly Dictionary<string, LocalStation> StationsByCallSign = BuildStations();

        public static IEnumerable<string> AllKeys
        {
            get { return Styles.Keys; }
        }

        public static int KnownCount => Styles.Count;

        public static bool TryGetStyle(string key, out ChannelLogoStyle style)
        {
            style = null;
            var normalized = NormalizeKey(key);
            if (normalized == null)
            {
                return false;
            }
            string mapped;
            if (Aliases.TryGetValue(normalized, out mapped))
            {
                normalized = mapped;
            }
            return Styles.TryGetValue(normalized, out style);
        }

        public static ChannelLogoStyle ResolveStyle(string key)
        {
            ChannelLogoStyle style;
            if (TryGetStyle(key, out style))
            {
                var clone = Clone(style);
                string call;
                string number;
                if (TryParseLocalKey(key, out call, out number))
                {
                    clone.ChannelNumber = number.Replace('-', '.');
                    clone.CallSign = call.ToUpperInvariant();
                    clone.Title = clone.CallSign;
                    clone.IsLocal = true;
                    clone.Key = LocalKey(call, clone.ChannelNumber);
                }
                return clone;
            }
            string parsedCall;
            string parsedNumber;
            if (TryParseLocalKey(key, out parsedCall, out parsedNumber))
            {
                LocalStation station;
                string network = null;
                if (TryFindStation(parsedCall, out station))
                {
                    network = station.Network;
                }
                return LocalStyle(parsedCall, parsedNumber.Replace('-', '.'), network);
            }
            return GenericStyle(NormalizeKey(key) ?? "channel");
        }

        public static bool TryParseLocalKey(string key, out string callSign, out string channelNumber)
        {
            callSign = null;
            channelNumber = null;
            var normalized = NormalizeKey(key);
            if (normalized == null || !normalized.StartsWith("local-", StringComparison.Ordinal))
            {
                return false;
            }
            var rest = normalized.Substring("local-".Length);
            int dash = rest.LastIndexOf('-');
            if (dash <= 0 || dash >= rest.Length - 1)
            {
                return false;
            }
            callSign = rest.Substring(0, dash);
            channelNumber = rest.Substring(dash + 1);
            return callSign.Length > 0 && channelNumber.Length > 0;
        }

        /// <summary>Relative plugin path for a logo key, e.g. /RightBack/Logos/mtv.png.</summary>
        public static string RelativePath(string key)
        {
            var normalized = NormalizeKey(key) ?? "channel";
            string mapped;
            if (Aliases.TryGetValue(normalized, out mapped))
            {
                normalized = mapped;
            }
            return PathPrefix + normalized + ".png";
        }

        public static string NormalizeKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return null;
            }
            var s = key.Trim();
            if (s.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            s = s.Replace('\\', '/');
            int slash = s.LastIndexOf('/');
            if (slash >= 0)
            {
                s = s.Substring(slash + 1);
            }
            var sb = new System.Text.StringBuilder();
            foreach (var ch in s.ToLowerInvariant())
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-' || ch == '_' || ch == '.')
                {
                    sb.Append(ch);
                }
            }
            var text = sb.ToString().Trim('.', '-', '_');
            return text.Length == 0 || text.Length > 80 ? null : text;
        }

        public static string LocalKey(string callSign, string channelNumber)
        {
            var call = VirtualChannelStore.Slug(callSign) ?? "local";
            var num = SanitizeNumber(channelNumber);
            return "local-" + call + "-" + num;
        }

        private static Dictionary<string, ChannelLogoStyle> Build()
        {
            var d = new Dictionary<string, ChannelLogoStyle>(StringComparer.OrdinalIgnoreCase);

            foreach (var preset in CableChannelCatalog.All)
            {
                d[preset.Id] = CableStyle(preset.Id, preset.Name, preset.StationAlias);
            }

            d["classic-tv"] = Badge("classic-tv", "WBRB", "CLASSIC TV", "TV", 18, 32, 74, 255, 214, 90, 240, 240, 245);
            d["movie-night"] = Badge("movie-night", "MOVIE", "NIGHT", "MN", 48, 12, 28, 255, 210, 120, 255, 80, 90);
            d[TvGuideChannelBuilder.ChannelId] = Badge(TvGuideChannelBuilder.ChannelId, "TV", "GUIDE", "GD", 12, 48, 92, 255, 220, 80, 80, 200, 255);
            d[WeatherSlideRenderer.WeatherChannelId] = Badge(WeatherSlideRenderer.WeatherChannelId, "LOCAL", "WEATHER", "WX", 8, 56, 120, 255, 255, 255, 80, 180, 255);
            d["weather-channel"] = Badge("weather-channel", "WEATHER", "CHANNEL", "WX", 8, 56, 120, 255, 255, 255, 80, 180, 255);

            // Extra cable brands named in filler aliases / user-facing packs, even when they are not catalog presets.
            AddCable(d, "hbo", "HBO", "HOME BOX", 20, 20, 20, 255, 255, 255, 180, 180, 180);
            AddCable(d, "showtime", "SHO", "SHOWTIME", 180, 20, 30, 255, 255, 255, 255, 210, 80);
            AddCable(d, "espn", "ESPN", "SPORTS", 180, 20, 20, 255, 255, 255, 20, 20, 20);
            AddCable(d, "fx", "FX", "FEARLESS", 10, 10, 10, 255, 255, 255, 220, 40, 40);
            AddCable(d, "amc", "AMC", "MOVIES", 20, 20, 20, 255, 210, 80, 180, 40, 40);
            AddCable(d, "bravo", "BRAVO", "POP", 90, 20, 110, 255, 255, 255, 255, 180, 40);
            AddCable(d, "history", "HISTORY", "CHANNEL", 40, 28, 12, 255, 220, 140, 180, 140, 60);
            AddCable(d, "ae", "A&E", "NETWORK", 20, 20, 20, 255, 255, 255, 200, 40, 40);
            AddCable(d, "food-network", "FOOD", "NETWORK", 200, 40, 40, 255, 255, 255, 255, 200, 80);
            AddCable(d, "hgtv", "HGTV", "HOME", 40, 140, 70, 255, 255, 255, 240, 220, 80);
            AddCable(d, "tlc", "TLC", "LIFE", 200, 40, 90, 255, 255, 255, 80, 200, 220);
            AddCable(d, "cnn", "CNN", "NEWS", 180, 16, 24, 255, 255, 255, 20, 20, 20);
            AddCable(d, "adult-swim", "SWIM", "ADULT", 10, 10, 10, 255, 255, 255, 80, 220, 255);
            AddCable(d, "metv", "ME TV", "CLASSIC", 20, 50, 120, 255, 220, 80, 255, 255, 255);
            AddCable(d, "ion", "ION", "TELEVISION", 40, 20, 80, 255, 255, 255, 180, 80, 255);

            foreach (var kv in LineupResolver.AllBuiltInStations())
            {
                foreach (var s in kv.Value)
                {
                    var key = LocalKey(s.CallSign, s.ChannelNumber);
                    d[key] = LocalStyle(s.CallSign, s.ChannelNumber, s.Network);
                    // Call-sign-only key uses the station's iconic number.
                    var callKey = VirtualChannelStore.Slug(s.CallSign);
                    if (!string.IsNullOrEmpty(callKey) && !d.ContainsKey(callKey))
                    {
                        d[callKey] = LocalStyle(s.CallSign, s.ChannelNumber, s.Network);
                    }
                }
            }

            return d;
        }

        private static Dictionary<string, string> BuildAliases()
        {
            var a = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "nick", "nickelodeon" },
                { "nick-at-nite", "tv-land" },
                { "cartoon", "cartoon-network" },
                { "cartoon_network", "cartoon-network" },
                { "cn", "cartoon-network" },
                { "disney", "disney-channel" },
                { "disney_channel", "disney-channel" },
                { "comedy", "comedy-central" },
                { "comedy_central", "comedy-central" },
                { "usa", "usa-network" },
                { "usa_network", "usa-network" },
                { "sci-fi", "syfy" },
                { "scifi", "syfy" },
                { "sci_fi", "syfy" },
                { "discovery-channel", "discovery" },
                { "tvland", "tv-land" },
                { "tv_land", "tv-land" },
                { "classic_movies", "classic-movies" },
                { "classic_sports", "classic-sports" },
                { "weather", "weather-local" },
                { "weather_local", "weather-local" },
                { "tv_guide", "tv-guide" },
                { "guide", "tv-guide" },
                { "wbrb-classic-tv", "classic-tv" },
                { "wbrb-movie-night", "movie-night" },
                { "a-e", "ae" },
                { "a_e", "ae" },
                { "aande", "ae" },
                { "food", "food-network" },
                { "food_network", "food-network" },
                { "adult_swim", "adult-swim" },
                { "adultswim", "adult-swim" },
                { "me-tv", "metv" },
                { "me_tv", "metv" },
                { "ion-television", "ion" }
            };
            return a;
        }

        private static Dictionary<string, LocalStation> BuildStations()
        {
            var d = new Dictionary<string, LocalStation>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in LineupResolver.AllBuiltInStations())
            {
                foreach (var s in kv.Value)
                {
                    if (!string.IsNullOrWhiteSpace(s.CallSign) && !d.ContainsKey(s.CallSign))
                    {
                        d[s.CallSign] = s;
                    }
                }
            }
            return d;
        }

        public static bool TryFindStation(string callSign, out LocalStation station)
        {
            station = null;
            if (string.IsNullOrWhiteSpace(callSign))
            {
                return false;
            }
            return StationsByCallSign.TryGetValue(callSign.Trim(), out station);
        }

        private static void AddCable(Dictionary<string, ChannelLogoStyle> d, string key, string title, string subtitle, byte br, byte bg, byte bb, byte fr, byte fg, byte fb, byte ar, byte ag, byte ab)
        {
            if (!d.ContainsKey(key))
            {
                d[key] = Badge(key, title, subtitle, title.Length <= 4 ? title : key.ToUpperInvariant(), br, bg, bb, fr, fg, fb, ar, ag, ab);
            }
        }

        private static ChannelLogoStyle CableStyle(string id, string name, string alias)
        {
            switch (id)
            {
                case "mtv": return Badge(id, "MTV", "MUSIC TV", "M", 255, 220, 0, 10, 10, 10, 10, 10, 10);
                case "vh1": return Badge(id, "VH1", "POP", "V", 180, 20, 90, 255, 255, 255, 255, 210, 80);
                case "nickelodeon": return Badge(id, "NICK", "KIDS", "N", 255, 120, 0, 255, 255, 255, 20, 20, 20);
                case "cartoon-network": return Badge(id, "CN", "CARTOON", "CN", 0, 0, 0, 255, 255, 255, 0, 180, 255);
                case "disney-channel": return Badge(id, "DISNEY", "CHANNEL", "D", 20, 50, 140, 255, 255, 255, 80, 180, 255);
                case "comedy-central": return Badge(id, "COMEDY", "CENTRAL", "CC", 20, 20, 20, 255, 220, 40, 255, 255, 255);
                case "usa-network": return Badge(id, "USA", "NETWORK", "USA", 10, 40, 110, 255, 255, 255, 200, 30, 40);
                case "tnt": return Badge(id, "TNT", "DRAMA", "TNT", 180, 20, 30, 255, 255, 255, 255, 210, 80);
                case "tbs": return Badge(id, "TBS", "VERY FUNNY", "TBS", 20, 90, 50, 255, 255, 255, 255, 210, 40);
                case "syfy": return Badge(id, "SYFY", "SCI-FI", "SF", 20, 10, 50, 180, 220, 255, 120, 80, 255);
                case "discovery": return Badge(id, "DISC", "DISCOVERY", "D", 10, 40, 70, 255, 255, 255, 80, 180, 90);
                case "classic-movies": return Badge(id, "HBO", "CLASSIC MOVIES", "HBO", 18, 18, 18, 255, 255, 255, 200, 200, 200);
                case "classic-sports": return Badge(id, "ESPN", "CLASSIC SPORTS", "ESP", 170, 16, 24, 255, 255, 255, 20, 20, 20);
                case "tv-land": return Badge(id, "TV LAND", "NICK AT NITE", "TVL", 90, 20, 110, 255, 220, 80, 255, 255, 255);
                default: return Badge(id, Trunc(name, 10), alias ?? "CABLE", "TV", 24, 36, 72, 255, 255, 255, 80, 180, 255);
            }
        }

        public static ChannelLogoStyle LocalStyle(string callSign, string channelNumber, string network)
        {
            byte br, bg, bb, ar, ag, ab;
            NetworkColors(network, out br, out bg, out bb, out ar, out ag, out ab);
            var key = LocalKey(callSign, channelNumber);
            return new ChannelLogoStyle
            {
                Key = key,
                Title = (callSign ?? "TV").ToUpperInvariant(),
                Subtitle = NetworkLabel(network),
                Mark = NetworkMark(network),
                BgR = br, BgG = bg, BgB = bb,
                FgR = 255, FgG = 255, FgB = 255,
                AccentR = ar, AccentG = ag, AccentB = ab,
                IsLocal = true,
                CallSign = (callSign ?? string.Empty).ToUpperInvariant(),
                ChannelNumber = string.IsNullOrWhiteSpace(channelNumber) ? "" : channelNumber.Trim(),
                Network = network
            };
        }

        public static void NetworkColors(string network, out byte br, out byte bg, out byte bb, out byte ar, out byte ag, out byte ab)
        {
            var n = (network ?? string.Empty).Trim().ToUpperInvariant();
            switch (n)
            {
                case "CBS": br = 10; bg = 28; bb = 72; ar = 80; ag = 160; ab = 255; break;
                case "NBC": br = 20; bg = 20; bb = 28; ar = 240; ag = 180; ab = 40; break;
                case "ABC": br = 18; bg = 18; bb = 18; ar = 240; ag = 200; ab = 40; break;
                case "FOX": br = 12; bg = 28; bb = 64; ar = 240; ag = 90; ab = 30; break;
                case "CW": br = 10; bg = 70; bb = 40; ar = 80; ag = 220; ab = 90; break;
                case "PBS": br = 16; bg = 48; bb = 96; ar = 80; ag = 170; ab = 230; break;
                case "MNT":
                case "MY":
                case "MYNETWORKTV": br = 20; bg = 70; bb = 40; ar = 180; ag = 220; ab = 40; break;
                case "METV":
                case "ME": br = 20; bg = 50; bb = 120; ar = 255; ag = 210; ab = 60; break;
                case "ION": br = 40; bg = 20; bb = 80; ar = 180; ag = 80; ab = 255; break;
                default: br = 28; bg = 32; bb = 48; ar = 220; ag = 180; ab = 60; break; // IND / independent
            }
        }

        public static string NetworkLabel(string network)
        {
            var n = (network ?? string.Empty).Trim().ToUpperInvariant();
            if (n == "MNT" || n == "MY") return "MYNETWORKTV";
            if (n == "IND" || n.Length == 0) return "INDEPENDENT";
            return n;
        }

        public static string NetworkMark(string network)
        {
            var n = (network ?? string.Empty).Trim().ToUpperInvariant();
            if (n == "MNT" || n == "MY" || n == "MYNETWORKTV") return "MY";
            if (n == "IND" || n.Length == 0) return "IND";
            if (n.Length <= 4) return n;
            return n.Substring(0, 4);
        }

        private static ChannelLogoStyle Badge(string key, string title, string subtitle, string mark, byte br, byte bg, byte bb, byte fr, byte fg, byte fb, byte ar, byte ag, byte ab)
        {
            return new ChannelLogoStyle
            {
                Key = key,
                Title = title,
                Subtitle = subtitle,
                Mark = mark,
                BgR = br, BgG = bg, BgB = bb,
                FgR = fr, FgG = fg, FgB = fb,
                AccentR = ar, AccentG = ag, AccentB = ab
            };
        }

        private static ChannelLogoStyle GenericStyle(string key)
        {
            int hash = 17;
            foreach (var ch in key)
            {
                hash = hash * 31 + ch;
            }
            byte br = (byte)(24 + (hash & 63));
            byte bg = (byte)(28 + ((hash >> 6) & 63));
            byte bb = (byte)(48 + ((hash >> 12) & 63));
            var title = key.Replace('-', ' ').Replace('_', ' ').ToUpperInvariant();
            if (title.Length > 12) title = title.Substring(0, 12);
            return Badge(key, title, "CHANNEL", "TV", br, bg, bb, 255, 255, 255, 240, 200, 80);
        }

        private static ChannelLogoStyle Clone(ChannelLogoStyle s)
        {
            return new ChannelLogoStyle
            {
                Key = s.Key,
                Title = s.Title,
                Subtitle = s.Subtitle,
                Mark = s.Mark,
                BgR = s.BgR, BgG = s.BgG, BgB = s.BgB,
                FgR = s.FgR, FgG = s.FgG, FgB = s.FgB,
                AccentR = s.AccentR, AccentG = s.AccentG, AccentB = s.AccentB,
                IsLocal = s.IsLocal,
                CallSign = s.CallSign,
                ChannelNumber = s.ChannelNumber,
                Network = s.Network
            };
        }

        private static string SanitizeNumber(string channelNumber)
        {
            if (string.IsNullOrWhiteSpace(channelNumber))
            {
                return "0";
            }
            var sb = new System.Text.StringBuilder();
            foreach (var ch in channelNumber.Trim())
            {
                if ((ch >= '0' && ch <= '9') || ch == '.')
                {
                    sb.Append(ch);
                }
            }
            var t = sb.ToString().Trim('.');
            return t.Length == 0 ? "0" : t.Replace('.', '-');
        }

        private static string Trunc(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= n ? s : s.Substring(0, n);
        }
    }
}
