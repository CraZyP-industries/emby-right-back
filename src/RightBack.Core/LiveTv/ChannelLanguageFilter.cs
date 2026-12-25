using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace RightBack.Core.LiveTv
{
    /// <summary>Persisted proxy-channel language filter. Defaults keep every channel visible.</summary>
    [DataContract]
    public sealed class ChannelLanguageFilterSettings
    {
        [DataMember(Name = "englishOnly")]
        public bool EnglishOnly { get; set; }

        [DataMember(Name = "allowedLanguages")]
        public string AllowedLanguages { get; set; } = string.Empty;

        private bool _includeUnknown = true;
        private bool _includeUnknownSet;

        /// <summary>Keep channels whose language could not be detected. Default true.</summary>
        [DataMember(Name = "includeUnknown")]
        public bool IncludeUnknown
        {
            get { return _includeUnknownSet ? _includeUnknown : true; }
            set { _includeUnknown = value; _includeUnknownSet = true; }
        }

        public bool IsPassthrough
        {
            get { return !EnglishOnly && string.IsNullOrWhiteSpace(AllowedLanguages); }
        }

        public bool IsActive
        {
            get { return !IsPassthrough || !IncludeUnknown; }
        }

        public static ChannelLanguageFilterSettings Defaults()
        {
            return new ChannelLanguageFilterSettings
            {
                EnglishOnly = false,
                AllowedLanguages = string.Empty,
                IncludeUnknown = true
            };
        }

        public static ChannelLanguageFilterSettings From(bool englishOnly, string allowedLanguages, bool includeUnknown)
        {
            return new ChannelLanguageFilterSettings
            {
                EnglishOnly = englishOnly,
                AllowedLanguages = ChannelLanguageDetector.NormalizeAllowedLanguages(allowedLanguages),
                IncludeUnknown = includeUnknown
            };
        }

        public string Describe()
        {
            if (IsPassthrough)
            {
                return IncludeUnknown
                    ? "All languages, including Unknown."
                    : "All detected languages. Unknown-language channels are hidden.";
            }
            var allowed = EffectiveAllowedCodes();
            var sb = new StringBuilder();
            sb.Append(EnglishOnly ? "English-only" : "Allowed languages");
            sb.Append(": ");
            if (allowed.Count == 0)
            {
                sb.Append("(none)");
            }
            else
            {
                for (int i = 0; i < allowed.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(allowed[i]);
                    sb.Append(" (");
                    sb.Append(ChannelLanguageDetector.LabelFor(allowed[i]));
                    sb.Append(')');
                }
            }
            sb.Append(IncludeUnknown ? ". Unknown-language channels stay enabled." : ". Unknown-language channels are hidden.");
            return sb.ToString();
        }

        public List<string> EffectiveAllowedCodes()
        {
            var list = ChannelLanguageDetector.ParseAllowedLanguages(AllowedLanguages);
            if (EnglishOnly)
            {
                bool hasEn = false;
                foreach (var c in list)
                {
                    if (string.Equals(c, "en", StringComparison.OrdinalIgnoreCase))
                    {
                        hasEn = true;
                        break;
                    }
                }
                if (!hasEn)
                {
                    list.Insert(0, "en");
                }
            }
            return list;
        }
    }

    /// <summary>Explicit per-channel enable/disable. Always wins over the language filter.</summary>
    [DataContract]
    public sealed class ChannelLanguageOverride
    {
        [DataMember(Name = "sourceId", Order = 0, EmitDefaultValue = false)]
        public string SourceId { get; set; }

        [DataMember(Name = "key", Order = 1)]
        public string Key { get; set; }

        [DataMember(Name = "enabled", Order = 2)]
        public bool Enabled { get; set; }
    }

    public sealed class ChannelLanguageOverrideMap
    {
        private readonly Dictionary<string, bool> _map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public int Count { get { return _map.Count; } }

        public static ChannelLanguageOverrideMap Parse(string json)
        {
            var map = new ChannelLanguageOverrideMap();
            if (string.IsNullOrWhiteSpace(json))
            {
                return map;
            }
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(List<ChannelLanguageOverride>));
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    var list = (List<ChannelLanguageOverride>)serializer.ReadObject(ms);
                    if (list == null)
                    {
                        return map;
                    }
                    foreach (var item in list)
                    {
                        if (item == null || string.IsNullOrWhiteSpace(item.Key))
                        {
                            continue;
                        }
                        map._map[NormalizeKey(item.SourceId, item.Key)] = item.Enabled;
                    }
                }
            }
            catch (Exception)
            {
                return new ChannelLanguageOverrideMap();
            }
            return map;
        }

        public static string Serialize(IEnumerable<ChannelLanguageOverride> overrides)
        {
            var list = new List<ChannelLanguageOverride>();
            if (overrides != null)
            {
                foreach (var item in overrides)
                {
                    if (item == null || string.IsNullOrWhiteSpace(item.Key))
                    {
                        continue;
                    }
                    list.Add(item);
                }
            }
            var serializer = new DataContractJsonSerializer(typeof(List<ChannelLanguageOverride>));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, list);
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public bool TryGet(string key, out bool enabled)
        {
            return TryGet(null, key, out enabled);
        }

        public bool TryGet(string sourceId, string key, out bool enabled)
        {
            enabled = false;
            if (string.IsNullOrWhiteSpace(key))
            {
                return false;
            }
            if (_map.TryGetValue(NormalizeKey(sourceId, key), out enabled))
            {
                return true;
            }
            return _map.TryGetValue(key.Trim(), out enabled);
        }

        public Dictionary<string, bool> ToDictionary()
        {
            return new Dictionary<string, bool>(_map, StringComparer.OrdinalIgnoreCase);
        }

        private static string NormalizeKey(string sourceId, string key)
        {
            string k = (key ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(sourceId))
            {
                return k;
            }
            if (k.StartsWith(sourceId.Trim() + "|", StringComparison.OrdinalIgnoreCase))
            {
                return k;
            }
            return sourceId.Trim() + "|" + k;
        }
    }

    public sealed class ChannelLanguageCountSummary
    {
        public int Total { get; set; }
        public int Included { get; set; }
        public int Excluded { get; set; }
        public Dictionary<string, int> ByLanguage { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> BySource { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class ChannelLanguageInspected
    {
        public string SourceId { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
        public string TvgId { get; set; }
        public string Number { get; set; }
        public string Group { get; set; }
        public string Language { get; set; }
        public string LanguageLabel { get; set; }
        public string LanguageSource { get; set; }
        public int LanguageConfidence { get; set; }
        public bool Included { get; set; }
        public bool HasOverride { get; set; }
        public bool OverrideEnabled { get; set; }
        public bool AllowedByLanguage { get; set; }
    }

    public sealed class ChannelLanguagePlaylistResult
    {
        public string FilteredM3u { get; set; }
        public List<ChannelLanguageInspected> Channels { get; set; } = new List<ChannelLanguageInspected>();
        public ChannelLanguageCountSummary Summary { get; set; } = new ChannelLanguageCountSummary();
        public int ExcludedCount { get; set; }
        public HashSet<string> ExcludedTvgIds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> AllowedTvgIds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Pure language allowlist for proxy channels. Per-channel overrides always win.
    /// Virtual WBRB channels are never passed through this filter.
    /// </summary>
    public static class ChannelLanguageFilter
    {
        public static Dictionary<string, bool> ParseOverrides(string json)
        {
            return ChannelLanguageOverrideMap.Parse(json).ToDictionary();
        }

        public static string ChannelKey(string sourceId, M3uParsedEntry entry)
        {
            return StreamHealthTracker.BuildStableKey(
                sourceId,
                entry == null ? null : FirstNonEmpty(entry.TvgId, entry.ChannelId),
                entry == null ? null : FirstNonEmpty(entry.Name, entry.TvgName),
                entry == null ? null : entry.StreamUrl);
        }

        public static bool Allows(ChannelLanguageDetection detection, ChannelLanguageFilterSettings settings, bool? channelOverride)
        {
            if (channelOverride.HasValue)
            {
                return channelOverride.Value;
            }
            return LanguageAllowed(detection, settings);
        }

        public static bool LanguageAllowed(ChannelLanguageDetection detection, ChannelLanguageFilterSettings settings)
        {
            settings = settings ?? ChannelLanguageFilterSettings.Defaults();
            detection = detection ?? ChannelLanguageDetector.Unknown();
            if (detection.IsUnknown)
            {
                return settings.IncludeUnknown;
            }
            if (settings.IsPassthrough)
            {
                return true;
            }
            foreach (var code in settings.EffectiveAllowedCodes())
            {
                if (string.Equals(code, detection.Code, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static ChannelLanguageInspected Inspect(
            string sourceId,
            M3uParsedEntry entry,
            IDictionary<string, string> epgLanguages,
            ChannelLanguageFilterSettings settings,
            ChannelLanguageOverrideMap overrides)
        {
            return Inspect(sourceId, entry, epgLanguages, null, null, settings, overrides);
        }

        public static ChannelLanguageInspected Inspect(
            string sourceId,
            M3uParsedEntry entry,
            IDictionary<string, string> epgLanguages,
            IDictionary<string, string> epgText,
            ChannelLanguageTagStore tags,
            ChannelLanguageFilterSettings settings,
            ChannelLanguageOverrideMap overrides)
        {
            settings = settings ?? ChannelLanguageFilterSettings.Defaults();
            string key = ChannelKey(sourceId, entry);
            string userOverride = tags != null ? tags.UserOverrideLanguage(sourceId, key) : null;
            var detection = ChannelLanguageDetector.Detect(entry, epgLanguages, epgText, userOverride);
            if (detection.IsUnknown && tags != null)
            {
                ChannelLanguageTag stored;
                if (tags.TryGet(sourceId, key, out stored) && stored != null)
                {
                    string storedCode = ChannelLanguageDetector.NormalizeLanguage(stored.Language);
                    if (!string.IsNullOrEmpty(storedCode))
                    {
                        detection = ChannelLanguageDetector.Known(storedCode, stored.Source);
                        if (stored.Confidence > 0)
                        {
                            detection.Confidence = stored.Confidence;
                        }
                    }
                }
            }
            bool allowedByLanguage = LanguageAllowed(detection, settings);
            bool included = allowedByLanguage;
            bool hasOverride = false;
            bool overrideEnabled = false;
            if (overrides != null && overrides.TryGet(sourceId, key, out overrideEnabled))
            {
                hasOverride = true;
                included = overrideEnabled;
            }
            return new ChannelLanguageInspected
            {
                SourceId = sourceId,
                Key = key,
                Name = entry == null ? null : FirstNonEmpty(entry.Name, entry.TvgName),
                TvgId = entry == null ? null : FirstNonEmpty(entry.TvgId, entry.ChannelId),
                Number = entry == null ? null : entry.Number,
                Group = entry == null ? null : entry.GroupTitle,
                Language = detection.Code,
                LanguageLabel = detection.Label,
                LanguageSource = detection.Source,
                LanguageConfidence = detection.Confidence,
                Included = included,
                HasOverride = hasOverride,
                OverrideEnabled = overrideEnabled,
                AllowedByLanguage = allowedByLanguage
            };
        }

        public static ChannelLanguageCountSummary Summarize(IEnumerable<ChannelLanguageInspected> channels)
        {
            var summary = new ChannelLanguageCountSummary();
            if (channels == null)
            {
                return summary;
            }
            foreach (var inspected in channels)
            {
                if (inspected == null)
                {
                    continue;
                }
                summary.Total++;
                if (inspected.Included) summary.Included++;
                else summary.Excluded++;
                int n;
                string lang = string.IsNullOrWhiteSpace(inspected.Language) ? ChannelLanguageDetector.UnknownCode : inspected.Language;
                summary.ByLanguage.TryGetValue(lang, out n);
                summary.ByLanguage[lang] = n + 1;
                string src = string.IsNullOrWhiteSpace(inspected.LanguageSource) ? ChannelLanguageSource.Unknown : inspected.LanguageSource;
                summary.BySource.TryGetValue(src, out n);
                summary.BySource[src] = n + 1;
            }
            return summary;
        }

        public static ChannelLanguagePlaylistResult ApplyToPlaylist(
            string m3uContent,
            string sourceId,
            IDictionary<string, string> epgLanguages,
            ChannelLanguageFilterSettings settings,
            ChannelLanguageOverrideMap overrides)
        {
            return ApplyToPlaylist(m3uContent, sourceId, epgLanguages, null, null, settings, overrides);
        }

        public static ChannelLanguagePlaylistResult ApplyToPlaylist(
            string m3uContent,
            string sourceId,
            IDictionary<string, string> epgLanguages,
            IDictionary<string, string> epgText,
            ChannelLanguageTagStore tags,
            ChannelLanguageFilterSettings settings,
            ChannelLanguageOverrideMap overrides)
        {
            settings = settings ?? ChannelLanguageFilterSettings.Defaults();
            overrides = overrides ?? new ChannelLanguageOverrideMap();
            var result = new ChannelLanguagePlaylistResult
            {
                FilteredM3u = m3uContent ?? string.Empty
            };
            if (string.IsNullOrEmpty(m3uContent))
            {
                return result;
            }

            var entries = M3uProxyRewriter.ParseEntries(m3uContent);
            var dropKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                var inspected = Inspect(sourceId, entry, epgLanguages, epgText, tags, settings, overrides);
                result.Channels.Add(inspected);
                if (inspected.Included)
                {
                    if (!string.IsNullOrWhiteSpace(inspected.TvgId))
                    {
                        result.AllowedTvgIds.Add(inspected.TvgId.Trim());
                    }
                }
                else
                {
                    result.ExcludedCount++;
                    dropKeys.Add(inspected.Key ?? string.Empty);
                    if (!string.IsNullOrWhiteSpace(inspected.TvgId))
                    {
                        result.ExcludedTvgIds.Add(inspected.TvgId.Trim());
                    }
                }
            }
            result.Summary = Summarize(result.Channels);
            string kept = dropKeys.Count == 0 ? m3uContent : DropEntries(m3uContent, sourceId, dropKeys);
            result.FilteredM3u = ChannelLanguageTags.StampM3u(kept, result.Channels);
            return result;
        }

        public static string ApplyToM3u(
            string m3uContent,
            string sourceId,
            string xmltvContent,
            ChannelLanguageFilterSettings settings,
            IDictionary<string, bool> overrides)
        {
            var map = new ChannelLanguageOverrideMap();
            if (overrides != null)
            {
                var list = new List<ChannelLanguageOverride>();
                foreach (var pair in overrides)
                {
                    list.Add(new ChannelLanguageOverride { Key = pair.Key, Enabled = pair.Value });
                }
                map = ChannelLanguageOverrideMap.Parse(ChannelLanguageOverrideMap.Serialize(list));
            }
            return ApplyToPlaylist(
                m3uContent,
                sourceId,
                ChannelLanguageDetector.ParseXmltvLanguages(xmltvContent),
                ChannelLanguageDetector.ParseXmltvText(xmltvContent),
                null,
                settings,
                map).FilteredM3u;
        }

        public static string FilterXmltv(string xmltvContent, ISet<string> excludedTvgIds)
        {
            if (string.IsNullOrWhiteSpace(xmltvContent) || excludedTvgIds == null || excludedTvgIds.Count == 0)
            {
                return xmltvContent;
            }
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
                    return xmltvContent;
                }
                var remove = new List<XElement>();
                foreach (var ch in doc.Root.Elements("channel"))
                {
                    string id = (string)ch.Attribute("id");
                    if (!string.IsNullOrWhiteSpace(id) && excludedTvgIds.Contains(id.Trim()))
                    {
                        remove.Add(ch);
                    }
                }
                foreach (var prog in doc.Root.Elements("programme"))
                {
                    string id = (string)prog.Attribute("channel");
                    if (!string.IsNullOrWhiteSpace(id) && excludedTvgIds.Contains(id.Trim()))
                    {
                        remove.Add(prog);
                    }
                }
                foreach (var el in remove)
                {
                    el.Remove();
                }
                var sb = new StringBuilder();
                using (var sw = new StringWriter(sb))
                {
                    doc.Save(sw);
                }
                return sb.ToString();
            }
            catch (Exception)
            {
                return xmltvContent;
            }
        }

        public static ChannelLanguageFilterSettings ResolveWizardSettings(
            bool? englishOnly,
            string allowedLanguages,
            bool? includeUnknown,
            ChannelLanguageFilterSettings existing)
        {
            existing = existing ?? ChannelLanguageFilterSettings.Defaults();
            bool skipped = !englishOnly.HasValue && allowedLanguages == null && !includeUnknown.HasValue;
            if (skipped)
            {
                return ChannelLanguageFilterSettings.From(existing.EnglishOnly, existing.AllowedLanguages, existing.IncludeUnknown);
            }
            return ChannelLanguageFilterSettings.From(
                englishOnly ?? existing.EnglishOnly,
                allowedLanguages ?? existing.AllowedLanguages,
                includeUnknown ?? existing.IncludeUnknown);
        }

        private static string DropEntries(string m3uContent, string sourceId, HashSet<string> dropKeys)
        {
            var lines = SplitLines(m3uContent);
            var drop = new HashSet<int>();
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].Trim();
                if (!trimmed.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                int urlIdx = FindStreamUrlIndex(lines, i);
                if (urlIdx < 0)
                {
                    continue;
                }
                var parsed = ParseEntry(lines, i, urlIdx);
                string key = ChannelKey(sourceId, parsed);
                if (!string.IsNullOrEmpty(key) && dropKeys.Contains(key))
                {
                    for (int k = i; k <= urlIdx; k++)
                    {
                        drop.Add(k);
                    }
                }
                i = urlIdx;
            }
            var sb = new StringBuilder(m3uContent.Length);
            for (int idx = 0; idx < lines.Count; idx++)
            {
                if (!drop.Contains(idx))
                {
                    sb.Append(lines[idx]);
                }
            }
            return sb.ToString();
        }

        private static M3uParsedEntry ParseEntry(List<string> lines, int extinfIndex, int urlIdx)
        {
            var parsed = M3uProxyRewriter.ParseEntries(lines[extinfIndex] + (lines[extinfIndex].EndsWith("\n") ? string.Empty : "\n") + lines[urlIdx]);
            if (parsed.Count > 0)
            {
                return parsed[0];
            }
            return new M3uParsedEntry
            {
                Name = string.Empty,
                StreamUrl = lines[urlIdx].Trim()
            };
        }

        private static List<string> SplitLines(string content)
        {
            var lines = new List<string>();
            int start = 0;
            for (int i = 0; i < content.Length; i++)
            {
                if (content[i] == '\n')
                {
                    lines.Add(content.Substring(start, i - start + 1));
                    start = i + 1;
                }
            }
            if (start < content.Length)
            {
                lines.Add(content.Substring(start));
            }
            return lines;
        }

        private static int FindStreamUrlIndex(List<string> lines, int extinfIndex)
        {
            for (int j = extinfIndex + 1; j < lines.Count; j++)
            {
                string t = lines[j].Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase)) return -1;
                if (t.StartsWith("#", StringComparison.Ordinal)) continue;
                return j;
            }
            return -1;
        }

        private static string FirstNonEmpty(string a, string b)
        {
            return !string.IsNullOrWhiteSpace(a) ? a : b;
        }
    }
}
