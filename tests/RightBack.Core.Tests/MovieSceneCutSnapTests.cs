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
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { Cand(1110, 0.8) }, new[] { Cut(1085) });
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1110, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.SnappedReason, first.Reason);
        Assert.Equal(BreakMarkSource.BlackFrame, first.ToBreakMark().Source);
    }

    [Fact]
    public void Tier2_NoCue_SnapsToNearestSceneCut()
    {
        var cuts = new[] { Cut(1000, 40), Cut(1130, 12), Cut(1280) };
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { Cand(1380, 0.9) }, cuts);
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1130, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.SceneCutReason, first.Reason);
        Assert.Equal(0.35, first.Confidence);
        var mark = first.ToBreakMark();
        Assert.Equal(BreakMarkSource.MovieSceneCut, mark.Source);
        Assert.Equal(MovieBreak.SceneCutReason, mark.Reason);
    }

    [Fact]
    public void Tier2_EqualDistance_PrefersHigherSceneScore()
    {
        var cuts = new[] { Cut(1720, 15), Cut(1760, 45) };
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark>(), cuts);
        Assert.Equal(1760, breaks.First(b => b.TargetSeconds == 1740).StartSeconds, 3);
    }

    [Fact]
    public void Tier3_NoCueNoSceneCutInWindow_FallsBackToExactTarget()
    {
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { Cand(1380, 0.9) }, new[] { Cut(1230), Cut(1780) });
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1080, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.FallbackReason, first.Reason);
        Assert.Equal(0, first.Confidence);
        Assert.Equal(BreakMarkSource.MovieSpacing, first.ToBreakMark().Source);
    }

    [Fact]
    public void SceneCut_RespectsMinimumSpacing()
    {
        // Targets every 300 s, window 200 s, min spacing 180 s.
        var planner = new MovieBreakPlanner(new MovieBreakOptions
        {
            MovieFirstActSeconds = 300,
            MovieBreakIntervalSeconds = 300,
            MovieSnapWindowSeconds = 200,
            MinSpacingSeconds = 180,
            MovieLateActIntervalSeconds = 0,
            MovieLateActWindowSeconds = 0
        });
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
        var planner = new MovieBreakPlanner(new MovieBreakOptions { IntroGuardSeconds = 1000, OutroGuardSeconds = 90 });
        var breaks = planner.Plan(3600, new List<BreakMark>(), new[] { Cut(1030), Cut(3550) });
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1080, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.FallbackReason, first.Reason);
        Assert.All(breaks, b => Assert.True(b.StartSeconds >= 1000 && b.StartSeconds <= 3510));
    }

    [Fact]
    public void SceneCut_DoesNotMoveFirstBreak_IntoOpeningAct()
    {
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark>(), new[] { Cut(1000) });
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1080, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.FallbackReason, first.Reason);
    }

    [Fact]
    public void PlanMarks_PassesSceneCutsThrough()
    {
        var marks = new MovieBreakPlanner().PlanMarks(3600, new List<BreakMark>(), new[] { Cut(1085) });
        Assert.Equal(BreakMarkSource.MovieSceneCut, marks.First().Source);
    }
}
