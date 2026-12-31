using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace RightBack.Core.LiveTv
{
    public sealed class CombinedSourceMergeOptions
    {
        /// <summary>When false, Apply is a no-op and the lineup stays as CombinedLineupBuilder left it.</summary>
        public bool Enabled { get; set; }

        public bool NormalizeGroups { get; set; } = true;

        public bool TagSports { get; set; } = true;

        /// <summary>Safer cross-source dedupe. Requires identical normalized names and compatible tvg-ids.</summary>
        public bool Deduplicate { get; set; }

        /// <summary>Comma-separated source ids. Earlier ids win when health and EPG are equal.</summary>
        public string PreferenceOrder { get; set; }
    }

    public sealed class CombinedSourceMergeChange
    {
        public string Kind { get; set; }
        public string SourceId { get; set; }
        public string Name { get; set; }
        public string From { get; set; }
        public string To { get; set; }
        public string Reason { get; set; }
    }

    public sealed class CombinedSourceMergeReport
    {
        public bool Enabled { get; set; }
        public int GroupsNormalized { get; set; }
        public int SportsTagged { get; set; }
        public int DuplicatesRemoved { get; set; }
        public int TvgIdsRewritten { get; set; }
        public List<CombinedSourceMergeChange> Changes { get; set; } = new List<CombinedSourceMergeChange>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Opt-in post-pass over a combined lineup: canonical groups, sports tags, safer
    /// de-duplication with a preference order, and collision-safe tvg-id rewrites so
    /// the merged XMLTV channel id still matches the M3U tvg-id.
    /// Per-source number ranges from the M3U proxy are left unchanged.
    /// </summary>
    public static class CombinedSourceMerge
    {
        public static CombinedSourceMergeReport Apply(CombinedLineupResult lineup, CombinedSourceMergeOptions options)
        {
            var report = new CombinedSourceMergeReport();
            options = options ?? new CombinedSourceMergeOptions();
            report.Enabled = options.Enabled;
            if (lineup == null || lineup.Channels == null || !options.Enabled)
            {
                return report;
            }

            if (options.Deduplicate)
            {
                DeduplicateSafe(lineup, options, report);
            }

            RewriteCollidingTvgIds(lineup, report);

            for (int i = 0; i < lineup.Channels.Count; i++)
            {
                var ch = lineup.Channels[i];
                if (ch == null)
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(ch.OriginalGroup))
                {
                    ch.OriginalGroup = ch.Group;
                }
                if (string.IsNullOrWhiteSpace(ch.OriginalTvgId))
                {
                    ch.OriginalTvgId = ch.TvgId;
                }

                if (options.NormalizeGroups && !ch.IsWbrbVirtual)
                {
                    string canonical;
                    if (ChannelGroupNormalizer.TryNormalize(ch.Group, ch.Name, ch.Language, out canonical)
                        && !string.Equals(ch.Group, canonical, StringComparison.Ordinal))
                    {
                        report.Changes.Add(new CombinedSourceMergeChange
                        {
                            Kind = "group",
                            SourceId = ch.SourceId,
                            Name = ch.Name,
                            From = ch.Group,
                            To = canonical,
                            Reason = "canonical group"
                        });
                        ch.Group = canonical;
                        report.GroupsNormalized++;
                    }
                    else if (!string.IsNullOrWhiteSpace(canonical))
                    {
                        ch.Group = canonical;
                    }
                }

                if (options.TagSports)
                {
                    bool sports = SportsTagDetector.IsSportsChannel(ch.OriginalGroup ?? ch.Group, ch.Name, ch.XmltvCategories);
                    if (sports && !ch.IsSports)
                    {
                        ch.IsSports = true;
                        report.SportsTagged++;
                        report.Changes.Add(new CombinedSourceMergeChange
                        {
                            Kind = "sports",
                            SourceId = ch.SourceId,
                            Name = ch.Name,
                            From = ch.Group,
                            To = SportsTagDetector.XmltvCategory,
                            Reason = "sports channel"
                        });
                    }
                    else
                    {
                        ch.IsSports = sports;
                    }
                }
            }

            return report;
        }

        public static Dictionary<string, string> BuildTvgIdMap(CombinedLineupResult lineup)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (lineup == null || lineup.Channels == null)
            {
                return map;
            }
            foreach (var ch in lineup.Channels)
            {
                if (ch == null || ch.IsWbrbVirtual)
                {
                    continue;
                }
                string original = string.IsNullOrWhiteSpace(ch.OriginalTvgId) ? ch.TvgId : ch.OriginalTvgId;
                if (string.IsNullOrWhiteSpace(original) || string.IsNullOrWhiteSpace(ch.TvgId))
                {
                    continue;
                }
                string key = MapKey(ch.SourceId, original);
                map[key] = ch.TvgId;
            }
            return map;
        }

        public static string RewriteXmltv(string xml, string sourceId, IDictionary<string, string> tvgIdMap, ISet<string> sportsTvgIds)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return xml;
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
                using (var sr = new StringReader(xml))
                using (var xr = XmlReader.Create(sr, settings))
                {
                    doc = XDocument.Load(xr);
                }
                if (doc.Root == null)
                {
                    return xml;
                }

                foreach (var ch in doc.Root.Elements("channel"))
                {
                    string id = (string)ch.Attribute("id");
                    string mapped = MapId(sourceId, id, tvgIdMap);
                    if (!string.IsNullOrWhiteSpace(mapped) && !string.Equals(mapped, id, StringComparison.Ordinal))
                    {
                        ch.SetAttributeValue("id", mapped);
                    }
                }

                foreach (var prog in doc.Root.Elements("programme"))
                {
                    string id = (string)prog.Attribute("channel");
                    string mapped = MapId(sourceId, id, tvgIdMap);
                    if (!string.IsNullOrWhiteSpace(mapped) && !string.Equals(mapped, id, StringComparison.Ordinal))
                    {
                        prog.SetAttributeValue("channel", mapped);
                    }
                    string sportsId = string.IsNullOrWhiteSpace(mapped) ? id : mapped;
                    if (sportsTvgIds != null && !string.IsNullOrWhiteSpace(sportsId) && sportsTvgIds.Contains(sportsId))
                    {
                        StampSportsCategory(prog);
                    }
                    else if (SportsTagDetector.IsSportsProgramme((string)prog.Element("title"), (string)prog.Element("sub-title"), ReadCategories(prog)))
                    {
                        StampSportsCategory(prog);
                    }
                }

                var sb = new StringBuilder();
                using (var sw = new Utf8StringWriter(sb))
                {
                    doc.Save(sw);
                }
                return sb.ToString();
            }
            catch (Exception)
            {
                return xml;
            }
        }

        public static HashSet<string> SportsTvgIds(CombinedLineupResult lineup)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (lineup == null || lineup.Channels == null)
            {
                return set;
            }
            foreach (var ch in lineup.Channels)
            {
                if (ch != null && ch.IsSports && !string.IsNullOrWhiteSpace(ch.TvgId))
                {
                    set.Add(ch.TvgId);
                }
            }
            return set;
        }

        public static List<string> ParsePreferenceOrder(string raw)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(raw))
            {
                return list;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string id = part.Trim();
                if (id.Length == 0 || !seen.Add(id))
                {
                    continue;
                }
                list.Add(id);
            }
            return list;
        }

        private static void DeduplicateSafe(CombinedLineupResult lineup, CombinedSourceMergeOptions options, CombinedSourceMergeReport report)
        {
            var preference = ParsePreferenceOrder(options.PreferenceOrder);
            var kept = new List<CombinedChannel>();
            var bestIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            int removed = 0;

            foreach (var ch in lineup.Channels)
            {
                if (ch == null)
                {
                    continue;
                }
                if (ch.IsWbrbVirtual)
                {
                    kept.Add(ch);
                    continue;
                }
                string nameKey = CombinedLineupBuilder.NormalizeChannelName(ch.Name);
                if (string.IsNullOrEmpty(nameKey))
                {
                    kept.Add(ch);
                    continue;
                }
                int existing;
                if (!bestIndex.TryGetValue(nameKey, out existing))
                {
                    bestIndex[nameKey] = kept.Count;
                    kept.Add(ch);
                    continue;
                }
                var current = kept[existing];
                if (!SafeToDedupe(current, ch))
                {
                    kept.Add(ch);
                    continue;
                }
                removed++;
                report.Changes.Add(new CombinedSourceMergeChange
                {
                    Kind = "dedupe",
                    SourceId = ch.SourceId,
                    Name = ch.Name,
                    From = current.SourceId,
                    To = Prefer(ch, current, preference) ? ch.SourceId : current.SourceId,
                    Reason = "identical channel"
                });
                if (Prefer(ch, current, preference))
                {
                    kept[existing] = ch;
                }
            }

            lineup.Channels = kept;
            lineup.DuplicatesRemoved += removed;
            report.DuplicatesRemoved = removed;
            int proxy = 0;
            foreach (var ch in kept)
            {
                if (ch != null && !ch.IsWbrbVirtual)
                {
                    proxy++;
                }
            }
            lineup.TotalProxyChannels = proxy;
        }

        private static bool SafeToDedupe(CombinedChannel a, CombinedChannel b)
        {
            if (a == null || b == null)
            {
                return false;
            }
            string idA = (a.TvgId ?? string.Empty).Trim();
            string idB = (b.TvgId ?? string.Empty).Trim();
            if (idA.Length == 0 || idB.Length == 0)
            {
                return true;
            }
            return string.Equals(idA, idB, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Prefer(CombinedChannel candidate, CombinedChannel incumbent, List<string> preference)
        {
            int healthC = HealthRank(candidate.Health);
            int healthI = HealthRank(incumbent.Health);
            if (healthC != healthI)
            {
                return healthC > healthI;
            }
            if (candidate.HasEpg != incumbent.HasEpg)
            {
                return candidate.HasEpg;
            }
            int prefC = PreferenceRank(candidate.SourceId, preference);
            int prefI = PreferenceRank(incumbent.SourceId, preference);
            if (prefC != prefI)
            {
                return prefC < prefI;
            }
            return false;
        }

        private static int PreferenceRank(string sourceId, List<string> preference)
        {
            if (preference == null || preference.Count == 0 || string.IsNullOrWhiteSpace(sourceId))
            {
                return int.MaxValue;
            }
            for (int i = 0; i < preference.Count; i++)
            {
                if (string.Equals(preference[i], sourceId, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return int.MaxValue;
        }

        private static int HealthRank(string health)
        {
            if (string.Equals(health, StreamHealthStatus.Online.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return 2;
            }
            if (string.Equals(health, StreamHealthStatus.Offline.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }
            return 1;
        }

        private static void RewriteCollidingTvgIds(CombinedLineupResult lineup, CombinedSourceMergeReport report)
        {
            var seen = new Dictionary<string, CombinedChannel>(StringComparer.OrdinalIgnoreCase);
            foreach (var ch in lineup.Channels)
            {
                if (ch == null || string.IsNullOrWhiteSpace(ch.TvgId))
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(ch.OriginalTvgId))
                {
                    ch.OriginalTvgId = ch.TvgId;
                }
                CombinedChannel first;
                if (!seen.TryGetValue(ch.TvgId, out first))
                {
                    seen[ch.TvgId] = ch;
                    continue;
                }
                if (ch.IsWbrbVirtual)
                {
                    continue;
                }
                string rewritten = UniqueTvgId(ch, seen);
                report.Changes.Add(new CombinedSourceMergeChange
                {
                    Kind = "tvg-id",
                    SourceId = ch.SourceId,
                    Name = ch.Name,
                    From = ch.TvgId,
                    To = rewritten,
                    Reason = "tvg-id collision"
                });
                ch.TvgId = rewritten;
                seen[rewritten] = ch;
                report.TvgIdsRewritten++;
            }
        }

        private static string UniqueTvgId(CombinedChannel ch, Dictionary<string, CombinedChannel> seen)
        {
            string source = string.IsNullOrWhiteSpace(ch.SourceId) ? "src" : ch.SourceId.Trim();
            string original = string.IsNullOrWhiteSpace(ch.OriginalTvgId) ? ch.TvgId : ch.OriginalTvgId;
            string candidate = source + "." + original;
            int n = 2;
            while (seen.ContainsKey(candidate))
            {
                candidate = source + "." + original + "." + n.ToString(CultureInfo.InvariantCulture);
                n++;
            }
            return candidate;
        }

        private static string MapKey(string sourceId, string tvgId)
        {
            return (sourceId ?? string.Empty).Trim() + "|" + (tvgId ?? string.Empty).Trim();
        }

        private static string MapId(string sourceId, string tvgId, IDictionary<string, string> map)
        {
            if (map == null || string.IsNullOrWhiteSpace(tvgId))
            {
                return tvgId;
            }
            string mapped;
            if (map.TryGetValue(MapKey(sourceId, tvgId), out mapped) && !string.IsNullOrWhiteSpace(mapped))
            {
                return mapped;
            }
            return tvgId;
        }

        private static List<string> ReadCategories(XElement prog)
        {
            var list = new List<string>();
            if (prog == null)
            {
                return list;
            }
            foreach (var cat in prog.Elements("category"))
            {
                if (!string.IsNullOrWhiteSpace(cat.Value))
                {
                    list.Add(cat.Value);
                }
            }
            return list;
        }

        private static void StampSportsCategory(XElement prog)
        {
            foreach (var cat in prog.Elements("category"))
            {
                if (string.Equals(cat.Value, SportsTagDetector.XmltvCategory, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            var title = prog.Element("title");
            var sports = new XElement("category", SportsTagDetector.XmltvCategory);
            if (title != null)
            {
                title.AddAfterSelf(sports);
            }
            else
            {
                prog.AddFirst(sports);
            }
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public Utf8StringWriter(StringBuilder sb) : base(sb, CultureInfo.InvariantCulture) { }
            public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
        }
    }
}
