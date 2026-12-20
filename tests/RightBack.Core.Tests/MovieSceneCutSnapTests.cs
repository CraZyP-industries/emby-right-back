using RightBack.Core.Detection;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class MovieSceneCutSnapTests
{
    private static BreakMark Cand(double seconds, double confidence) =>
        new BreakMark { StartPositionTicks = (long)Math.Round(seconds * ChapterEntry.TicksPerSecond), Confidence = confidence };

    private static SceneChangeHit Cut(double seconds, double score = 10) => new SceneChangeHit(seconds, score);

    [Fact]
    public void Tier1_BlackSilenceCueInWindow_WinsOverSceneCut()
    {
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { Cand(930, 0.8) }, new[] { Cut(905) });
        var first = breaks.First(b => b.TargetSeconds == 900);
        Assert.Equal(930, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.SnappedReason, first.Reason);
        Assert.Equal(BreakMarkSource.BlackFrame, first.ToBreakMark().Source);
    }

    [Fact]
    public void Tier2_NoCue_SnapsToNearestSceneCut()
    {
        var cuts = new[] { Cut(820, 40), Cut(950, 12), Cut(1100) };
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { Cand(1200, 0.9) }, cuts);
        var first = breaks.First(b => b.TargetSeconds == 900);
        Assert.Equal(950, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.SceneCutReason, first.Reason);
        Assert.Equal(0.35, first.Confidence);
        var mark = first.ToBreakMark();
        Assert.Equal(BreakMarkSource.MovieSceneCut, mark.Source);
        Assert.Equal(MovieBreak.SceneCutReason, mark.Reason);
    }

    [Fact]
    public void Tier2_EqualDistance_PrefersHigherSceneScore()
    {
        var cuts = new[] { Cut(880, 15), Cut(920, 45) };
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark>(), cuts);
        Assert.Equal(920, breaks.First(b => b.TargetSeconds == 900).StartSeconds, 3);
    }

    [Fact]
    public void Tier3_NoCueNoSceneCutInWindow_FallsBackToExactTarget()
    {
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { Cand(1200, 0.9) }, new[] { Cut(1050), Cut(1600) });
        var first = breaks.First(b => b.TargetSeconds == 900);
        Assert.Equal(900, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.FallbackReason, first.Reason);
        Assert.Equal(0, first.Confidence);
        Assert.Equal(BreakMarkSource.MovieSpacing, first.ToBreakMark().Source);
    }

    [Fact]
    public void SceneCut_RespectsMinimumSpacing()
    {
        // Targets every 300 s, window 200 s, min spacing 180 s.
        var planner = new MovieBreakPlanner(new MovieBreakOptions { MovieBreakIntervalSeconds = 300, MovieSnapWindowSeconds = 200, MinSpacingSeconds = 180 });
        var breaks = planner.Plan(1200, new List<BreakMark>(), new[] { Cut(450), Cut(560) });
        for (int i = 1; i < breaks.Count; i++)
        {
            Assert.True(breaks[i].StartSeconds - breaks[i - 1].StartSeconds >= 180, "breaks too close");
        }
        // 450 is used by the 300 target (or 600 target); 560 must not be placed within 180 s of it.
        Assert.DoesNotContain(breaks, b => b.StartSeconds == 560 && breaks.Any(o => o != b && Math.Abs(o.StartSeconds - 560) < 180));
    }

    [Fact]
    public void SceneCut_StaysOutOfIntroAndOutroGuards()
    {
        var planner = new MovieBreakPlanner(new MovieBreakOptions { IntroGuardSeconds = 880, OutroGuardSeconds = 90 });
        var breaks = planner.Plan(3600, new List<BreakMark>(), new[] { Cut(850), Cut(3550) });
        var first = breaks.First(b => b.TargetSeconds == 900);
        Assert.Equal(900, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.FallbackReason, first.Reason);
        Assert.All(breaks, b => Assert.True(b.StartSeconds >= 880 && b.StartSeconds <= 3510));
    }

    [Fact]
    public void PlanMarks_PassesSceneCutsThrough()
    {
        var marks = new MovieBreakPlanner().PlanMarks(3600, new List<BreakMark>(), new[] { Cut(905) });
        Assert.Equal(BreakMarkSource.MovieSceneCut, marks.First().Source);
    }
}
