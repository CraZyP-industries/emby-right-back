using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    public sealed class FillerPathInfo
    {
        public FillerClipType Type { get; set; }

        /// <summary>Lowercase channel, or null for shared/generic clips.</summary>
        public string Channel { get; set; }

        /// <summary>Start year of the decade (1980 for "1980s"), or null.</summary>
        public int? Decade { get; set; }

        public string DecadeLabel => Decade.HasValue ? Decade.Value.ToString(CultureInfo.InvariantCulture) + "s" : null;

        /// <summary>Lowercase market tag, or null.</summary>
        public string Market { get; set; }
    }

    /// <summary>
    /// Reads FieldStation42-style filler paths, e.g.
    /// catalog/_shared/commercials/nbc/1980s/spot.mp4, catalog/_shared/bumps/cbs/pre/x.mp4,
    /// bumps/abc/post/x.mp4, signoff/, off_air/, station_id/. Case-insensitive; / and \ both work.
    /// </summary>
    public static class FillerPathParser
    {
        private static readonly HashSet<string> GenericFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "_shared", "shared", "generic", "all", "common", "default", "misc", "general",
            "pre", "post", "next", "commercials", "commercial", "bumps", "bump", "bumpers",
            "signoff", "signoffs", "sign_off", "sign-off", "off_air", "offair", "off-air", "station_id", "stationid", "station-id",
            "station_ids", "station-ids", "stationids", "idents", "ident", "promos", "promo",
            "in", "out", "brb", "back", "bumper_in", "bumper-in", "bumperin", "bumper_out", "bumper-out", "bumperout",
            "catalog", "filler", "markets", "market",
            "_review", "review", "_inbox", "inbox", "_inbox-accepted", "inbox-accepted",
            "too-long", "too_long", "silent", "noncompliant", "reels"
        };

        private static readonly HashSet<string> KnownMarkets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "nyc", "newyork", "new_york", "la", "losangeles", "los_angeles", "chicago", "philadelphia", "philly",
            "boston", "dallas", "houston", "atlanta", "miami", "seattle", "denver", "detroit", "phoenix",
            "minneapolis", "pittsburgh", "cleveland", "baltimore", "tampa", "orlando", "stlouis", "st_louis",
            "portland", "sacramento", "sandiego", "san_diego", "kansascity", "kansas_city"
        };

        // "1980s", "80s", "1980's"
        private static readonly Regex DecadeToken = new Regex(@"^(?:(19|20)?(\d)0)'?s$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // a bare year 1950-2029 inside a filename, not followed by p/i (resolutions) or more digits
        private static readonly Regex YearToken = new Regex(@"(?<![0-9a-z])(19[5-9]\d|20[0-2]\d)(?![0-9a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex MarketTag = new Regex(@"^(?:market|dma)[_-](.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static FillerPathInfo Parse(string path)
        {
            var info = new FillerPathInfo();
            if (string.IsNullOrWhiteSpace(path))
            {
                return info;
            }
            if (FillerStagingPaths.IsExcludedFromIndex(path))
            {
                return info;
            }

            var parts = path.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            // last part is the file name if it has an extension
            int folderCount = parts.Length;
            string fileName = null;
            if (parts.Length > 0 && parts[parts.Length - 1].Contains("."))
            {
                fileName = parts[parts.Length - 1];
                folderCount--;
            }

            int typeIndex = -1;
            for (int i = 0; i < folderCount; i++)
            {
                var f = parts[i].ToLowerInvariant();
                FillerClipType t = TypeOfFolder(f);
                if (t != FillerClipType.Unknown)
                {
                    info.Type = t;
                    typeIndex = i;
                    // keep scanning: deeper folders can refine (e.g. bumps/... then pre)
                }
            }

            if (typeIndex >= 0)
            {
                // pre/post subfolders under bumps
                bool underBumps = info.Type == FillerClipType.Bump || info.Type == FillerClipType.PreBump || info.Type == FillerClipType.PostBump;
                for (int i = typeIndex + 1; i < folderCount; i++)
                {
                    var f = parts[i].ToLowerInvariant();
                    if (underBumps && IsBumperOutFolder(f))
                    {
                        info.Type = FillerClipType.PreBump;
                    }
                    else if (underBumps && IsBumperInFolder(f))
                    {
                        info.Type = FillerClipType.PostBump;
                    }
                }

                // channel: first folder after the type folder that is not generic / decade / market
                for (int i = typeIndex + 1; i < folderCount; i++)
                {
                    var f = parts[i];
                    if (TryMarket(parts, i, out var market))
                    {
                        if (info.Market == null)
                        {
                            info.Market = market;
                        }
                        if (IsMarketFolderMarker(f))
                        {
                            i++; // skip the market name that follows "markets"
                        }
                        continue;
                    }
                    if (GenericFolders.Contains(f) || ParseDecadeFolder(f).HasValue)
                    {
                        continue;
                    }
                    info.Channel = Normalize(f);
                    break;
                }
            }

            // v1.3: clips outside the known folders can still be named or tagged as bumpers / idents / sign-offs.
            if (info.Type == FillerClipType.Unknown && fileName != null)
            {
                var named = ClassifyName(StripExtension(fileName));
                if (named != FillerClipType.Unknown)
                {
                    info.Type = named;
                    if (info.Channel == null)
                    {
                        info.Channel = StationFromName(StripExtension(fileName));
                    }
                }
            }

            // market anywhere in the path
            if (info.Market == null)
            {
                for (int i = 0; i < folderCount; i++)
                {
                    if (TryMarket(parts, i, out var market))
                    {
                        info.Market = market;
                        break;
                    }
                }
            }

            // decade: folders first (deepest wins), then file name
            for (int i = folderCount - 1; i >= 0 && !info.Decade.HasValue; i--)
            {
                info.Decade = ParseDecadeFolder(parts[i]);
            }
            if (!info.Decade.HasValue && fileName != null)
            {
                info.Decade = ParseDecadeFileName(fileName);
            }

            return info;
        }

        private static bool IsBumperOutFolder(string f)
        {
            return f == "pre" || f == "out" || f == "brb" || f == "bumper_out" || f == "bumper-out" || f == "bumperout";
        }

        private static bool IsBumperInFolder(string f)
        {
            return f == "post" || f == "in" || f == "back" || f == "bumper_in" || f == "bumper-in" || f == "bumperin";
        }

        private static string StripExtension(string name)
        {
            int dot = name.LastIndexOf('.');
            return dot > 0 ? name.Substring(0, dot) : name;
        }

        private static string Underscored(string text)
        {
            var sb = new System.Text.StringBuilder("_");
            foreach (var ch in (text ?? string.Empty).ToLowerInvariant())
            {
                sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            }
            sb.Append('_');
            var t = sb.ToString();
            while (t.Contains("__"))
            {
                t = t.Replace("__", "_");
            }
            return t;
        }

        /// <summary>
        /// Classifies a clip by a name or tag such as "WCBS_1990s_bumper", "ident", "station_id", "wbrb", "right_back" or "signoff".
        /// BumperOut ("we'll be right back") is a PreBump, BumperIn ("now back to our show") a PostBump, a plain bumper a Bump. Unknown when nothing fits.
        /// </summary>
        public static FillerClipType ClassifyName(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return FillerClipType.Unknown;
            }
            var t = Underscored(text);
            if (t.Contains("_signoff_") || t.Contains("_signoffs_") || t.Contains("_sign_off_"))
            {
                return FillerClipType.SignOff;
            }
            if (t.Contains("_ident_") || t.Contains("_idents_") || t.Contains("_stationid_") || t.Contains("_station_id_") || t.Contains("_station_ids_"))
            {
                return FillerClipType.StationId;
            }
            if (t.Contains("_bumper_in_") || t.Contains("_bumperin_") || t.Contains("_now_back_") || t.Contains("_back_to_"))
            {
                return FillerClipType.PostBump;
            }
            if (t.Contains("_bumper_out_") || t.Contains("_bumperout_") || t.Contains("_wbrb_") || t.Contains("_brb_") || t.Contains("_right_back_") || t.Contains("_rightback_"))
            {
                return FillerClipType.PreBump;
            }
            if (t.Contains("_bumper_") || t.Contains("_bumpers_") || t.Contains("_bump_"))
            {
                return FillerClipType.Bump;
            }
            return FillerClipType.Unknown;
        }

        /// <summary>Classifies by the clip name first, then by any of its tags. Unknown when neither says anything.</summary>
        public static FillerClipType ClassifyNameOrTags(string name, IEnumerable<string> tags)
        {
            var t = ClassifyName(name);
            if (t != FillerClipType.Unknown || tags == null)
            {
                return t;
            }
            foreach (var tag in tags)
            {
                t = ClassifyName(tag);
                if (t != FillerClipType.Unknown)
                {
                    return t;
                }
            }
            return FillerClipType.Unknown;
        }

        private static string StationFromName(string name)
        {
            var tokens = new List<string>();
            foreach (var tok in name.Split(new[] { ' ', '_', '-', '.', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries))
            {
                tokens.Add(tok.ToLowerInvariant());
            }
            for (int i = 0; i < tokens.Count; i++)
            {
                if (i + 1 < tokens.Count && ChannelAliasMatcher.IsKnownStation(tokens[i] + "_" + tokens[i + 1]))
                {
                    return Normalize(tokens[i] + "_" + tokens[i + 1]);
                }
                if (ChannelAliasMatcher.IsKnownStation(tokens[i]))
                {
                    return Normalize(tokens[i]);
                }
            }
            return null;
        }

        private static FillerClipType TypeOfFolder(string f)
        {
            switch (f)
            {
                case "commercials":
                case "commercial":
                case "ads":
                    return FillerClipType.Commercial;
                case "bumps":
                case "bump":
                case "bumpers":
                case "bumper":
                    return FillerClipType.Bump;
                case "signoff":
                case "sign_off":
                case "sign-off":
                case "signoffs":
                    return FillerClipType.SignOff;
                case "off_air":
                case "offair":
                case "off-air":
                    return FillerClipType.OffAir;
                case "station_id":
                case "stationid":
                case "station-id":
                case "station_ids":
                case "station-ids":
                case "stationids":
                case "idents":
                case "ident":
                    return FillerClipType.StationId;
                case "promos":
                case "promo":
                    return FillerClipType.Promo;
                default:
                    return FillerClipType.Unknown;
            }
        }

        private static bool IsMarketFolderMarker(string f)
        {
            return string.Equals(f, "markets", StringComparison.OrdinalIgnoreCase) || string.Equals(f, "market", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryMarket(string[] parts, int i, out string market)
        {
            market = null;
            var f = parts[i];
            var m = MarketTag.Match(f);
            if (m.Success)
            {
                market = Normalize(m.Groups[1].Value);
                return true;
            }
            if (IsMarketFolderMarker(f) && i + 1 < parts.Length)
            {
                market = Normalize(parts[i + 1]);
                return true;
            }
            if (KnownMarkets.Contains(f))
            {
                market = Normalize(f);
                return true;
            }
            return false;
        }

        /// <summary>Decade from a whole folder name like "1980s", "80s", "1984".</summary>
        public static int? ParseDecadeFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                return null;
            }
            var f = folder.Trim();
            var d = ParseDecadeText(f);
            if (d.HasValue)
            {
                return d;
            }
            if (Regex.IsMatch(f, @"^(19[3-9]\d|20[0-2]\d)$"))
            {
                return DecadeOfYear(int.Parse(f, CultureInfo.InvariantCulture));
            }
            return null;
        }

        /// <summary>Parses "1980s", "80s", "90s", "2000s", "1980", "80" (decade start). Null if not a decade.</summary>
        public static int? ParseDecadeText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            var t = text.Trim().ToLowerInvariant();
            var m = DecadeToken.Match(t);
            if (m.Success)
            {
                int digit = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                int century = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : (digit >= 3 ? 19 : 20);
                return century * 100 + digit * 10;
            }
            if (Regex.IsMatch(t, @"^(19[3-9]|20[0-2])0$"))
            {
                return int.Parse(t, CultureInfo.InvariantCulture);
            }
            return null;
        }

        private static int? ParseDecadeFileName(string fileName)
        {
            var name = fileName;
            int dot = name.LastIndexOf('.');
            if (dot > 0)
            {
                name = name.Substring(0, dot);
            }
            foreach (var token in name.Split(new[] { ' ', '_', '-', '.', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var d = ParseDecadeText(token);
                if (d.HasValue)
                {
                    return d;
                }
            }
            var y = YearToken.Match(name);
            if (y.Success)
            {
                return DecadeOfYear(int.Parse(y.Groups[1].Value, CultureInfo.InvariantCulture));
            }
            return null;
        }

        /// <summary>Normalizes request decade text: "1980", "1980s", "80s", "1985" all give 1980.</summary>
        public static int? ParseDecadeQuery(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            var t = text.Trim();
            var d = ParseDecadeText(t);
            if (d.HasValue)
            {
                return d;
            }
            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year))
            {
                if (year >= 1950 && year <= 2029)
                {
                    return DecadeOfYear(year);
                }
                if (year >= 50 && year <= 99)
                {
                    return 1900 + (year / 10) * 10;
                }
            }
            return null;
        }

        private static int DecadeOfYear(int year) => (year / 10) * 10;

        private static string Normalize(string s) => s.Trim().ToLowerInvariant();
    }
}
