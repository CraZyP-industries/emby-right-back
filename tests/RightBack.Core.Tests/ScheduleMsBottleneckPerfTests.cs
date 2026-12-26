using System.Diagnostics;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

[Collection("LiveTvTimeline")]
public class ScheduleMsBottleneckPerfTests
{
    [Fact]
    public void MovieNightAndTwentyEightChannelGuide_StayFast_OnA7033ItemLibrary()
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var library = Library7033();
        var movies = library.Where(i => i.IsMovie).ToList();
        var episodes = library.Where(i => !i.IsMovie).ToList();
        Assert.Equal(7033, library.Count);
        Assert.True(movies.Count >= 1500);
        Assert.True(episodes.Count >= 5000);

        var index = FillerLibrary();
        var at = new DateTime(2026, 12, 25, 3, 15, 0, DateTimeKind.Utc);
        var movieNight = Channel("movie-night");
        movieNight.ContentType = "Movie";
        movieNight.EnableBumpers = true;
        movieNight.EnableIdents = true;

        var scheduler = Real(index);
        var coldPlan = Stopwatch.StartNew();
        var plan = scheduler.GetCurrentPlaybackPlan(movieNight, movies, at, 6 * 3600);
        coldPlan.Stop();
        Assert.NotNull(plan.CurrentProgram);
        Assert.True(coldPlan.ElapsedMilliseconds < 8000, "cold movie-night plan took " + coldPlan.ElapsedMilliseconds + " ms");

        var warmPlan = Stopwatch.StartNew();
        var again = scheduler.GetCurrentPlaybackPlan(movieNight, movies, at.AddSeconds(2), 6 * 3600);
        warmPlan.Stop();
        Assert.Equal(plan.CurrentProgram.ProgramItemId, again.CurrentProgram.ProgramItemId);
        Assert.True(warmPlan.ElapsedMilliseconds < 250, "warm movie-night plan took " + warmPlan.ElapsedMilliseconds + " ms");

        VirtualChannelScheduler.InvalidateTimelineCache();
        var channels = new List<VirtualChannelDefinition>();
        for (int i = 0; i < 28; i++)
        {
            var channel = Channel(i == 0 ? "movie-night" : "ch-" + i);
            channel.ContentType = i == 0 ? "Movie" : "Episode";
            channel.EnableBumpers = true;
            channel.EnableIdents = true;
            channels.Add(channel);
        }

        long firstMs = MeasureColdGuide(channels, movies, episodes, index, at, out var guides);
        Assert.All(guides, g => Assert.NotEmpty(g));
        if (firstMs < 45000)
        {
            return;
        }

        // The self-hosted macOS runner can stall one cold pass. Keep the 45s budget and
        // fail only when a second cold build is also over the limit.
        VirtualChannelScheduler.InvalidateTimelineCache();
        long retryMs = MeasureColdGuide(channels, movies, episodes, index, at, out guides);
        Assert.All(guides, g => Assert.NotEmpty(g));
        Assert.True(retryMs < 45000, "cold 28-channel guide took " + firstMs + " ms, retry took " + retryMs + " ms");
    }

    private static long MeasureColdGuide(
        List<VirtualChannelDefinition> channels,
        List<LiveTvContentItem> movies,
        List<LiveTvContentItem> episodes,
        InMemoryFillerIndex index,
        DateTime at,
        out List<BroadcastProgram>[] guides)
    {
        var built = new List<BroadcastProgram>[channels.Count];
        var coldGuide = Stopwatch.StartNew();
        Parallel.For(0, channels.Count, i =>
        {
            var pool = i == 0 ? movies : episodes;
            built[i] = Real(index).BuildGuide(channels[i], pool, at, at.AddHours(48));
        });
        coldGuide.Stop();
        guides = built;
        return coldGuide.ElapsedMilliseconds;
    }

    [Fact]
    public void CoveringWindow_ReusesALargerCachedGuide()
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var channel = Channel("movie-night");
        channel.ContentType = "Movie";
        var items = Library7033().Where(i => i.IsMovie).Take(40).ToList();
        var at = new DateTime(2026, 12, 25, 3, 15, 0, DateTimeKind.Utc);
        var scheduler = Scheduler(Commercials(30));
        scheduler.TimelineSalt = "cover";
        var wide = scheduler.BuildGuide(channel, items, at, at.AddHours(48));
        var narrow = scheduler.BuildGuide(channel, items, at.AddMinutes(1), at.AddHours(6));
        Assert.NotEmpty(wide);
        Assert.NotEmpty(narrow);
        Assert.All(narrow, p => Assert.True(p.EndUtc > at.AddMinutes(1) && p.StartUtc < at.AddHours(6)));
        var fresh = Scheduler(Commercials(30));
        fresh.TimelineSalt = "cover-fresh";
        VirtualChannelScheduler.InvalidateTimelineCache();
        var expected = fresh.BuildGuide(channel, items, at.AddMinutes(1), at.AddHours(6));
        Assert.Equal(Keys(expected), Keys(narrow));
    }

    [Fact]
    public async Task ConcurrentGuideMisses_ShareOneRefreshingCacheBuild()
    {
        var cache = new RefreshingCache<string>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));
        int builds = 0;
        var started = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        string Slow()
        {
            Interlocked.Increment(ref builds);
            started.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return "guide";
        }
        var first = Task.Run(() => cache.Get(Slow));
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
        var rebuild = Task.Run(() => cache.Rebuild(Slow));
        var others = Enumerable.Range(0, 3).Select(_ => Task.Run(() => cache.Get(Slow))).ToArray();
        await Task.Delay(50);
        release.Set();
        Assert.Equal("guide", await first);
        Assert.Equal("guide", await rebuild);
        Assert.All(await Task.WhenAll(others), v => Assert.Equal("guide", v));
        Assert.Equal(1, builds);
    }

    [Fact]
    public void HlsColdStart_ReusesThePlanBuiltBeforeTheSessionLock()
    {
        var emby = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Emby", "Api", "LiveTvHlsService.cs"));
        var jelly = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Jellyfin", "Api", "LiveTvHlsService.cs"));
        Assert.Contains("coldPlan ?? source.GetLivePlaybackPlan", emby);
        Assert.Contains("coldPlan ?? source.GetLivePlaybackPlan", jelly);
        Assert.DoesNotContain("Fill the schedule cache here", emby);
        Assert.DoesNotContain("Fill the schedule cache here", jelly);
    }

    [Fact]
    public async Task RefreshingCache_IsBuilding_ReflectsInFlightColdBuild()
    {
        var cache = new RefreshingCache<string>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));
        Assert.False(cache.IsBuilding);
        var started = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var task = Task.Run(() => cache.Get(() =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return "ok";
        }));
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
        Assert.True(cache.IsBuilding);
        release.Set();
        Assert.Equal("ok", await task);
        Assert.False(cache.IsBuilding);
    }

    [Fact]
    public void LiveTvScheduleSource_CoalescesNowSchedulesAndBoundsParallelism()
    {
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var src = File.ReadAllText(Path.Combine(RepoRoot(), "src", host, "LiveTv", "LiveTvScheduleSource.cs"));
            Assert.Contains("RefreshingCacheCoordinator.GetPreferred(GuideCache, BuildGuideWindow, NowCache,", src);
            Assert.Contains("var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, Environment.ProcessorCount)) };", src);
            Assert.Contains("Parallel.ForEach(channels, parallelOptions, c =>", src);
        }
    }

    [Fact]
    public async Task ConcurrentColdChannelBuilds_CoalesceEpochWalk()
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var channel = Channel("nickelodeon-coalesce");
        channel.ContentType = "Episode";
        var items = Library7033().Where(i => !i.IsMovie).Take(60).ToList();
        var at = new DateTime(2026, 2, 15, 12, 0, 0, DateTimeKind.Utc);
        var spot = new FillerClip { ItemId = "c0", Name = "Spot", FilePath = "/f/c0.mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 };

        int singleWalkBreaks = 0;
        var baseline = new VirtualChannelScheduler((ch, idx, target) =>
        {
            Interlocked.Increment(ref singleWalkBreaks);
            return new List<FillerClip> { spot };
        }, zone: Est)
        {
            TimelineSalt = "coalesce-baseline"
        };
        var expected = baseline.BuildGuide(channel, items, at, at.AddHours(48));
        Assert.True(singleWalkBreaks > 500, "expected a multi-week cold epoch walk, got " + singleWalkBreaks + " breaks");

        VirtualChannelScheduler.InvalidateTimelineCache();
        int concurrentBreaks = 0;
        var firstEntered = new ManualResetEventSlim();
        var allowFinish = new ManualResetEventSlim();
        var first = new VirtualChannelScheduler((ch, idx, target) =>
        {
            if (Interlocked.Increment(ref concurrentBreaks) == 1)
            {
                firstEntered.Set();
                allowFinish.Wait(TimeSpan.FromSeconds(10));
            }
            return new List<FillerClip> { spot };
        }, zone: Est)
        {
            TimelineSalt = "coalesce-shared"
        };
        var second = new VirtualChannelScheduler((ch, idx, target) =>
        {
            Interlocked.Increment(ref concurrentBreaks);
            return new List<FillerClip> { spot };
        }, zone: Est)
        {
            TimelineSalt = "coalesce-shared"
        };

        var guideTask = Task.Run(() => first.BuildGuide(channel, items, at, at.AddHours(48)));
        Assert.True(firstEntered.Wait(TimeSpan.FromSeconds(10)));
        var liveTask = Task.Run(() => second.BuildGuide(channel, items, at.AddMinutes(5), at.AddHours(6)));
        await Task.Delay(50);
        allowFinish.Set();

        var wide = await guideTask;
        var narrow = await liveTask;
        Assert.Equal(Keys(expected), Keys(wide));
        Assert.NotEmpty(narrow);
        Assert.Equal(singleWalkBreaks, concurrentBreaks);
    }

    [Fact]
    public void CachedBreakPlannerAndBumperSelector_MatchUncachedFillerIndexExactly()
    {
        var index = FillerLibrary();
        // Wrap in a non-InMemoryFillerIndex proxy so the uncached BumperSelector path runs for comparison.
        var uncached = new FilteredFillerIndex(index, _ => true);

        var cachedCooldown = new ScheduleCooldownTracker(5, 0);
        var uncachedCooldown = new ScheduleCooldownTracker(5, 0);
        var cachedBumperCd = new ScheduleCooldownTracker(2, 0);
        var uncachedBumperCd = new ScheduleCooldownTracker(2, 0);

        for (int seed = 1; seed <= 50; seed++)
        {
            var req = new BreakRequest
            {
                Seconds = 90,
                Channel = "nickelodeon",
                Decade = 1990,
                IncludeBumps = true,
                EraWeight = 2.0
            };
            var cPlan = new BreakPlanner(index, new Random(seed), 90, cachedCooldown) { BumperCooldown = cachedBumperCd }.Build(req);
            var uPlan = new BreakPlanner(uncached, new Random(seed), 90, uncachedCooldown) { BumperCooldown = uncachedBumperCd }.Build(req);
            Assert.Equal(uPlan.FallbackUsed, cPlan.FallbackUsed);
            Assert.Equal(uPlan.BumperOutTier, cPlan.BumperOutTier);
            Assert.Equal(uPlan.BumperInTier, cPlan.BumperInTier);
            Assert.Equal(uPlan.TotalSeconds, cPlan.TotalSeconds);
            Assert.Equal(uPlan.Clips.Select(c => c.ItemId).ToArray(), cPlan.Clips.Select(c => c.ItemId).ToArray());
        }

        // Verify cloned count-only cooldown tracker produces identical subsequent breaks.
        var clonedCd = cachedCooldown.Clone();
        var clonedBumperCd = cachedBumperCd.Clone();
        var reqAfter = new BreakRequest { Seconds = 90, Channel = "nickelodeon", Decade = 1990, IncludeBumps = true, EraWeight = 2.0 };
        var p1 = new BreakPlanner(index, new Random(999), 90, cachedCooldown) { BumperCooldown = cachedBumperCd }.Build(reqAfter);
        var p2 = new BreakPlanner(index, new Random(999), 90, clonedCd) { BumperCooldown = clonedBumperCd }.Build(reqAfter);
        Assert.Equal(p1.Clips.Select(c => c.ItemId).ToArray(), p2.Clips.Select(c => c.ItemId).ToArray());
    }

    private static VirtualChannelScheduler Real(InMemoryFillerIndex index)
    {
        var pools = new ChannelFillerPools(index);
        return new VirtualChannelScheduler(
            VirtualChannelScheduler.FromPlanner(index, pools: pools),
            VirtualChannelScheduler.FromSlotPlanner(index, pools),
            Est,
            new SchedulerOptions { HolidayOverridesEnabled = true, GlobalHolidayOverrides = HolidayPresets.Classic() })
        {
            TimelineSalt = "scale-7033",
            ShowPromoIndex = index
        };
    }

    private static InMemoryFillerIndex FillerLibrary()
    {
        var clips = new List<FillerClip>();
        for (int i = 0; i < 400; i++)
        {
            clips.Add(new FillerClip
            {
                ItemId = "c" + i,
                Name = "Spot " + i,
                FilePath = "/f/c" + i + ".mp4",
                Type = FillerClipType.Commercial,
                DurationSeconds = 15 + (i % 4) * 15
            });
        }
        for (int i = 0; i < 80; i++)
        {
            clips.Add(new FillerClip
            {
                ItemId = "b" + i,
                Name = i % 2 == 0 ? "wbrb " + i : "back " + i,
                FilePath = "/f/b" + i + ".mp4",
                Type = i % 2 == 0 ? FillerClipType.PreBump : FillerClipType.PostBump,
                DurationSeconds = 5
            });
        }
        for (int i = 0; i < 40; i++)
        {
            clips.Add(new FillerClip
            {
                ItemId = "i" + i,
                Name = "Ident " + i,
                FilePath = "/f/i" + i + ".mp4",
                Type = FillerClipType.StationId,
                DurationSeconds = 8
            });
        }
        for (int i = 0; i < 60; i++)
        {
            clips.Add(new FillerClip
            {
                ItemId = "p" + i,
                Name = "Promo " + i,
                FilePath = "/f/p" + i + ".mp4",
                Type = FillerClipType.Promo,
                DurationSeconds = 20,
                PromotedTitle = "Series " + (i % 120)
            });
        }
        var index = new InMemoryFillerIndex();
        index.ReplaceAll(clips);
        return index;
    }

    private static List<LiveTvContentItem> Library7033()
    {
        var items = new List<LiveTvContentItem>(7033);
        for (int i = 0; i < 1800; i++)
        {
            items.Add(new LiveTvContentItem
            {
                ItemId = "m" + i,
                Title = "Movie Title " + i,
                MediaPath = "/m/m" + i + ".mkv",
                DurationSeconds = 88 * 60 + (i % 25) * 60,
                IsMovie = true,
                ProductionYear = 1970 + (i % 50),
                BreakSeconds = new List<double> { 18 * 60, 29 * 60, 40 * 60, 51 * 60, 62 * 60 }
            });
        }
        for (int i = 0; i < 5233; i++)
        {
            string title = i % 40 == 0 ? "The Trial, Part 1" : i % 40 == 1 ? "The Trial, Part 2" : "Episode " + (1 + i % 24);
            items.Add(new LiveTvContentItem
            {
                ItemId = "e" + i,
                Title = title,
                EpisodeTitle = title,
                SeriesName = "Series " + (i % 120),
                SeriesId = "s" + (i % 120),
                SeasonNumber = 1 + (i % 8),
                EpisodeNumber = 1 + (i % 24),
                MediaPath = "/m/e" + i + ".mkv",
                DurationSeconds = 22 * 60 + (i % 8) * 30,
                BreakSeconds = new List<double> { 8 * 60, 16 * 60 }
            });
        }
        return items;
    }

    private static string Keys(IEnumerable<BroadcastProgram> programs) =>
        string.Join("|", programs.Select(p => p.StartUtc.ToString("o") + "/" + p.EndUtc.ToString("o") + "/" + p.ProgramItemId));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
