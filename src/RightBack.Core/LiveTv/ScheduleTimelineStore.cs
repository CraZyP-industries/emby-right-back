using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RightBack.Core.Filler;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Day-boundary checkpoints of the continuous UTC schedule so BuildSchedule / BuildGuide / live slot lookup
    /// do not resimulate from 2026-01-01 on every call. Midnight carry-over is preserved because a window restores
    /// the previous UTC day's checkpoint and then plays forward.
    /// </summary>
    internal static class ScheduleTimelineStore
    {
        private const int MaxChannels = 128;
        private readonly static object Sync = new object();
        private readonly static Dictionary<string, ChannelTimeline> Timelines = new Dictionary<string, ChannelTimeline>(StringComparer.Ordinal);
        private readonly static Dictionary<string, object> BuildLocks = new Dictionary<string, object>(StringComparer.Ordinal);
        private readonly static LinkedList<string> Lru = new LinkedList<string>();

        /// <summary>
        /// Per-timelineKey gate used to coalesce concurrent cold epoch walks for the same channel
        /// (e.g. a live stream tune arriving while the cold guide build is still simulating that channel).
        /// </summary>
        public static object GetBuildLock(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return new object();
            }
            lock (Sync)
            {
                object gate;
                if (!BuildLocks.TryGetValue(key, out gate))
                {
                    if (BuildLocks.Count >= MaxChannels * 2)
                    {
                        BuildLocks.Clear();
                    }
                    gate = new object();
                    BuildLocks[key] = gate;
                }
                return gate;
            }
        }

        public static string Key(
            VirtualChannelDefinition channel,
            IList<LiveTvContentItem> items,
            SchedulerOptions options,
            TimeZoneInfo zone,
            bool hasFiller,
            bool hasSlotFiller,
            bool hasSignOff,
            int fillerCount,
            string salt)
        {
            var sb = new StringBuilder(256);
            sb.Append(channel?.Id ?? string.Empty).Append('|');
            sb.Append(channel?.ContentType ?? string.Empty).Append('|');
            sb.Append(ChannelContentFilter.Signature(channel)).Append('|');
            sb.Append(DaypartMatcher.Signature(channel)).Append('|');
            sb.Append(channel != null && channel.EnableBumpers ? '1' : '0');
            sb.Append(channel != null && channel.EnableIdents ? '1' : '0');
            sb.Append('|').Append(channel?.BreakTargetSeconds ?? 0);
            sb.Append('|').Append(channel?.MarathonBlockSize ?? -1);
            sb.Append('|').Append(channel?.ClockAlignMinutes ?? -1);
            sb.Append('|').Append(channel?.FillerCooldownCount ?? -1);
            sb.Append('|').Append(channel?.UnscannedFallbackBreakIntervalMinutes ?? -1);
            sb.Append('|').Append(channel != null && channel.HolidayOverridesAllowed ? '1' : '0');
            sb.Append('|').Append(channel?.SignOffStartHour ?? -1).Append('-').Append(channel?.SignOffEndHour ?? -1);
            sb.Append('|').Append(channel?.SignOffSequence == null ? string.Empty : string.Join(",", channel.SignOffSequence));
            AppendHolidays(sb, channel?.HolidayOverrides);
            sb.Append("|opt:");
            if (options != null)
            {
                sb.Append(options.MarathonBlockSize).Append(',')
                    .Append(options.ClockAlignMinutes).Append(',')
                    .Append(options.ClockAlignMinPadSeconds).Append(',')
                    .Append(options.ClockAlignMaxPadSeconds).Append(',')
                    .Append(options.FillerCooldownCount).Append(',')
                    .Append(options.FillerCooldownMinutes).Append(',')
                    .Append(options.FillerEraWeight.ToString("0.###", CultureInfo.InvariantCulture)).Append(',')
                    .Append(options.UnscannedFallbackBreakIntervalMinutes).Append(',')
                    .Append(options.UnscannedFallbackMinDurationMinutes).Append(',')
                    .Append(options.KeepMultiPartEpisodesTogether ? '1' : '0').Append(',')
                    .Append(options.HolidayOverridesEnabled ? '1' : '0');
                AppendHolidays(sb, options.GlobalHolidayOverrides);
            }
            sb.Append("|z:").Append(zone != null ? zone.Id : string.Empty);
            sb.Append("|f:").Append(hasFiller ? '1' : '0').Append(hasSlotFiller ? '1' : '0').Append(hasSignOff ? '1' : '0');
            sb.Append('|').Append(fillerCount.ToString(CultureInfo.InvariantCulture));
            sb.Append('|').Append(salt ?? string.Empty);
            sb.Append("|n:").Append(items == null ? 0 : items.Count);
            if (items != null)
            {
                unchecked
                {
                    int hash = 17;
                    foreach (var item in items)
                    {
                        if (item == null) continue;
                        hash = hash * 31 + VirtualChannelScheduler.StableHash(item.ItemId);
                        hash = hash * 31 + (int)Math.Round(item.DurationSeconds);
                        hash = hash * 31 + (OriginalFillerPolicy.Applies(item) ? 1 : 0);
                        hash = hash * 31 + (item.BreakSeconds == null ? 0 : item.BreakSeconds.Count);
                        if (item.BreakSeconds != null && item.BreakSeconds.Count > 0)
                        {
                            var breaks = new List<double>(item.BreakSeconds);
                            breaks.Sort();
                            foreach (var b in breaks)
                            {
                                hash = hash * 31 + (int)Math.Round(b);
                            }
                        }
                    }
                    sb.Append('|').Append(hash.ToString(CultureInfo.InvariantCulture));
                }
            }
            return sb.ToString();
        }

        public static bool TryGetWindow(string key, DateTime fromUtc, DateTime toUtc, out List<BroadcastProgram> programs)
        {
            programs = null;
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }
            lock (Sync)
            {
                ChannelTimeline timeline;
                if (!Timelines.TryGetValue(key, out timeline) || timeline.Window == null)
                {
                    return false;
                }
                if (timeline.Window == null || fromUtc < timeline.WindowFrom || toUtc > timeline.WindowTo)
                {
                    return false;
                }
                Touch(key);
                if (timeline.WindowFrom == fromUtc && timeline.WindowTo == toUtc)
                {
                    programs = new List<BroadcastProgram>(timeline.Window);
                    return true;
                }
                programs = new List<BroadcastProgram>();
                foreach (var program in timeline.Window)
                {
                    if (program != null && program.EndUtc > fromUtc && program.StartUtc < toUtc)
                    {
                        programs.Add(program);
                    }
                }
                return true;
            }
        }

        public static void StoreWindow(string key, DateTime fromUtc, DateTime toUtc, List<BroadcastProgram> programs)
        {
            if (string.IsNullOrEmpty(key) || programs == null)
            {
                return;
            }
            lock (Sync)
            {
                ChannelTimeline timeline;
                if (!Timelines.TryGetValue(key, out timeline))
                {
                    EvictIfNeeded();
                    timeline = new ChannelTimeline();
                    Timelines[key] = timeline;
                    Lru.AddLast(key);
                }
                else
                {
                    Touch(key);
                }
                timeline.WindowFrom = fromUtc;
                timeline.WindowTo = toUtc;
                timeline.Window = new List<BroadcastProgram>(programs);
            }
        }

        public static bool TryRestore(string key, DateTime day, out ScheduleCheckpoint checkpoint)
        {
            checkpoint = null;
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }
            lock (Sync)
            {
                ChannelTimeline timeline;
                if (!Timelines.TryGetValue(key, out timeline))
                {
                    return false;
                }
                ScheduleCheckpoint found;
                if (!timeline.ByDay.TryGetValue(day, out found) || found == null)
                {
                    return false;
                }
                Touch(key);
                checkpoint = found.Clone();
                return true;
            }
        }

        public static void Store(string key, ScheduleCheckpoint checkpoint)
        {
            if (string.IsNullOrEmpty(key) || checkpoint == null)
            {
                return;
            }
            lock (Sync)
            {
                ChannelTimeline timeline;
                if (!Timelines.TryGetValue(key, out timeline))
                {
                    EvictIfNeeded();
                    timeline = new ChannelTimeline();
                    Timelines[key] = timeline;
                    Lru.AddLast(key);
                }
                else
                {
                    Touch(key);
                }
                timeline.ByDay[checkpoint.Day] = checkpoint.Clone();
                Prune(timeline);
            }
        }

        private static void Prune(ChannelTimeline timeline)
        {
            if (timeline.ByDay.Count <= 16)
            {
                return;
            }
            DateTime newest = DateTime.MinValue;
            foreach (var day in timeline.ByDay.Keys)
            {
                if (day > newest)
                {
                    newest = day;
                }
            }
            var cutoff = newest.AddDays(-16);
            var stale = new List<DateTime>();
            foreach (var day in timeline.ByDay.Keys)
            {
                if (day < cutoff)
                {
                    stale.Add(day);
                }
            }
            foreach (var day in stale)
            {
                timeline.ByDay.Remove(day);
            }
        }

        public static void Clear()
        {
            lock (Sync)
            {
                Timelines.Clear();
                BuildLocks.Clear();
                Lru.Clear();
            }
        }

        private static void Touch(string key)
        {
            var node = Lru.Find(key);
            if (node != null)
            {
                Lru.Remove(node);
                Lru.AddLast(node);
            }
        }

        private static void EvictIfNeeded()
        {
            while (Timelines.Count >= MaxChannels && Lru.First != null)
            {
                var oldest = Lru.First.Value;
                Lru.RemoveFirst();
                Timelines.Remove(oldest);
            }
        }

        private static void AppendHolidays(StringBuilder sb, IList<HolidayOverrideRule> rules)
        {
            if (rules == null)
            {
                return;
            }
            foreach (var rule in rules)
            {
                if (rule == null) continue;
                sb.Append('[').Append(rule.Name ?? string.Empty).Append(',')
                    .Append(rule.StartKey).Append('-').Append(rule.EndKey).Append(',')
                    .Append(rule.Enabled ? '1' : '0').Append(',').Append(rule.Priority).Append(']');
            }
        }

        private sealed class ChannelTimeline
        {
            public readonly Dictionary<DateTime, ScheduleCheckpoint> ByDay = new Dictionary<DateTime, ScheduleCheckpoint>();
            public DateTime WindowFrom;
            public DateTime WindowTo;
            public List<BroadcastProgram> Window;
        }
    }

    internal sealed class ScheduleCheckpoint
    {
        public DateTime Day;
        public DateTime Cursor;
        public int BreakCounter;
        public bool PrevInSignOff;
        public bool LastOriginalFiller;
        public DateTime SignOffDoneUntil;
        public string PendingKey;
        public List<SequencedProgram> Pending = new List<SequencedProgram>();
        public ScheduleCooldownTracker Cooldown;
        public ScheduleCooldownTracker BumperCooldown;

        public ScheduleCheckpoint Clone()
        {
            var copy = new ScheduleCheckpoint
            {
                Day = Day,
                Cursor = Cursor,
                BreakCounter = BreakCounter,
                PrevInSignOff = PrevInSignOff,
                LastOriginalFiller = LastOriginalFiller,
                SignOffDoneUntil = SignOffDoneUntil,
                PendingKey = PendingKey,
                Cooldown = Cooldown != null ? Cooldown.Clone() : null,
                BumperCooldown = BumperCooldown != null ? BumperCooldown.Clone() : null
            };
            foreach (var item in Pending)
            {
                copy.Pending.Add(item);
            }
            return copy;
        }
    }
}
