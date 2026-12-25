using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RightBack.Core.LiveTv
{
    /// <summary>Normalized language detection for one proxy channel.</summary>
    public sealed class ChannelLanguageDetection
    {
        public const string UnknownCode = "unknown";
        public const string SourcePlaylist = "playlist";
        public const string SourceEpg = "epg";
        public const string SourceNameHeuristic = "name_heuristic";
        public const string SourceUnknown = "unknown";

        public string Code { get; set; } = UnknownCode;
        public string Label { get; set; } = "Unknown";
        public string Source { get; set; } = SourceUnknown;

        public bool IsUnknown
        {
            get { return string.Equals(Code, UnknownCode, StringComparison.OrdinalIgnoreCase); }
        }
    }

    /// <summary>
    /// Layered, deterministic language detection for FAST / IPTV proxy channels.
    /// Live Roku-style M3U playlists often omit tvg-language and use genre group-title values,
    /// so detection walks playlist tags, then XMLTV, then conservative name markers.
    /// </summary>
    public static class ChannelLanguageSource
    {
        public const string Playlist = "playlist";
        public const string Epg = "epg";
        public const string NameHeuristic = "name_heuristic";
        public const string Unknown = "unknown";
    }

    public static class ChannelLanguageDetector
    {
        public const string UnknownCode = ChannelLanguageDetection.UnknownCode;

        private static readonly Regex GenericAttr = new Regex(
            "(?<![\\w-])(?<key>[a-zA-Z0-9_-]+)\\s*=\\s*(?:\"(?<v>[^\"]*)\"|'(?<v>[^']*)'|(?<v>[^\\s,]+))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly string[] PlaylistLanguageKeys =
        {
            "tvg-language", "tvg-lang", "lang", "language", "group-language"
        };

        private static readonly Dictionary<string, string> CodeAliases = BuildCodeAliases();
        private static readonly Dictionary<string, string> Labels = BuildLabels();
        private static readonly List<NameMarker> NameMarkers = BuildNameMarkers();
        private static readonly string[] FalsePositivePhrases =
        {
            "spanish harlem",
            "latin jazz",
            "russian doll",
            "french connection",
            "french open",
            "china beach",
            "china syndrome"
        };

        public static ChannelLanguageDetection Detect(M3uParsedEntry entry, IDictionary<string, string> epgByChannelId)
        {
            return Detect(
                entry == null ? null : entry.Language,
                entry == null ? null : FirstNonEmpty(entry.TvgId, entry.ChannelId),
                entry == null ? null : FirstNonEmpty(entry.Name, entry.TvgName),
                entry == null ? null : entry.GroupTitle,
                epgByChannelId);
        }

        /// <summary>Playlist language, then a single EPG language value, then name/group heuristics.</summary>
        public static ChannelLanguageDetection Detect(string playlistLanguage, string epgLanguage, string channelName, string groupTitle)
        {
            Dictionary<string, string> epg = null;
            string tvgId = null;
            if (!string.IsNullOrWhiteSpace(epgLanguage))
            {
                tvgId = "_";
                epg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { tvgId, epgLanguage } };
            }
            return Detect(playlistLanguage, tvgId, channelName, groupTitle, epg);
        }

        public static ChannelLanguageDetection Detect(
            string playlistLanguage,
            string tvgId,
            string channelName,
            string groupTitle,
            IDictionary<string, string> epgByChannelId)
        {
            string playlistCode = NormalizeLanguage(playlistLanguage);
            if (!string.IsNullOrEmpty(playlistCode))
            {
                return Known(playlistCode, ChannelLanguageDetection.SourcePlaylist);
            }

            string epg;
            if (epgByChannelId != null && !string.IsNullOrWhiteSpace(tvgId)
                && epgByChannelId.TryGetValue(tvgId.Trim(), out epg)
                && !string.IsNullOrWhiteSpace(epg))
            {
                string epgCode = NormalizeLanguage(epg);
                if (!string.IsNullOrEmpty(epgCode))
                {
                    return Known(epgCode, ChannelLanguageDetection.SourceEpg);
                }
            }

            string heuristic = DetectFromName(channelName, groupTitle);
            if (!string.IsNullOrEmpty(heuristic))
            {
                return Known(heuristic, ChannelLanguageDetection.SourceNameHeuristic);
            }

            return Unknown();
        }

        public static ChannelLanguageDetection Unknown()
        {
            return new ChannelLanguageDetection
            {
                Code = ChannelLanguageDetection.UnknownCode,
                Label = "Unknown",
                Source = ChannelLanguageDetection.SourceUnknown
            };
        }

        public static ChannelLanguageDetection Known(string code, string source)
        {
            string normalized = NormalizeLanguage(code);
            if (string.IsNullOrEmpty(normalized))
            {
                return Unknown();
            }
            return new ChannelLanguageDetection
            {
                Code = normalized,
                Label = LabelFor(normalized),
                Source = string.IsNullOrWhiteSpace(source) ? ChannelLanguageDetection.SourceUnknown : source
            };
        }

        /// <summary>Reads a language tag from an #EXTINF attribute block.</summary>
        public static string ReadPlaylistLanguage(string extinfHead)
        {
            if (string.IsNullOrEmpty(extinfHead))
            {
                return null;
            }
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in GenericAttr.Matches(extinfHead))
            {
                string key = m.Groups["key"].Value;
                string value = m.Groups["v"].Value.Trim();
                if (string.IsNullOrEmpty(value) || values.ContainsKey(key))
                {
                    continue;
                }
                values[key] = value;
            }
            for (int i = 0; i < PlaylistLanguageKeys.Length; i++)
            {
                string value;
                if (values.TryGetValue(PlaylistLanguageKeys[i], out value) && !string.IsNullOrEmpty(value))
                {
                    return value;
                }
            }
            return null;
        }

        /// <summary>
        /// Parses XMLTV channel &lt;language&gt; values and programme title/desc/category lang attributes.
        /// Majority / consistent match wins. Keys are XMLTV channel ids.
        /// </summary>
        public static Dictionary<string, string> ParseXmltvLanguages(string xmltvContent)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(xmltvContent))
            {
                return result;
            }

            var votes = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Ignore,
                    XmlResolver = null,
                    IgnoreComments = true
                };
                XDocument doc;
                using (var sr = new StringReader(xmltvContent))
                using (var xr = XmlReader.Create(sr, settings))
                {
                    doc = XDocument.Load(xr);
                }
                if (doc.Root == null)
                {
                    return result;
                }

                foreach (var ch in doc.Root.Elements("channel"))
                {
                    string id = (string)ch.Attribute("id");
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }
                    foreach (var langEl in ch.Elements("language"))
                    {
                        AddVote(votes, id.Trim(), (string)langEl);
                        string attr = (string)langEl.Attribute("lang");
                        AddVote(votes, id.Trim(), attr);
                    }
                    AddVote(votes, id.Trim(), (string)ch.Attribute("lang"));
                }

                foreach (var prog in doc.Root.Elements("programme"))
                {
                    string id = (string)prog.Attribute("channel");
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }
                    id = id.Trim();
                    AddVote(votes, id, (string)prog.Attribute("lang"));
                    VoteElementLang(votes, id, prog, "title");
                    VoteElementLang(votes, id, prog, "desc");
                    VoteElementLang(votes, id, prog, "category");
                    foreach (var langEl in prog.Elements("language"))
                    {
                        AddVote(votes, id, (string)langEl);
                    }
                }
            }
            catch (Exception)
            {
                return result;
            }

            foreach (var pair in votes)
            {
                string winner = Majority(pair.Value);
                if (!string.IsNullOrEmpty(winner))
                {
                    result[pair.Key] = winner;
                }
            }
            return result;
        }

        public static string NormalizeLanguage(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }
            string value = raw.Trim();
            int comma = value.IndexOfAny(new[] { ',', ';', '/', '|' });
            if (comma > 0)
            {
                value = value.Substring(0, comma).Trim();
            }
            int dash = value.IndexOf('-');
            if (dash > 0)
            {
                value = value.Substring(0, dash).Trim();
            }
            int under = value.IndexOf('_');
            if (under > 0)
            {
                value = value.Substring(0, under).Trim();
            }
            if (value.Length == 0)
            {
                return null;
            }

            string key = Fold(value);
            if (string.Equals(key, "unknown", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "und", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "zxx", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, "mul", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string mapped;
            if (CodeAliases.TryGetValue(key, out mapped))
            {
                return mapped;
            }
            if (key.Length == 2 && IsAsciiLetters(key))
            {
                return key;
            }
            return null;
        }

        public static string NormalizeAllowedLanguages(string csv)
        {
            var codes = ParseAllowedLanguages(csv);
            if (codes.Count == 0)
            {
                return string.Empty;
            }
            var sb = new StringBuilder();
            foreach (var code in codes)
            {
                if (sb.Length > 0)
                {
                    sb.Append(", ");
                }
                sb.Append(code);
            }
            return sb.ToString();
        }

        public static List<string> ParseAllowedLanguages(string csv)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(csv))
            {
                return list;
            }
            foreach (var part in csv.Split(new[] { ',', ';', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string code = NormalizeLanguage(part);
                if (string.IsNullOrEmpty(code) || !seen.Add(code))
                {
                    continue;
                }
                list.Add(code);
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public static string LabelFor(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || string.Equals(code, ChannelLanguageDetection.UnknownCode, StringComparison.OrdinalIgnoreCase))
            {
                return "Unknown";
            }
            string label;
            if (Labels.TryGetValue(code.Trim().ToLowerInvariant(), out label))
            {
                return label;
            }
            return code.Trim().ToLowerInvariant();
        }

        internal static string DetectFromName(string channelName, string groupTitle)
        {
            string haystack = ((channelName ?? string.Empty) + " " + (groupTitle ?? string.Empty)).Trim();
            if (haystack.Length == 0)
            {
                return null;
            }
            if (ContainsFalsePositive(haystack))
            {
                // Still allow explicit bracket / parenthesis markers on those titles.
                string tagged = MatchTaggedCode(haystack);
                return tagged;
            }

            string taggedCode = MatchTaggedCode(haystack);
            if (!string.IsNullOrEmpty(taggedCode))
            {
                return taggedCode;
            }

            if (haystack.IndexOf("日本語", StringComparison.Ordinal) >= 0)
            {
                return "ja";
            }
            if (haystack.IndexOf("中文", StringComparison.Ordinal) >= 0)
            {
                return "zh";
            }
            if (haystack.IndexOf("한국어", StringComparison.Ordinal) >= 0)
            {
                return "ko";
            }
            if (haystack.IndexOf("العربية", StringComparison.Ordinal) >= 0)
            {
                return "ar";
            }

            string script = MatchScript(haystack);
            if (!string.IsNullOrEmpty(script))
            {
                return script;
            }

            string folded = Fold(haystack);
            foreach (var marker in NameMarkers)
            {
                if (HasWord(folded, marker.Token))
                {
                    return marker.Code;
                }
            }
            return null;
        }

        private static bool ContainsFalsePositive(string haystack)
        {
            string folded = Fold(haystack);
            for (int i = 0; i < FalsePositivePhrases.Length; i++)
            {
                if (folded.IndexOf(FalsePositivePhrases[i], StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static string MatchTaggedCode(string haystack)
        {
            var matches = Regex.Matches(haystack, @"[\(\[]\s*([A-Za-z]{2,3}|ESP|SPA|ENG|FRA|FRE|DEU|GER|ITA|POR|ZHO|CHI|JPN|KOR|ARA|HIN|RUS|POL|VIE|TGL)\s*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (Match m in matches)
            {
                string code = NormalizeLanguage(m.Groups[1].Value);
                if (!string.IsNullOrEmpty(code))
                {
                    return code;
                }
            }
            return null;
        }

        private static string MatchScript(string text)
        {
            bool cjk = false, hiraKata = false, hangul = false, arabic = false, devanagari = false, cyrillic = false;
            foreach (char c in text)
            {
                if (c >= 0x3040 && c <= 0x30FF) hiraKata = true;
                else if (c >= 0xAC00 && c <= 0xD7AF) hangul = true;
                else if (c >= 0x4E00 && c <= 0x9FFF) cjk = true;
                else if (c >= 0x0600 && c <= 0x06FF) arabic = true;
                else if (c >= 0x0900 && c <= 0x097F) devanagari = true;
                else if (c >= 0x0400 && c <= 0x04FF) cyrillic = true;
            }
            if (hiraKata) return "ja";
            if (hangul) return "ko";
            if (cjk) return "zh";
            if (arabic) return "ar";
            if (devanagari) return "hi";
            if (cyrillic) return "ru";
            return null;
        }

        private static bool HasWord(string foldedHaystack, string foldedToken)
        {
            if (string.IsNullOrEmpty(foldedHaystack) || string.IsNullOrEmpty(foldedToken))
            {
                return false;
            }
            int start = 0;
            while (start <= foldedHaystack.Length - foldedToken.Length)
            {
                int idx = foldedHaystack.IndexOf(foldedToken, start, StringComparison.Ordinal);
                if (idx < 0)
                {
                    return false;
                }
                bool leftOk = idx == 0 || !IsWordChar(foldedHaystack[idx - 1]);
                int end = idx + foldedToken.Length;
                bool rightOk = end >= foldedHaystack.Length || !IsWordChar(foldedHaystack[end]);
                if (leftOk && rightOk)
                {
                    return true;
                }
                start = idx + 1;
            }
            return false;
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c);
        }

        private static void VoteElementLang(Dictionary<string, Dictionary<string, int>> votes, string channelId, XElement parent, string localName)
        {
            foreach (var el in parent.Elements(localName))
            {
                AddVote(votes, channelId, (string)el.Attribute("lang"));
            }
        }

        private static void AddVote(Dictionary<string, Dictionary<string, int>> votes, string channelId, string raw)
        {
            string code = NormalizeLanguage(raw);
            if (string.IsNullOrEmpty(code) || string.IsNullOrWhiteSpace(channelId))
            {
                return;
            }
            Dictionary<string, int> map;
            if (!votes.TryGetValue(channelId, out map))
            {
                map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                votes[channelId] = map;
            }
            int n;
            map.TryGetValue(code, out n);
            map[code] = n + 1;
        }

        private static string Majority(Dictionary<string, int> counts)
        {
            if (counts == null || counts.Count == 0)
            {
                return null;
            }
            string best = null;
            int bestCount = 0;
            int total = 0;
            bool tie = false;
            foreach (var pair in counts)
            {
                total += pair.Value;
                if (pair.Value > bestCount)
                {
                    best = pair.Key;
                    bestCount = pair.Value;
                    tie = false;
                }
                else if (pair.Value == bestCount)
                {
                    tie = true;
                }
            }
            if (best == null || tie)
            {
                return null;
            }
            // Require a consistent majority so mixed-language guides stay unknown.
            if (bestCount * 2 <= total && counts.Count > 1)
            {
                return null;
            }
            return best;
        }

        private static string FirstNonEmpty(string a, string b)
        {
            return !string.IsNullOrWhiteSpace(a) ? a : b;
        }

        private static string Fold(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            string formD = value.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(formD.Length);
            foreach (char c in formD)
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.NonSpacingMark)
                {
                    continue;
                }
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString().Normalize(NormalizationForm.FormC);
        }

        private static bool IsAsciiLetters(string value)
        {
            foreach (char c in value)
            {
                if (c < 'a' || c > 'z')
                {
                    return false;
                }
            }
            return true;
        }

        private static Dictionary<string, string> BuildCodeAliases()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            AddAlias(map, "en", "en", "eng", "english");
            AddAlias(map, "es", "es", "spa", "esp", "spanish", "espanol", "español", "castilian");
            AddAlias(map, "fr", "fr", "fra", "fre", "french", "francais", "français");
            AddAlias(map, "de", "de", "deu", "ger", "german", "deutsch");
            AddAlias(map, "pt", "pt", "por", "portuguese", "portugues", "português");
            AddAlias(map, "it", "it", "ita", "italian", "italiano");
            AddAlias(map, "zh", "zh", "zho", "chi", "chinese", "zhongwen");
            AddAlias(map, "ja", "ja", "jpn", "japanese");
            AddAlias(map, "ko", "ko", "kor", "korean");
            AddAlias(map, "ar", "ar", "ara", "arabic");
            AddAlias(map, "hi", "hi", "hin", "hindi");
            AddAlias(map, "ru", "ru", "rus", "russian");
            AddAlias(map, "pl", "pl", "pol", "polish");
            AddAlias(map, "vi", "vi", "vie", "vietnamese");
            AddAlias(map, "tl", "tl", "tgl", "fil", "tagalog", "filipino");
            AddAlias(map, "pa", "pa", "pan", "punjabi");
            AddAlias(map, "nl", "nl", "nld", "dut", "dutch");
            AddAlias(map, "sv", "sv", "swe", "swedish");
            AddAlias(map, "tr", "tr", "tur", "turkish");
            AddAlias(map, "he", "he", "heb", "hebrew");
            AddAlias(map, "th", "th", "tha", "thai");
            AddAlias(map, "id", "id", "ind", "indonesian");
            AddAlias(map, "ms", "ms", "msa", "may", "malay");
            return map;
        }

        private static void AddAlias(Dictionary<string, string> map, string code, params string[] aliases)
        {
            foreach (var alias in aliases)
            {
                map[Fold(alias)] = code;
            }
        }

        private static Dictionary<string, string> BuildLabels()
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "en", "English" },
                { "es", "Spanish" },
                { "fr", "French" },
                { "de", "German" },
                { "pt", "Portuguese" },
                { "it", "Italian" },
                { "zh", "Chinese" },
                { "ja", "Japanese" },
                { "ko", "Korean" },
                { "ar", "Arabic" },
                { "hi", "Hindi" },
                { "ru", "Russian" },
                { "pl", "Polish" },
                { "vi", "Vietnamese" },
                { "tl", "Tagalog" },
                { "pa", "Punjabi" },
                { "nl", "Dutch" },
                { "sv", "Swedish" },
                { "tr", "Turkish" },
                { "he", "Hebrew" },
                { "th", "Thai" },
                { "id", "Indonesian" },
                { "ms", "Malay" },
                { "unknown", "Unknown" }
            };
        }

        private static List<NameMarker> BuildNameMarkers()
        {
            // Conservative markers only. Bare language adjectives such as "Spanish" or "French"
            // are omitted so English titles stay unclassified.
            var list = new List<NameMarker>();
            AddMarker(list, "es", "univision", "telemundo", "estrella", "en espanol", "noticias", "deportes", "novelas", "televisa");
            AddMarker(list, "fr", "francais", "en francais", "tv5monde", "france 24");
            AddMarker(list, "de", "deutsch", "auf deutsch");
            AddMarker(list, "it", "italiano", "in italiano");
            AddMarker(list, "pt", "portugues", "em portugues");
            AddMarker(list, "zh", "zhongwen");
            AddMarker(list, "hi", "hindi");
            AddMarker(list, "pa", "punjabi");
            AddMarker(list, "tl", "tagalog", "filipino");
            AddMarker(list, "vi", "vietnamese", "tieng viet");
            AddMarker(list, "pl", "polish");
            AddMarker(list, "ar", "arabic");
            AddMarker(list, "ru", "russian");
            return list;
        }

        private static void AddMarker(List<NameMarker> list, string code, params string[] tokens)
        {
            foreach (var token in tokens)
            {
                list.Add(new NameMarker { Code = code, Token = Fold(token) });
            }
        }

        private sealed class NameMarker
        {
            public string Code;
            public string Token;
        }
    }
}
