using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RightBack.Core.LiveTv
{
    /// <summary>What the title of a multi-part episode says about it ("Part 2", "Pt. 2", "(2)", "Part II").</summary>
    public sealed class MultiPartInfo
    {
        public int PartNumber { get; set; }

        /// <summary>The "of N" count when the title says it ("Part 1 of 2"), otherwise null.</summary>
        public int? TotalParts { get; set; }

        /// <summary>The title with the part marker removed, trimmed ("The Trial, Part 1" gives "The Trial").</summary>
        public string BaseTitle { get; set; }
    }

    /// <summary>v1.5: finds linked multi-part episodes by title and metadata. Pure managed code, no host types.</summary>
    public static class MultiPartEpisodeDetector
    {
        // "Part 1", "Pt. 2", "Part II", "Part Three", optionally "of 2". The number must end the title or be followed by punctuation,
        // so "Part Time Lover" or "Part I Love You" are not read as part markers.
        private static readonly Regex PartWord = new Regex(
            @"\b(?:part|pt)\.?\s*(?<n>\d{1,2}|[ivx]{1,5}|one|two|three|four|five|six|seven|eight|nine|ten)\b(?:\s*(?:of|/)\s*(?<t>\d{1,2}|[ivx]{1,5}|one|two|three|four|five|six))?(?=\s*(?:$|[\)\]:,.;\-\u2013\u2014!?]))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        // A trailing "(1)" / "(2)": a single digit in parentheses ("(2019)" is a year, never a part).
        private static readonly Regex Paren = new Regex(@"\(\s*(?<n>[1-9])\s*\)\s*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static bool TryParseTitle(string title, out MultiPartInfo info)
        {
            info = null;
            if (string.IsNullOrWhiteSpace(title))
            {
                return false;
            }
            var t = title.Trim();

            var m = PartWord.Match(t);
            if (m.Success)
            {
                int n = ParseNumber(m.Groups["n"].Value);
                if (n >= 1)
                {
                    int total = m.Groups["t"].Success ? ParseNumber(m.Groups["t"].Value) : 0;
                    info = new MultiPartInfo
                    {
                        PartNumber = n,
                        TotalParts = total >= 2 ? (int?)total : null,
                        BaseTitle = CleanBase(t.Remove(m.Index, m.Length))
                    };
                    return true;
                }
            }

            var p = Paren.Match(t);
            if (p.Success)
            {
                int n = int.Parse(p.Groups["n"].Value, CultureInfo.InvariantCulture);
                info = new MultiPartInfo { PartNumber = n, BaseTitle = CleanBase(t.Remove(p.Index, p.Length)) };
                return true;
            }
            return false;
        }

        /// <summary>True when one file covers several episodes (Emby IndexNumberEnd greater than IndexNumber, like S01E01-E02).</summary>
        public static bool IsMultiEpisodeFile(LiveTvContentItem item)
        {
            return item != null && item.EpisodeNumber.HasValue && item.EpisodeNumberEnd.HasValue && item.EpisodeNumberEnd.Value > item.EpisodeNumber.Value;
        }

        internal static string TitleOf(LiveTvContentItem item)
        {
            return !string.IsNullOrWhiteSpace(item.EpisodeTitle) ? item.EpisodeTitle : item.Title;
        }

        /// <summary>Lower-case key for matching titles: letters and digits only.</summary>
        internal static string NormalizeTitle(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return string.Empty;
            }
            var sb = new StringBuilder();
            foreach (var ch in s.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        private static string CleanBase(string s)
        {
            if (s == null)
            {
                return string.Empty;
            }
            s = Regex.Replace(s, @"\s{2,}", " ");
            s = s.Trim(' ', '-', '\u2013', '\u2014', ':', ',', ';', '.', '(', ')', '[', ']');
            return s.Trim();
        }

        private static int ParseNumber(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }
            text = text.Trim().ToLowerInvariant();
            int n;
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n))
            {
                return n;
            }
            switch (text)
            {
                case "one": return 1;
                case "two": return 2;
                case "three": return 3;
                case "four": return 4;
                case "five": return 5;
                case "six": return 6;
                case "seven": return 7;
                case "eight": return 8;
                case "nine": return 9;
                case "ten": return 10;
            }
            return ParseRoman(text);
        }

        private static int ParseRoman(string s)
        {
            int total = 0;
            int prev = 0;
            for (int i = s.Length - 1; i >= 0; i--)
            {
                int v;
                switch (s[i])
                {
                    case 'i': v = 1; break;
                    case 'v': v = 5; break;
                    case 'x': v = 10; break;
                    default: return 0;
                }
                total += v < prev ? -v : v;
                prev = Math.Max(prev, v);
            }
            return total;
        }
    }

    /// <summary>
    /// A program that must be scheduled as one piece: one episode, or the linked parts of a multi-part episode in order.
    /// </summary>
    public sealed class ProgramUnit
    {
        public List<LiveTvContentItem> Items { get; } = new List<LiveTvContentItem>();

        /// <summary>Parts of the unit, in play order. Empty for a single episode.</summary>
        public List<int> PartNumbers { get; } = new List<int>();

        public bool IsMultiPart => Items.Count > 1;

        public LiveTvContentItem First => Items[0];

        /// <summary>Lower-case series key ("series id" when known, else series name), or null for movies and loose files.</summary>
        public string SeriesKey => MultiPartGrouper.SeriesKeyOf(Items[0]);
    }

    /// <summary>v1.5: groups linked multi-part episodes into <see cref="ProgramUnit"/>s so the scheduler never splits them.</summary>
    public static class MultiPartGrouper
    {
        // A story told over episodes that all carry the same title is at most this many episodes long.
        private const int MaxSameTitleStory = 4;

        private static readonly Regex PlaceholderTitle = new Regex(@"^(?:tba|tbd|untitled|episode\d*|ep\d*|special|unknown|noname)$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static string SeriesKeyOf(LiveTvContentItem item)
        {
            if (item == null || item.IsMovie)
            {
                return null;
            }
            if (!string.IsNullOrWhiteSpace(item.SeriesId))
            {
                return "id:" + item.SeriesId.Trim().ToLowerInvariant();
            }
            if (!string.IsNullOrWhiteSpace(item.SeriesName))
            {
                return "name:" + item.SeriesName.Trim().ToLowerInvariant();
            }
            return null;
        }

        /// <summary>
        /// Groups items. The result keeps the input order (a unit sits where its first member was) and every item appears in exactly one
        /// unit. With keepTogether false every item is its own unit. Linking needs the same series and the same season, and one of:
        /// (1) the same base title with part numbers 1, 2, 3 ... (Part 1 / Pt. 1 / (1) / Part I);
        /// (2) part markers whose titles differ but whose episode numbers are next to each other, in part order;
        /// (3) the same non-empty episode title on consecutive episode numbers (a two-part story titled the same on both episodes).
        /// A multi-episode FILE (IndexNumberEnd) is already one file; it is flagged but needs no linking.
        /// </summary>
        private static readonly object GroupCacheSync = new object();
        private static System.Runtime.CompilerServices.ConditionalWeakTable<IList<LiveTvContentItem>, GroupCacheEntry> GroupCache
            = new System.Runtime.CompilerServices.ConditionalWeakTable<IList<LiveTvContentItem>, GroupCacheEntry>();

        /// <summary>Drops cached multi-part groupings. Called when the schedule timeline is invalidated.</summary>
        public static void ClearGroupCache()
        {
            lock (GroupCacheSync)
            {
                GroupCache = new System.Runtime.CompilerServices.ConditionalWeakTable<IList<LiveTvContentItem>, GroupCacheEntry>();
            }
            _lastItems = null;
            _lastUnits = null;
        }

        [ThreadStatic]
        private static IList<LiveTvContentItem> _lastItems;
        [ThreadStatic]
        private static bool _lastKeepTogether;
        [ThreadStatic]
        private static int _lastCount;
        [ThreadStatic]
        private static List<ProgramUnit> _lastUnits;

        public static List<ProgramUnit> Group(IList<LiveTvContentItem> items, bool keepTogether = true)
        {
            var units = new List<ProgramUnit>();
            if (items == null)
            {
                return units;
            }
            if (ReferenceEquals(items, _lastItems) && keepTogether == _lastKeepTogether && items.Count == _lastCount && _lastUnits != null)
            {
                return new List<ProgramUnit>(_lastUnits);
            }
            lock (GroupCacheSync)
            {
                GroupCacheEntry cached;
                if (GroupCache.TryGetValue(items, out cached) && cached != null && cached.KeepTogether == keepTogether && cached.Count == items.Count && cached.Units != null)
                {
                    Remember(items, keepTogether, cached.Units);
                    return new List<ProgramUnit>(cached.Units);
                }
            }
            units = GroupUncached(items, keepTogether);
            lock (GroupCacheSync)
            {
                GroupCache.Remove(items);
                GroupCache.Add(items, new GroupCacheEntry { KeepTogether = keepTogether, Count = items.Count, Units = units });
            }
            Remember(items, keepTogether, units);
            return new List<ProgramUnit>(units);
        }

        private static void Remember(IList<LiveTvContentItem> items, bool keepTogether, List<ProgramUnit> units)
        {
            _lastItems = items;
            _lastKeepTogether = keepTogether;
            _lastCount = items.Count;
            _lastUnits = units;
        }

        private sealed class GroupCacheEntry
        {
            public bool KeepTogether;
            public int Count;
            public List<ProgramUnit> Units;
        }

        private static List<ProgramUnit> GroupUncached(IList<LiveTvContentItem> items, bool keepTogether)
        {
            var units = new List<ProgramUnit>();
            if (items == null)
            {
                return units;
            }
            var unitOf = new Dictionary<LiveTvContentItem, ProgramUnit>();
            var order = new List<LiveTvContentItem>();
            foreach (var i in items)
            {
                if (i != null)
                {
                    order.Add(i);
                }
            }
            var linked = keepTogether ? FindLinks(order) : new List<List<LiveTvContentItem>>();
            foreach (var group in linked)
            {
                var u = new ProgramUnit();
                foreach (var g in group)
                {
                    u.Items.Add(g);
                    unitOf[g] = u;
                    MultiPartInfo info;
                    u.PartNumbers.Add(MultiPartEpisodeDetector.TryParseTitle(MultiPartEpisodeDetector.TitleOf(g), out info) ? info.PartNumber : u.PartNumbers.Count + 1);
                }
            }
            var emitted = new HashSet<ProgramUnit>();
            foreach (var i in order)
            {
                ProgramUnit u;
                if (unitOf.TryGetValue(i, out u))
                {
                    if (emitted.Add(u))
                    {
                        units.Add(u);
                    }
                }
                else
                {
                    var single = new ProgramUnit();
                    single.Items.Add(i);
                    units.Add(single);
                }
            }
            return units;
        }

        private sealed class Candidate
        {
            public LiveTvContentItem Item;
            public MultiPartInfo Info;
            public string BaseKey;
            public int Season;
        }

        private static List<List<LiveTvContentItem>> FindLinks(List<LiveTvContentItem> order)
        {
            var result = new List<List<LiveTvContentItem>>();
            var used = new HashSet<LiveTvContentItem>();

            // Candidates per series + season.
            var bySeason = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
            foreach (var item in order)
            {
                var series = SeriesKeyOf(item);
                if (series == null)
                {
                    continue;
                }
                var c = new Candidate { Item = item, Season = item.SeasonNumber ?? -1 };
                MultiPartInfo info;
                if (MultiPartEpisodeDetector.TryParseTitle(MultiPartEpisodeDetector.TitleOf(item), out info))
                {
                    c.Info = info;
                    c.BaseKey = MultiPartEpisodeDetector.NormalizeTitle(info.BaseTitle);
                }
                var key = series + "|s" + c.Season.ToString(CultureInfo.InvariantCulture);
                List<Candidate> list;
                if (!bySeason.TryGetValue(key, out list))
                {
                    list = new List<Candidate>();
                    bySeason[key] = list;
                }
                list.Add(c);
            }

            foreach (var kv in bySeason)
            {
                var list = kv.Value;

                // (1) Same base title, consecutive part numbers.
                var byBase = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
                foreach (var c in list)
                {
                    if (c.Info == null)
                    {
                        continue;
                    }
                    List<Candidate> g;
                    if (!byBase.TryGetValue(c.BaseKey, out g))
                    {
                        g = new List<Candidate>();
                        byBase[c.BaseKey] = g;
                    }
                    g.Add(c);
                }
                foreach (var g in byBase.Values)
                {
                    AddRuns(g, used, result, requireSameBase: true);
                }

                // (2) Part markers with different titles but neighbouring episode numbers.
                var rest = list.FindAll(c => c.Info != null && !used.Contains(c.Item) && c.Item.EpisodeNumber.HasValue && !MultiPartEpisodeDetector.IsMultiEpisodeFile(c.Item));
                AddRuns(rest, used, result, requireSameBase: false);

                // (3) Identical episode titles on consecutive episode numbers.
                var byTitle = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
                foreach (var c in list)
                {
                    if (used.Contains(c.Item) || !c.Item.EpisodeNumber.HasValue || MultiPartEpisodeDetector.IsMultiEpisodeFile(c.Item))
                    {
                        continue;
                    }
                    var t = MultiPartEpisodeDetector.NormalizeTitle(MultiPartEpisodeDetector.TitleOf(c.Item));
                    if (t.Length == 0)
                    {
                        continue;
                    }
                    List<Candidate> g;
                    if (!byTitle.TryGetValue(t, out g))
                    {
                        g = new List<Candidate>();
                        byTitle[t] = g;
                    }
                    g.Add(c);
                }
                foreach (var kv2 in byTitle)
                {
                    var g = kv2.Value;
                    // Placeholder titles ("TBA", "Untitled", "Episode 7") and titles shared by many episodes are not stories.
                    if (g.Count < 2 || g.Count > MaxSameTitleStory || PlaceholderTitle.IsMatch(kv2.Key))
                    {
                        continue;
                    }
                    g.Sort((a, b) => a.Item.EpisodeNumber.Value.CompareTo(b.Item.EpisodeNumber.Value));
                    var run = new List<LiveTvContentItem> { g[0].Item };
                    for (int i = 1; i <= g.Count; i++)
                    {
                        if (i < g.Count && g[i].Item.EpisodeNumber.Value == g[i - 1].Item.EpisodeNumber.Value + 1)
                        {
                            run.Add(g[i].Item);
                            continue;
                        }
                        if (run.Count >= 2)
                        {
                            foreach (var r in run) used.Add(r);
                            result.Add(run);
                        }
                        run = i < g.Count ? new List<LiveTvContentItem> { g[i].Item } : null;
                    }
                }
            }
            return result;
        }

        // Splits candidates into runs of consecutive part numbers (1,2,3). A run needs at least 2 parts and starts at the lowest part present.
        private static void AddRuns(List<Candidate> candidates, HashSet<LiveTvContentItem> used, List<List<LiveTvContentItem>> result, bool requireSameBase)
        {
            if (candidates.Count < 2)
            {
                return;
            }
            var sorted = new List<Candidate>(candidates);
            sorted.RemoveAll(c => used.Contains(c.Item));
            sorted.Sort((a, b) =>
            {
                int c = a.Info.PartNumber.CompareTo(b.Info.PartNumber);
                if (c != 0) return c;
                return Nullable.Compare(a.Item.EpisodeNumber, b.Item.EpisodeNumber);
            });
            var run = new List<Candidate>();
            for (int i = 0; i <= sorted.Count; i++)
            {
                bool extend = false;
                if (i < sorted.Count && run.Count > 0)
                {
                    var prev = run[run.Count - 1];
                    extend = sorted[i].Info.PartNumber == prev.Info.PartNumber + 1;
                    if (extend && !requireSameBase)
                    {
                        extend = prev.Item.EpisodeNumber.HasValue && sorted[i].Item.EpisodeNumber.HasValue
                            && sorted[i].Item.EpisodeNumber.Value == prev.Item.EpisodeNumber.Value + 1;
                    }
                }
                if (i < sorted.Count && (run.Count == 0 || extend))
                {
                    run.Add(sorted[i]);
                    continue;
                }
                if (run.Count >= 2)
                {
                    var items = new List<LiveTvContentItem>();
                    foreach (var r in run)
                    {
                        items.Add(r.Item);
                        used.Add(r.Item);
                    }
                    result.Add(items);
                }
                run = new List<Candidate>();
                if (i < sorted.Count)
                {
                    run.Add(sorted[i]);
                }
            }
        }
    }
}
