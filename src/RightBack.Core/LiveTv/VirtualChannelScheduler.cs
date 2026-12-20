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
    /// Deterministic virtual channel schedule. Each UTC day has its own program order, a shuffle of the
    /// candidate items seeded by (channel id, date), starting at 00:00 UTC. A program that runs past
    /// midnight finishes, then the next day's order begins. The same inputs always give the same schedule.
    /// </summary>
    public sealed class VirtualChannelScheduler
    {
        private readonly FillerBreakProvider _filler;

        public VirtualChannelScheduler(FillerBreakProvider filler = null)
        {
            _filler = filler;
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
                    IncludeBumps = true
                });
                return plan.Clips;
            };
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

            var day = fromUtc.Date;
            var cursor = day;
            int breakCounter = 0;
            int guard = 0;
            while (cursor < toUtc && guard++ < 20000)
            {
                var order = DayOrder(candidates, channel.Id, day);
                var nextDay = day.AddDays(1);
                int i = 0;
                while (cursor < nextDay && cursor < toUtc && guard++ < 20000)
                {
                    var item = order[i % order.Count];
                    i++;
                    var program = BuildProgram(channel, item, cursor, ref breakCounter);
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

        private BroadcastProgram BuildProgram(VirtualChannelDefinition channel, LiveTvContentItem item, DateTime start, ref int breakCounter)
        {
            var p = new BroadcastProgram
            {
                ProgramItemId = item.ItemId,
                Title = item.Title,
                SeriesName = item.SeriesName,
                EpisodeTitle = item.EpisodeTitle,
                Overview = item.Overview,
                StartUtc = start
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
                    var clips = _filler(channel, StableHash((channel.Id ?? string.Empty) + "|" + (item.ItemId ?? string.Empty) + "|" + k.ToString(CultureInfo.InvariantCulture)) & 0x7fffffff, channel.BreakTargetSeconds);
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
