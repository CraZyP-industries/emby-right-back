using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RightBack.Core.LiveTv
{
    public sealed class M3uRenumberedEntry
    {
        public string Name { get; set; }
        public string OldNumber { get; set; }
        public string NewNumber { get; set; }
    }

    public sealed class M3uProxyRewriteResult
    {
        public string RewrittenM3u { get; set; }
        public int TotalChannels { get; set; }
        public int ShiftedChannels { get; set; }
        public int UnnumberedAssigned { get; set; }
        public int ReservedCount { get; set; }
        public int OfflineExcludedCount { get; set; }
        public int RangeStart { get; set; }
        public int RangeEnd { get; set; }
        public int RangeDroppedCount { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
        public List<M3uRenumberedEntry> RenumberedEntries { get; set; } = new List<M3uRenumberedEntry>();
    }

    public sealed class M3uParsedEntry
    {
        public string Name { get; set; }
        public string Number { get; set; }
        public string TvgId { get; set; }
        public string TvgName { get; set; }
        public string TvgLogo { get; set; }
        public string GroupTitle { get; set; }
        public string StreamUrl { get; set; }
        public string Language { get; set; }
        public string ChannelId { get; set; }
    }

    /// <summary>
    /// Provider-agnostic M3U rewriter that moves IPTV channel numbers out of the reserved
    /// local/broadcast (and optional cable) range. Everything except channel-number attributes
    /// is preserved verbatim, so existing XMLTV guide matching by tvg-id/name keeps working.
    /// </summary>
    public static class M3uProxyRewriter
    {
        private static readonly Regex NumberAttr = new Regex(
            "(?<![\\w-])(?<key>tvg-chno|channel-number|chno)\\s*=\\s*(?:\"(?<v>[^\"]*)\"|'(?<v>[^']*)'|(?<v>[^\\s,]+))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex DurationPrefix = new Regex(
            "^\\s*#EXTINF\\s*:\\s*[-+]?[0-9]*\\.?[0-9]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private sealed class Parsed
        {
            public bool HasNumber;
            public int Major;
            public string Suffix = string.Empty; // includes separator, e.g. ".1" or "-2"
            public string Raw;
        }

        private static readonly Regex GenericAttr = new Regex(
            "(?<![\\w-])(?<key>[a-zA-Z0-9_-]+)\\s*=\\s*(?:\"(?<v>[^\"]*)\"|'(?<v>[^']*)'|(?<v>[^\\s,]+))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Parses all #EXTINF channel entries and their following stream URLs from an M3U playlist.</summary>
        public static List<M3uParsedEntry> ParseEntries(string m3uContent)
        {
            var list = new List<M3uParsedEntry>();
            if (string.IsNullOrEmpty(m3uContent))
            {
                return list;
            }
            var lines = SplitLines(m3uContent);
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
                string head = AttributePart(trimmed);
                var entry = new M3uParsedEntry
                {
                    Name = DisplayName(lines, i) ?? string.Empty,
                    StreamUrl = lines[urlIdx].Trim()
                };
                var p = ParseNumber(lines[i]);
                if (p.HasNumber)
                {
                    entry.Number = p.Raw;
                }
                foreach (Match m in GenericAttr.Matches(head))
                {
                    string k = m.Groups["key"].Value;
                    string v = m.Groups["v"].Value.Trim();
                    if (string.Equals(k, "tvg-id", StringComparison.OrdinalIgnoreCase)) entry.TvgId = v;
                    else if (string.Equals(k, "tvg-name", StringComparison.OrdinalIgnoreCase)) entry.TvgName = v;
                    else if (string.Equals(k, "tvg-logo", StringComparison.OrdinalIgnoreCase)) entry.TvgLogo = v;
                    else if (string.Equals(k, "group-title", StringComparison.OrdinalIgnoreCase)) entry.GroupTitle = v;
                    else if (string.Equals(k, "channel-id", StringComparison.OrdinalIgnoreCase)) entry.ChannelId = v;
                }
                entry.Language = ChannelLanguageDetector.ReadPlaylistLanguage(head);
                list.Add(entry);
                i = urlIdx;
            }
            return list;
        }

        private static M3uParsedEntry BuildParsedEntry(List<string> lines, int extinfIndex, int urlIdx)
        {
            var entry = new M3uParsedEntry
            {
                Name = DisplayName(lines, extinfIndex) ?? string.Empty,
                StreamUrl = lines[urlIdx].Trim()
            };
            string head = AttributePart(lines[extinfIndex].Trim());
            foreach (Match m in GenericAttr.Matches(head))
            {
                string k = m.Groups["key"].Value;
                string v = m.Groups["v"].Value.Trim();
                if (string.Equals(k, "tvg-id", StringComparison.OrdinalIgnoreCase)) entry.TvgId = v;
                else if (string.Equals(k, "tvg-name", StringComparison.OrdinalIgnoreCase)) entry.TvgName = v;
                else if (string.Equals(k, "tvg-logo", StringComparison.OrdinalIgnoreCase)) entry.TvgLogo = v;
                else if (string.Equals(k, "group-title", StringComparison.OrdinalIgnoreCase)) entry.GroupTitle = v;
                else if (string.Equals(k, "channel-id", StringComparison.OrdinalIgnoreCase)) entry.ChannelId = v;
            }
            entry.Language = ChannelLanguageDetector.ReadPlaylistLanguage(head);
            return entry;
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

        public static M3uProxyRewriteResult Rewrite(string m3uContent, M3uProxySource source, IEnumerable<string> activeVirtualChannelNumbers)
        {
            return RewriteCore(m3uContent, source, activeVirtualChannelNumbers, null, null);
        }

        /// <summary>
        /// Rewrites and optionally drops offline streams, deciding per channel entry so health can be looked up
        /// by the stable sourceId + tvg-id/name key (v1.1.2) instead of the raw (possibly token-rotated) URL.
        /// </summary>
        public static M3uProxyRewriteResult Rewrite(string m3uContent, M3uProxySource source, IEnumerable<string> activeVirtualChannelNumbers, Func<M3uParsedEntry, bool> isEntryOffline)
        {
            M3uProxySource src = source;
            if (isEntryOffline == null)
            {
                return RewriteCore(m3uContent, src, activeVirtualChannelNumbers, null, null);
            }
            return RewriteCore(m3uContent, src, activeVirtualChannelNumbers, null, isEntryOffline);
        }

        public static M3uProxyRewriteResult Rewrite(string m3uContent, M3uProxySource source, IEnumerable<string> activeVirtualChannelNumbers, Func<string, bool> isStreamOffline)
        {
            return RewriteCore(m3uContent, source, activeVirtualChannelNumbers, isStreamOffline, null);
        }

        private static M3uProxyRewriteResult RewriteCore(string m3uContent, M3uProxySource source, IEnumerable<string> activeVirtualChannelNumbers, Func<string, bool> isStreamOffline, Func<M3uParsedEntry, bool> isEntryOffline)
        {
            source = source ?? new M3uProxySource();
            var result = new M3uProxyRewriteResult();
            string content = m3uContent ?? string.Empty;
            int min = source.EffectiveMinChannelNumber;
            int offset = source.Offset;
            int rangeStart = source.EffectiveRangeStart;
            int rangeEnd = source.EffectiveRangeEnd;
            result.RangeStart = rangeStart;
            result.RangeEnd = rangeEnd;

            // Reserved major numbers.
            var reserved = new HashSet<int>();
            for (int i = 1; i < min; i++)
            {
                reserved.Add(i);
            }
            if (activeVirtualChannelNumbers != null)
            {
                foreach (var n in activeVirtualChannelNumbers)
                {
                    AddReserved(reserved, n);
                }
            }
            if (source.ReservedNumbers != null)
            {
                foreach (var n in source.ReservedNumbers)
                {
                    AddReserved(reserved, n);
                }
            }
            result.ReservedCount = reserved.Count;

            // Split keeping line endings.
            var lines = SplitLines(content);

            // Parse entries.
            var entries = new List<int>(); // indexes of #EXTINF lines
            var parsed = new Dictionary<int, Parsed>();
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].TrimStart().StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
                {
                    entries.Add(i);
                    parsed[i] = ParseNumber(lines[i]);
                }
            }
            result.TotalChannels = entries.Count;

            // Decide which entries shift.
            var shift = new Dictionary<int, bool>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedMajor = new HashSet<int>();
            foreach (var i in entries)
            {
                var p = parsed[i];
                bool s;
                if (!p.HasNumber)
                {
                    s = true;
                }
                else if (source.ShiftAll)
                {
                    s = true;
                }
                else
                {
                    s = p.Major < min || reserved.Contains(p.Major) || used.Contains(Normalize(p.Raw));
                }
                shift[i] = s;
                if (!s)
                {
                    used.Add(Normalize(p.Raw));
                    usedMajor.Add(p.Major);
                }
            }

            int nextUnnumbered = offset + 900;
            if (nextUnnumbered < rangeStart || nextUnnumbered > rangeEnd)
            {
                nextUnnumbered = rangeStart;
            }
            var droppedLines = new HashSet<int>();
            foreach (var i in entries)
            {
                if (!shift[i])
                {
                    continue;
                }
                var p = parsed[i];
                string newNumber;
                if (!p.HasNumber)
                {
                    int n;
                    if (!TryNextFreeMajor(nextUnnumbered, rangeStart, rangeEnd, reserved, usedMajor, used, string.Empty, true, out n))
                    {
                        MarkDropped(droppedLines, lines, i);
                        result.RangeDroppedCount++;
                        continue;
                    }
                    nextUnnumbered = n + 1;
                    if (nextUnnumbered > rangeEnd)
                    {
                        nextUnnumbered = rangeStart;
                    }
                    newNumber = n.ToString(CultureInfo.InvariantCulture);
                    result.UnnumberedAssigned++;
                }
                else
                {
                    long target = (long)p.Major + offset;
                    if (target > int.MaxValue - 1)
                    {
                        target = offset;
                    }
                    int preferred = (int)target;
                    bool preferredInRange = preferred >= rangeStart && preferred <= rangeEnd;
                    int searchFrom = preferredInRange ? preferred : rangeStart;
                    int major;
                    if (!TryNextFreeMajor(searchFrom, rangeStart, rangeEnd, reserved, usedMajor, used, p.Suffix, p.Suffix.Length == 0, out major))
                    {
                        MarkDropped(droppedLines, lines, i);
                        result.RangeDroppedCount++;
                        continue;
                    }
                    newNumber = major.ToString(CultureInfo.InvariantCulture) + p.Suffix;
                    result.ShiftedChannels++;
                }
                used.Add(Normalize(newNumber));
                int nm;
                if (TryMajor(newNumber, out nm))
                {
                    usedMajor.Add(nm);
                }
                lines[i] = SetNumber(lines[i], newNumber);
                if (result.RenumberedEntries.Count < 1000)
                {
                    result.RenumberedEntries.Add(new M3uRenumberedEntry
                    {
                        Name = DisplayName(lines, i),
                        OldNumber = p.HasNumber ? p.Raw : null,
                        NewNumber = newNumber
                    });
                }
            }

            if (result.RangeDroppedCount > 0)
            {
                string sourceId = string.IsNullOrWhiteSpace(source.Id) ? "source" : source.Id;
                result.Warnings.Add(
                    "M3U proxy source '" + sourceId + "' has more channels than its number range "
                    + rangeStart.ToString(CultureInfo.InvariantCulture) + "-"
                    + rangeEnd.ToString(CultureInfo.InvariantCulture) + " can hold; "
                    + result.RangeDroppedCount.ToString(CultureInfo.InvariantCulture)
                    + " channel(s) were left out of the rewritten playlist.");
            }

            HashSet<int> excludedLines = droppedLines.Count > 0 ? droppedLines : null;
            if (isStreamOffline != null || isEntryOffline != null)
            {
                if (excludedLines == null)
                {
                    excludedLines = new HashSet<int>();
                }
                foreach (var i in entries)
                {
                    if (droppedLines.Contains(i))
                    {
                        continue;
                    }
                    int urlIdx = FindStreamUrlIndex(lines, i);
                    if (urlIdx < 0) continue;
                    bool offline;
                    if (isEntryOffline != null)
                    {
                        offline = isEntryOffline(BuildParsedEntry(lines, i, urlIdx));
                    }
                    else
                    {
                        offline = isStreamOffline(lines[urlIdx].Trim());
                    }
                    if (offline)
                    {
                        for (int k = i; k <= urlIdx; k++)
                        {
                            excludedLines.Add(k);
                        }
                        result.OfflineExcludedCount++;
                    }
                }
            }

            var sb = new StringBuilder(content.Length + 64);
            for (int idx = 0; idx < lines.Count; idx++)
            {
                if (excludedLines != null && excludedLines.Contains(idx))
                {
                    continue;
                }
                sb.Append(lines[idx]);
            }
            result.RewrittenM3u = sb.ToString();
            return result;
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

        private static Parsed ParseNumber(string extinf)
        {
            var p = new Parsed();
            // Only look at the attribute part (before the first comma outside quotes).
            string head = AttributePart(extinf);
            var matches = NumberAttr.Matches(head);
            Match chosen = null;
            foreach (Match m in matches)
            {
                if (string.Equals(m.Groups["key"].Value, "tvg-chno", StringComparison.OrdinalIgnoreCase))
                {
                    chosen = m;
                    break;
                }
                if (chosen == null)
                {
                    chosen = m;
                }
            }
            if (chosen == null)
            {
                return p;
            }
            string v = chosen.Groups["v"].Value.Trim();
            int major;
            string suffix;
            if (!SplitNumber(v, out major, out suffix))
            {
                return p;
            }
            p.HasNumber = true;
            p.Major = major;
            p.Suffix = suffix;
            p.Raw = v;
            return p;
        }

        private static string AttributePart(string line)
        {
            bool inQuote = false;
            char q = '\0';
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuote)
                {
                    if (c == q) inQuote = false;
                }
                else if (c == '"' || c == '\'')
                {
                    inQuote = true;
                    q = c;
                }
                else if (c == ',')
                {
                    return line.Substring(0, i);
                }
            }
            return line;
        }

        private static bool SplitNumber(string v, out int major, out string suffix)
        {
            major = 0;
            suffix = string.Empty;
            if (string.IsNullOrEmpty(v))
            {
                return false;
            }
            int i = 0;
            while (i < v.Length && v[i] >= '0' && v[i] <= '9')
            {
                i++;
            }
            if (i == 0 || !int.TryParse(v.Substring(0, i), NumberStyles.None, CultureInfo.InvariantCulture, out major))
            {
                return false;
            }
            suffix = v.Substring(i);
            if (suffix.Length > 0 && suffix[0] != '.' && suffix[0] != '-')
            {
                return false;
            }
            return true;
        }

        private static bool TryMajor(string v, out int major)
        {
            string suffix;
            return SplitNumber(v, out major, out suffix);
        }

        private static string Normalize(string v)
        {
            if (v == null)
            {
                return string.Empty;
            }
            v = v.Trim().Replace('-', '.');
            int major;
            string suffix;
            if (SplitNumber(v, out major, out suffix))
            {
                return major.ToString(CultureInfo.InvariantCulture) + suffix;
            }
            return v;
        }

        private static void AddReserved(HashSet<int> reserved, string spec)
        {
            if (string.IsNullOrWhiteSpace(spec))
            {
                return;
            }
            spec = spec.Trim();
            int dash = spec.IndexOf('-');
            if (dash > 0 && dash < spec.Length - 1 && IsDigits(spec.Substring(0, dash).Trim()) && IsDigits(spec.Substring(dash + 1).Trim()))
            {
                int lo, hi;
                if (int.TryParse(spec.Substring(0, dash).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out lo)
                    && int.TryParse(spec.Substring(dash + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out hi))
                {
                    if (lo > hi) { int t = lo; lo = hi; hi = t; }
                    if (hi - lo > 100000) hi = lo + 100000;
                    for (int n = lo; n <= hi; n++)
                    {
                        reserved.Add(n);
                    }
                }
                return;
            }
            int major;
            if (TryMajor(spec, out major))
            {
                reserved.Add(major);
            }
        }

        private static bool IsDigits(string s)
        {
            if (s.Length == 0) return false;
            foreach (var c in s)
            {
                if (c < '0' || c > '9') return false;
            }
            return true;
        }

        private static string SetNumber(string line, string newNumber)
        {
            string ending = string.Empty;
            string body = line;
            while (body.EndsWith("\n", StringComparison.Ordinal) || body.EndsWith("\r", StringComparison.Ordinal))
            {
                ending = body[body.Length - 1] + ending;
                body = body.Substring(0, body.Length - 1);
            }
            string head = AttributePart(body);
            string tail = body.Substring(head.Length);
            if (NumberAttr.IsMatch(head))
            {
                head = NumberAttr.Replace(head, m => m.Groups["key"].Value + "=\"" + newNumber + "\"");
            }
            else
            {
                var dm = DurationPrefix.Match(head);
                if (dm.Success)
                {
                    head = head.Substring(0, dm.Length) + " tvg-chno=\"" + newNumber + "\"" + head.Substring(dm.Length);
                }
                else
                {
                    head = head + " tvg-chno=\"" + newNumber + "\"";
                }
            }
            return head + tail + ending;
        }

        private static void MarkDropped(HashSet<int> droppedLines, List<string> lines, int extinfIndex)
        {
            int urlIdx = FindStreamUrlIndex(lines, extinfIndex);
            int last = urlIdx >= 0 ? urlIdx : extinfIndex;
            for (int k = extinfIndex; k <= last; k++)
            {
                droppedLines.Add(k);
            }
        }

        /// <summary>
        /// Finds the next free major in [rangeStart, rangeEnd], starting at <paramref name="from"/>
        /// and wrapping to rangeStart. Returns false when the range has no free slot.
        /// </summary>
        private static bool TryNextFreeMajor(
            int from,
            int rangeStart,
            int rangeEnd,
            HashSet<int> reserved,
            HashSet<int> usedMajor,
            HashSet<string> used,
            string suffix,
            bool wholeNumberUsesMajor,
            out int major)
        {
            major = 0;
            if (rangeEnd < rangeStart)
            {
                return false;
            }
            int span = rangeEnd - rangeStart + 1;
            if (span <= 0)
            {
                return false;
            }
            int start = from;
            if (start < rangeStart || start > rangeEnd)
            {
                start = rangeStart;
            }
            suffix = suffix ?? string.Empty;
            for (int step = 0; step < span; step++)
            {
                int n = rangeStart + ((start - rangeStart + step) % span);
                string candidate = n.ToString(CultureInfo.InvariantCulture) + suffix;
                if (reserved.Contains(n) || used.Contains(Normalize(candidate)))
                {
                    continue;
                }
                if (wholeNumberUsesMajor && usedMajor.Contains(n))
                {
                    continue;
                }
                major = n;
                return true;
            }
            return false;
        }

        private static string DisplayName(List<string> lines, int extinfIndex)
        {
            string head = lines[extinfIndex];
            string attr = AttributePart(head);
            if (attr.Length < head.TrimEnd('\r', '\n').Length)
            {
                return head.Substring(attr.Length + 1).Trim();
            }
            return null;
        }
    }
}
