using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace RightBack.Core.LiveTv
{
    public sealed class XmltvSourceInput
    {
        public string SourceId { get; set; }
        public string XmlContent { get; set; }
    }

    public sealed class XmltvMergeResult
    {
        public string MergedXml { get; set; }
        public int ChannelCount { get; set; }
        public int ProgrammeCount { get; set; }
        public int SourcesMerged { get; set; }
        public List<string> SourceErrors { get; set; } = new List<string>();
    }

    public sealed class XmltvProgramSnippet
    {
        public string Title { get; set; }
        public string SubTitle { get; set; }
        public string Description { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public string IconUrl { get; set; }
        public double ProgressPercent { get; set; }

        /// <summary>v1.5: "Marathon 2 of 3" while a marathon block is on, otherwise null.</summary>
        public string MarathonLabel { get; set; }

        /// <summary>v1.5: "Part 1 of 2" for linked multi-part episodes, otherwise null.</summary>
        public string MultiPartLabel { get; set; }

        /// <summary>v1.5: name of the active holiday / seasonal override, otherwise null.</summary>
        public string ActiveHoliday { get; set; }

        /// <summary>Picture shape of the program's own file. Null when unknown or for upstream guide entries.</summary>
        public PictureFormat Picture { get; set; }

        public bool IsMarathon => !string.IsNullOrEmpty(MarathonLabel);

        public bool IsMultiPart => !string.IsNullOrEmpty(MultiPartLabel);
    }

    public sealed class XmltvChannelNowNext
    {
        public XmltvProgramSnippet Current { get; set; }
        public XmltvProgramSnippet Next { get; set; }

        /// <summary>v1.6: live break / bumper / countdown state, set for WBRB virtual channels only.</summary>
        public ChannelLiveState Live { get; set; }

        /// <summary>Picture shape of whatever is on the air now: the show, or the commercial or bumper during a break.</summary>
        public PictureFormat OnAirPicture { get; set; }
    }

    /// <summary>
    /// Resilient XMLTV merger and lightweight Now/Next extractor.
    /// Isolates malformed or empty upstream guides so one broken feed never breaks the merged XMLTV.
    /// </summary>
    public static class XmltvMerger
    {
        /// <summary>
        /// Decodes raw HTTP response bytes into UTF-8 XML text, automatically decompressing
        /// gzipped (.xml.gz) payloads when gzip magic bytes (0x1F 0x8B) are present.
        /// </summary>
        public const int DefaultMaxDecompressedBytes = 100 * 1024 * 1024;

        public static string DecompressIfGzipped(byte[] rawBytes, int maxDecompressedBytes = DefaultMaxDecompressedBytes)
        {
            if (rawBytes == null || rawBytes.Length == 0)
            {
                return string.Empty;
            }
            if (rawBytes.Length >= 2 && rawBytes[0] == 0x1F && rawBytes[1] == 0x8B)
            {
                int limit = maxDecompressedBytes > 0 ? maxDecompressedBytes : DefaultMaxDecompressedBytes;
                using (var input = new MemoryStream(rawBytes))
                using (var gzip = new GZipStream(input, CompressionMode.Decompress))
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[81920];
                    int read;
                    long total = 0;
                    while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += read;
                        if (total > limit)
                        {
                            throw new InvalidDataException("Decompressed upstream response exceeds maximum allowed size.");
                        }
                        output.Write(buffer, 0, read);
                    }
                    output.Position = 0;
                    using (var reader = new StreamReader(output, System.Text.Encoding.UTF8, true))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            if (maxDecompressedBytes > 0 && rawBytes.Length > maxDecompressedBytes)
            {
                throw new InvalidDataException("Upstream response exceeds maximum allowed size.");
            }
            return System.Text.Encoding.UTF8.GetString(rawBytes);
        }

        public static XmltvMergeResult Merge(IEnumerable<XmltvSourceInput> sources, ISet<string> allowedChannelIds = null)
        {
            var result = new XmltvMergeResult();
            var root = new XElement("tv", new XAttribute("generator-info-name", "RightBack Combined"));
            var seenChannels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenProgrammes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var channelElements = new List<XElement>();
            var programmeElements = new List<XElement>();
            bool filter = allowedChannelIds != null && allowedChannelIds.Count > 0;

            if (sources != null)
            {
                foreach (var src in sources)
                {
                    if (src == null || string.IsNullOrWhiteSpace(src.XmlContent))
                    {
                        continue;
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
                        using (var sr = new StringReader(src.XmlContent))
                        using (var xr = XmlReader.Create(sr, settings))
                        {
                            doc = XDocument.Load(xr);
                        }

                        var tv = doc.Root;
                        if (tv == null || !string.Equals(tv.Name.LocalName, "tv", StringComparison.OrdinalIgnoreCase))
                        {
                            result.SourceErrors.Add((src.SourceId ?? "unknown") + ": root element is not <tv>.");
                            continue;
                        }

                        foreach (var ch in tv.Elements("channel"))
                        {
                            string id = (string)ch.Attribute("id");
                            if (string.IsNullOrWhiteSpace(id)) continue;
                            if (filter && !allowedChannelIds.Contains(id)) continue;
                            if (seenChannels.Add(id))
                            {
                                channelElements.Add(new XElement(ch));
                            }
                        }

                        foreach (var prog in tv.Elements("programme"))
                        {
                            string chId = (string)prog.Attribute("channel");
                            string start = (string)prog.Attribute("start");
                            if (string.IsNullOrWhiteSpace(chId) || string.IsNullOrWhiteSpace(start)) continue;
                            if (filter && !allowedChannelIds.Contains(chId)) continue;
                            string dedupeKey = chId + "|" + start;
                            if (seenProgrammes.Add(dedupeKey))
                            {
                                programmeElements.Add(new XElement(prog));
                            }
                        }

                        result.SourcesMerged++;
                    }
                    catch (Exception ex)
                    {
                        result.SourceErrors.Add((src.SourceId ?? "unknown") + ": " + ex.Message);
                    }
                }
            }

            foreach (var ch in channelElements) root.Add(ch);
            foreach (var pr in programmeElements) root.Add(pr);

            result.ChannelCount = channelElements.Count;
            result.ProgrammeCount = programmeElements.Count;

            var mergedDoc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
            var sb = new StringBuilder();
            using (var sw = new Utf8StringWriter(sb))
            {
                mergedDoc.Save(sw);
            }
            result.MergedXml = sb.ToString();
            return result;
        }

        /// <summary>
        /// Extracts the currently airing and next upcoming program per channel ID from an XMLTV document.
        /// </summary>
        public static Dictionary<string, XmltvChannelNowNext> ExtractNowNext(string xmltvContent, DateTime utcNow)
        {
            var map = new Dictionary<string, XmltvChannelNowNext>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(xmltvContent))
            {
                return map;
            }
            var now = utcNow.Kind == DateTimeKind.Local ? utcNow.ToUniversalTime() : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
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
                if (doc.Root == null) return map;

                foreach (var prog in doc.Root.Elements("programme"))
                {
                    string chId = (string)prog.Attribute("channel");
                    DateTime start, stop;
                    if (string.IsNullOrWhiteSpace(chId)
                        || !TryParseXmltvTimestamp((string)prog.Attribute("start"), out start)
                        || !TryParseXmltvTimestamp((string)prog.Attribute("stop"), out stop))
                    {
                        continue;
                    }
                    if (stop <= now) continue;

                    XmltvChannelNowNext entry;
                    if (!map.TryGetValue(chId, out entry))
                    {
                        entry = new XmltvChannelNowNext();
                        map[chId] = entry;
                    }

                    if (start <= now && stop > now)
                    {
                        if (entry.Current == null)
                        {
                            entry.Current = ToSnippet(prog, start, stop, now);
                        }
                    }
                    else if (start > now)
                    {
                        if (entry.Next == null || start < entry.Next.StartUtc)
                        {
                            entry.Next = ToSnippet(prog, start, stop, now);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Best-effort extraction; malformed EPG never breaks client API.
            }
            return map;
        }

        public static bool TryParseXmltvTimestamp(string raw, out DateTime utc)
        {
            utc = default(DateTime);
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.Length < 14) return false;

            DateTime baseDt;
            if (!DateTime.TryParseExact(s.Substring(0, 14), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out baseDt))
            {
                return false;
            }

            TimeSpan offset = TimeSpan.Zero;
            string rest = s.Substring(14).Trim();
            if (rest.Length >= 5 && (rest[0] == '+' || rest[0] == '-'))
            {
                int sign = rest[0] == '-' ? -1 : 1;
                int hh, mm;
                if (int.TryParse(rest.Substring(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out hh)
                    && int.TryParse(rest.Substring(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out mm))
                {
                    offset = new TimeSpan(sign * hh, sign * mm, 0);
                }
            }

            utc = DateTime.SpecifyKind(baseDt - offset, DateTimeKind.Utc);
            return true;
        }

        private static XmltvProgramSnippet ToSnippet(XElement prog, DateTime start, DateTime stop, DateTime now)
        {
            double totalSec = (stop - start).TotalSeconds;
            double progress = 0;
            if (totalSec > 0 && now > start)
            {
                progress = Math.Max(0, Math.Min(100, (now - start).TotalSeconds * 100.0 / totalSec));
            }
            return new XmltvProgramSnippet
            {
                Title = (string)prog.Element("title"),
                SubTitle = (string)prog.Element("sub-title"),
                Description = (string)prog.Element("desc"),
                StartUtc = start,
                EndUtc = stop,
                IconUrl = (string)prog.Element("icon")?.Attribute("src"),
                ProgressPercent = Math.Round(progress, 1)
            };
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public Utf8StringWriter(StringBuilder sb) : base(sb, CultureInfo.InvariantCulture) { }
            public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
        }
    }
}
