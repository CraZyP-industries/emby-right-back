using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.Abstractions;
using RightBack.Core.Detection;
using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Builds a finite live-style queue for one movie or episode. Seek starts at 0.
    /// Does not wrap to another title. Closing bumper is off unless requested.
    /// </summary>
    public static class OnDemandBroadcastPlanner
    {
        public static LivePlaybackPlan Build(LiveTvContentItem item, IFillerIndex filler, OnDemandBroadcastOptions options = null)
        {
            return Build(item, null, filler, options);
        }

        public static LivePlaybackPlan Build(LiveTvContentItem item, IList<ChapterEntry> chapters, IFillerIndex filler, OnDemandBroadcastOptions options = null)
        {
            options = options ?? new OnDemandBroadcastOptions();
            var plan = new LivePlaybackPlan
            {
                ChannelId = "ondemand",
                TunedAtUtc = DateTime.UtcNow,
                SeekSeconds = 0
            };
            if (item == null || item.DurationSeconds <= 1 || string.IsNullOrEmpty(item.MediaPath))
            {
                return plan;
            }

            var working = CloneItem(item);
            if (chapters != null && chapters.Count > 0)
            {
                working.BreakSeconds = BreakSecondsFromChapters(chapters, options.BreakChapterLabel);
            }

            var cuts = ResolveCuts(working, options);
            var program = new BroadcastProgram
            {
                ProgramItemId = working.ItemId,
                Title = working.Title,
                SeriesName = working.SeriesName,
                EpisodeTitle = working.EpisodeTitle,
                StartUtc = plan.TunedAtUtc,
                UsedFallbackBreaks = working.BreakSeconds == null || working.BreakSeconds.Count == 0
            };

            string channel = FirstNonBlank(options.Channel, FirstStudio(working));
            int? decade = options.Decade ?? DecadeOf(working.ProductionYear);
            int breakSeconds = OnDemandBroadcast.ResolveBreakSeconds(options.BreakSeconds, options.BreakSeconds);
            int seedBase = VirtualChannelScheduler.StableHash((working.ItemId ?? string.Empty) + "|ondemand");

            double offset = 0;
            double sliceStart = 0;
            var points = new List<double>(cuts) { working.DurationSeconds };
            int breakIndex = 0;
            for (int k = 0; k < points.Count; k++)
            {
                double sliceEnd = points[k];
                double len = sliceEnd - sliceStart;
                if (len > 0.05)
                {
                    program.Segments.Add(new BroadcastSegment
                    {
                        Kind = SegmentKind.Content,
                        ItemId = working.ItemId,
                        MediaPath = working.MediaPath,
                        StartOffsetSeconds = sliceStart,
                        DurationSeconds = len,
                        ChannelStartOffsetSeconds = offset,
                        Title = working.Title
                    });
                    offset += len;
                }
                sliceStart = sliceEnd;

                bool isLast = k == points.Count - 1;
                if (!isLast)
                {
                    breakIndex++;
                    var clips = BuildBreak(filler, channel, decade, options.Market, breakSeconds, options.IncludeBumpers, options.EraWeight, seedBase, breakIndex);
                    foreach (var clip in clips)
                    {
                        AddFiller(program, clip, ref offset);
                    }
                }
            }

            if (options.IncludeClosingBumper && filler != null)
            {
                var ident = BumperSelector.SelectIdent(filler, channel, decade, options.Market, new Random(seedBase ^ 0x51ed));
                if (ident != null && ident.Found && ident.Clip != null && ident.Clip.DurationSeconds > 0)
                {
                    AddFiller(program, ident.Clip, ref offset);
                }
            }

            program.TotalDurationSeconds = offset;
            program.EndUtc = program.StartUtc.AddSeconds(offset);
            plan.CurrentProgram = program;
            if (program.Segments.Count > 0)
            {
                plan.CurrentSegment = program.Segments[0];
                plan.CurrentSegmentRemainingSeconds = program.Segments[0].DurationSeconds;
                plan.Queue.AddRange(program.Segments);
            }
            return plan;
        }

        public static List<double> BreakSecondsFromChapters(IList<ChapterEntry> chapters, string prefix)
        {
            var breaks = new List<double>();
            if (chapters == null || chapters.Count == 0)
            {
                return breaks;
            }
            var filter = new UniformChapterFilter().Analyze(chapters as IReadOnlyList<ChapterEntry> ?? new List<ChapterEntry>(chapters));
            var usable = filter.UsableChapters;
            var label = string.IsNullOrWhiteSpace(prefix) ? BreakMark.DefaultLabel : prefix.Trim();
            for (int i = 0; i < usable.Count; i++)
            {
                var ch = usable[i];
                if (ch == null || ch.Name == null || ch.MarkerKind != ChapterMarkerKind.Chapter)
                {
                    continue;
                }
                if (!ch.Name.StartsWith(label, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                breaks.Add(ch.StartPositionTicks / (double)ChapterEntry.TicksPerSecond);
            }
            return breaks;
        }

        public static int CountBreaks(LivePlaybackPlan plan)
        {
            if (plan == null || plan.Queue == null)
            {
                return 0;
            }
            int breaks = 0;
            bool inFiller = false;
            for (int i = 0; i < plan.Queue.Count; i++)
            {
                bool filler = plan.Queue[i].Kind == SegmentKind.Filler;
                if (filler && !inFiller)
                {
                    breaks++;
                }
                inFiller = filler;
            }
            return breaks;
        }

        private static List<double> ResolveCuts(LiveTvContentItem item, OnDemandBroadcastOptions options)
        {
            var cuts = CleanMarks(item.BreakSeconds, item.DurationSeconds);
            if (cuts.Count > 0)
            {
                return cuts;
            }
            if (item.IsMovie)
            {
                var planner = new MovieBreakPlanner(new MovieBreakOptions
                {
                    MovieFirstActSeconds = options.MovieFirstActSeconds > 0 ? options.MovieFirstActSeconds : MovieBreakOptions.DefaultFirstActSeconds,
                    MovieBreakIntervalSeconds = options.MovieBreakIntervalSeconds > 0 ? options.MovieBreakIntervalSeconds : MovieBreakOptions.DefaultIntervalSeconds,
                    MovieSnapWindowSeconds = options.MovieSnapWindowSeconds > 0 ? options.MovieSnapWindowSeconds : 120,
                    MovieLateActIntervalSeconds = options.MovieLateActIntervalSeconds,
                    MovieLateActWindowSeconds = options.MovieLateActWindowSeconds
                });
                var movieBreaks = planner.Plan(item.DurationSeconds, new List<BreakMark>());
                for (int i = 0; i < movieBreaks.Count; i++)
                {
                    cuts.Add(movieBreaks[i].StartSeconds);
                }
                return CleanMarks(cuts, item.DurationSeconds);
            }

            int interval = OnDemandBroadcast.ResolveUnscannedFallbackMinutes(options.UnscannedFallbackIntervalMinutes);
            return UnscannedBreakFallback.Plan(item.DurationSeconds, interval, options.UnscannedFallbackMinDurationMinutes);
        }

        private static List<double> CleanMarks(IList<double> marks, double duration)
        {
            var cuts = new List<double>();
            if (marks == null)
            {
                return cuts;
            }
            for (int i = 0; i < marks.Count; i++)
            {
                double b = marks[i];
                if (b > 1.0 && b < duration - 1.0 && !cuts.Exists(x => Math.Abs(x - b) < 1.0))
                {
                    cuts.Add(b);
                }
            }
            cuts.Sort();
            return cuts;
        }

        private static List<FillerClip> BuildBreak(IFillerIndex filler, string channel, int? decade, string market, int seconds, bool bumps, double eraWeight, int seedBase, int breakIndex)
        {
            var clips = new List<FillerClip>();
            if (filler == null)
            {
                return clips;
            }
            var seed = VirtualChannelScheduler.StableHash(seedBase.ToString(CultureInfo.InvariantCulture) + "#" + breakIndex.ToString(CultureInfo.InvariantCulture));
            var plan = new BreakPlanner(filler, new Random(seed), 90).Build(new BreakRequest
            {
                Seconds = seconds,
                Channel = channel,
                Decade = decade,
                Market = market,
                IncludeBumps = bumps,
                EraWeight = eraWeight > 0 ? eraWeight : 1.0
            });
            if (plan != null && plan.Clips != null)
            {
                clips.AddRange(plan.Clips);
            }
            return clips;
        }

        private static void AddFiller(BroadcastProgram program, FillerClip clip, ref double offset)
        {
            if (clip == null || clip.DurationSeconds <= 0 || string.IsNullOrEmpty(clip.FilePath))
            {
                return;
            }
            program.Segments.Add(new BroadcastSegment
            {
                Kind = SegmentKind.Filler,
                Role = clip.Role,
                ItemId = clip.ItemId,
                MediaPath = clip.FilePath,
                StartOffsetSeconds = 0,
                DurationSeconds = clip.DurationSeconds,
                ChannelStartOffsetSeconds = offset,
                Title = clip.Name
            });
            offset += clip.DurationSeconds;
        }

        private static LiveTvContentItem CloneItem(LiveTvContentItem item)
        {
            return new LiveTvContentItem
            {
                ItemId = item.ItemId,
                Title = item.Title,
                SeriesName = item.SeriesName,
                EpisodeTitle = item.EpisodeTitle,
                MediaPath = item.MediaPath,
                DurationSeconds = item.DurationSeconds,
                IsMovie = item.IsMovie,
                ProductionYear = item.ProductionYear,
                Studios = item.Studios,
                SeriesStudios = item.SeriesStudios,
                BreakSeconds = item.BreakSeconds != null ? new List<double>(item.BreakSeconds) : new List<double>()
            };
        }

        private static string FirstStudio(LiveTvContentItem item)
        {
            if (item.Studios != null)
            {
                for (int i = 0; i < item.Studios.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(item.Studios[i]))
                    {
                        return item.Studios[i].Trim();
                    }
                }
            }
            if (item.SeriesStudios != null)
            {
                for (int i = 0; i < item.SeriesStudios.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(item.SeriesStudios[i]))
                    {
                        return item.SeriesStudios[i].Trim();
                    }
                }
            }
            return null;
        }

        private static int? DecadeOf(int? year)
        {
            if (!year.HasValue || year.Value < 1900)
            {
                return null;
            }
            return (year.Value / 10) * 10;
        }

        private static string FirstNonBlank(string a, string b)
        {
            if (!string.IsNullOrWhiteSpace(a))
            {
                return a.Trim();
            }
            return string.IsNullOrWhiteSpace(b) ? null : b.Trim();
        }
    }
}
