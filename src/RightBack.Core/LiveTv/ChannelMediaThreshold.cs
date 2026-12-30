using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>Unique matching items and total runtime used by optional channel media-threshold gating.</summary>
    public sealed class ChannelMediaStats
    {
        public int UniqueItemCount { get; set; }

        public double RuntimeMinutes { get; set; }
    }

    /// <summary>Effective on-air status after manual enable and optional media thresholds.</summary>
    public sealed class ChannelAvailability
    {
        public bool ManuallyEnabled { get; set; }

        public bool EffectivelyEnabled { get; set; }

        public bool NeedsMoreMedia { get; set; }

        public string Reason { get; set; }

        public int UniqueItemCount { get; set; }

        public double RuntimeMinutes { get; set; }

        public int? MinimumItemCount { get; set; }

        public int? MinimumRuntimeMinutes { get; set; }
    }

    /// <summary>
    /// Optional Nostalgex-style media-threshold auto-hide. Null or &lt;= 0 thresholds keep the previous
    /// <see cref="VirtualChannelDefinition.Enabled"/> behavior. Manual <c>enabled: false</c> always wins.
    /// </summary>
    public static class ChannelMediaGate
    {
        public const int RecommendedMinimumItemCount = 8;

        public const int RecommendedMinimumRuntimeMinutes = 240;

        public const string ReasonManuallyDisabled = "manually disabled";

        public const string ReasonNeedsMoreMedia = "needs more media";

        public const string ReasonNoFittingPbs = "no fitting PBS programming";

        public const string ReasonNoFittingProgramming = "no fitting programming";

        public static bool HasThreshold(VirtualChannelDefinition channel)
        {
            return channel != null
                && ((channel.MinimumItemCount.HasValue && channel.MinimumItemCount.Value > 0)
                    || (channel.MinimumRuntimeMinutes.HasValue && channel.MinimumRuntimeMinutes.Value > 0));
        }

        public static ChannelMediaStats Measure(IEnumerable<LiveTvContentItem> items)
        {
            var stats = new ChannelMediaStats();
            if (items == null)
            {
                return stats;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            double seconds = 0;
            foreach (var item in items)
            {
                if (item == null)
                {
                    continue;
                }
                var key = ItemKey(item);
                if (!seen.Add(key))
                {
                    continue;
                }
                stats.UniqueItemCount++;
                if (item.DurationSeconds > 0)
                {
                    seconds += item.DurationSeconds;
                }
            }
            stats.RuntimeMinutes = seconds / 60.0;
            return stats;
        }

        public static ChannelAvailability Evaluate(VirtualChannelDefinition channel, ChannelMediaStats stats)
        {
            stats = stats ?? new ChannelMediaStats();
            var availability = new ChannelAvailability
            {
                ManuallyEnabled = channel != null && channel.Enabled,
                UniqueItemCount = stats.UniqueItemCount,
                RuntimeMinutes = stats.RuntimeMinutes,
                MinimumItemCount = channel?.MinimumItemCount,
                MinimumRuntimeMinutes = channel?.MinimumRuntimeMinutes
            };
            if (channel == null || !channel.Enabled)
            {
                availability.EffectivelyEnabled = false;
                availability.Reason = ReasonManuallyDisabled;
                return availability;
            }
            if (!HasThreshold(channel))
            {
                availability.EffectivelyEnabled = true;
                return availability;
            }
            bool itemsOk = !channel.MinimumItemCount.HasValue || channel.MinimumItemCount.Value <= 0
                || stats.UniqueItemCount >= channel.MinimumItemCount.Value;
            bool runtimeOk = !channel.MinimumRuntimeMinutes.HasValue || channel.MinimumRuntimeMinutes.Value <= 0
                || stats.RuntimeMinutes + 0.0001 >= channel.MinimumRuntimeMinutes.Value;
            if (itemsOk && runtimeOk)
            {
                availability.EffectivelyEnabled = true;
                return availability;
            }
            availability.EffectivelyEnabled = false;
            availability.NeedsMoreMedia = true;
            availability.Reason = ReasonNeedsMoreMedia;
            return availability;
        }

        public static void Apply(VirtualChannelDefinition channel, ChannelMediaStats stats)
        {
            if (channel == null)
            {
                return;
            }
            var availability = Evaluate(channel, stats);
            channel.MediaGateEvaluated = true;
            channel.ObservedItemCount = availability.UniqueItemCount;
            channel.ObservedRuntimeMinutes = availability.RuntimeMinutes;
            channel.AvailabilityReason = availability.Reason;
            if (!channel.Enabled)
            {
                channel.MediaThresholdSatisfied = false;
            }
            else if (!HasThreshold(channel))
            {
                channel.MediaThresholdSatisfied = true;
                channel.AvailabilityReason = null;
            }
            else
            {
                channel.MediaThresholdSatisfied = availability.EffectivelyEnabled;
            }
            channel.StandbyScreen = channel.Enabled && HasThreshold(channel) && !channel.MediaThresholdSatisfied;
        }

        /// <summary>
        /// True when the channel should appear in M3U, XMLTV, Client/Lineup, schedules, and stream lookups.
        /// Empty and below-minimum channels stay listed unless <see cref="VirtualChannelDefinition.HideWhenEmpty"/> is on.
        /// Manual <c>enabled: false</c> always wins. With hiding on, unevaluated threshold channels stay hidden.
        /// </summary>
        public static bool IsLive(VirtualChannelDefinition channel)
        {
            if (channel == null || !channel.Enabled)
            {
                return false;
            }
            if (!channel.HideWhenEmpty)
            {
                return true;
            }
            if (channel.HiddenForEmptyPbs)
            {
                return false;
            }
            if (!HasThreshold(channel))
            {
                return true;
            }
            return channel.MediaGateEvaluated && channel.MediaThresholdSatisfied;
        }

        /// <summary>Marks an enabled channel that has no playable schedule so it can show a stand-by screen.</summary>
        public static void MarkEmptySchedule(VirtualChannelDefinition channel)
        {
            if (channel == null || !channel.Enabled)
            {
                return;
            }
            channel.StandbyScreen = true;
            if (string.IsNullOrWhiteSpace(channel.AvailabilityReason))
            {
                channel.AvailabilityReason = ReasonNoFittingProgramming;
            }
            if (channel.HideWhenEmpty)
            {
                channel.HiddenForEmptyPbs = true;
            }
        }

        public static string NeedsMoreMediaLabel(int itemCount, double runtimeMinutes, int minimumItems, int minimumMinutes)
        {
            int items = minimumItems > 0 ? minimumItems : RecommendedMinimumItemCount;
            int minutes = minimumMinutes > 0 ? minimumMinutes : RecommendedMinimumRuntimeMinutes;
            int runtime = (int)Math.Floor(runtimeMinutes);
            return "Needs more media (" + itemCount.ToString(CultureInfo.InvariantCulture) + "/" + items.ToString(CultureInfo.InvariantCulture)
                + " items, " + runtime.ToString(CultureInfo.InvariantCulture) + "/" + minutes.ToString(CultureInfo.InvariantCulture) + " min)";
        }

        private static string ItemKey(LiveTvContentItem item)
        {
            if (!string.IsNullOrWhiteSpace(item.ItemId))
            {
                return item.ItemId.Trim();
            }
            return (item.Title ?? string.Empty) + "|" + (item.MediaPath ?? string.Empty) + "|" + (item.SeriesName ?? string.Empty);
        }
    }
}
