using System;
using System.Collections.Generic;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>The content a daypart schedules, and how it was found.</summary>
    public sealed class DaypartPoolResult
    {
        public List<LiveTvContentItem> Items { get; set; } = new List<LiveTvContentItem>();

        /// <summary>True when the block's own filter matched nothing and the channel's normal pool was used instead.</summary>
        public bool FellBack { get; set; }

        /// <summary>How many items matched the block's filter before any fallback.</summary>
        public int MatchedCount { get; set; }

        public string Note { get; set; }
    }

    /// <summary>
    /// Pure, deterministic daypart logic (v1.3): which block of a channel is on at a local time, and which library
    /// items that block may schedule. No clocks, no time zones and no I/O: callers pass the local time.
    /// </summary>
    public static class DaypartMatcher
    {
        /// <summary>True when the rule covers this local wall-clock time. Overnight blocks (22-4) match 23:30 and 01:30.</summary>
        public static bool Matches(DaypartRule rule, DateTimeOffset local)
        {
            if (rule == null || !rule.IsValid)
            {
                return false;
            }
            int hour = local.Hour;
            DayOfWeek day = local.DayOfWeek;
            if (!rule.WrapsMidnight)
            {
                return hour >= rule.StartHour && hour < rule.EndHour && rule.AppliesOn(day);
            }
            // Wrapping block: the evening part belongs to the day it starts on, the after-midnight part to the day before.
            if (hour >= rule.StartHour)
            {
                return rule.AppliesOn(day);
            }
            if (hour < rule.EndHour)
            {
                return rule.AppliesOn(Previous(day));
            }
            return false;
        }

        /// <summary>Index of the first matching rule, or -1.</summary>
        public static int ResolveIndex(IList<DaypartRule> rules, DateTimeOffset local)
        {
            if (rules == null)
            {
                return -1;
            }
            for (int i = 0; i < rules.Count; i++)
            {
                if (Matches(rules[i], local))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>The first matching rule, or null when none applies (the channel then plays its normal programming).</summary>
        public static DaypartRule Resolve(IList<DaypartRule> rules, DateTimeOffset local)
        {
            int i = ResolveIndex(rules, local);
            return i >= 0 ? rules[i] : null;
        }

        public static DaypartRule Resolve(VirtualChannelDefinition channel, DateTimeOffset local)
        {
            return channel == null ? null : Resolve(channel.Dayparts, local);
        }

        /// <summary>
        /// The items a block may schedule.
        /// superset: everything the channel could play (all content types it needs, no genre filter applied).
        /// basePool: what the channel plays outside any block (its own genre / tag / studio filter applied).
        ///
        /// A block with its own genre / tag / studio filter takes matching items from the superset. A block without one keeps the
        /// channel filter. A content type override (Episode / Movie / Mixed) narrows the superset first. When the block finds nothing,
        /// the channel's normal pool is used, so a small library never leaves a block empty.
        /// </summary>
        public static DaypartPoolResult FilterPool(VirtualChannelDefinition channel, DaypartRule rule, IList<LiveTvContentItem> superset, IList<LiveTvContentItem> basePool)
        {
            var result = new DaypartPoolResult();
            var normal = new List<LiveTvContentItem>(basePool ?? new List<LiveTvContentItem>());
            if (rule == null)
            {
                result.Items = normal;
                result.MatchedCount = normal.Count;
                return result;
            }
            string type = rule.HasContentTypeOverride ? rule.ContentType : (channel != null ? channel.ContentType : null);
            var typed = new List<LiveTvContentItem>();
            foreach (var item in superset ?? new List<LiveTvContentItem>())
            {
                if (item != null && TypeMatches(item, type))
                {
                    typed.Add(item);
                }
            }

            List<LiveTvContentItem> picked;
            if (rule.HasContentFilters)
            {
                var filter = new VirtualChannelDefinition
                {
                    Id = channel?.Id,
                    Name = channel?.Name,
                    Number = channel?.Number,
                    Tier = channel?.Tier,
                    StationAlias = channel?.StationAlias,
                    IncludeGenres = rule.IncludeGenres,
                    IncludeTags = rule.IncludeTags,
                    IncludeStudios = rule.IncludeStudios,
                    CollectionNames = channel?.CollectionNames,
                    PlaylistNames = channel?.PlaylistNames,
                    SourceCollectionIds = channel?.SourceCollectionIds,
                    ExcludeKeywords = channel?.ExcludeKeywords,
                    MinYear = channel?.MinYear,
                    MaxYear = channel?.MaxYear,
                    FallbackToAllWhenEmpty = false
                };
                picked = ChannelContentFilter.Apply(typed, filter).Items;
            }
            else if (rule.HasContentTypeOverride)
            {
                var r = ChannelContentFilter.Apply(typed, channel);
                picked = r.Items;
            }
            else
            {
                picked = normal;
            }

            result.MatchedCount = picked.Count;
            if (picked.Count == 0)
            {
                result.FellBack = true;
                result.Items = normal;
                result.Note = (channel?.Id ?? "channel") + ": daypart '" + (rule.Name ?? "?") + "' matched 0 items; using the channel's normal pool.";
            }
            else
            {
                result.Items = picked;
            }
            return result;
        }

        /// <summary>Content-type test for one item: Movie, Episode, or anything else (Mixed / blank) = all.</summary>
        public static bool TypeMatches(LiveTvContentItem item, string contentType)
        {
            if (item == null)
            {
                return false;
            }
            var t = (contentType ?? string.Empty).Trim();
            if (string.Equals(t, "Movie", StringComparison.OrdinalIgnoreCase))
            {
                return item.IsMovie;
            }
            if (string.Equals(t, "Episode", StringComparison.OrdinalIgnoreCase))
            {
                return !item.IsMovie;
            }
            return true;
        }

        /// <summary>A copy of the channel with the block's decade applied, used for commercial / bumper selection inside the block.</summary>
        public static VirtualChannelDefinition WithOverrides(VirtualChannelDefinition channel, DaypartRule rule)
        {
            if (channel == null || rule == null || string.IsNullOrWhiteSpace(rule.Decade))
            {
                return channel;
            }
            return new VirtualChannelDefinition
            {
                Id = channel.Id,
                Number = channel.Number,
                Name = channel.Name,
                ContentType = rule.HasContentTypeOverride ? rule.ContentType : channel.ContentType,
                StationAlias = channel.StationAlias,
                Decade = rule.Decade,
                BreakTargetSeconds = channel.BreakTargetSeconds,
                Tier = channel.Tier,
                Enabled = channel.Enabled,
                EnableBumpers = channel.EnableBumpers,
                EnableIdents = channel.EnableIdents,
                SignOffStartHour = channel.SignOffStartHour,
                SignOffEndHour = channel.SignOffEndHour,
                FillerPools = channel.FillerPools
            };
        }

        /// <summary>True when the local hour is inside the channel's sign-off window (handles wrap-around like 2 to 5 or 23 to 5).</summary>
        public static bool InSignOffWindow(VirtualChannelDefinition channel, DateTimeOffset local)
        {
            if (channel == null || !channel.HasSignOffWindow)
            {
                return false;
            }
            int s = channel.SignOffStartHour.Value;
            int e = channel.SignOffEndHour.Value % 24;
            int h = local.Hour;
            return s < e ? (h >= s && h < e) : (h >= s || h < e);
        }

        /// <summary>Stable text of everything that changes which content a channel loads, for cache keys.</summary>
        public static string Signature(VirtualChannelDefinition channel)
        {
            if (channel == null || !channel.HasDayparts)
            {
                return string.Empty;
            }
            var sb = new StringBuilder("dp=");
            foreach (var d in channel.Dayparts)
            {
                if (d == null)
                {
                    continue;
                }
                sb.Append('[').Append((d.ContentType ?? string.Empty).Trim().ToLowerInvariant()).Append('|')
                  .Append(Join(d.IncludeGenres)).Append('|').Append(Join(d.IncludeTags)).Append('|').Append(Join(d.IncludeStudios)).Append(']');
            }
            return sb.ToString();
        }

        private static string Join(List<string> list)
        {
            if (list == null)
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
            return string.Join(",", norm);
        }

        private static DayOfWeek Previous(DayOfWeek d)
        {
            return (DayOfWeek)(((int)d + 6) % 7);
        }
    }
}
