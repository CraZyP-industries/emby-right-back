using RightBack.Core.Abstractions;
using RightBack.Core.Bridge;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class OriginalFillerTests
{
    private static readonly DateTime From = DayStartUtc;
    private static readonly DateTime To = DayStartUtc.AddHours(6);

    private static LiveTvContentItem Tagged(LiveTvContentItem item, string tag = "wbrb-original-filler")
    {
        item.Tags = new List<string> { tag };
        return item;
    }

    private static VirtualChannelDefinition IdentChannel()
    {
        var c = Channel();
        c.EnableIdents = true;
        c.EnableBumpers = true;
        return c;
    }

    private static FillerSlotProvider Idents()
    {
        return (channel, key, kind) => new FillerClip
        {
            ItemId = "ident",
            Name = kind.ToString(),
            FilePath = "/f/ident.mp4",
            Type = FillerClipType.StationId,
            DurationSeconds = 8
        };
    }

    private static InMemoryFillerIndex PromoIndex()
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(new[]
        {
            new FillerClip { ItemId = "ad1", Name = "Spot", FilePath = "/f/spot.mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 },
            new FillerClip { ItemId = "promo", Name = "Promo", FilePath = "/f/promo.mp4", Type = FillerClipType.Promo, DurationSeconds = 12, PromotedTitle = "Show" }
        });
        return idx;
    }

    private static VirtualChannelScheduler FullScheduler(SchedulerOptions? options = null)
    {
        var scheduler = new VirtualChannelScheduler(Commercials(30), Idents(), Est, options ?? new SchedulerOptions { UnscannedFallbackBreakIntervalMinutes = 10, ClockAlignMinutes = 30 });
        scheduler.ShowPromoIndex = PromoIndex();
        return scheduler;
    }

    private static void AssertOneContentSegment(BroadcastProgram program, double duration)
    {
        Assert.Single(program.Segments);
        Assert.Equal(SegmentKind.Content, program.Segments[0].Kind);
        Assert.Equal(duration, program.Segments[0].DurationSeconds, 3);
        Assert.Equal(0, program.Segments[0].StartOffsetSeconds, 3);
        Assert.Equal(duration, program.TotalDurationSeconds, 3);
        Assert.Equal(0, program.PadSeconds, 3);
        Assert.False(program.UsedFallbackBreaks);
        Assert.DoesNotContain(program.Segments, s => s.Kind == SegmentKind.Filler);
    }

    [Fact]
    public void ItemTag_SeriesTag_SeasonTag_Match_IgnoringCaseAndSpaces()
    {
        var item = Ep("e1", "Show", 1, 1);
        item.Tags = new List<string> { "  WBRB-Original-Filler  " };
        Assert.True(OriginalFillerPolicy.Applies(item));

        var series = Ep("e2", "Show", 1, 2);
        series.SeriesTags = new List<string> { "wbrb-original-filler" };
        Assert.True(OriginalFillerPolicy.Applies(series));

        var season = Ep("e3", "Show", 1, 3);
        season.SeasonTags = new List<string> { "WBRB-ORIGINAL-FILLER" };
        Assert.True(OriginalFillerPolicy.Applies(season));
    }

    [Fact]
    public void NearMissTag_DoesNotMatch()
    {
        var item = Ep("e1", "Show", 1, 1);
        item.Tags = new List<string> { "wbrb-original-filler-extra", "original-filler", "wbrb original filler" };
        Assert.False(OriginalFillerPolicy.Applies(item));
        Assert.False(OriginalFillerPolicy.Applies(Ep("e2", "Show", 1, 2)));
    }

    [Fact]
    public void Clone_KeepsTagsSeasonTagsAndFlag()
    {
        var item = Tagged(Ep("e1", "Show", 1, 1, breaks: 400));
        item.SeriesTags = new List<string> { "series" };
        item.SeasonTags = new List<string> { "season" };
        OriginalFillerPolicy.Stamp(item);
        var clone = item.Clone();
        Assert.Equal(item.Tags, clone.Tags);
        Assert.Equal(item.SeriesTags, clone.SeriesTags);
        Assert.Equal(item.SeasonTags, clone.SeasonTags);
        Assert.True(clone.OriginalFiller);
        Assert.Equal(item.BreakSeconds, clone.BreakSeconds);
    }

    [Fact]
    public void LiveTv_TaggedEpisodeWithChapters_IsOneSegment()
    {
        var tagged = Tagged(Ep("t1", "Show", 1, 1, seconds: 1320, breaks: new double[] { 400, 800 }));
        var other = Ep("u1", "Other", 1, 1, seconds: 1320, breaks: new double[] { 400, 800 });
        var schedule = FullScheduler().BuildSchedule(IdentChannel(), new[] { tagged, other }, From, To);
        var program = schedule.First(p => p.ProgramItemId == "t1");
        AssertOneContentSegment(program, 1320);
        Assert.Equal(program.StartUtc.AddSeconds(1320), program.EndUtc);
    }

    [Fact]
    public void LiveTv_TaggedEpisodeWithNoMarks_SkipsFallbackBreaks()
    {
        var tagged = Tagged(Ep("t1", "Show", 1, 1, seconds: 1800));
        var other = Ep("u1", "Other", 1, 1, seconds: 1800);
        var schedule = FullScheduler().BuildSchedule(IdentChannel(), new[] { tagged, other }, From, To);
        AssertOneContentSegment(schedule.First(p => p.ProgramItemId == "t1"), 1800);
        Assert.Contains(schedule.Where(p => p.ProgramItemId == "u1"), p => p.UsedFallbackBreaks || p.Segments.Any(s => s.Kind == SegmentKind.Filler));
    }

    [Fact]
    public void LiveTv_TaggedMovie_HasNoMovieOrChapterBreaks()
    {
        var movie = Tagged(Movie("m1", 5400));
        movie.BreakSeconds = new List<double> { 1080, 2400, 3600 };
        var other = Movie("m2", 5400);
        other.BreakSeconds = new List<double> { 1080, 2400 };
        var channel = IdentChannel();
        channel.ContentType = "Movie";
        var schedule = FullScheduler().BuildSchedule(channel, new[] { movie, other }, From, To);
        AssertOneContentSegment(schedule.First(p => p.ProgramItemId == "m1"), 5400);
    }

    [Fact]
    public void LiveTv_LongTaggedEpisode_StaysOneSegment()
    {
        var tagged = Tagged(Ep("t1", "Show", 1, 1, seconds: 5400));
        var other = Ep("u1", "Other", 1, 1, seconds: 1320, breaks: 600);
        var schedule = FullScheduler().BuildSchedule(IdentChannel(), new[] { tagged, other }, From, DayStartUtc.AddHours(8));
        AssertOneContentSegment(schedule.First(p => p.ProgramItemId == "t1"), 5400);
    }

    [Fact]
    public void LiveTv_NoFillerImmediatelyBeforeOrAfter_IncludingUntaggedNeighbors()
    {
        var before = Ep("a", "Alpha", 1, 1, seconds: 1320, breaks: 600);
        var tagged = Tagged(Ep("b", "Beta", 1, 1, seconds: 1320, breaks: new double[] { 400, 800 }));
        var after = Ep("c", "Gamma", 1, 1, seconds: 1320, breaks: 600);
        var schedule = FullScheduler().BuildSchedule(IdentChannel(), new[] { before, tagged, after }, From, DayStartUtc.AddHours(12));

        for (int i = 0; i < schedule.Count; i++)
        {
            if (schedule[i].ProgramItemId != "b")
            {
                continue;
            }
            AssertOneContentSegment(schedule[i], 1320);
            if (i > 0)
            {
                var prev = schedule[i - 1];
                Assert.Equal(prev.EndUtc, schedule[i].StartUtc);
                Assert.Equal(0, prev.PadSeconds, 3);
                if (prev.Segments.Count > 0)
                {
                    Assert.Equal(SegmentKind.Content, prev.Segments[prev.Segments.Count - 1].Kind);
                }
            }
            if (i + 1 < schedule.Count)
            {
                var next = schedule[i + 1];
                Assert.Equal(schedule[i].EndUtc, next.StartUtc);
                if (next.Segments.Count > 0)
                {
                    Assert.Equal(SegmentKind.Content, next.Segments[0].Kind);
                }
            }
        }
    }

    [Fact]
    public void LiveTv_SeriesTag_CoversEveryEpisode()
    {
        var a = Ep("a", "Show", 1, 1, seconds: 1320, breaks: 600);
        var b = Ep("b", "Show", 1, 2, seconds: 1320, breaks: 600);
        a.SeriesTags = new List<string> { "wbrb-original-filler" };
        b.SeriesTags = new List<string> { "wbrb-original-filler" };
        var schedule = FullScheduler().BuildSchedule(IdentChannel(), new[] { a, b }, From, To);
        foreach (var program in schedule.Where(p => p.ProgramItemId == "a" || p.ProgramItemId == "b"))
        {
            AssertOneContentSegment(program, 1320);
        }
    }

    [Fact]
    public void GuideDuration_EqualsFileDuration_AndMatchesTheStreamPlan()
    {
        var tagged = Tagged(Ep("t1", "Show", 1, 1, seconds: 1500, breaks: new double[] { 500, 1000 }));
        var other = Ep("u1", "Other", 1, 1, seconds: 1320, breaks: 600);
        var scheduler = FullScheduler();
        var channel = IdentChannel();
        var guide = scheduler.BuildGuide(channel, new[] { tagged, other }, From, To);
        var program = guide.First(p => p.ProgramItemId == "t1");
        Assert.Equal(1500, program.TotalDurationSeconds, 3);
        Assert.Equal(1500, (program.EndUtc - program.StartUtc).TotalSeconds, 3);

        var plan = scheduler.GetCurrentPlaybackPlan(channel, new[] { tagged, other }, program.StartUtc.AddSeconds(10));
        Assert.Equal("t1", plan.CurrentProgram.ProgramItemId);
        Assert.Equal(SegmentKind.Content, plan.CurrentSegment.Kind);
        Assert.DoesNotContain(plan.Queue.TakeWhile(s => s.ItemId == "t1" || s.Kind == SegmentKind.Filler).Take(1), s => s.Kind == SegmentKind.Filler);
        Assert.Equal(1500, plan.CurrentProgram.TotalDurationSeconds, 3);
    }

    [Fact]
    public void OnDemand_TaggedItem_IsOneSegmentWithNothingBeforeOrAfter()
    {
        var item = Tagged(Ep("ep1", "Show", 1, 1, seconds: 1320, breaks: new double[] { 400, 800 }));
        var options = new OnDemandBroadcastOptions { Channel = "nbc", Decade = 1980, IncludeClosingBumper = true, UnscannedFallbackIntervalMinutes = 10 };
        var plan = OnDemandBroadcastPlanner.Build(item, IndexWithIdent(), options);
        Assert.Single(plan.Queue);
        Assert.Equal(SegmentKind.Content, plan.Queue[0].Kind);
        Assert.Equal(1320, plan.Queue[0].DurationSeconds, 3);
        Assert.Equal(1320, plan.CurrentProgram.TotalDurationSeconds, 3);
        Assert.Equal(0, OnDemandBroadcastPlanner.CountBreaks(plan));
    }

    [Fact]
    public void OnDemand_TaggedMovieAndUnscannedEpisode_SkipBreaks()
    {
        var movie = Tagged(Movie("m1", 5400));
        var episode = Tagged(Ep("e1", "Show", 1, 1, seconds: 1800));
        var options = new OnDemandBroadcastOptions { UnscannedFallbackIntervalMinutes = 10, IncludeClosingBumper = true };
        Assert.Equal(0, OnDemandBroadcastPlanner.CountBreaks(OnDemandBroadcastPlanner.Build(movie, IndexWithIdent(), options)));
        Assert.Equal(0, OnDemandBroadcastPlanner.CountBreaks(OnDemandBroadcastPlanner.Build(episode, IndexWithIdent(), options)));
        Assert.Single(OnDemandBroadcastPlanner.Build(movie, IndexWithIdent(), options).Queue);
    }

    [Fact]
    public void UntaggedSchedule_StillInsertsBreaksAndFallback()
    {
        var scanned = Ep("s1", "Show", 1, 1, seconds: 1320, breaks: new double[] { 400, 800 });
        var unscanned = Ep("u1", "Other", 1, 1, seconds: 1800);
        var schedule = FullScheduler().BuildSchedule(IdentChannel(), new[] { scanned, unscanned }, From, To);
        Assert.Contains(schedule, p => p.ProgramItemId == "s1" && p.Segments.Any(s => s.Kind == SegmentKind.Filler));
        Assert.Contains(schedule, p => p.ProgramItemId == "u1" && (p.UsedFallbackBreaks || p.Segments.Any(s => s.Kind == SegmentKind.Filler)));
    }

    [Fact]
    public void DaypartFilter_KeepsChannelExcludeKeywords()
    {
        var keep = Item("keep", genres: new[] { "Animation" });
        var excluded = Item("skip", genres: new[] { "Animation" });
        excluded.Tags = new List<string> { "sports" };
        var channel = Channel();
        channel.ExcludeKeywords = new List<string> { "sports" };
        var rule = new DaypartRule { Name = "Cartoons", StartHour = 7, EndHour = 11, IncludeGenres = new List<string> { "Animation" } };
        var result = DaypartMatcher.FilterPool(channel, rule, new[] { keep, excluded }, new[] { keep });
        Assert.Equal(new[] { "keep" }, result.Items.Select(i => i.ItemId));
        Assert.False(result.FellBack);
    }

    [Fact]
    public void DaypartFilter_EmptyAfterExclude_FallsBackToNormalPool()
    {
        var drama = Item("d1", genres: new[] { "Drama" });
        var cartoon = Item("c1", genres: new[] { "Animation" });
        cartoon.Tags = new List<string> { "sports" };
        var channel = Channel();
        channel.ExcludeKeywords = new List<string> { "sports" };
        var rule = new DaypartRule { Name = "Cartoons", StartHour = 7, EndHour = 11, IncludeGenres = new List<string> { "Animation" } };
        var result = DaypartMatcher.FilterPool(channel, rule, new[] { drama, cartoon }, new[] { drama });
        Assert.True(result.FellBack);
        Assert.Equal(new[] { "d1" }, result.Items.Select(i => i.ItemId));
    }

    [Fact]
    public void TimelineCache_RebuildsWhenTheOriginalFillerTagChanges()
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var item = Ep("e1", "Show", 1, 1, seconds: 1320, breaks: 600);
        var other = Ep("u1", "Other", 1, 1, seconds: 1320, breaks: 600);
        var scheduler = FullScheduler();
        scheduler.TimelineSalt = "orig-filler";
        var tagged = Tagged(item.Clone());
        var first = scheduler.BuildSchedule(IdentChannel(), new[] { tagged, other }, From, To);
        AssertOneContentSegment(first.First(p => p.ProgramItemId == "e1"), 1320);

        tagged.Tags = new List<string>();
        tagged.OriginalFiller = false;
        var second = scheduler.BuildSchedule(IdentChannel(), new[] { tagged, other }, From, To);
        Assert.Contains(second.First(p => p.ProgramItemId == "e1").Segments, s => s.Kind == SegmentKind.Filler);
    }

    [Fact]
    public void ScanSkip_LeavesExistingChaptersUnchanged()
    {
        var store = new MemoryChapterStore();
        var original = new[]
        {
            new ChapterEntry(0, "Chapter 1"),
            new ChapterEntry(300 * ChapterEntry.TicksPerSecond, "WBRB Break 1"),
            new ChapterEntry(600 * ChapterEntry.TicksPerSecond, "Chapter 2")
        };
        store.Set("tagged", original);
        var before = store.GetChapters("tagged").Select(c => c.StartPositionTicks + "|" + c.Name).ToArray();
        Assert.True(OriginalFillerPolicy.ShouldSkipScan(Tagged(Ep("tagged", "Show", 1, 1, breaks: 300))));
        Assert.True(OriginalFillerPolicy.ShouldSkipRepair(Tagged(Ep("tagged", "Show", 1, 1, breaks: 300))));
        var after = store.GetChapters("tagged").Select(c => c.StartPositionTicks + "|" + c.Name).ToArray();
        Assert.Equal(before, after);
        Assert.Equal(0, store.SaveCount);
    }

    [Fact]
    public void ScanSkip_DoesNotUseTheNoBreaksLedger_AndUndoStillAllowed()
    {
        Assert.Equal("Skipped: tagged wbrb-original-filler", OriginalFillerPolicy.SkipReason);
        Assert.True(OriginalFillerPolicy.ShouldSkipScan(Tagged(Ep("e1", "Show", 1, 1))));
        Assert.False(OriginalFillerPolicy.ShouldSkipScan(Ep("e2", "Show", 1, 2)));
        Assert.False(OriginalFillerPolicy.ShouldSkipUndo());
        Assert.True(OriginalFillerPolicy.ShouldSkipRepair(Tagged(Ep("e1", "Show", 1, 1))));
    }

    [Fact]
    public void RemovingTheTag_AllowsScanAgain()
    {
        var item = Tagged(Ep("e1", "Show", 1, 1));
        Assert.True(OriginalFillerPolicy.ShouldSkipScan(item));
        item.Tags = new List<string>();
        item.OriginalFiller = false;
        Assert.False(OriginalFillerPolicy.ShouldSkipScan(item));
    }

    [Fact]
    public void Fs42Export_OmitsTaggedItems()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rb-orig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new FileChapterSnapshotStore(dir);
            store.SaveOriginalIfMissing("1", Array.Empty<ChapterEntry>());
            store.SaveAppliedMarks("1", new List<AppliedBreakMark> { new AppliedBreakMark { StartPositionTicks = 600L * ChapterEntry.TicksPerSecond } }, false);
            store.SaveOriginalIfMissing("2", Array.Empty<ChapterEntry>());
            store.SaveAppliedMarks("2", new List<AppliedBreakMark> { new AppliedBreakMark { StartPositionTicks = 300L * ChapterEntry.TicksPerSecond } }, false);
            var items = new Dictionary<string, Fs42ItemInfo>
            {
                ["1"] = new Fs42ItemInfo { MediaPath = "/media/tagged.mkv", Title = "Tagged", DurationSeconds = 1320, OriginalFiller = true },
                ["2"] = new Fs42ItemInfo { MediaPath = "/media/plain.mkv", Title = "Plain", DurationSeconds = 1320 }
            };
            var manifest = new Fs42ManifestBuilder(store).Build(id => items[id]);
            var entry = Assert.Single(manifest.Entries);
            Assert.Equal("2", entry.ItemId);
            Assert.Contains(manifest.Skipped, s => s.Contains("tagged wbrb-original-filler"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void HostScanRepairAndRefreshPaths_SkipTaggedItems()
    {
        Assert.Contains("OriginalFillerPolicy.SkipReason", Read("src", "RightBack.Emby", "Tasks", "OvernightBreakScanTask.cs"));
        Assert.Contains("OriginalFillerPolicy.SkipReason", Read("src", "RightBack.Jellyfin", "Tasks", "OvernightBreakScanTask.cs"));
        Assert.Contains("OriginalFillerHost.Applies", Read("src", "RightBack.Emby", "Tasks", "OvernightBreakScanTask.cs"));
        Assert.Contains("OriginalFillerHost.Applies", Read("src", "RightBack.Jellyfin", "Tasks", "OvernightBreakScanTask.cs"));
        Assert.Contains("OriginalFillerPolicy", Read("src", "RightBack.Emby", "Api", "DebugService.cs"));
        Assert.Contains("SeasonTags", Read("src", "RightBack.Emby", "LiveTv", "LiveTvScheduleSource.cs"));
        Assert.Contains("SeasonTags", Read("src", "RightBack.Jellyfin", "LiveTv", "LiveTvScheduleSource.cs"));
        Assert.Contains("ContentCache.Clear()", Read("src", "RightBack.Emby", "LiveTv", "LiveTvScheduleSource.cs"));
        Assert.Contains("OriginalFiller", Read("src", "RightBack.Emby", "LiveTv", "OnDemandItemLoader.cs"));
        Assert.Contains("OriginalFiller", Read("src", "RightBack.Jellyfin", "LiveTv", "OnDemandItemLoader.cs"));
        Assert.Contains("OriginalFiller", Read("src", "RightBack.Jellyfin", "MediaSegments", "RightBackMediaSegmentProvider.cs"));
    }

    private static LiveTvContentItem Item(string id, string[]? genres = null)
    {
        return new LiveTvContentItem
        {
            ItemId = id,
            Title = id,
            MediaPath = "/m/" + id + ".mkv",
            DurationSeconds = 1320,
            Genres = (genres ?? Array.Empty<string>()).ToList(),
            Tags = new List<string>(),
            SeriesTags = new List<string>()
        };
    }

    private static IFillerIndex IndexWithIdent()
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(new[]
        {
            new FillerClip { ItemId = "c1", Name = "Spot", FilePath = "/f/c1.mp4", Type = FillerClipType.Commercial, DurationSeconds = 30, Channel = "nbc", Decade = 1980 },
            new FillerClip { ItemId = "id1", Name = "Ident", FilePath = "/f/ident.mp4", Type = FillerClipType.StationId, DurationSeconds = 5, Channel = "nbc", Decade = 1980 }
        });
        return idx;
    }

    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    }
}
