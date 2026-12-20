using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>What <see cref="ChannelContentFilter.Apply"/> did.</summary>
    public sealed class ChannelContentFilterResult
    {
        public List<LiveTvContentItem> Items { get; set; } = new List<LiveTvContentItem>();

        /// <summary>True when the channel has any genre / tag / studio filter.</summary>
        public bool FilterActive { get; set; }

        /// <summary>How many items matched the filter (before any fallback).</summary>
        public int MatchedCount { get; set; }

        /// <summary>True when nothing matched and the unfiltered content was returned instead.</summary>
        public bool FellBack { get; set; }

        /// <summary>Short human-readable note for the debug log. Null when no filter applies.</summary>
        public string Note { get; set; }
    }

    /// <summary>
    /// Pure genre / tag / studio filter for virtual channel content (v1.2).
    ///
    /// Rules:
    /// - Matching is case-insensitive and ignores surrounding spaces.
    /// - Inside one list (for example IncludeGenres) an item passes when it has ANY listed value.
    /// - When several lists are set, an item must pass EACH of them (genre AND tag AND studio).
    /// - For episodes the item's own values and its series' values both count.
    /// - Empty or missing lists do not filter.
    /// - When a filter is set and nothing matches: strict by default (empty result), or the unfiltered
    ///   content when the channel has FallbackToAllWhenEmpty (the cable presets do).
    /// </summary>
    public static class ChannelContentFilter
    {
        public static bool HasFilters(VirtualChannelDefinition channel)
        {
            return channel != null && (HasValues(channel.IncludeGenres) || HasValues(channel.IncludeTags) || HasValues(channel.IncludeStudios));
        }

        public static bool Matches(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            if (item == null)
            {
                return false;
            }
            if (channel == null)
            {
                return true;
            }
            return PassesList(channel.IncludeGenres, item.Genres, item.SeriesGenres)
                && PassesList(channel.IncludeTags, item.Tags, item.SeriesTags)
                && PassesList(channel.IncludeStudios, item.Studios, item.SeriesStudios);
        }

        public static ChannelContentFilterResult Apply(IEnumerable<LiveTvContentItem> items, VirtualChannelDefinition channel)
        {
            var all = new List<LiveTvContentItem>(items ?? new List<LiveTvContentItem>());
            var result = new ChannelContentFilterResult { FilterActive = HasFilters(channel) };
            if (!result.FilterActive)
            {
                result.Items = all;
                result.MatchedCount = all.Count;
                return result;
            }
            foreach (var item in all)
            {
                if (Matches(item, channel))
                {
                    result.Items.Add(item);
                }
            }
            result.MatchedCount = result.Items.Count;
            if (result.MatchedCount == 0)
            {
                if (channel.FallbackToAllWhenEmpty && all.Count > 0)
                {
                    result.FellBack = true;
                    result.Items = all;
                    result.Note = channel.Id + ": 0 of " + all.Count + " items match the genre/tag/studio filter; playing all library content (FallbackToAllWhenEmpty).";
                }
                else
                {
                    result.Note = channel.Id + ": 0 of " + all.Count + " items match the genre/tag/studio filter; channel will be empty (strict).";
                }
            }
            else
            {
                result.Note = channel.Id + ": " + result.MatchedCount + " of " + all.Count + " items match the genre/tag/studio filter.";
            }
            return result;
        }

        /// <summary>Stable text of the filter settings, for cache keys.</summary>
        public static string Signature(VirtualChannelDefinition channel)
        {
            if (channel == null)
            {
                return string.Empty;
            }
            return "g=" + Join(channel.IncludeGenres) + ";t=" + Join(channel.IncludeTags) + ";s=" + Join(channel.IncludeStudios) + ";f=" + (channel.FallbackToAllWhenEmpty ? "1" : "0");
        }

        private static string Join(List<string> list)
        {
            if (list == null || list.Count == 0)
            {
                return string.Empty;
            }
            var norm = new List<string>();
            foreach (var s in list)
            {
                if (!string.IsNullOrWhiteSpace(s))
                {
                    norm.Add(s.Trim().ToLowerInvariant());
                }
            }
            norm.Sort(StringComparer.Ordinal);
            return string.Join("|", norm);
        }

        private static bool HasValues(List<string> list)
        {
            if (list == null)
            {
                return false;
            }
            foreach (var s in list)
            {
                if (!string.IsNullOrWhiteSpace(s))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool PassesList(List<string> wanted, List<string> own, List<string> series)
        {
            if (!HasValues(wanted))
            {
                return true;
            }
            foreach (var w in wanted)
            {
                if (string.IsNullOrWhiteSpace(w))
                {
                    continue;
                }
                if (Contains(own, w) || Contains(series, w))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Contains(List<string> values, string wanted)
        {
            if (values == null)
            {
                return false;
            }
            var w = wanted.Trim();
            foreach (var v in values)
            {
                if (v != null && string.Equals(v.Trim(), w, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
