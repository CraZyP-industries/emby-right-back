using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class V160LiveStateTests
{
    private static readonly DateTime Start = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Utc);

    private static BroadcastSegment Content(double at, double len) => new BroadcastSegment { Kind = SegmentKind.Content, ItemId = "e", MediaPath = "/m/e.mkv", DurationSeconds = len, ChannelStartOffsetSeconds = at, StartOffsetSeconds = at };

    private static BroadcastSegment Filler(double at, double len, FillerKind role) => new BroadcastSegment { Kind = SegmentKind.Filler, ItemId = "f" + at, MediaPath = "/f.mp4", DurationSeconds = len, ChannelStartOffsetSeconds = at, Role = role };

    /// <summary>
    /// 0-600 show | 600-610 bumper out | 610-670 two commercials | 670-680 bumper in | 680-1300 show | 1300-1330 pad (30 min slot ends at 1800 with ident-free pad).
    /// </summary>
    private static BroadcastProgram BreakProgram(DateTime start, string title = "Rugrats")
    {
        var p = new BroadcastProgram
        {
            ProgramItemId = "e1", Title = "Ep", SeriesName = title, EpisodeTitle = "Ep", StartUtc = start, DaypartName = "Saturday Morning"
        };
        p.Segments.Add(Content(0, 600));
        p.Segments.Add(Filler(600, 10, FillerKind.BumperOut));
        p.Segments.Add(Filler(610, 30, FillerKind.Commercial));
        p.Segments.Add(Filler(640, 30, FillerKind.Commercial));
        p.Segments.Add(Filler(670, 10, FillerKind.BumperIn));
        p.Segments.Add(Content(680, 620));
        p.Segments.Add(Filler(1300, 30, FillerKind.Commercial));
        p.TotalDurationSeconds = 1330;
        p.EndUtc = start.AddSeconds(1330);
        return p;
    }

    private static List<BroadcastProgram> Day()
    {
        var a = BreakProgram(Start, "Rugrats");
        var b = BreakProgram(a.EndUtc, "Doug");
        return new List<BroadcastProgram> { a, b };
    }

    private static ChannelLiveState At(double seconds, List<BroadcastProgram>? schedule = null)
    {
        var state = ChannelLiveStateCalculator.Compute(schedule ?? Day(), Start.AddSeconds(seconds));
        Assert.NotNull(state);
        return state!;
    }

    [Fact]
    public void DuringTheShow_CountsDownToTheNextBreak()
    {
        var s = At(100);
        Assert.Equal(PlaybackSegmentKind.Program, s.SegmentKind);
        Assert.False(s.IsInCommercialBreak);
        Assert.Equal(500, s.SecondsUntilNextBreak);
        Assert.Null(s.BreakSecondsRemaining);
        Assert.Equal(1230, s.ProgramSecondsRemaining);
        Assert.Equal("Next Break in 8:20", s.StatusText);
    }

    [Fact]
    public void BumperOut_StartsTheBreak_AndCountsDownToTheShow()
    {
        var s = At(602.5);
        Assert.Equal(PlaybackSegmentKind.BumperOut, s.SegmentKind);
        Assert.True(s.IsInCommercialBreak);
        Assert.Null(s.SecondsUntilNextBreak);
        Assert.Equal(78, s.BreakSecondsRemaining); // 680 - 602.5 = 77.5, rounded up
        Assert.Equal("Commercial Break \u00b7 Back in 1:18", s.StatusText);
    }

    [Fact]
    public void CommercialBreak_ReportsHowLongUntilTheShowReturns()
    {
        var s = At(635);
        Assert.Equal(PlaybackSegmentKind.CommercialBreak, s.SegmentKind);
        Assert.True(s.IsInCommercialBreak);
        Assert.Equal(45, s.BreakSecondsRemaining);
        Assert.Equal("Commercial Break \u00b7 Back in 0:45", s.StatusText);
    }

    [Fact]
    public void BumperIn_IsStillPartOfTheBreak()
    {
        var s = At(675);
        Assert.Equal(PlaybackSegmentKind.BumperIn, s.SegmentKind);
        Assert.True(s.IsInCommercialBreak);
        Assert.Equal(5, s.BreakSecondsRemaining);
    }

    [Fact]
    public void AfterTheLastBreak_NoMoreBreaksAreAnnounced()
    {
        var s = At(700);
        Assert.Equal(PlaybackSegmentKind.Program, s.SegmentKind);
        Assert.Null(s.SecondsUntilNextBreak);
        Assert.Null(s.StatusText);
    }

    [Fact]
    public void TrailingPad_IsUpNext_AndNamesTheNextProgram()
    {
        var s = At(1310);
        Assert.Equal(PlaybackSegmentKind.UpNext, s.SegmentKind);
        Assert.False(s.IsInCommercialBreak);
        Assert.Equal("Doug", s.UpNextTitle);
        Assert.Equal(Start.AddSeconds(1330), s.UpNextStartUtc);
        Assert.Equal(20, s.ProgramSecondsRemaining);
        Assert.Equal("Up Next: Doug", s.StatusText);
    }

    [Fact]
    public void ProgressPercent_FollowsTheWallClock()
    {
        Assert.Equal(0.0, At(0).ProgressPercent);
        Assert.Equal(50.0, At(665).ProgressPercent);
        Assert.InRange(At(1329).ProgressPercent, 99.9, 100.0);
    }

    [Fact]
    public void BoundaryInstants_BelongToTheNewSegment_AndTheNextProgram()
    {
        Assert.Equal(PlaybackSegmentKind.BumperOut, At(600).SegmentKind);
        Assert.Equal(PlaybackSegmentKind.Program, At(680).SegmentKind);
        var next = At(1330);
        Assert.Equal("Doug", next.ProgramTitle);
        Assert.Equal(PlaybackSegmentKind.Program, next.SegmentKind);
    }

    [Fact]
    public void NothingOnTheAir_GivesNull()
    {
        Assert.Null(ChannelLiveStateCalculator.Compute(Day(), Start.AddHours(-1)));
        Assert.Null(ChannelLiveStateCalculator.Compute(Day(), Start.AddHours(5)));
        Assert.Null(ChannelLiveStateCalculator.Compute(new List<BroadcastProgram>(), Start));
        Assert.Null(ChannelLiveStateCalculator.Compute(null, Start));
    }

    [Fact]
    public void Marathon_Daypart_AndHoliday_AreReported()
    {
        var schedule = Day();
        schedule[0].MarathonIndex = 2;
        schedule[0].MarathonSize = 3;
        schedule[0].DaypartName = "Nick at Nite";
        schedule[0].ActiveHoliday = "Christmas";
        var s = At(10, schedule);
        Assert.True(s.IsMarathon);
        Assert.Equal(2, s.MarathonEpisodeIndex);
        Assert.Equal(3, s.MarathonBlockSize);
        Assert.Equal("Nick at Nite", s.ActiveDaypart);
        Assert.Equal("Christmas", s.ActiveHoliday);
        Assert.Equal("Nick at Nite \u00b7 Marathon 2/3", s.BadgeText);
    }

    [Fact]
    public void NoMarathon_MeansZeroes_AndBadgeFallsBackToHolidayThenDaypart()
    {
        var schedule = Day();
        var s = At(10, schedule);
        Assert.False(s.IsMarathon);
        Assert.Equal(0, s.MarathonEpisodeIndex);
        Assert.Equal(0, s.MarathonBlockSize);
        Assert.Equal("Saturday Morning", s.BadgeText);
        schedule[0].ActiveHoliday = "Halloween";
        Assert.Equal("Halloween", At(10, schedule).BadgeText);
    }

    [Fact]
    public void LeadingFiller_IsAnIdent_UnlessItIsASignOffClip()
    {
        var p = new BroadcastProgram { ProgramItemId = "e", Title = "Show", StartUtc = Start, EndUtc = Start.AddSeconds(630) };
        p.Segments.Add(Filler(0, 10, FillerKind.Ident));
        p.Segments.Add(Content(10, 620));
        p.TotalDurationSeconds = 630;
        var s = ChannelLiveStateCalculator.Compute(new[] { p }, Start.AddSeconds(5))!;
        Assert.Equal(PlaybackSegmentKind.Ident, s.SegmentKind);
        Assert.Equal(PlaybackSegmentKind.Program, ChannelLiveStateCalculator.Compute(new[] { p }, Start.AddSeconds(50))!.SegmentKind);

        p.Segments[0].Role = FillerKind.SignOff;
        Assert.Equal(PlaybackSegmentKind.SignOff, ChannelLiveStateCalculator.Compute(new[] { p }, Start.AddSeconds(5))!.SegmentKind);
    }

    [Fact]
    public void SignOffProgram_IsSignOff_WithNoBreakNumbers()
    {
        var p = new BroadcastProgram { ProgramItemId = "signoff:c", Title = "Sign Off", IsSignOff = true, StartUtc = Start, EndUtc = Start.AddSeconds(120) };
        p.Segments.Add(new BroadcastSegment { Kind = SegmentKind.Filler, DurationSeconds = 60, ChannelStartOffsetSeconds = 0, SignOffStep = 0 });
        p.Segments.Add(new BroadcastSegment { Kind = SegmentKind.Filler, DurationSeconds = 60, ChannelStartOffsetSeconds = 60, SignOffStep = 1, IsSignOffLoop = true });
        var s = ChannelLiveStateCalculator.Compute(new[] { p }, Start.AddSeconds(70))!;
        Assert.Equal(PlaybackSegmentKind.SignOff, s.SegmentKind);
        Assert.False(s.IsInCommercialBreak);
        Assert.Null(s.SecondsUntilNextBreak);
        Assert.Null(s.BreakSecondsRemaining);
        Assert.Equal("Off the air", s.StatusText);
    }

    [Fact]
    public void GenericBump_IsOutBeforeTheCommercials_AndInAfterThem()
    {
        var p = new BroadcastProgram { ProgramItemId = "e", Title = "Show", StartUtc = Start, EndUtc = Start.AddSeconds(1000) };
        p.Segments.Add(Content(0, 400));
        p.Segments.Add(Filler(400, 10, FillerKind.Bump));
        p.Segments.Add(Filler(410, 30, FillerKind.Commercial));
        p.Segments.Add(Filler(440, 10, FillerKind.Bump));
        p.Segments.Add(Content(450, 550));
        Assert.Equal(PlaybackSegmentKind.BumperOut, ChannelLiveStateCalculator.Classify(p, 1));
        Assert.Equal(PlaybackSegmentKind.CommercialBreak, ChannelLiveStateCalculator.Classify(p, 2));
        Assert.Equal(PlaybackSegmentKind.BumperIn, ChannelLiveStateCalculator.Classify(p, 3));
    }

    [Fact]
    public void Clock_FormatsMinutesAndHours()
    {
        Assert.Equal("0:00", ChannelLiveStateCalculator.Clock(0));
        Assert.Equal("0:45", ChannelLiveStateCalculator.Clock(45));
        Assert.Equal("4:12", ChannelLiveStateCalculator.Clock(252));
        Assert.Equal("1:05:00", ChannelLiveStateCalculator.Clock(3900));
        Assert.Equal("0:00", ChannelLiveStateCalculator.Clock(-5));
    }

    [Fact]
    public void WithTheRealScheduler_BreaksAreFoundAndTheResultIsRepeatable()
    {
        var ch = V150TestKit.Channel("live");
        var items = new[] { V150TestKit.Ep("e1", "Show", 1, 1, "Ep", 1320, 440, 880), V150TestKit.Ep("e2", "Other", 1, 1, "Ep", 1320, 440, 880) };
        var scheduler = V150TestKit.Scheduler(V150TestKit.Commercials(30));
        var from = V150TestKit.DayStartUtc.AddHours(3);
        var schedule = scheduler.BuildSchedule(ch, items, from, from.AddHours(3));
        var first = schedule[0];
        var breakSeg = first.Segments.First(s => s.Kind == SegmentKind.Filler);
        var inside = first.StartUtc.AddSeconds(breakSeg.ChannelStartOffsetSeconds + 5);

        var a = ChannelLiveStateCalculator.Compute(schedule, inside)!;
        var b = ChannelLiveStateCalculator.Compute(scheduler.BuildSchedule(ch, items, from, from.AddHours(3)), inside)!;
        Assert.True(a.IsInCommercialBreak);
        Assert.Equal(PlaybackSegmentKind.CommercialBreak, a.SegmentKind);
        Assert.NotNull(a.BreakSecondsRemaining);
        Assert.InRange(a.BreakSecondsRemaining!.Value, 1, 120);
        Assert.Equal(a.SegmentKind, b.SegmentKind);
        Assert.Equal(a.BreakSecondsRemaining, b.BreakSecondsRemaining);

        var early = ChannelLiveStateCalculator.Compute(schedule, first.StartUtc.AddSeconds(60))!;
        Assert.Equal(PlaybackSegmentKind.Program, early.SegmentKind);
        Assert.Equal(380, early.SecondsUntilNextBreak);
    }

    [Fact]
    public void TopShelfDto_KeepsEveryOldField_AndAddsTheNewOnes()
    {
        var root = FindRepoRoot();
        var src = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));
        int start = src.IndexOf("class ClientTopShelfItemDto", StringComparison.Ordinal);
        int end = src.IndexOf("class ClientTopShelfResponse", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        var dto = src.Substring(start, end - start);
        foreach (var old in new[] { "ChannelNumber", "ChannelName", "SourceId", "IsLocal", "IsWbrbVirtual", "LogoUrl", "StreamUrl", "ProgramTitle", "ProgramSubTitle", "ProgramDescription", "StartUtc", "EndUtc", "ProgressPercent", "ArtworkUrl", "DeepLink" })
        {
            Assert.Contains(" " + old + " { get; set; }", dto);
        }
        foreach (var added in new[] { "PlaybackSegmentKind", "IsInCommercialBreak", "SecondsUntilNextBreak", "BreakSecondsRemaining", "ProgramSecondsRemaining", "ActiveDaypart", "ActiveHoliday", "MarathonEpisodeIndex", "MarathonBlockSize", "UpNextTitle", "UpNextStartUtc" })
        {
            Assert.Contains(" " + added + " { get; set; }", dto);
        }
        // /Client/Lineup keeps its old shape too.
        int ls = src.IndexOf("class ClientChannelDto", StringComparison.Ordinal);
        int le = src.IndexOf("class ClientLineupResponse", StringComparison.Ordinal);
        var lineup = src.Substring(ls, le - ls);
        foreach (var old in new[] { "Number", "Name", "Group", "Tier", "HlsPath", "CrtStreamPath", "ActiveDaypart", "ActiveHoliday", "MarathonBlockSize", "ClockAlignMinutes", "CurrentProgram", "NextProgram" })
        {
            Assert.Contains(" " + old + " { get; set; }", lineup);
        }
        Assert.Contains("PlaybackSegmentKind", lineup);
    }

    internal static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
