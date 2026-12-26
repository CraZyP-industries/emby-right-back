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
    /// <summary>Persisted language tag for one proxy channel.</summary>
    [DataContract]
    public sealed class ChannelLanguageTag
    {
        [DataMember(Name = "sourceId", Order = 0, EmitDefaultValue = false)]
        public string SourceId { get; set; }

        [DataMember(Name = "key", Order = 1)]
        public string Key { get; set; }

        [DataMember(Name = "language", Order = 2)]
        public string Language { get; set; }

        [DataMember(Name = "source", Order = 3)]
        public string Source { get; set; }

        [DataMember(Name = "confidence", Order = 4)]
        public int Confidence { get; set; }

        [DataMember(Name = "updatedUtc", Order = 5)]
        public string UpdatedUtc { get; set; }
    }

    /// <summary>
    /// Deterministic channel-key to language-tag map. User overrides and upstream playlist tags
    /// are never replaced by automatic detection.
    /// </summary>
    public sealed class ChannelLanguageTagStore
    {
        private readonly Dictionary<string, ChannelLanguageTag> _map = new Dictionary<string, ChannelLanguageTag>(StringComparer.OrdinalIgnoreCase);

        public int Count { get { return _map.Count; } }

        public static ChannelLanguageTagStore Parse(string json)
        {
            var store = new ChannelLanguageTagStore();
            if (string.IsNullOrWhiteSpace(json))
            {
                return store;
            }
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(List<ChannelLanguageTag>));
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    var list = (List<ChannelLanguageTag>)serializer.ReadObject(ms);
                    if (list == null)
                    {
                        return store;
                    }
                    foreach (var item in list)
                    {
                        if (item == null || string.IsNullOrWhiteSpace(item.Key))
                        {
                            continue;
                        }
                        store._map[NormalizeKey(item.SourceId, item.Key)] = Clone(item);
                    }
                }
            }
            catch (Exception)
            {
                return new ChannelLanguageTagStore();
            }
            return store;
        }

        public static string Serialize(ChannelLanguageTagStore store)
        {
            var list = new List<ChannelLanguageTag>();
            if (store != null)
            {
                foreach (var pair in store._map)
                {
                    if (pair.Value != null)
                    {
                        list.Add(Clone(pair.Value));
                    }
                }
            }
            list.Sort(CompareTags);
            var serializer = new DataContractJsonSerializer(typeof(List<ChannelLanguageTag>));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, list);
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public bool TryGet(string sourceId, string key, out ChannelLanguageTag tag)
        {
            tag = null;
            if (string.IsNullOrWhiteSpace(key))
            {
                return false;
            }
            if (_map.TryGetValue(NormalizeKey(sourceId, key), out tag))
            {
                return true;
            }
            return _map.TryGetValue(key.Trim(), out tag);
        }

        public string UserOverrideLanguage(string sourceId, string key)
        {
            ChannelLanguageTag tag;
            if (!TryGet(sourceId, key, out tag) || tag == null)
            {
                return null;
            }
            if (!string.Equals(tag.Source, ChannelLanguageSource.UserOverride, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return ChannelLanguageDetector.NormalizeLanguage(tag.Language);
        }

        public void SetUserOverride(string sourceId, string key, string language, DateTime utcNow)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return;
            }
            string normalizedKey = NormalizeKey(sourceId, key);
            string code = ChannelLanguageDetector.NormalizeLanguage(language);
            if (string.IsNullOrEmpty(code))
            {
                _map.Remove(normalizedKey);
                return;
            }
            _map[normalizedKey] = new ChannelLanguageTag
            {
                SourceId = string.IsNullOrWhiteSpace(sourceId) ? null : sourceId.Trim(),
                Key = normalizedKey,
                Language = code,
                Source = ChannelLanguageSource.UserOverride,
                Confidence = ChannelLanguageDetector.ConfidenceFor(ChannelLanguageSource.UserOverride),
                UpdatedUtc = FormatUtc(utcNow)
            };
        }

        public bool UpsertDetected(string sourceId, string key, ChannelLanguageDetection detection, DateTime utcNow)
        {
            if (string.IsNullOrWhiteSpace(key) || detection == null || detection.IsUnknown)
            {
                return false;
            }
            string normalizedKey = NormalizeKey(sourceId, key);
            ChannelLanguageTag existing;
            if (_map.TryGetValue(normalizedKey, out existing) && existing != null)
            {
                if (string.Equals(existing.Source, ChannelLanguageSource.UserOverride, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                if (string.Equals(existing.Source, ChannelLanguageSource.Playlist, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(detection.Source, ChannelLanguageSource.Playlist, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            _map[normalizedKey] = new ChannelLanguageTag
            {
                SourceId = string.IsNullOrWhiteSpace(sourceId) ? null : sourceId.Trim(),
                Key = normalizedKey,
                Language = detection.Code,
                Source = detection.Source,
                Confidence = detection.Confidence,
                UpdatedUtc = FormatUtc(utcNow)
            };
            return true;
        }

        private static int CompareTags(ChannelLanguageTag a, ChannelLanguageTag b)
        {
            string ak = a == null ? string.Empty : (a.Key ?? string.Empty);
            string bk = b == null ? string.Empty : (b.Key ?? string.Empty);
            return string.Compare(ak, bk, StringComparison.OrdinalIgnoreCase);
        }

        private static ChannelLanguageTag Clone(ChannelLanguageTag item)
        {
            return new ChannelLanguageTag
            {
                SourceId = item.SourceId,
                Key = item.Key,
                Language = item.Language,
                Source = item.Source,
                Confidence = item.Confidence,
                UpdatedUtc = item.UpdatedUtc
            };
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

        private static string FormatUtc(DateTime utcNow)
        {
            DateTime utc = utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime();
            return utc.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    public sealed class ChannelLanguageDetectAndTagResult
    {
        public ChannelLanguageTagStore Store { get; set; }
        public int Tagged { get; set; }
        public int SkippedUserOverride { get; set; }
        public int SkippedPlaylist { get; set; }
        public int Unknown { get; set; }
        public List<ChannelLanguageInspected> Channels { get; set; } = new List<ChannelLanguageInspected>();
    }

    /// <summary>Bulk detection, M3U stamping, and DTD-valid XMLTV language emission.</summary>
    public static class ChannelLanguageTags
    {
        public static ChannelLanguageDetectAndTagResult DetectAndTag(
            string sourceId,
            IEnumerable<M3uParsedEntry> entries,
            IDictionary<string, string> epgLanguages,
            IDictionary<string, string> epgText,
            ChannelLanguageTagStore store,
            DateTime utcNow)
        {
            store = store ?? new ChannelLanguageTagStore();
            var result = new ChannelLanguageDetectAndTagResult { Store = store };
            if (entries == null)
            {
                return result;
            }
            foreach (var entry in entries)
            {
                if (entry == null)
                {
                    continue;
                }
                string key = ChannelLanguageFilter.ChannelKey(sourceId, entry);
                string userOverride = store.UserOverrideLanguage(sourceId, key);
                if (!string.IsNullOrEmpty(userOverride))
                {
                    result.SkippedUserOverride++;
                    continue;
                }
                var detection = ChannelLanguageDetector.Detect(entry, epgLanguages, epgText, null);
                var inspected = new ChannelLanguageInspected
                {
                    SourceId = sourceId,
                    Key = key,
                    Name = FirstNonEmpty(entry.Name, entry.TvgName),
                    TvgId = FirstNonEmpty(entry.TvgId, entry.ChannelId),
                    Language = detection.Code,
                    LanguageLabel = detection.Label,
                    LanguageSource = detection.Source,
                    LanguageConfidence = detection.Confidence
                };
                result.Channels.Add(inspected);
                if (detection.IsUnknown)
                {
                    result.Unknown++;
                    continue;
                }
                if (string.Equals(detection.Source, ChannelLanguageSource.Playlist, StringComparison.OrdinalIgnoreCase))
                {
                    result.SkippedPlaylist++;
                    store.UpsertDetected(sourceId, key, detection, utcNow);
                    continue;
                }
                if (store.UpsertDetected(sourceId, key, detection, utcNow))
                {
                    result.Tagged++;
                }
            }
            return result;
        }

        public static Dictionary<string, string> LanguageMap(IEnumerable<ChannelLanguageInspected> channels)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (channels == null)
            {
                return map;
            }
            foreach (var ch in channels)
            {
                if (ch == null || string.IsNullOrWhiteSpace(ch.TvgId))
                {
                    continue;
                }
                string code = ChannelLanguageDetector.NormalizeLanguage(ch.Language);
                if (string.IsNullOrEmpty(code))
                {
                    continue;
                }
                map[ch.TvgId.Trim()] = code;
            }
            return map;
        }

        /// <summary>Inserts tvg-language on EXTINF lines that do not already carry a playlist language tag.</summary>
        public static string StampM3u(string m3uContent, IEnumerable<ChannelLanguageInspected> channels)
        {
            if (string.IsNullOrEmpty(m3uContent) || channels == null)
            {
                return m3uContent ?? string.Empty;
            }
            var byKey = new Dictionary<string, ChannelLanguageInspected>(StringComparer.OrdinalIgnoreCase);
            string sourceId = null;
            foreach (var ch in channels)
            {
                if (ch == null || string.IsNullOrWhiteSpace(ch.Key))
                {
                    continue;
                }
                byKey[ch.Key] = ch;
                if (sourceId == null)
                {
                    sourceId = ch.SourceId;
                }
            }
            if (byKey.Count == 0)
            {
                return m3uContent;
            }

            var lines = SplitLines(m3uContent);
            var sb = new StringBuilder(m3uContent.Length + 32);
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();
                if (!trimmed.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append(line);
                    continue;
                }
                if (!string.IsNullOrEmpty(ChannelLanguageDetector.ReadPlaylistLanguage(trimmed)))
                {
                    sb.Append(line);
                    continue;
                }
                int urlIdx = FindStreamUrlIndex(lines, i);
                if (urlIdx < 0)
                {
                    sb.Append(line);
                    continue;
                }
                var parsed = M3uProxyRewriter.ParseEntries(lines[i] + (lines[i].EndsWith("\n") ? string.Empty : "\n") + lines[urlIdx]);
                M3uParsedEntry entry = parsed.Count > 0 ? parsed[0] : null;
                string key = ChannelLanguageFilter.ChannelKey(sourceId, entry);
                ChannelLanguageInspected match = null;
                if (!string.IsNullOrEmpty(key))
                {
                    byKey.TryGetValue(key, out match);
                }
                string code = match == null ? null : ChannelLanguageDetector.NormalizeLanguage(match.Language);
                if (string.IsNullOrEmpty(code))
                {
                    sb.Append(line);
                    continue;
                }
                sb.Append(InsertTvgLanguage(line, code));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Emits DTD-valid XMLTV language metadata: display-name lang on channel, and programme
        /// language after keyword/category. Channel cannot contain a language child.
        /// </summary>
        public static string StampXmltv(string xmltvContent, IDictionary<string, string> languagesByChannelId)
        {
            if (string.IsNullOrWhiteSpace(xmltvContent) || languagesByChannelId == null || languagesByChannelId.Count == 0)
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

                foreach (var ch in doc.Root.Elements("channel"))
                {
                    string id = (string)ch.Attribute("id");
                    string code;
                    if (string.IsNullOrWhiteSpace(id) || !languagesByChannelId.TryGetValue(id.Trim(), out code))
                    {
                        continue;
                    }
                    code = ChannelLanguageDetector.NormalizeLanguage(code);
                    if (string.IsNullOrEmpty(code))
                    {
                        continue;
                    }
                    foreach (var display in ch.Elements("display-name"))
                    {
                        if (display.Attribute("lang") == null)
                        {
                            display.SetAttributeValue("lang", code);
                        }
                    }
                }

                foreach (var prog in doc.Root.Elements("programme"))
                {
                    string id = (string)prog.Attribute("channel");
                    string code;
                    if (string.IsNullOrWhiteSpace(id) || !languagesByChannelId.TryGetValue(id.Trim(), out code))
                    {
                        continue;
                    }
                    code = ChannelLanguageDetector.NormalizeLanguage(code);
                    if (string.IsNullOrEmpty(code) || prog.Element("language") != null)
                    {
                        continue;
                    }
                    var language = new XElement("language", code);
                    XElement before = FirstChild(prog, ProgrammeAfterLanguage);
                    if (before != null)
                    {
                        before.AddBeforeSelf(language);
                    }
                    else
                    {
                        XElement after = LastChild(prog, "keyword")
                            ?? LastChild(prog, "category")
                            ?? LastChild(prog, "date")
                            ?? LastChild(prog, "credits")
                            ?? LastChild(prog, "desc")
                            ?? LastChild(prog, "sub-title")
                            ?? LastChild(prog, "title");
                        if (after != null)
                        {
                            after.AddAfterSelf(language);
                        }
                        else
                        {
                            prog.Add(language);
                        }
                    }
                }

                var sb = new StringBuilder();
                var writerSettings = new XmlWriterSettings
                {
                    OmitXmlDeclaration = false,
                    Encoding = new UTF8Encoding(false),
                    Indent = false
                };
                using (var xw = XmlWriter.Create(sb, writerSettings))
                {
                    doc.Save(xw);
                }
                return PreserveXmltvProlog(xmltvContent, sb.ToString());
            }
            catch (Exception)
            {
                return xmltvContent;
            }
        }

        private static readonly string[] ProgrammeAfterLanguage =
        {
            "orig-language", "length", "icon", "url", "country", "episode-num",
            "video", "audio", "previously-shown", "premiere", "last-chance", "new",
            "subtitles", "rating", "star-rating", "review"
        };

        private static XElement LastChild(XElement parent, string name)
        {
            XElement last = null;
            foreach (var el in parent.Elements(name))
            {
                last = el;
            }
            return last;
        }

        private static XElement FirstChild(XElement parent, string[] names)
        {
            foreach (var el in parent.Elements())
            {
                for (int i = 0; i < names.Length; i++)
                {
                    if (el.Name.LocalName == names[i])
                    {
                        return el;
                    }
                }
            }
            return null;
        }

        /// <summary>Keeps the original XML declaration and XMLTV DOCTYPE when the rewrite dropped them.</summary>
        private static string PreserveXmltvProlog(string original, string rewritten)
        {
            if (string.IsNullOrEmpty(original) || string.IsNullOrEmpty(rewritten))
            {
                return rewritten;
            }
            string prolog = ExtractXmltvProlog(original);
            if (string.IsNullOrEmpty(prolog))
            {
                return rewritten;
            }
            string body = StripXmltvProlog(rewritten);
            return prolog + body;
        }

        private static string ExtractXmltvProlog(string xml)
        {
            int i = 0;
            if (xml.Length > 0 && xml[0] == '\uFEFF')
            {
                i = 1;
            }
            int start = i;
            if (StartsAt(xml, i, "<?xml"))
            {
                int end = xml.IndexOf("?>", i, StringComparison.Ordinal);
                if (end < 0)
                {
                    return null;
                }
                i = end + 2;
                i = SkipWs(xml, i);
            }
            if (StartsAt(xml, i, "<!DOCTYPE"))
            {
                int end = xml.IndexOf('>', i);
                if (end < 0)
                {
                    return null;
                }
                i = end + 1;
            }
            if (i <= start)
            {
                return null;
            }
            string prolog = xml.Substring(start, i - start).TrimEnd();
            return prolog.Length == 0 ? null : prolog + "\n";
        }

        private static string StripXmltvProlog(string xml)
        {
            int i = 0;
            if (xml.Length > 0 && xml[0] == '\uFEFF')
            {
                i = 1;
            }
            if (StartsAt(xml, i, "<?xml"))
            {
                int end = xml.IndexOf("?>", i, StringComparison.Ordinal);
                if (end >= 0)
                {
                    i = SkipWs(xml, end + 2);
                }
            }
            if (StartsAt(xml, i, "<!DOCTYPE"))
            {
                int end = xml.IndexOf('>', i);
                if (end >= 0)
                {
                    i = SkipWs(xml, end + 1);
                }
            }
            return xml.Substring(i);
        }

        private static bool StartsAt(string value, int index, string token)
        {
            return index >= 0 && index + token.Length <= value.Length
                && string.Compare(value, index, token, 0, token.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }

        private static int SkipWs(string value, int index)
        {
            while (index < value.Length && char.IsWhiteSpace(value[index]))
            {
                index++;
            }
            return index;
        }

        private static string InsertTvgLanguage(string extinfLine, string code)
        {
            int comma = LastUnquotedComma(extinfLine);
            string head = comma >= 0 ? extinfLine.Substring(0, comma) : extinfLine.TrimEnd('\r', '\n');
            string tail = comma >= 0 ? extinfLine.Substring(comma) : (extinfLine.EndsWith("\n") ? "\n" : string.Empty);
            if (head.EndsWith("\r"))
            {
                head = head.Substring(0, head.Length - 1);
            }
            return head + " tvg-language=\"" + code + "\"" + tail;
        }

        private static int LastUnquotedComma(string line)
        {
            bool quoted = false;
            int last = -1;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    quoted = !quoted;
                }
                else if (c == ',' && !quoted)
                {
                    last = i;
                }
            }
            return last;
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
