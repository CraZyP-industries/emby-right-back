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
            return channel != null && (HasValues(channel.IncludeGenres) || HasValues(channel.IncludeTags) || HasValues(channel.IncludeStudios) || HasValues(channel.IncludeKeywords) || HasValues(channel.ThemeKeywords) || HasValues(channel.TitleKeywords) || HasValues(channel.ExcludeKeywords) || DuplicateCutPolicy.Deduplicates(channel.DuplicateCutPolicy) || HasSourceScope(channel) || HasDateRange(channel) || ChannelProgrammingFit.AppliesTo(channel));
        }

        /// <summary>v1.6: true when the channel is pointed at Emby Collections or Playlists (by name or id).</summary>
        /// <summary>v1.9.0: true when the channel has a MinYear or MaxYear date-range filter.</summary>
        public static bool HasDateRange(VirtualChannelDefinition channel)
        {
            return channel != null && (channel.MinYear.HasValue || channel.MaxYear.HasValue);
        }

        /// <summary>v1.9.0: true when the item's ProductionYear falls inside the channel's MinYear..MaxYear range (or no date range is set).</summary>
        public static bool MatchesDateRange(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            if (item == null) return false;
            if (!HasDateRange(channel)) return true;
            if (!item.ProductionYear.HasValue) return false;
            int year = item.ProductionYear.Value;
            int? min = channel.MinYear;
            int? max = channel.MaxYear;
            if (min.HasValue && max.HasValue && min.Value > max.Value)
            {
                int tmp = min.Value;
                min = max;
                max = tmp;
            }
            if (min.HasValue && year < min.Value) return false;
            if (max.HasValue && year > max.Value) return false;
            return true;
        }

        public static bool HasSourceScope(VirtualChannelDefinition channel)
        {
            return channel != null && (HasValues(channel.CollectionNames) || HasValues(channel.PlaylistNames) || HasValues(channel.SourceCollectionIds));
        }

        /// <summary>
        /// v1.6: true when the item belongs to any Collection / Playlist the channel lists (or the channel lists none).
        /// Names match case-insensitively; ids match either a collection or a playlist of the item. The sources are a union:
        /// a channel with a collection AND a playlist plays both.
        /// </summary>
        public static bool MatchesSourceScope(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            if (item == null)
            {
                return false;
            }
            if (!HasSourceScope(channel))
            {
                return true;
            }
            return AnyShared(channel.CollectionNames, item.CollectionNames)
                || AnyShared(channel.PlaylistNames, item.PlaylistNames)
                || AnyShared(channel.SourceCollectionIds, item.CollectionIds)
                || AnyShared(channel.SourceCollectionIds, item.PlaylistIds);
        }

        /// <summary>v1.6: the items that belong to the channel's collection / playlist sources (all items when the channel has none).</summary>
        public static List<LiveTvContentItem> ApplySourceScope(IEnumerable<LiveTvContentItem> items, VirtualChannelDefinition channel)
        {
            var all = new List<LiveTvContentItem>(items ?? new List<LiveTvContentItem>());
            if (!HasSourceScope(channel))
            {
                return all;
            }
            var kept = all.FindAll(i => MatchesSourceScope(i, channel));
            return kept.Count == 0 && channel.FallbackToAllWhenEmpty ? all : kept;
        }

        private static bool AnyShared(List<string> wanted, List<string> own)
        {
            if (!HasValues(wanted) || own == null || own.Count == 0)
            {
                return false;
            }
            foreach (var w in wanted)
            {
                if (!string.IsNullOrWhiteSpace(w) && Contains(own, w))
                {
                    return true;
                }
            }
            return false;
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
            return MatchesFilters(item, channel)
                && ChannelProgrammingFit.Fits(channel, item);
        }

        private static bool MatchesFilters(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            return MatchesSourceScope(item, channel)
                && MatchesDateRange(item, channel)
                && PassesList(channel.IncludeGenres, item.Genres, item.SeriesGenres)
                && PassesList(channel.IncludeTags, item.Tags, item.SeriesTags)
                && PassesList(channel.IncludeStudios, item.Studios, item.SeriesStudios)
                && MatchesKeywordRules(item, channel)
                && !MatchesExcludeKeywords(item, channel)
                && ChannelProgrammingFit.Fits(channel, item);
        }

        public static ChannelContentFilterResult Apply(IEnumerable<LiveTvContentItem> items, VirtualChannelDefinition channel)
        {
            var all = new List<LiveTvContentItem>(items ?? new List<LiveTvContentItem>());
            bool applyFit = ChannelProgrammingFit.AppliesTo(channel);
            var result = new ChannelContentFilterResult { FilterActive = HasFilters(channel) };
            if (!result.FilterActive)
            {
                // Custom and holiday channels do not use programming fit. Skip the extra
                // origin pass so a large library stays on the previous filter path.
                result.Items = DuplicateCutSelector.Apply(all, channel != null ? channel.DuplicateCutPolicy : null);
                result.MatchedCount = result.Items.Count;
                return result;
            }
            foreach (var item in all)
            {
                if (item == null)
                {
                    continue;
                }
                if (channel == null || (MatchesFilters(item, channel) && (!applyFit || ChannelProgrammingFit.Fits(channel, item))))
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
                    result.Items = DuplicateCutSelector.Apply(all, channel.DuplicateCutPolicy);
                    result.Note = channel.Id + ": 0 of " + all.Count + " items match the genre/tag/studio filter; playing all library content (FallbackToAllWhenEmpty).";
                }
                else
                {
                    result.Note = channel.Id + ": 0 of " + all.Count + " items match the genre/tag/studio filter; channel will be empty (strict).";
                }
            }
            else
            {
                result.Items = DuplicateCutSelector.Apply(result.Items, channel.DuplicateCutPolicy);
                result.MatchedCount = result.Items.Count;
                result.Note = channel.Id + ": " + result.MatchedCount + " of " + all.Count + " items match the genre/tag/studio filter.";
            }
            // Matches already applied programming fit. Re-run it only when fallback
            // put the unfiltered library back, which can include titles that do not fit.
            if (applyFit && result.FellBack)
            {
                result.Items = ChannelProgrammingFit.FilterItems(channel, result.Items);
            }
            if (applyFit)
            {
                result.FellBack = false;
                var report = ChannelProgrammingFit.Measure(channel, all, result.Items);
                if (result.Items.Count == 0)
                {
                    result.Note = channel.Id + ": 0 of " + all.Count + " items fit this channel's programming rules; repeating is impossible and unfitting shows are not borrowed.";
                }
                else if (report.Thin)
                {
                    result.Note = report.Note;
                }
                else if (result.Note == null)
                {
                    result.Note = channel.Id + ": " + result.MatchedCount + " of " + all.Count + " items fit this channel.";
                }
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
            return "g=" + Join(channel.IncludeGenres) + ";t=" + Join(channel.IncludeTags) + ";s=" + Join(channel.IncludeStudios) + ";k=" + Join(channel.IncludeKeywords) + ";f=" + (channel.FallbackToAllWhenEmpty ? "1" : "0")
                + (HasValues(channel.ThemeKeywords) ? ";th=" + Join(channel.ThemeKeywords) : string.Empty)
                + (HasValues(channel.TitleKeywords) ? ";tk=" + Join(channel.TitleKeywords) : string.Empty)
                + (HasValues(channel.ExcludeKeywords) ? ";x=" + Join(channel.ExcludeKeywords) : string.Empty)
                + (!string.IsNullOrWhiteSpace(channel.DuplicateCutPolicy) ? ";d=" + DuplicateCutPolicy.Normalize(channel.DuplicateCutPolicy) : string.Empty)
                + (HasSourceScope(channel) ? ";c=" + Join(channel.CollectionNames) + ";p=" + Join(channel.PlaylistNames) + ";i=" + Join(channel.SourceCollectionIds) : string.Empty)
                + (HasDateRange(channel) ? ";y=" + (channel.MinYear.HasValue ? channel.MinYear.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "") + "-" + (channel.MaxYear.HasValue ? channel.MaxYear.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "") : string.Empty)
                + ";" + ChannelProgrammingFit.Signature(channel);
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

        private static bool MatchesKeywordRules(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            if (HasValues(channel.TitleKeywords) && MatchesTitleKeywords(item, channel))
            {
                return true;
            }
            return MatchesKeywords(item, channel) && MatchesThemeKeywords(item, channel);
        }

        public static bool MatchesTitleKeywords(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            return item != null && channel != null && HolidaySubChannelCatalog.MatchesTitleKeywords(item, channel.TitleKeywords);
        }

        private static bool MatchesKeywords(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            if (!HasValues(channel.IncludeKeywords))
            {
                return true;
            }
            return HolidayChannelCatalog.ContainsKeyword(channel.IncludeKeywords, item.Title, item.SeriesName, item.EpisodeTitle, item.Overview)
                || ContainsKeywordInList(channel.IncludeKeywords, item.Tags)
                || ContainsKeywordInList(channel.IncludeKeywords, item.SeriesTags)
                || ContainsKeywordInList(channel.IncludeKeywords, item.Genres)
                || ContainsKeywordInList(channel.IncludeKeywords, item.SeriesGenres)
                || ContainsKeywordInList(channel.IncludeKeywords, item.Studios)
                || ContainsKeywordInList(channel.IncludeKeywords, item.SeriesStudios);
        }

        private static bool MatchesThemeKeywords(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            if (!HasValues(channel.ThemeKeywords))
            {
                return true;
            }
            return HolidayChannelCatalog.ContainsKeyword(channel.ThemeKeywords, item.Title, item.SeriesName, item.EpisodeTitle, item.Overview)
                || ContainsKeywordInList(channel.ThemeKeywords, item.Tags)
                || ContainsKeywordInList(channel.ThemeKeywords, item.SeriesTags)
                || ContainsKeywordInList(channel.ThemeKeywords, item.Genres)
                || ContainsKeywordInList(channel.ThemeKeywords, item.SeriesGenres)
                || ContainsKeywordInList(channel.ThemeKeywords, item.Studios)
                || ContainsKeywordInList(channel.ThemeKeywords, item.SeriesStudios);
        }

        private static bool MatchesExcludeKeywords(LiveTvContentItem item, VirtualChannelDefinition channel)
        {
            if (!HasValues(channel.ExcludeKeywords))
            {
                return false;
            }
            return HolidayChannelCatalog.ContainsKeyword(channel.ExcludeKeywords, item.Title, item.SeriesName, item.EpisodeTitle, item.Overview)
                || ContainsKeywordInList(channel.ExcludeKeywords, item.Tags)
                || ContainsKeywordInList(channel.ExcludeKeywords, item.SeriesTags)
                || ContainsKeywordInList(channel.ExcludeKeywords, item.Genres)
                || ContainsKeywordInList(channel.ExcludeKeywords, item.SeriesGenres)
                || ContainsKeywordInList(channel.ExcludeKeywords, item.Studios)
                || ContainsKeywordInList(channel.ExcludeKeywords, item.SeriesStudios);
        }

        private static bool ContainsKeywordInList(List<string> keywords, List<string> values)
        {
            if (values == null)
            {
                return false;
            }
            foreach (var v in values)
            {
                if (HolidayChannelCatalog.ContainsKeyword(keywords, v))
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
