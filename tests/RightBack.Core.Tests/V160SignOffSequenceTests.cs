using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class V160SignOffSequenceTests
{
    private static FillerClip Clip(string id, string name, FillerClipType type, double seconds, string? channel = null)
        => new FillerClip { ItemId = id, Name = name, FilePath = "/f/" + id + ".mp4", Type = type, DurationSeconds = seconds, Channel = channel };

    private static InMemoryFillerIndex Index(params FillerClip[] clips)
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(clips);
        return idx;
    }

    // ---------------- parser ----------------

    [Fact]
    public void Parser_ReadsBuiltInNames_AndLoopsTheLastStep()
    {
        var steps = SignOffSequenceParser.Parse(new[] { "station-id", " National Anthem ", "color-bars" });
        Assert.Equal(3, steps.Count);
        Assert.Equal(SignOffStepKind.StationId, steps[0].Kind);
        Assert.Equal(SignOffStepKind.Anthem, steps[1].Kind);
        Assert.Equal(SignOffStepKind.TestPattern, steps[2].Kind);
        Assert.False(steps[0].Loops);
        Assert.False(steps[1].Loops);
        Assert.True(steps[2].Loops);
    }

    [Fact]
    public void Parser_TreatsOtherTextAsKeywords_AndSkipsBlanks()
    {
        var steps = SignOffSequenceParser.Parse(new[] { "", "  ", "Closing Prayer | Star Spangled, Taps" });
        Assert.Single(steps);
        Assert.Equal(SignOffStepKind.Keywords, steps[0].Kind);
        Assert.Equal(new[] { "closing prayer", "star spangled", "taps" }, steps[0].Keywords);
        Assert.True(steps[0].Loops);
        Assert.Empty(SignOffSequenceParser.Parse(null));
        Assert.Empty(SignOffSequenceParser.Parse(new[] { " " }));
    }

    [Fact]
    public void Parser_CapsTheNumberOfSteps_AndSplitsTextBoxes()
    {
        var many = Enumerable.Range(1, 20).Select(i => "step" + i);
        Assert.Equal(SignOffSequenceParser.MaxSteps, SignOffSequenceParser.Parse(many).Count);
        Assert.Equal(new[] { "station-id", "anthem", "bars" }, SignOffSequenceParser.SplitText("station-id -> anthem\r\n bars ;"));
    }

    // ---------------- clip picking ----------------

    [Fact]
    public void Selector_FindsClipsByRole_AndByKeyword()
    {
        var idx = Index(
            Clip("id1", "WNBC station id", FillerClipType.StationId, 8),
            Clip("an1", "Anthem 1982", FillerClipType.SignOff, 90),
            Clip("pt1", "Test pattern", FillerClipType.OffAir, 30),
            Clip("ad1", "Cereal ad", FillerClipType.Commercial, 30));
        var ch = V150TestKit.Channel();
        Assert.Equal("id1", SignOffStepSelector.Select(idx, ch, SignOffSequenceParser.ParseStep("station-id"), 1)!.ItemId);
        Assert.Equal("an1", SignOffStepSelector.Select(idx, ch, SignOffSequenceParser.ParseStep("anthem"), 1)!.ItemId);
        Assert.Equal("pt1", SignOffStepSelector.Select(idx, ch, SignOffSequenceParser.ParseStep("color-bars"), 1)!.ItemId);
        Assert.Equal("ad1", SignOffStepSelector.Select(idx, ch, SignOffSequenceParser.ParseStep("cereal"), 1)!.ItemId);
        Assert.Null(SignOffStepSelector.Select(idx, ch, SignOffSequenceParser.ParseStep("goodnight prayer"), 1));
    }

    [Fact]
    public void Selector_PrefersTheChannelStation_AndIsDeterministic()
    {
        var idx = Index(
            Clip("a", "Anthem generic", FillerClipType.SignOff, 60),
            Clip("b", "Anthem wnbc", FillerClipType.SignOff, 60, "wnbc"),
            Clip("c", "Anthem wcbs", FillerClipType.SignOff, 60, "wcbs"));
        var ch = V150TestKit.Channel();
        ch.StationAlias = "wnbc";
        var step = SignOffSequenceParser.ParseStep("anthem");
        for (int key = 0; key < 10; key++)
        {
            Assert.Equal("b", SignOffStepSelector.Select(idx, ch, step, key)!.ItemId);
        }
        ch.StationAlias = null;
        Assert.Equal(SignOffStepSelector.Select(idx, ch, step, 4)!.ItemId, SignOffStepSelector.Select(idx, ch, step, 4)!.ItemId);
    }

    // ---------------- scheduler ----------------

    private static readonly DateTime Day = new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static VirtualChannelDefinition SignOffChannel(params string[] steps)
    {
        var ch = V150TestKit.Channel("so");
        ch.SignOffStartHour = 1;   // 01:00 local (UTC-5) = 06:00 UTC
        ch.SignOffEndHour = 5;     // 05:00 local = 10:00 UTC
        if (steps.Length > 0) ch.SignOffSequence = steps.ToList();
        return ch;
    }

    private static SignOffStepProvider Steps(double idSeconds = 10, double anthemSeconds = 60, double barsSeconds = 120, bool bars = true, bool anthem = true, bool id = true)
    {
        return (channel, key, step) =>
        {
            switch (step.Kind)
            {
                case SignOffStepKind.StationId: return id ? Clip("id", "Station ID", FillerClipType.StationId, idSeconds) : null!;
                case SignOffStepKind.Anthem: return anthem ? Clip("anthem", "Anthem", FillerClipType.SignOff, anthemSeconds) : null!;
                case SignOffStepKind.TestPattern: return bars ? Clip("bars", "Color bars", FillerClipType.OffAir, barsSeconds) : null!;
                default: return null!;
            }
        };
    }

    private static List<LiveTvContentItem> Library() => new List<LiveTvContentItem>
    {
        V150TestKit.Ep("a", "Alpha", 1, 1), V150TestKit.Ep("b", "Beta", 1, 1), V150TestKit.Ep("c", "Gamma", 1, 1)
    };

    private static List<BroadcastProgram> Build(VirtualChannelDefinition ch, SignOffStepProvider? steps, FillerSlotProvider? slot = null, DateTime? from = null, TimeZoneInfo? zone = null)
    {
        var scheduler = new VirtualChannelScheduler(V150TestKit.Commercials(30), slot, zone ?? V150TestKit.Est, null, steps);
        var start = from ?? Day;
        return scheduler.BuildSchedule(ch, Library(), start, start.AddHours(14));
    }

    [Fact]
    public void IntroClipsPlayOnceInOrder_ThenTheFinalClipLoopsUntilSignOn()
    {
        var ch = SignOffChannel("station-id", "anthem", "color-bars");
        var schedule = Build(ch, Steps());
        var signOff = schedule.Where(p => p.IsSignOff).ToList();
        Assert.NotEmpty(signOff);
        var segs = signOff.SelectMany(p => p.Segments).ToList();

        // Intro: station id (step 0), then anthem (step 1), exactly once.
        Assert.Equal(new[] { "id", "anthem" }, segs.Take(2).Select(s => s.ItemId));
        Assert.Equal(new[] { 0, 1 }, segs.Take(2).Select(s => s.SignOffStep));
        Assert.Single(segs, s => s.ItemId == "id");
        Assert.Single(segs, s => s.ItemId == "anthem");
        Assert.All(segs.Skip(2), s => { Assert.Equal("bars", s.ItemId); Assert.Equal(2, s.SignOffStep); Assert.True(s.IsSignOffLoop); });
        Assert.True(segs.Count(s => s.IsSignOffLoop) > 10);

        // The loop runs right up to sign-on (05:00 local = 10:00 UTC) and the show resumes then.
        var sign = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(sign, signOff.Last().EndUtc);
        var after = schedule.First(p => !p.IsSignOff && p.StartUtc >= sign);
        Assert.Equal(sign, after.StartUtc);
        Assert.False(after.IsSignOff);
    }

    [Fact]
    public void SignOffPrograms_AreContiguous_AndTheSignOffStartsInsideTheWindow()
    {
        var ch = SignOffChannel("station-id", "anthem", "color-bars");
        var schedule = Build(ch, Steps());
        var windowStart = new DateTime(2026, 12, 19, 6, 0, 0, DateTimeKind.Utc);
        var first = schedule.First(p => p.IsSignOff);
        Assert.True(first.StartUtc >= windowStart);
        Assert.True(first.StartUtc < windowStart.AddMinutes(30));
        for (int i = 1; i < schedule.Count; i++)
        {
            Assert.Equal(schedule[i - 1].EndUtc, schedule[i].StartUtc);
        }
        foreach (var p in schedule.Where(p => p.IsSignOff))
        {
            Assert.Equal(p.TotalDurationSeconds, p.Segments.Sum(s => s.DurationSeconds), 3);
            Assert.True(p.Segments.Count <= 241);
        }
    }

    [Fact]
    public void TheLastLoopClipIsTrimmedToTheSignOnTime()
    {
        var ch = SignOffChannel("anthem", "color-bars");
        var schedule = Build(ch, Steps(barsSeconds: 700));
        var lastSeg = schedule.Where(p => p.IsSignOff).SelectMany(p => p.Segments).Last();
        Assert.True(lastSeg.DurationSeconds <= 700);
        var end = schedule.Where(p => p.IsSignOff).Last().EndUtc;
        Assert.Equal(new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc), end);
    }

    [Fact]
    public void NoSequence_BehavesExactlyLikeV130()
    {
        var plain = SignOffChannel();
        var withProvider = Build(plain, Steps());
        var withoutProvider = Build(plain, null);
        Assert.Equal(Describe(withoutProvider), Describe(withProvider));
        Assert.DoesNotContain(withProvider, p => p.IsSignOff);
        Assert.Empty(plain.SignOffSequence ?? new List<string>());
        Assert.False(plain.HasSignOffSequence);
    }

    [Fact]
    public void V130SingleClipSignOff_StillPlaysOnceAtTheStartOfTheWindow()
    {
        var ch = SignOffChannel();
        int calls = 0;
        FillerSlotProvider slot = (channel, key, kind) =>
        {
            if (kind != FillerKind.SignOff) return null!;
            calls++;
            return Clip("so1", "Sign off", FillerClipType.SignOff, 40);
        };
        var schedule = Build(ch, Steps(), slot);
        var withSignOffClip = schedule.Where(p => p.Segments.Any(s => s.ItemId == "so1")).ToList();
        Assert.Single(withSignOffClip);
        Assert.False(withSignOffClip[0].IsSignOff);
        Assert.True(calls >= 1);
    }

    [Fact]
    public void SequenceWithNoClipsInTheLibrary_FallsBackToV130()
    {
        var ch = SignOffChannel("station-id", "anthem", "color-bars");
        var nothing = Build(ch, (c, k, s) => null!);
        var baseline = Build(SignOffChannel(), null);
        Assert.Equal(Describe(baseline), Describe(nothing));
    }

    [Fact]
    public void MissingFinalClip_PlaysTheIntroOnce_ThenNormalProgramsContinue()
    {
        var ch = SignOffChannel("station-id", "anthem", "color-bars");
        var schedule = Build(ch, Steps(bars: false));
        var signOff = schedule.Where(p => p.IsSignOff).ToList();
        Assert.Single(signOff);
        Assert.Equal(new[] { "id", "anthem" }, signOff[0].Segments.Select(s => s.ItemId));
        Assert.DoesNotContain(signOff[0].Segments, s => s.IsSignOffLoop);
        int at = schedule.IndexOf(signOff[0]);
        Assert.False(schedule[at + 1].IsSignOff);
        Assert.Equal(1, schedule.Count(p => p.IsSignOff));
    }

    [Fact]
    public void MissingIntroSteps_AreSkipped()
    {
        var ch = SignOffChannel("station-id", "anthem", "color-bars");
        var schedule = Build(ch, Steps(id: false));
        var segs = schedule.Where(p => p.IsSignOff).SelectMany(p => p.Segments).ToList();
        Assert.Equal("anthem", segs[0].ItemId);
        Assert.Equal(1, segs[0].SignOffStep);
        Assert.DoesNotContain(segs, s => s.ItemId == "id");
    }

    [Fact]
    public void SingleStepSequence_JustLoops()
    {
        var ch = SignOffChannel("color-bars");
        var segs = Build(ch, Steps()).Where(p => p.IsSignOff).SelectMany(p => p.Segments).ToList();
        Assert.All(segs, s => Assert.Equal("bars", s.ItemId));
        Assert.True(segs.Count > 10);
    }

    [Fact]
    public void WindowAlreadyOnAtMidnightUtc_SkipsTheIntro_AndLoopsToTheEnd()
    {
        var ch = V150TestKit.Channel("midnight");
        ch.SignOffStartHour = 22;
        ch.SignOffEndHour = 4;
        ch.SignOffSequence = new List<string> { "station-id", "anthem", "color-bars" };
        var schedule = Build(ch, Steps(), null, Day, TimeZoneInfo.Utc);
        var first = schedule[0];
        Assert.True(first.IsSignOff);
        Assert.True(first.StartUtc <= Day);
        Assert.True(first.EndUtc > Day);
        Assert.All(schedule.Where(p => p.IsSignOff && p.StartUtc >= Day && p.StartUtc < Day.AddHours(4)).SelectMany(p => p.Segments), s => Assert.True(s.IsSignOffLoop));
        Assert.Equal(Day.AddHours(4), schedule.Where(p => p.IsSignOff && p.StartUtc < Day.AddHours(4)).Last().EndUtc);
    }

    [Fact]
    public void LivePlan_InsideTheLoop_SeeksIntoTheLoopClip()
    {
        var ch = SignOffChannel("anthem", "color-bars");
        var scheduler = new VirtualChannelScheduler(V150TestKit.Commercials(30), null, V150TestKit.Est, null, Steps());
        var now = new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);
        var plan = scheduler.GetCurrentPlaybackPlan(ch, Library(), now);
        Assert.NotNull(plan.CurrentSegment);
        Assert.Equal("bars", plan.CurrentSegment.ItemId);
        Assert.True(plan.CurrentProgram.IsSignOff);
        Assert.InRange(plan.SeekSeconds, 0, 120);
        Assert.True(plan.Queue.Count > 5);

        var state = ChannelLiveStateCalculator.Compute(scheduler.BuildSchedule(ch, Library(), now.AddSeconds(-1), now.AddHours(1)), now);
        Assert.Equal(PlaybackSegmentKind.SignOff, state!.SegmentKind);
    }

    [Fact]
    public void ChannelsWithoutASignOffWindow_IgnoreTheSequence()
    {
        var ch = V150TestKit.Channel("nowindow");
        ch.SignOffSequence = new List<string> { "anthem" };
        Assert.False(ch.HasSignOffSequence);
        Assert.DoesNotContain(Build(ch, Steps()), p => p.IsSignOff);
    }

    private static string Describe(IEnumerable<BroadcastProgram> programs)
        => string.Join(";", programs.Select(p => p.ProgramItemId + "@" + p.StartUtc.ToString("HHmmss") + "+" + p.TotalDurationSeconds.ToString("0.###") + "/" + p.Segments.Count));
}
