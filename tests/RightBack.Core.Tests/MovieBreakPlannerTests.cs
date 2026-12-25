using RightBack.Core.Detection;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class MovieBreakPlannerTests
{
    private static BreakMark Cand(double seconds, double confidence) =>
        new BreakMark { StartPositionTicks = (long)Math.Round(seconds * ChapterEntry.TicksPerSecond), Confidence = confidence };

    private static MovieBreakOptions EvenGrid(double intervalSeconds) => new MovieBreakOptions
    {
        MovieFirstActSeconds = intervalSeconds,
        MovieBreakIntervalSeconds = intervalSeconds,
        MovieLateActIntervalSeconds = 0,
        MovieLateActWindowSeconds = 0
    };

    [Fact]
    public void DefaultSpacing_LongerFirstAct_ThenTighterInterval()
    {
        var breaks = new MovieBreakPlanner().Plan(7200, new List<BreakMark>());
        Assert.Equal(1080.0, breaks[0].StartSeconds, 3);
        Assert.Equal(660.0, breaks[1].StartSeconds - breaks[0].StartSeconds, 3);
        Assert.All(breaks, b => Assert.Equal(MovieBreak.FallbackReason, b.Reason));
        Assert.All(breaks, b => Assert.True(b.StartSeconds >= 1080 && b.StartSeconds <= 7110));
    }

    [Fact]
    public void ConfigurableInterval_IsUsed()
    {
        var breaks = new MovieBreakPlanner(EvenGrid(1200)).Plan(7200, null!);
        Assert.Equal(new[] { 1200.0, 2400, 3600, 4800, 6000 }, breaks.Select(b => b.StartSeconds));
    }

    [Fact]
    public void Snaps_ToHighestScoringCandidate_WithinWindow()
    {
        var candidates = new List<BreakMark> { Cand(1090, 0.5), Cand(1140, 0.9), Cand(1110, 0.7) };
        var breaks = new MovieBreakPlanner().Plan(3600, candidates);
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1140, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.SnappedReason, first.Reason);
        Assert.Equal(0.9, first.Confidence);
    }

    [Fact]
    public void Candidate_OutsideWindow_IsNotUsed()
    {
        var candidates = new List<BreakMark> { Cand(1280, 0.9) }; // 200 s away > 120
        var breaks = new MovieBreakPlanner().Plan(3600, candidates);
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1080, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.FallbackReason, first.Reason);
    }

    [Fact]
    public void FallsBack_WhenNoFadeNearTarget_ButSnapsOthers()
    {
        var candidates = new List<BreakMark> { Cand(1750, 0.8) };
        var breaks = new MovieBreakPlanner().Plan(3600, candidates);
        Assert.Equal(MovieBreak.FallbackReason, breaks.First(b => b.TargetSeconds == 1080).Reason);
        Assert.Equal(MovieBreak.SnappedReason, breaks.First(b => b.TargetSeconds == 1740).Reason);
        Assert.Equal(MovieBreak.FallbackReason, breaks.First(b => b.TargetSeconds == 2400).Reason);
    }

    [Fact]
    public void IntroAndOutroGuards_AreRespected()
    {
        // 20 min movie, interval 5 min: targets 300.., outro guard 90 -> last allowed 1110.
        var planner = new MovieBreakPlanner(new MovieBreakOptions
        {
            MovieFirstActSeconds = 300,
            MovieBreakIntervalSeconds = 300,
            IntroGuardSeconds = 400,
            OutroGuardSeconds = 90,
            MovieLateActIntervalSeconds = 0,
            MovieLateActWindowSeconds = 0
        });
        var breaks = planner.Plan(1200, new List<BreakMark>());
        Assert.All(breaks, b => Assert.True(b.StartSeconds >= 400 && b.StartSeconds <= 1110));
        Assert.DoesNotContain(breaks, b => b.TargetSeconds == 300);
    }

    [Fact]
    public void Snap_DoesNotMoveBreak_IntoGuardZone()
    {
        var planner = new MovieBreakPlanner(new MovieBreakOptions { IntroGuardSeconds = 1000 });
        var breaks = planner.Plan(3600, new List<BreakMark> { Cand(1030, 0.9) });
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1080, first.StartSeconds, 3);
    }

    [Fact]
    public void Snap_DoesNotMoveFirstBreak_IntoOpeningAct()
    {
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { Cand(1000, 0.95) });
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1080, first.StartSeconds, 3);
        Assert.True(first.StartSeconds >= 1080);
    }

    [Fact]
    public void ShortMovie_BelowFirstAct_GetsNoBreaks()
    {
        var breaks = new MovieBreakPlanner().Plan(800, new List<BreakMark>());
        Assert.Empty(breaks);
    }

    [Fact]
    public void VeryShortMovie_GetsNoBreaks()
    {
        Assert.Empty(new MovieBreakPlanner().Plan(300, new List<BreakMark>()));
        Assert.Empty(new MovieBreakPlanner().Plan(0, new List<BreakMark>()));
        Assert.Empty(new MovieBreakPlanner().Plan(200, new List<BreakMark>()));
    }

    [Fact]
    public void OneCandidate_IsNotUsedForTwoTargets()
    {
        var planner = new MovieBreakPlanner(new MovieBreakOptions
        {
            MovieFirstActSeconds = 300,
            MovieBreakIntervalSeconds = 300,
            MovieSnapWindowSeconds = 200,
            MinSpacingSeconds = 60,
            MovieLateActIntervalSeconds = 0,
            MovieLateActWindowSeconds = 0
        });
        var breaks = planner.Plan(1200, new List<BreakMark> { Cand(450, 0.9) });
        Assert.Equal(1, breaks.Count(b => b.Reason == MovieBreak.SnappedReason));
    }

    [Fact]
    public void PlanMarks_CarriesReason()
    {
        var marks = new MovieBreakPlanner().PlanMarks(3600, new List<BreakMark>());
        Assert.All(marks, m => Assert.Equal(MovieBreak.FallbackReason, m.Reason));
        Assert.All(marks, m => Assert.Equal(BreakMarkSource.MovieSpacing, m.Source));
    }

    [Fact]
    public void InvalidInterval_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MovieBreakPlanner(new MovieBreakOptions { MovieBreakIntervalSeconds = 0 }));
    }
}
