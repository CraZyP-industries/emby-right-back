using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.Abstractions;
using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.LiveTv
{
    /// <summary>Builds filler clips for one commercial break. Must be deterministic for the same inputs.</summary>
    public delegate IList<FillerClip> FillerBreakProvider(VirtualChannelDefinition channel, int breakIndex, double targetSeconds);

    /// <summary>
    /// v1.3: picks one short clip played between programs: an Ident (station id) or, in the sign-off window, a SignOff.
    /// Returns null when the Filler library has nothing suitable (the scheduler then plays on). Must be deterministic for the same key.
    /// </summary>
    public delegate FillerClip FillerSlotProvider(VirtualChannelDefinition channel, int slotKey, FillerKind kind);

    /// <summary>
    /// Deterministic virtual channel schedule. Each UTC day has its own program order, a shuffle of the
    /// candidate items seeded by (channel id, date), starting at 00:00 UTC. A program that runs past
    /// midnight finishes, then the next day's order begins. The same inputs always give the same schedule.
    ///
    /// v1.3 dayparts: when a channel has dayparts, the rule that matches the LOCAL start time of each program picks
    /// that program's content pool (each block has its own shuffled order for the day). Live playback and the XMLTV
    /// guide both go through <see cref="BuildSchedule"/>, so they always agree. Channels without dayparts schedule
    /// exactly as in v1.2.
    /// </summary>
    public sealed class VirtualChannelScheduler
    {
        private readonly FillerBreakProvider _filler;
        private readonly FillerSlotProvider _slotFiller;
        private readonly TimeZoneInfo _zone;

        /// <param name="filler">Commercial break provider (null = no breaks).</param>
        /// <param name="slotFiller">Optional ident / sign-off provider (null = none are inserted).</param>
        /// <param name="zone">Time zone that dayparts and the sign-off window are read in. Null = the server's local zone.</param>
        public VirtualChannelScheduler(FillerBreakProvider filler = null, FillerSlotProvider slotFiller = null, TimeZoneInfo zone = null)
        {
            _filler = filler;
            _slotFiller = slotFiller;
            _zone = zone ?? TimeZoneInfo.Local;
        }

        public TimeZoneInfo Zone => _zone;

        /// <summary>Converts a UTC time to the scheduler's local time (daypart / sign-off clock).</summary>
        public DateTimeOffset ToLocal(DateTime utc)
        {
            return TimeZoneInfo.ConvertTime(new DateTimeOffset(AsUtc(utc)), _zone);
        }

        /// <summary>The daypart that is on for this channel at a UTC instant, or null.</summary>
        public DaypartRule ResolveDaypart(VirtualChannelDefinition channel, DateTime utc)
        {
            return DaypartMatcher.Resolve(channel, ToLocal(utc));
        }

        /// <summary>Time zone by id ("America/New_York"); blank or unknown ids give the server's local zone.</summary>
        public static TimeZoneInfo ResolveZone(string id)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
                }
                catch (Exception)
                {
                }
            }
            return TimeZoneInfo.Local;
        }

        /// <summary>Creates a provider that uses BreakPlanner with channel/decade matching. Uses its own cooldown tracker so schedules stay repeatable.</summary>
        public static FillerBreakProvider FromPlanner(IFillerIndex index, int cooldownMinutes = 60)
        {
            return (channel, breakIndex, target) =>
            {
                if (index == null)
                {
                    return new List<FillerClip>();
                }
                var seed = StableHash((channel.Id ?? string.Empty) + "#" + breakIndex.ToString(CultureInfo.InvariantCulture));
                var planner = new BreakPlanner(index, new Random(seed), 90, new InMemoryRecentClipTracker(cooldownMinutes));
                var plan = planner.Build(new BreakRequest
                {
                    Seconds = (int)Math.Round(target),
                    Channel = channel.StationAlias,
                    Decade = channel.DecadeValue,
                    IncludeBumps = channel.EnableBumpers
                });
                return plan.Clips;
            };
        }

        /// <summary>Creates the ident / sign-off provider: station + decade first, then station, then generic decade, then generic, else nothing.</summary>
        public static FillerSlotProvider FromSlotPlanner(IFillerIndex index)
        {
            return (channel, key, kind) =>
            {
                if (index == null || channel == null)
                {
                    return null;
                }
                var random = new Random(key & 0x7fffffff);
                var pick = kind == FillerKind.SignOff
                    ? BumperSelector.SelectSignOff(index, channel.StationAlias, channel.DecadeValue, null, random)
                    : BumperSelector.SelectIdent(index, channel.StationAlias, channel.DecadeValue, null, random);
                return pick.Clip;
            };
        }

        private sealed class DayCursor
        {
            public List<LiveTvContentItem> Order;
            public int Next;
        }

        public List<BroadcastProgram> BuildSchedule(VirtualChannelDefinition channel, IList<LiveTvContentItem> items, DateTime fromUtc, DateTime toUtc)
        {
            var result = new List<BroadcastProgram>();
            var candidates = CleanCandidates(items);
            if (channel == null || candidates.Count == 0 || toUtc <= fromUtc)
            {
                return result;
            }
            fromUtc = AsUtc(fromUtc);
            toUtc = AsUtc(toUtc);

            bool dayparts = channel.HasDayparts;
            // The channel's normal pool. Without dayparts the items are used exactly as given (v1.2 behavior).
            var basePool = candidates;
            if (dayparts)
            {
                basePool = ChannelContentFilter.Apply(candidates.FindAll(i => DaypartMatcher.TypeMatches(i, channel.ContentType)), channel).Items;
            }
            var rulePools = new Dictionary<int, List<LiveTvContentItem>>();

            var day = fromUtc.Date;
            var cursor = day;
            int breakCounter = 0;
            int guard = 0;
            bool prevInSignOff = false;
            while (cursor < toUtc && guard++ < 20000)
            {
                var cursors = new Dictionary<int, DayCursor>();
                var nextDay = day.AddDays(1);
                while (cursor < nextDay && cursor < toUtc && guard++ < 20000)
                {
                    var local = ToLocal(cursor);
                    int ruleIndex = dayparts ? DaypartMatcher.ResolveIndex(channel.Dayparts, local) : -1;
                    var rule = ruleIndex >= 0 ? channel.Dayparts[ruleIndex] : null;

                    List<LiveTvContentItem> pool = basePool;
                    if (rule != null)
                    {
                        if (!rulePools.TryGetValue(ruleIndex, out pool))
                        {
                            pool = DaypartMatcher.FilterPool(channel, rule, candidates, basePool).Items;
                            rulePools[ruleIndex] = pool;
                        }
                    }
                    if (pool.Count == 0)
                    {
                        // Nothing to play in this block (strict filter, empty library): leave a gap and look again in 30 minutes.
                        cursor = NextHalfHour(cursor);
                        continue;
                    }

                    DayCursor dc;
                    if (!cursors.TryGetValue(ruleIndex, out dc))
                    {
                        dc = new DayCursor { Order = DayOrder(pool, ruleIndex < 0 ? channel.Id : (channel.Id ?? string.Empty) + "~dp" + ruleIndex.ToString(CultureInfo.InvariantCulture), day) };
                        cursors[ruleIndex] = dc;
                    }
                    var item = dc.Order[dc.Next % dc.Order.Count];
                    dc.Next++;

                    bool inSignOff = DaypartMatcher.InSignOffWindow(channel, local);
                    var slotKind = inSignOff && !prevInSignOff ? FillerKind.SignOff : FillerKind.Ident;
                    prevInSignOff = inSignOff;

                    var program = BuildProgram(channel, DaypartMatcher.WithOverrides(channel, rule), item, cursor, ref breakCounter, rule, slotKind);
                    if (program.TotalDurationSeconds <= 0.5)
                    {
                        break;
                    }
                    result.Add(program);
                    cursor = program.EndUtc;
                }
                if (cursor < nextDay)
                {
                    cursor = nextDay;
                }
                day = cursor.Date;
            }

            // Keep programs that overlap the window.
            result.RemoveAll(p => p.EndUtc <= fromUtc || p.StartUtc >= toUtc);
            return result;
        }

        private static DateTime NextHalfHour(DateTime utc)
        {
            long half = TimeSpan.TicksPerMinute * 30;
            return new DateTime((utc.Ticks / half + 1) * half, DateTimeKind.Utc);
        }

        private BroadcastProgram BuildProgram(VirtualChannelDefinition channel, VirtualChannelDefinition breakChannel, LiveTvContentItem item, DateTime start, ref int breakCounter, DaypartRule rule, FillerKind slotKind)
        {
            var p = new BroadcastProgram
            {
                ProgramItemId = item.ItemId,
                Title = item.Title,
                SeriesName = item.SeriesName,
                EpisodeTitle = item.EpisodeTitle,
                Overview = item.Overview,
                StartUtc = start,
                DaypartName = rule != null ? rule.Name : null,
                BlockLabel = rule != null ? rule.EffectiveLabel : null
            };
            double duration = item.DurationSeconds;
            var cuts = new List<double>();
            if (item.BreakSeconds != null)
            {
                foreach (var b in item.BreakSeconds)
                {
                    if (b > 1.0 && b < duration - 1.0 && !cuts.Exists(x => Math.Abs(x - b) < 1.0))
                    {
                        cuts.Add(b);
                    }
                }
            }
            cuts.Sort();

            double offset = 0;

            // Between programs: a station ident, or the sign-off clip at the start of the sign-off window.
            if (_slotFiller != null && (slotKind == FillerKind.SignOff || channel.EnableIdents))
            {
                int key = StableHash((channel.Id ?? string.Empty) + "|" + (item.ItemId ?? string.Empty) + "|slot|" + slotKind) & 0x7fffffff;
                FillerClip slot = null;
                try
                {
                    slot = _slotFiller(breakChannel, key, slotKind);
                }
                catch (Exception)
                {
                    // A broken ident lookup must never break playback.
                }
                if (slot != null && slot.DurationSeconds > 0)
                {
                    p.Segments.Add(new BroadcastSegment
                    {
                        Kind = SegmentKind.Filler,
                        ItemId = slot.ItemId,
                        MediaPath = slot.FilePath,
                        StartOffsetSeconds = 0,
                        DurationSeconds = slot.DurationSeconds,
                        ChannelStartOffsetSeconds = offset,
                        Title = slot.Name
                    });
                    offset += slot.DurationSeconds;
                }
            }

            double sliceStart = 0;
            var points = new List<double>(cuts) { duration };
            for (int k = 0; k < points.Count; k++)
            {
                double sliceEnd = points[k];
                double len = sliceEnd - sliceStart;
                if (len > 0.05)
                {
                    p.Segments.Add(new BroadcastSegment
                    {
                        Kind = SegmentKind.Content,
                        ItemId = item.ItemId,
                        MediaPath = item.MediaPath,
                        StartOffsetSeconds = sliceStart,
                        DurationSeconds = len,
                        ChannelStartOffsetSeconds = offset,
                        Title = item.Title
                    });
                    offset += len;
                }
                sliceStart = sliceEnd;

                bool isLast = k == points.Count - 1;
                if (!isLast && _filler != null)
                {
                    breakCounter++;
                    var clips = _filler(breakChannel, StableHash((channel.Id ?? string.Empty) + "|" + (item.ItemId ?? string.Empty) + "|" + k.ToString(CultureInfo.InvariantCulture)) & 0x7fffffff, channel.BreakTargetSeconds);
                    if (clips != null)
                    {
                        foreach (var c in clips)
                        {
                            if (c == null || c.DurationSeconds <= 0)
                            {
                                continue;
                            }
                            p.Segments.Add(new BroadcastSegment
                            {
                                Kind = SegmentKind.Filler,
                                ItemId = c.ItemId,
                                MediaPath = c.FilePath,
                                StartOffsetSeconds = 0,
                                DurationSeconds = c.DurationSeconds,
                                ChannelStartOffsetSeconds = offset,
                                Title = c.Name
                            });
                            offset += c.DurationSeconds;
                        }
                    }
                }
            }
            p.TotalDurationSeconds = offset;
            p.EndUtc = start.AddSeconds(offset);
            return p;
        }

        /// <summary>Finds what is on at nowUtc and returns the live queue starting at the exact seek point.</summary>
        public LivePlaybackPlan GetCurrentPlaybackPlan(VirtualChannelDefinition channel, IList<LiveTvContentItem> items, DateTime nowUtc, double lookaheadSeconds = 4 * 3600)
        {
            nowUtc = AsUtc(nowUtc);
            var plan = new LivePlaybackPlan { ChannelId = channel?.Id, TunedAtUtc = nowUtc };
            var schedule = BuildSchedule(channel, items, nowUtc.AddSeconds(-1), nowUtc.AddSeconds(Math.Max(600, lookaheadSeconds)));
            int programIndex = schedule.FindIndex(p => p.StartUtc <= nowUtc && nowUtc < p.EndUtc);
            if (programIndex < 0)
            {
                return plan;
            }
            var program = schedule[programIndex];
            plan.CurrentProgram = program;
            double into = (nowUtc - program.StartUtc).TotalSeconds;
            int segIndex = -1;
            for (int s = 0; s < program.Segments.Count; s++)
            {
                var seg = program.Segments[s];
                if (seg.ChannelStartOffsetSeconds <= into + 1e-6 && into < seg.ChannelStartOffsetSeconds + seg.DurationSeconds - 1e-9)
                {
                    segIndex = s;
                    break;
                }
            }
            if (segIndex < 0)
            {
                segIndex = Math.Max(0, program.Segments.Count - 1);
            }
            var current = program.Segments[segIndex];
            double inSegment = Math.Max(0, into - current.ChannelStartOffsetSeconds);
            plan.CurrentSegment = current;
            plan.SeekSeconds = current.StartOffsetSeconds + inSegment;
            plan.CurrentSegmentRemainingSeconds = Math.Max(0, current.DurationSeconds - inSegment);

            plan.Queue.Add(current);
            for (int s = segIndex + 1; s < program.Segments.Count; s++)
            {
                plan.Queue.Add(program.Segments[s]);
            }
            for (int pi = programIndex + 1; pi < schedule.Count; pi++)
            {
                plan.Queue.AddRange(schedule[pi].Segments);
            }
            return plan;
        }

        private static List<LiveTvContentItem> CleanCandidates(IList<LiveTvContentItem> items)
        {
            var list = new List<LiveTvContentItem>();
            if (items != null)
            {
                foreach (var i in items)
                {
                    if (i != null && i.DurationSeconds > 1 && !string.IsNullOrEmpty(i.MediaPath))
                    {
                        list.Add(i);
                    }
                }
            }
            list.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.ItemId ?? string.Empty, b.ItemId ?? string.Empty);
                return c != 0 ? c : string.CompareOrdinal(a.MediaPath, b.MediaPath);
            });
            return list;
        }

        private static List<LiveTvContentItem> DayOrder(List<LiveTvContentItem> sorted, string channelId, DateTime day)
        {
            var list = new List<LiveTvContentItem>(sorted);
            var rng = new Random(StableHash((channelId ?? string.Empty) + "@" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) & 0x7fffffff);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                var t = list[i];
                list[i] = list[j];
                list[j] = t;
            }
            return list;
        }

        /// <summary>FNV-1a 32-bit hash, stable across processes (unlike string.GetHashCode).</summary>
        public static int StableHash(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (var ch in s ?? string.Empty)
                {
                    h ^= ch;
                    h *= 16777619;
                }
                return (int)h;
            }
        }

        private static DateTime AsUtc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);
    }
}
