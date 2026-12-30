using System;
using System.Collections.Concurrent;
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
        private static readonly ConcurrentDictionary<string, ChannelLogoStyle> RememberedLocalStyles =
            new ConcurrentDictionary<string, ChannelLogoStyle>(StringComparer.OrdinalIgnoreCase);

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
                    clone.ChannelNumber = number;
                    clone.CallSign = call.ToUpperInvariant();
                    clone.Title = clone.CallSign;
                    clone.IsLocal = true;
                    clone.Key = LocalKey(call, clone.ChannelNumber);
                    if (string.IsNullOrWhiteSpace(clone.Network))
                    {
                        LocalStation known;
                        if (TryFindStation(call, out known))
                        {
                            return LocalStyle(known.CallSign, clone.ChannelNumber, known.Network);
                        }
                    }
                }
                return clone;
            }

            string parsedCall;
            string parsedNumber;
            if (TryParseLocalKey(key, out parsedCall, out parsedNumber))
            {
                ChannelLogoStyle remembered;
                var normalized = NormalizeKey(key);
                if (normalized != null && RememberedLocalStyles.TryGetValue(normalized, out remembered))
                {
                    return Clone(remembered);
                }

                LocalStation station;
                if (TryFindStation(parsedCall, out station))
                {
                    var number = string.IsNullOrWhiteSpace(parsedNumber) ? station.ChannelNumber : parsedNumber;
                    if (IsDuplicateChannelSlug(parsedNumber, station.ChannelNumber))
                    {
                        number = station.ChannelNumber;
                    }
                    return LocalStyle(station.CallSign, number, station.Network);
                }

                var canonical = LocalKey(parsedCall, parsedNumber);
                if (RememberedLocalStyles.TryGetValue(canonical, out remembered))
                {
                    return Clone(remembered);
                }

                return LocalStyle(parsedCall, parsedNumber, InferNetworkFromCallSign(parsedCall));
            }

            ChannelLogoStyle overlay;
            var overlayKey = NormalizeKey(key);
            if (overlayKey != null && RememberedLocalStyles.TryGetValue(overlayKey, out overlay))
            {
                return Clone(overlay);
            }
            return GenericStyle(overlayKey ?? "channel");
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
            if (rest.Length == 0)
            {
                return false;
            }

            var parts = rest.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                return false;
            }

            int numberStart = parts.Length;
            while (numberStart > 1 && IsChannelNumberPart(parts[numberStart - 1]))
            {
                numberStart--;
            }
            if (numberStart <= 0 || numberStart >= parts.Length)
            {
                int dash = rest.LastIndexOf('-');
                if (dash <= 0 || dash >= rest.Length - 1)
                {
                    return false;
                }
                callSign = CleanCallSign(rest.Substring(0, dash)) ?? rest.Substring(0, dash);
                channelNumber = rest.Substring(dash + 1).Replace('-', '.');
                return callSign.Length > 0 && channelNumber.Length > 0;
            }

            var callParts = new string[numberStart];
            Array.Copy(parts, callParts, numberStart);
            callSign = CleanCallSign(string.Join("-", callParts)) ?? string.Join("-", callParts);
            channelNumber = FormatChannelNumberParts(parts, numberStart);

            LocalStation station;
            if (TryFindStation(callSign, out station) && IsDuplicateChannelSlug(channelNumber, station.ChannelNumber))
            {
                channelNumber = station.ChannelNumber;
            }
            return !string.IsNullOrEmpty(callSign) && !string.IsNullOrEmpty(channelNumber);
        }

        /// <summary>Stores a local badge style so later PNG requests for the same key keep the parsed network.</summary>
        public static void RememberLocalStyle(ChannelLogoStyle style)
        {
            if (style == null || string.IsNullOrWhiteSpace(style.Key))
            {
                return;
            }
            var key = NormalizeKey(style.Key);
            if (key == null)
            {
                return;
            }
            RememberedLocalStyles[key] = Clone(style);
            ChannelLogoCache.Forget(key);
        }

        public static void ClearRememberedLocalStyles()
        {
            RememberedLocalStyles.Clear();
        }

        /// <summary>Strips a trailing channel number from labels such as "WNBC 4" or "WNBC-4".</summary>
        public static string CleanCallSign(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            var s = value.Trim();
            int paren = s.IndexOf('(');
            if (paren > 0)
            {
                s = s.Substring(0, paren).Trim();
            }
            s = StripTrailingChannelNumber(s);
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        /// <summary>Canonical network token, e.g. NBC, CBS, MYNETWORKTV → MNT. Unknown values are uppercased.</summary>
        public static string NormalizeNetwork(string network)
        {
            if (string.IsNullOrWhiteSpace(network))
            {
                return null;
            }
            var n = network.Trim().ToUpperInvariant();
            n = n.Replace("_", " ").Replace("-", " ");
            while (n.Contains("  "))
            {
                n = n.Replace("  ", " ");
            }
            if (n.EndsWith(" HD", StringComparison.Ordinal))
            {
                n = n.Substring(0, n.Length - 3).Trim();
            }
            if (n.EndsWith(" TV", StringComparison.Ordinal) && n != "ME TV")
            {
                n = n.Substring(0, n.Length - 3).Trim();
            }
            switch (n)
            {
                case "CBS":
                case "NBC":
                case "ABC":
                case "FOX":
                case "CW":
                case "PBS":
                case "NET":
                case "PARAMOUNT":
                case "DUMONT":
                case "ION":
                case "UPN":
                case "WB":
                    return n;
                case "FOX5PLUS":
                case "FOX 5+":
                    return "FOX5PLUS";
                case "MNT":
                case "MY":
                case "MYNET":
                case "MYNETWORK":
                case "MYNETWORKTV":
                case "MY NETWORK TV":
                case "MY NET":
                    return "MNT";
                case "METV":
                case "ME TV":
                case "ME":
                    return "METV";
                case "MHZ WORLDVIEW":
                case "MHZWORLDVIEW":
                    return "MHZ WORLDVIEW";
                case "IND":
                case "INDEPENDENT":
                case "INDIE":
                    return "IND";
                default:
                    return n;
            }
        }

        public static bool IsKnownNetwork(string network)
        {
            var n = NormalizeNetwork(network);
            return n == "CBS" || n == "NBC" || n == "ABC" || n == "FOX" || n == "CW" || n == "PBS"
                || n == "NET" || n == "PARAMOUNT" || n == "DUMONT" || n == "MHZ WORLDVIEW"
                || n == "MNT" || n == "IND" || n == "ION" || n == "METV";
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
            var cleaned = CleanCallSign(callSign) ?? callSign;
            var call = VirtualChannelStore.Slug(cleaned) ?? "local";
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

            d["xmas-movies"] = Badge("xmas-movies", "MOVIES", "HOLIDAY", "XM", 18, 72, 36, 255, 236, 180, 220, 40, 40);
            d["xmas-alt"] = Badge("xmas-alt", "CULT", "HOLIDAY", "XA", 48, 18, 28, 255, 210, 160, 180, 40, 80);
            d["xmas-sitcoms"] = Badge("xmas-sitcoms", "SITCOM", "HOLIDAY", "XS", 28, 48, 88, 255, 230, 160, 80, 180, 220);
            d["creepmas"] = Badge("creepmas", "CREEP", "MAS", "CR", 18, 28, 22, 210, 255, 180, 80, 180, 70);
            d["henson-xmas"] = Badge("henson-xmas", "PUPPET", "HOLIDAY", "PP", 72, 28, 48, 255, 230, 200, 240, 160, 60);
            d["rankin-bass"] = Badge("rankin-bass", "STOP", "MOTION", "SM", 36, 28, 64, 255, 220, 140, 200, 80, 60);
            d["xmas-tv"] = Badge("xmas-tv", "TIME", "CAPSULE", "TV", 24, 36, 72, 255, 236, 180, 80, 160, 220);
            d["halloween-family"] = Badge("halloween-family", "FAMILY", "HALLOWEEN", "HF", 72, 36, 12, 255, 220, 140, 240, 140, 40);
            d["halloween-after-dark"] = Badge("halloween-after-dark", "AFTER", "DARK", "HD", 16, 12, 20, 255, 180, 80, 180, 40, 40);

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

            foreach (var call in RightBack.Core.Lineup.StationHistoryCatalog.Default.AllCallSigns())
            {
                var station = RightBack.Core.Lineup.StationHistoryCatalog.Default.FindStationByCallSign(call);
                if (station == null)
                {
                    continue;
                }
                var display = call.ToUpperInvariant();
                var network = station.History != null && station.History.Count > 0
                    ? station.History[station.History.Count - 1].Network
                    : "IND";
                foreach (var span in station.History)
                {
                    var spanKey = RightBack.Core.Lineup.StationHistoryCatalog.NormalizeCall(span.CallSign);
                    if (spanKey == call || spanKey == call + "tv")
                    {
                        display = span.CallSign;
                        network = span.Network;
                    }
                }
                var histKey = LocalKey(display, station.VirtualChannel);
                if (!d.ContainsKey(histKey))
                {
                    d[histKey] = LocalStyle(display, station.VirtualChannel, network);
                }
                var callKey = VirtualChannelStore.Slug(display);
                if (!string.IsNullOrEmpty(callKey) && !d.ContainsKey(callKey))
                {
                    d[callKey] = LocalStyle(display, station.VirtualChannel, network);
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
            foreach (var call in RightBack.Core.Lineup.StationHistoryCatalog.Default.AllCallSigns())
            {
                var hist = RightBack.Core.Lineup.StationHistoryCatalog.Default.FindStationByCallSign(call);
                if (hist == null || hist.History == null)
                {
                    continue;
                }
                foreach (var span in hist.History)
                {
                    if (string.IsNullOrWhiteSpace(span.CallSign) || d.ContainsKey(span.CallSign))
                    {
                        continue;
                    }
                    d[span.CallSign] = new LocalStation(hist.VirtualChannel, span.CallSign, span.Network);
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
            var raw = callSign.Trim();
            if (StationsByCallSign.TryGetValue(raw, out station))
            {
                return true;
            }
            var cleaned = CleanCallSign(raw);
            if (!string.IsNullOrEmpty(cleaned) && !string.Equals(cleaned, raw, StringComparison.OrdinalIgnoreCase)
                && StationsByCallSign.TryGetValue(cleaned, out station))
            {
                return true;
            }
            var slug = VirtualChannelStore.Slug(cleaned ?? raw);
            if (!string.IsNullOrEmpty(slug) && StationsByCallSign.TryGetValue(slug, out station))
            {
                return true;
            }
            return false;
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
            var cleaned = CleanCallSign(callSign) ?? callSign;
            var canonicalNetwork = NormalizeNetwork(network) ?? network;
            byte br, bg, bb, ar, ag, ab;
            NetworkColors(canonicalNetwork, out br, out bg, out bb, out ar, out ag, out ab);
            var key = LocalKey(cleaned, channelNumber);
            return new ChannelLogoStyle
            {
                Key = key,
                Title = (cleaned ?? "TV").ToUpperInvariant(),
                Subtitle = NetworkLabel(canonicalNetwork),
                Mark = NetworkMark(canonicalNetwork),
                BgR = br, BgG = bg, BgB = bb,
                FgR = 255, FgG = 255, FgB = 255,
                AccentR = ar, AccentG = ag, AccentB = ab,
                IsLocal = true,
                CallSign = (cleaned ?? string.Empty).ToUpperInvariant(),
                ChannelNumber = string.IsNullOrWhiteSpace(channelNumber) ? "" : channelNumber.Trim(),
                Network = canonicalNetwork
            };
        }

        public static void NetworkColors(string network, out byte br, out byte bg, out byte bb, out byte ar, out byte ag, out byte ab)
        {
            var n = NormalizeNetwork(network) ?? string.Empty;
            switch (n)
            {
                case "CBS": br = 10; bg = 28; bb = 72; ar = 80; ag = 160; ab = 255; break;
                case "NBC": br = 20; bg = 20; bb = 28; ar = 240; ag = 180; ab = 40; break;
                case "ABC": br = 18; bg = 18; bb = 18; ar = 240; ag = 200; ab = 40; break;
                case "FOX": br = 12; bg = 28; bb = 64; ar = 240; ag = 90; ab = 30; break;
                case "FOX5PLUS":
                case "FOX 5+": br = 16; bg = 24; bb = 56; ar = 255; ag = 196; ab = 64; break;
                case "UPN": br = 18; bg = 48; bb = 28; ar = 180; ag = 230; ab = 70; break;
                case "WB": br = 20; bg = 70; bb = 40; ar = 240; ag = 210; ab = 70; break;
                case "CW": br = 10; bg = 70; bb = 40; ar = 80; ag = 220; ab = 90; break;
                case "PBS":
                case "NET":
                case "MHZ WORLDVIEW": br = 16; bg = 48; bb = 96; ar = 80; ag = 170; ab = 230; break;
                case "PARAMOUNT": br = 12; bg = 36; bb = 84; ar = 80; ag = 160; ab = 255; break;
                case "DUMONT": br = 48; bg = 24; bb = 16; ar = 230; ag = 180; ab = 70; break;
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
            var n = NormalizeNetwork(network) ?? string.Empty;
            if (n == "MNT" || n == "MY") return "MYNETWORKTV";
            if (n == "FOX5PLUS" || n == "FOX 5+") return "FOX 5+";
            if (n == "IND" || n.Length == 0) return "INDEPENDENT";
            return n;
        }

        public static string NetworkMark(string network)
        {
            var n = NormalizeNetwork(network) ?? string.Empty;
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
            var titleKey = key;
            if (titleKey.StartsWith("holiday-", StringComparison.OrdinalIgnoreCase) && titleKey.Length > "holiday-".Length)
            {
                titleKey = titleKey.Substring("holiday-".Length);
            }
            var title = titleKey.Replace('-', ' ').Replace('_', ' ').ToUpperInvariant();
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
                else if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z'))
                {
                    sb.Append(char.ToLowerInvariant(ch));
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

        private static bool IsChannelNumberPart(string part)
        {
            if (string.IsNullOrEmpty(part))
            {
                return false;
            }
            for (int i = 0; i < part.Length; i++)
            {
                if (part[i] < '0' || part[i] > '9')
                {
                    return false;
                }
            }
            return true;
        }

        private static string FormatChannelNumberParts(string[] parts, int start)
        {
            if (start >= parts.Length)
            {
                return "0";
            }
            if (start == parts.Length - 1)
            {
                return parts[start];
            }
            var sb = new System.Text.StringBuilder();
            for (int i = start; i < parts.Length; i++)
            {
                if (sb.Length > 0)
                {
                    sb.Append('.');
                }
                sb.Append(parts[i]);
            }
            return sb.ToString();
        }

        private static bool IsDuplicateChannelSlug(string parsedNumber, string stationNumber)
        {
            if (string.IsNullOrWhiteSpace(parsedNumber) || string.IsNullOrWhiteSpace(stationNumber))
            {
                return false;
            }
            var parsed = parsedNumber.Trim().Replace('-', '.');
            var station = stationNumber.Trim();
            if (string.Equals(parsed, station, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return parsed == station + "." + station.Replace('.', '-')
                || parsed == station + "." + station
                || parsed.Replace(".", "-") == station + "-" + station;
        }

        private static string StripTrailingChannelNumber(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return s;
            }
            int i = s.Length - 1;
            bool sawDigit = false;
            while (i >= 0 && (char.IsDigit(s[i]) || s[i] == '.'))
            {
                if (char.IsDigit(s[i]))
                {
                    sawDigit = true;
                }
                i--;
            }
            if (!sawDigit || i < 0)
            {
                return s;
            }
            if (s[i] == ' ' || s[i] == '-' || s[i] == '_' || s[i] == '.')
            {
                var call = s.Substring(0, i).Trim();
                return call.Length > 0 ? call : s;
            }
            return s;
        }

        private static string InferNetworkFromCallSign(string callSign)
        {
            LocalStation station;
            if (TryFindStation(callSign, out station))
            {
                return station.Network;
            }
            return null;
        }
    }
}
