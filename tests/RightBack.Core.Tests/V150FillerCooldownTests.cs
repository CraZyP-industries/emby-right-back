using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class V150FillerCooldownTests
{
    private static FillerClip Spot(string id, double seconds = 30, int? decade = null, string? name = null, double weight = 1)
        => new FillerClip { ItemId = id, Name = name ?? id, FilePath = "/f/" + (name ?? id) + ".mp4", Type = FillerClipType.Commercial, DurationSeconds = seconds, Decade = decade, Weight = weight };

    private static InMemoryFillerIndex Index(params FillerClip[] clips)
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(clips);
        return idx;
    }

    [Fact]
    public void Tracker_CountWindow_ExpiresOldestFirst()
    {
        var t = new ScheduleCooldownTracker(3, 0);
        t.MarkServed(new[] { "a", "b", "c" });
        Assert.True(t.IsOnCooldown("a"));
        Assert.True(t.IsOnCooldown("c"));
        Assert.False(t.IsOnCooldown("never"));
        t.MarkServed(new[] { "d" });
        Assert.False(t.IsOnCooldown("a"));      // pushed out by the 3-clip window
        Assert.True(t.IsOnCooldown("b"));
        Assert.True(t.IsOnCooldown("d"));
        Assert.True(t.LastServed("d") > t.LastServed("b"));
        Assert.Null(t.LastServed("never"));
    }

    [Fact]
    public void Tracker_MinutesWindow_UsesScheduleTime_NotTheWallClock()
    {
        var t = new ScheduleCooldownTracker(0, 30) { NowUtc = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc) };
        Assert.True(t.IsEnabled);
        t.MarkServed(new[] { "a" });
        t.NowUtc = t.NowUtc.AddMinutes(29);
        Assert.True(t.IsOnCooldown("a"));
        t.NowUtc = t.NowUtc.AddMinutes(2);
        Assert.False(t.IsOnCooldown("a"));
    }

    [Fact]
    public void Tracker_TryReserve_ReportsWhetherTheClipWasFresh()
    {
        var t = new ScheduleCooldownTracker(2, 0);
        Assert.True(t.TryReserve("a"));
        Assert.False(t.TryReserve("a"));
        Assert.True(t.TryReserve(null!));
        Assert.False(new ScheduleCooldownTracker(0, 0).IsEnabled);
    }

    private static List<string> Spots(BreakPlanner planner, int breaks, int seconds = 90)
    {
        var all = new List<string>();
        for (int i = 0; i < breaks; i++)
        {
            all.AddRange(planner.Build(new BreakRequest { Seconds = seconds, Bumps = false }).Clips.Select(c => c.ItemId!));
        }
        return all;
    }

    [Fact]
    public void Cooldown_NoClipRepeatsWithinTheWindow_AcrossBreaks()
    {
        var idx = Index(Enumerable.Range(1, 10).Select(i => Spot("c" + i)).ToArray());
        var tracker = new ScheduleCooldownTracker(5, 0);
        var all = new List<string>();
        for (int b = 0; b < 30; b++)
        {
            var planner = new BreakPlanner(idx, new Random(b + 1), 90, tracker);
            all.AddRange(planner.Build(new BreakRequest { Seconds = 90, Bumps = false }).Clips.Select(c => c.ItemId!));
        }
        Assert.Equal(90, all.Count);
        for (int i = 0; i < all.Count; i++)
        {
            for (int k = Math.Max(0, i - 5); k < i; k++)
            {
                Assert.NotEqual(all[k], all[i]);
            }
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Cooldown_RelaxesOnATinyPool_WithoutBackToBackRepeats(int poolSize)
    {
        var idx = Index(Enumerable.Range(1, poolSize).Select(i => Spot("c" + i)).ToArray());
        var tracker = new ScheduleCooldownTracker(5, 0);
        var all = new List<string>();
        for (int b = 0; b < 12; b++)
        {
            var plan = new BreakPlanner(idx, new Random(b + 1), 90, tracker).Build(new BreakRequest { Seconds = 90, Bumps = false });
            Assert.NotEmpty(plan.Clips);               // the break is still filled: the cooldown gave way
            all.AddRange(plan.Clips.Select(c => c.ItemId!));
        }
        for (int i = 1; i < all.Count; i++)
        {
            Assert.NotEqual(all[i - 1], all[i]);
        }
    }

    [Fact]
    public void Cooldown_SingleClipLibrary_StillPlays()
    {
        var idx = Index(Spot("only"));
        var tracker = new ScheduleCooldownTracker(5, 0);
        for (int b = 0; b < 4; b++)
        {
            var plan = new BreakPlanner(idx, new Random(b), 90, tracker).Build(new BreakRequest { Seconds = 30, Bumps = false });
            Assert.Single(plan.Clips);
        }
    }

    [Fact]
    public void Scheduler_NeverRepeatsACommercialWithinFiveSpots_OverAWholeDay()
    {
        var idx = Index(Enumerable.Range(1, 10).Select(i => Spot("c" + i)).ToArray());
        var scheduler = Scheduler(VirtualChannelScheduler.FromPlanner(idx), new SchedulerOptions { FillerCooldownCount = 5 });
        var items = Enumerable.Range(1, 6).Select(i => Ep("e" + i, "Show", 1, i, "Story " + i, 1320, 300, 600, 900, 1200)).ToList();
        var schedule = scheduler.BuildSchedule(Channel(), items, DayStartUtc, DayStartUtc.AddHours(24));
        var spots = schedule.SelectMany(p => p.Segments).Where(s => s.Kind == SegmentKind.Filler).Select(s => s.ItemId!).ToList();
        Assert.True(spots.Count > 150);
        for (int i = 0; i < spots.Count; i++)
        {
            for (int k = Math.Max(0, i - 5); k < i; k++)
            {
                Assert.NotEqual(spots[k], spots[i]);
            }
        }
        // Repeatable: the same build gives the same spots.
        var again = Scheduler(VirtualChannelScheduler.FromPlanner(idx), new SchedulerOptions { FillerCooldownCount = 5 })
            .BuildSchedule(Channel(), items, DayStartUtc, DayStartUtc.AddHours(24));
        Assert.Equal(spots, again.SelectMany(p => p.Segments).Where(s => s.Kind == SegmentKind.Filler).Select(s => s.ItemId!).ToList());
    }

    [Fact]
    public void Scheduler_CooldownCanBeTurnedOff_PerChannel()
    {
        var idx = Index(Enumerable.Range(1, 4).Select(i => Spot("c" + i)).ToArray());
        var channel = Channel();
        channel.FillerCooldownCount = 0;
        Assert.Equal(0, new SchedulerOptions { FillerCooldownCount = 5 }.ResolveCooldownCount(channel));
        var items = new[] { Ep("e1", "Show", 1, 1, "Ep", 1320, 300, 600, 900, 1200) };
        var schedule = Scheduler(VirtualChannelScheduler.FromPlanner(idx), new SchedulerOptions { FillerCooldownCount = 5 }).BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(3));
        Assert.Contains(schedule, p => p.Segments.Any(s => s.Kind == SegmentKind.Filler));
    }

    [Fact]
    public void EraWeight_FavoursClipsFromTheRequestedDecade()
    {
        var clips = Enumerable.Range(1, 4).Select(i => Spot("n" + i, 30, 1990)).Concat(Enumerable.Range(1, 4).Select(i => Spot("o" + i, 30, 1980))).ToArray();
        var idx = Index(clips);
        int Count(double eraWeight)
        {
            int era = 0;
            for (int i = 0; i < 400; i++)
            {
                var plan = new BreakPlanner(idx, new Random(i)).Build(new BreakRequest { Seconds = 30, Decade = 1990, Bumps = false, EraWeight = eraWeight });
                if (plan.Clips[0].Decade == 1990) era++;
            }
            return era;
        }
        int plain = Count(1);
        int weighted = Count(25);
        Assert.InRange(plain, 140, 260);       // no preference: about half
        Assert.True(weighted > 360);          // 25x weight: about 96 percent
    }

    [Fact]
    public void ClipWeight_MakesHeavyClipsPlayMoreOften()
    {
        var idx = Index(Spot("heavy", 30, null, null, 20), Spot("a"), Spot("b"), Spot("c"), Spot("d"));
        int heavy = 0;
        for (int i = 0; i < 400; i++)
        {
            var plan = new BreakPlanner(idx, new Random(i)).Build(new BreakRequest { Seconds = 30, Bumps = false });
            if (plan.Clips[0].ItemId == "heavy") heavy++;
        }
        Assert.True(heavy > 280);     // 20 of 24 shares is about 83 percent; uniform would be 20 percent
    }

    [Fact]
    public void EqualWeights_KeepTheV14RandomDraw()
    {
        var idx = Index(Enumerable.Range(1, 6).Select(i => Spot("c" + i)).ToArray());
        for (int seed = 0; seed < 20; seed++)
        {
            var a = new BreakPlanner(idx, new Random(seed)).Build(new BreakRequest { Seconds = 90, Bumps = false });
            var b = new BreakPlanner(idx, new Random(seed)).Build(new BreakRequest { Seconds = 90, Bumps = false, EraWeight = 1.0, PreferKeywords = null });
            Assert.Equal(a.ItemIds, b.ItemIds);
        }
    }

    [Theory]
    [InlineData("weight:3", 3.0)]
    [InlineData("Weight-2.5", 2.5)]
    [InlineData("weight_4", 4.0)]
    [InlineData("weight=100", 10.0)]
    [InlineData("weight:0", 0.1)]
    public void WeightParser_ReadsTagsAndClampsTheRange(string tag, double expected)
    {
        Assert.Equal(expected, FillerWeightParser.Parse(new[] { "other", tag }, "Spot"), 3);
    }

    [Fact]
    public void WeightParser_FallsBackToTheTitle_AndThenToOne()
    {
        Assert.Equal(2.0, FillerWeightParser.Parse(null, "Coke Spot [weight 2]"), 3);
        Assert.Equal(1.0, FillerWeightParser.Parse(new[] { "retro" }, "Coke Spot"), 3);
        Assert.Equal(1.0, FillerWeightParser.Parse(null, null), 3);
        Assert.Equal(1.0, FillerWeightParser.Parse(new[] { "overweight" }, "x"), 3);
    }

    [Fact]
    public void SeasonalKeywords_PickMatchingCommercialsFirst_AndFallBackWhenNoneMatch()
    {
        var clips = new List<FillerClip> { Spot("x1", 30, null, "Christmas Toys"), Spot("x2", 30, null, "Xmas Candy"), Spot("x3", 30, null, "Merry Christmas Bank") };
        clips.AddRange(Enumerable.Range(1, 10).Select(i => Spot("n" + i, 30, null, "Regular " + i)));
        var idx = Index(clips.ToArray());

        for (int seed = 0; seed < 10; seed++)
        {
            var plan = new BreakPlanner(idx, new Random(seed)).Build(new BreakRequest { Seconds = 90, Bumps = false, PreferKeywords = new[] { "christmas", "xmas" } });
            Assert.Equal(3, plan.Clips.Count);
            Assert.All(plan.Clips, c => Assert.StartsWith("x", c.ItemId));
        }

        // No matching clip at all (Halloween): the normal pool plays, the break is still full.
        var none = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 90, Bumps = false, PreferKeywords = new[] { "halloween" } });
        Assert.Equal(3, none.Clips.Count);
    }

    [Fact]
    public void SeasonalPicker_PrefersSeasonalBumpers_ButNeverReturnsNothingWhenSomethingExists()
    {
        var bumpers = Index(
            new FillerClip { ItemId = "b1", Name = "Christmas Now Back", FilePath = "/f/christmas_now_back.mp4", Type = FillerClipType.PostBump, DurationSeconds = 5 },
            new FillerClip { ItemId = "b2", Name = "Now Back", FilePath = "/f/now_back.mp4", Type = FillerClipType.PostBump, DurationSeconds = 5 });
        for (int seed = 0; seed < 8; seed++)
        {
            var pick = SeasonalFillerPicker.Pick(bumpers, new[] { "christmas" }, null, i => BumperSelector.SelectBumperIn(i, null!, null, null, new Random(seed)));
            Assert.Equal("b1", pick.Clip!.ItemId);
        }
        var plain = Index(new FillerClip { ItemId = "b2", Name = "Now Back", FilePath = "/f/now_back.mp4", Type = FillerClipType.PostBump, DurationSeconds = 5 });
        var fallback = SeasonalFillerPicker.Pick(plain, new[] { "christmas" }, null, i => BumperSelector.SelectBumperIn(i, null!, null, null, new Random(1)));
        Assert.Equal("b2", fallback.Clip!.ItemId);
    }

    [Fact]
    public void BumperCooldown_AvoidsTheLastBumper_AndRelaxesWhenThereIsOnlyOne()
    {
        var two = Index(
            new FillerClip { ItemId = "b1", Name = "Back A", FilePath = "/f/a.mp4", Type = FillerClipType.PostBump, DurationSeconds = 5 },
            new FillerClip { ItemId = "b2", Name = "Back B", FilePath = "/f/b.mp4", Type = FillerClipType.PostBump, DurationSeconds = 5 });
        var cool = new ScheduleCooldownTracker(1, 0);
        string? last = null;
        for (int i = 0; i < 10; i++)
        {
            var pick = SeasonalFillerPicker.Pick(two, null, cool, idx => BumperSelector.SelectBumperIn(idx, null!, null, null, new Random(i)));
            Assert.NotEqual(last, pick.Clip!.ItemId);
            last = pick.Clip.ItemId;
            cool.MarkServed(new[] { last });
        }
        var one = Index(new FillerClip { ItemId = "b1", Name = "Back A", FilePath = "/f/a.mp4", Type = FillerClipType.PostBump, DurationSeconds = 5 });
        cool.MarkServed(new[] { "b1" });
        Assert.Equal("b1", SeasonalFillerPicker.Pick(one, null, cool, idx => BumperSelector.SelectBumperIn(idx, null!, null, null, new Random(1))).Clip!.ItemId);
    }

    [Fact]
    public void SlotPlanner_UsesSeasonalIdents_WhenTheHolidayIsOn()
    {
        var idx = Index(
            new FillerClip { ItemId = "i1", Name = "Christmas Ident", FilePath = "/f/christmas_id.mp4", Type = FillerClipType.StationId, DurationSeconds = 5 },
            new FillerClip { ItemId = "i2", Name = "Plain Ident", FilePath = "/f/plain_id.mp4", Type = FillerClipType.StationId, DurationSeconds = 5 });
        var provider = VirtualChannelScheduler.FromSlotPlanner(idx);
        var holiday = Channel();
        holiday.BreakContext = new FillerBreakContext { SeasonalKeywords = new[] { "christmas" } };
        for (int key = 0; key < 20; key++)
        {
            Assert.Equal("i1", provider(holiday, key, FillerKind.Ident).ItemId);
        }
        var normal = Channel();
        var seen = Enumerable.Range(0, 40).Select(k => provider(normal, k, FillerKind.Ident).ItemId).Distinct().ToList();
        Assert.Equal(2, seen.Count);
    }
}
