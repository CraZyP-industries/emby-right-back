using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>One duplicate-cut group after a policy is applied.</summary>
    public sealed class DuplicateCutGroup
    {
        public string GroupKey { get; set; }

        public LiveTvContentItem Selected { get; set; }

        public List<LiveTvContentItem> Skipped { get; set; } = new List<LiveTvContentItem>();
    }

    /// <summary>Selected and skipped cuts for a dry-run preview.</summary>
    public sealed class DuplicateCutPreview
    {
        public string Policy { get; set; }

        public List<LiveTvContentItem> Selected { get; set; } = new List<LiveTvContentItem>();

        public List<LiveTvContentItem> Skipped { get; set; } = new List<LiveTvContentItem>();

        public List<DuplicateCutGroup> Groups { get; set; } = new List<DuplicateCutGroup>();
    }

    /// <summary>
    /// Groups library items that look like alternate cuts of the same title and keeps one cut
    /// according to <see cref="DuplicateCutPolicy"/>.
    /// </summary>
    public static class DuplicateCutSelector
    {
        private static readonly string[] CutPhrases =
        {
            "director's cut", "directors cut", "director’s cut",
            "extended cut", "extended edition", "extended version",
            "theatrical cut", "theatrical version", "theatrical edition",
            "original broadcast", "broadcast cut", "broadcast edit", "broadcast version",
            "tv edit", "tv cut", "television edit", "network cut", "as aired",
            "uncut", "unrated", "special edition", "anniversary edition",
            "final cut", "assembly cut"
        };

        private static readonly string[] BroadcastHints =
        {
            "original broadcast", "broadcast cut", "broadcast edit", "broadcast version",
            "tv edit", "tv cut", "television edit", "network cut", "as aired"
        };

        public static List<LiveTvContentItem> Apply(IEnumerable<LiveTvContentItem> items, string policy)
        {
            return Preview(items, policy).Selected;
        }

        public static DuplicateCutPreview Preview(IEnumerable<LiveTvContentItem> items, string policy)
        {
            var normalized = DuplicateCutPolicy.Normalize(policy);
            var preview = new DuplicateCutPreview { Policy = normalized };
            var list = new List<LiveTvContentItem>();
            if (items != null)
            {
                foreach (var item in items)
                {
                    if (item != null)
                    {
                        list.Add(item);
                    }
                }
            }

            if (!DuplicateCutPolicy.Deduplicates(normalized) || list.Count == 0)
            {
                preview.Selected.AddRange(list);
                return preview;
            }

            var groups = new Dictionary<string, List<LiveTvContentItem>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var item in list)
            {
                var key = GroupKey(item);
                List<LiveTvContentItem> bucket;
                if (!groups.TryGetValue(key, out bucket))
                {
                    bucket = new List<LiveTvContentItem>();
                    groups[key] = bucket;
                    order.Add(key);
                }
                bucket.Add(item);
            }

            foreach (var key in order)
            {
                var bucket = groups[key];
                var group = new DuplicateCutGroup { GroupKey = key };
                if (bucket.Count == 1)
                {
                    group.Selected = bucket[0];
                    preview.Selected.Add(bucket[0]);
                    preview.Groups.Add(group);
                    continue;
                }

                var winner = Pick(bucket, normalized);
                group.Selected = winner;
                preview.Selected.Add(winner);
                foreach (var item in bucket)
                {
                    if (!ReferenceEquals(item, winner))
                    {
                        group.Skipped.Add(item);
                        preview.Skipped.Add(item);
                    }
                }
                preview.Groups.Add(group);
            }

            return preview;
        }

        public static string GroupKey(LiveTvContentItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }
            if (!item.IsMovie)
            {
                var series = NormalizeTitle(item.SeriesName);
                var episode = NormalizeTitle(string.IsNullOrWhiteSpace(item.EpisodeTitle) ? item.Title : item.EpisodeTitle);
                var season = item.SeasonNumber.HasValue ? item.SeasonNumber.Value.ToString(CultureInfo.InvariantCulture) : "";
                var number = item.EpisodeNumber.HasValue ? item.EpisodeNumber.Value.ToString(CultureInfo.InvariantCulture) : "";
                return "e|" + series + "|" + season + "|" + number + "|" + episode;
            }
            var year = item.ProductionYear.HasValue ? item.ProductionYear.Value.ToString(CultureInfo.InvariantCulture) : "";
            return "m|" + NormalizeTitle(item.Title) + "|" + year;
        }

        public static string NormalizeTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return string.Empty;
            }
            var s = title.Trim().ToLowerInvariant();
            s = StripYearSuffix(s);
            foreach (var phrase in CutPhrases)
            {
                s = ReplacePhrase(s, phrase);
            }
            var sb = new StringBuilder(s.Length);
            bool space = false;
            foreach (var ch in s)
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    space = false;
                }
                else if (!space && sb.Length > 0)
                {
                    sb.Append(' ');
                    space = true;
                }
            }
            return sb.ToString().Trim();
        }

        private static LiveTvContentItem Pick(List<LiveTvContentItem> bucket, string policy)
        {
            LiveTvContentItem best = bucket[0];
            foreach (var item in bucket)
            {
                if (Better(item, best, policy))
                {
                    best = item;
                }
            }
            return best;
        }

        private static bool Better(LiveTvContentItem candidate, LiveTvContentItem current, string policy)
        {
            if (policy == DuplicateCutPolicy.PreferOriginalBroadcast)
            {
                bool candBroadcast = LooksLikeOriginalBroadcast(candidate);
                bool curBroadcast = LooksLikeOriginalBroadcast(current);
                if (candBroadcast != curBroadcast)
                {
                    return candBroadcast;
                }
            }
            if (candidate.DurationSeconds > current.DurationSeconds + 0.0001)
            {
                return true;
            }
            if (current.DurationSeconds > candidate.DurationSeconds + 0.0001)
            {
                return false;
            }
            return string.Compare(candidate.ItemId ?? string.Empty, current.ItemId ?? string.Empty, StringComparison.OrdinalIgnoreCase) < 0;
        }

        public static bool LooksLikeOriginalBroadcast(LiveTvContentItem item)
        {
            if (item == null)
            {
                return false;
            }
            if (ContainsHint(item.Title) || ContainsHint(item.EpisodeTitle) || ContainsHint(item.Overview))
            {
                return true;
            }
            return ContainsHintInList(item.Tags) || ContainsHintInList(item.SeriesTags);
        }

        private static bool ContainsHintInList(IList<string> values)
        {
            if (values == null)
            {
                return false;
            }
            foreach (var v in values)
            {
                if (ContainsHint(v))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ContainsHint(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            foreach (var hint in BroadcastHints)
            {
                if (text.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static string StripYearSuffix(string title)
        {
            int open = title.LastIndexOf('(');
            int close = title.LastIndexOf(')');
            if (open > 0 && close == title.Length - 1 && close - open == 5)
            {
                bool digits = true;
                for (int i = open + 1; i < close; i++)
                {
                    if (title[i] < '0' || title[i] > '9')
                    {
                        digits = false;
                        break;
                    }
                }
                if (digits)
                {
                    return title.Substring(0, open).Trim();
                }
            }
            return title;
        }

        private static string ReplacePhrase(string text, string phrase)
        {
            int idx = text.IndexOf(phrase, StringComparison.Ordinal);
            while (idx >= 0)
            {
                text = (text.Substring(0, idx) + " " + text.Substring(idx + phrase.Length)).Trim();
                idx = text.IndexOf(phrase, StringComparison.Ordinal);
            }
            return text;
        }
    }
}
