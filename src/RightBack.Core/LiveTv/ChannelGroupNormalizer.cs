using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Maps provider-specific M3U group-title values onto a small canonical set.
    /// Blank or unknown groups stay unchanged so existing lineups keep their labels
    /// until an admin turns combined-source merge on.
    /// </summary>
    public static class ChannelGroupNormalizer
    {
        public const string News = "News";
        public const string Sports = "Sports";
        public const string Movies = "Movies";
        public const string Kids = "Kids";
        public const string Music = "Music";
        public const string Entertainment = "Entertainment";
        public const string Local = "Local";
        public const string Spanish = "Spanish";
        public const string Documentary = "Documentary";
        public const string Comedy = "Comedy";
        public const string Drama = "Drama";
        public const string Weather = "Weather";
        public const string Guide = "Guide";
        public const string ClassicTv = "Classic TV";
        public const string Public = "Public";
        public const string Shopping = "Shopping";
        public const string Religious = "Religious";
        public const string Other = "Other";

        public static readonly string[] CanonicalGroups =
        {
            News, Sports, Movies, Kids, Music, Entertainment, Local, Spanish,
            Documentary, Comedy, Drama, Weather, Guide, ClassicTv, Public,
            Shopping, Religious, Other
        };

        private static readonly Dictionary<string, string> Exact = BuildExact();

        /// <summary>
        /// Returns a canonical group for <paramref name="groupTitle"/>, using
        /// <paramref name="channelName"/> and <paramref name="language"/> as hints.
        /// Unknown groups return <see cref="Other"/> when merge is applying a rewrite;
        /// callers that want to keep the original should check <see cref="TryNormalize"/>.
        /// </summary>
        public static string Normalize(string groupTitle, string channelName = null, string language = null)
        {
            string canonical;
            if (TryNormalize(groupTitle, channelName, language, out canonical))
            {
                return canonical;
            }
            return Other;
        }

        public static bool TryNormalize(string groupTitle, string channelName, string language, out string canonical)
        {
            canonical = null;
            if (IsSpanish(language) || ContainsAny(groupTitle, SpanishHints) || ContainsAny(channelName, SpanishHints))
            {
                canonical = Spanish;
                return true;
            }

            string key = Fold(groupTitle);
            if (key.Length > 0)
            {
                string mapped;
                if (Exact.TryGetValue(key, out mapped))
                {
                    canonical = mapped;
                    return true;
                }
                if (ContainsAny(key, SportsHints))
                {
                    canonical = Sports;
                    return true;
                }
                if (ContainsAny(key, NewsHints))
                {
                    canonical = News;
                    return true;
                }
                if (ContainsAny(key, KidsHints))
                {
                    canonical = Kids;
                    return true;
                }
                if (ContainsAny(key, MovieHints))
                {
                    canonical = Movies;
                    return true;
                }
                if (ContainsAny(key, MusicHints))
                {
                    canonical = Music;
                    return true;
                }
                if (ContainsAny(key, LocalHints))
                {
                    canonical = Local;
                    return true;
                }
                if (ContainsAny(key, EntertainmentHints))
                {
                    canonical = Entertainment;
                    return true;
                }
            }

            if (ContainsAny(channelName, SportsHints))
            {
                canonical = Sports;
                return true;
            }
            if (ContainsAny(channelName, NewsHints))
            {
                canonical = News;
                return true;
            }
            return false;
        }

        public static bool IsCanonical(string group)
        {
            if (string.IsNullOrWhiteSpace(group))
            {
                return false;
            }
            for (int i = 0; i < CanonicalGroups.Length; i++)
            {
                if (string.Equals(CanonicalGroups[i], group.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsSpanish(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
            {
                return false;
            }
            string s = language.Trim().ToLowerInvariant();
            return s == "es" || s == "spa" || s == "spanish" || s.StartsWith("es-", StringComparison.Ordinal);
        }

        private static string Fold(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }
            return value.Trim().ToLowerInvariant();
        }

        private static bool ContainsAny(string haystack, string[] needles)
        {
            if (string.IsNullOrWhiteSpace(haystack) || needles == null)
            {
                return false;
            }
            string s = haystack.ToLowerInvariant();
            for (int i = 0; i < needles.Length; i++)
            {
                if (s.IndexOf(needles[i], StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static readonly string[] SpanishHints = { "spanish", "latino", "latina", "telenovela", "en espanol", "en español", "deportes", "noticias" };
        private static readonly string[] SportsHints = { "sport", "espn", "nfl", "nba", "mlb", "nhl", "soccer", "football", "fifa", "ufc", "golf", "tennis", "nascar", "olympic" };
        private static readonly string[] NewsHints = { "news", "noticias", "weather nation" };
        private static readonly string[] KidsHints = { "kids", "kid ", "children", "cartoon", "nick", "disney junior" };
        private static readonly string[] MovieHints = { "movie", "cinema", "film" };
        private static readonly string[] MusicHints = { "music", "mtv", "radio" };
        private static readonly string[] LocalHints = { "local", "locals", "broadcast" };
        private static readonly string[] EntertainmentHints = { "entertain", "lifestyle", "reality", "general" };

        private static Dictionary<string, string> BuildExact()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Add(map, News, "news", "noticias", "local news", "news now");
            Add(map, Sports, "sports", "sport", "live sports");
            Add(map, Movies, "movies", "movie", "cinema", "films", "classic movies");
            Add(map, Kids, "kids", "children", "family", "animation", "cartoons");
            Add(map, Music, "music", "radio");
            Add(map, Entertainment, "entertainment", "entertain", "general", "lifestyle", "variety");
            Add(map, Local, "local", "locals", "broadcast", "ota");
            Add(map, Spanish, "spanish", "latino", "latina", "espanol", "español");
            Add(map, Documentary, "documentary", "documentaries", "docs", "science");
            Add(map, Comedy, "comedy");
            Add(map, Drama, "drama");
            Add(map, Weather, "weather");
            Add(map, Guide, "guide");
            Add(map, ClassicTv, "classic tv", "classic", "classics");
            Add(map, Public, "public", "pbs", "educational");
            Add(map, Shopping, "shopping", "shop");
            Add(map, Religious, "religious", "religion", "faith");
            return map;
        }

        private static void Add(Dictionary<string, string> map, string canonical, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                map[keys[i]] = canonical;
            }
        }
    }
}
