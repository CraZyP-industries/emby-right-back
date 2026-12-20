using RightBack.Core.Detection;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class BreakPointScorerTests
{
    private static FfmpegDetectionResult Make(
        (double s, double e)[]? black = null,
        (double s, double e)[]? silence = null,
        (double t, double score)[]? scenes = null)
    {
        var r = new FfmpegDetectionResult();
        foreach (var b in black ?? Array.Empty<(double, double)>()) r.BlackIntervals.Add(new TimeInterval(b.s, b.e));
        foreach (var s in silence ?? Array.Empty<(double, double)>()) r.SilenceIntervals.Add(new TimeInterval(s.s, s.e));
        foreach (var s in scenes ?? Array.Empty<(double, double)>()) r.SceneChanges.Add(new SceneChangeHit(s.t, s.score));
        return r;
    }

    [Fact]
    public void Defaults_MatchSpec()
    {
        var o = new BreakDetectionOptions();
        Assert.Equal(0.35, o.BlackMinDurationSeconds);
        Assert.Equal(0.10, o.BlackPixelThreshold);
        Assert.Equal(0.98, o.BlackPictureRatioThreshold);
        Assert.Equal(-50.0, o.SilenceNoiseDb);
        Assert.Equal(0.40, o.SilenceMinDurationSeconds);
        Assert.Equal(10.0, o.SceneChangeThreshold);
        Assert.Equal(180.0, o.MinSpacingSeconds);
        Assert.Equal(120.0, o.IntroGuardSeconds);
        Assert.Equal(90.0, o.OutroGuardSeconds);
        Assert.Equal(1.5, o.OverlapWindowSeconds);
    }

    [Fact]
    public void BlackPlusSilencePlusScene_ScoresHighest_AtMidpoint()
    {
        var scorer = new BreakPointScorer();
        var all = scorer.ScoreCandidates(Make(new[] { (600.0, 602.0) }, new[] { (600.5, 602.5) }, new[] { (600.0, 40.0) }));
        var blackOnly = scorer.ScoreCandidates(Make(new[] { (600.0, 602.0) }));
        var silenceOnly = scorer.ScoreCandidates(Make(silence: new[] { (600.5, 602.5) }));

        Assert.Single(all);
        Assert.Equal(0.90, all[0].Confidence, 3);
        Assert.Equal(601.25, all[0].StartSeconds, 3); // midpoint of overlap 600.5..602.0
        Assert.True(all[0].Confidence > blackOnly[0].Confidence);
        Assert.True(blackOnly[0].Confidence > silenceOnly[0].Confidence);
    }

    [Fact]
    public void SceneBelowThreshold_GivesNoBoost()
    {
        var scorer = new BreakPointScorer();
        var withWeakScene = scorer.ScoreCandidates(Make(new[] { (600.0, 602.0) }, scenes: new[] { (600.0, 5.0) }));
        Assert.Equal(0.50, withWeakScene[0].Confidence, 3);
    }

    [Fact]
    public void IntroAndOutroGuards_AreRespected()
    {
        var scorer = new BreakPointScorer();
        var d = Make(
            new[] { (60.0, 61.0), (600.0, 601.0), (1400.0, 1401.0) },
            new[] { (60.0, 61.0), (600.0, 601.0), (1400.0, 1401.0) });
        var breaks = scorer.SelectBreaks(d, 1440);
        Assert.Single(breaks);
        Assert.Equal(600.5, breaks[0].StartSeconds, 3);
    }

    [Fact]
    public void MinSpacing_KeepsStrongerCandidate()
    {
        var scorer = new BreakPointScorer();
        // 600: black only (0.50). 700: black + silence + scene (0.90). 100 s apart < 180 s spacing.
        var d = Make(
            new[] { (600.0, 601.0), (700.0, 701.0) },
            new[] { (700.0, 701.0) },
            new[] { (700.0, 30.0) });
        var breaks = scorer.SelectBreaks(d, 1440);
        Assert.Single(breaks);
        Assert.Equal(700.5, breaks[0].StartSeconds, 3);
    }

    [Fact]
    public void WellSpacedBreaks_AreAllKept_InTimeOrder()
    {
        var scorer = new BreakPointScorer();
        var d = Make(
            new[] { (900.0, 901.0), (300.0, 301.0), (600.0, 601.0) },
            new[] { (900.0, 901.0), (300.0, 301.0), (600.0, 601.0) });
        var breaks = scorer.SelectBreaks(d, 1440);
        Assert.Equal(new[] { 300.5, 600.5, 900.5 }, breaks.Select(b => Math.Round(b.StartSeconds, 3)));
    }

    [Fact]
    public void WeakCandidates_BelowMinConfidence_AreDropped()
    {
        var scorer = new BreakPointScorer();
        var d = Make(silence: new[] { (600.0, 601.0) }); // silence only = 0.30 < 0.45
        Assert.Empty(scorer.SelectBreaks(d, 1440));
    }

    [Fact]
    public void EmptyOrNullInput_ReturnsEmpty()
    {
        var scorer = new BreakPointScorer();
        Assert.Empty(scorer.SelectBreaks(new FfmpegDetectionResult(), 1440));
        Assert.Empty(scorer.SelectBreaks(null!, 1440));
        Assert.Empty(scorer.ScoreCandidates(null!));
    }

    [Fact]
    public void FfmpegArguments_AreReadOnly_AndUseConfiguredThresholds()
    {
        var args = BreakPointScorer.BuildFfmpegArguments("/media/My Show/ep 1.mkv", new BreakDetectionOptions());
        Assert.Contains("-i \"/media/My Show/ep 1.mkv\"", args);
        Assert.Contains("blackdetect=d=0.35:pix_th=0.1:pic_th=0.98", args);
        Assert.Contains("scdet=t=10", args);
        Assert.Contains("silencedetect=noise=-50dB:d=0.4", args);
        Assert.Contains("-threads 1", args);
        Assert.EndsWith("-f null -", args);
        Assert.DoesNotContain("-vn", args);
        Assert.DoesNotContain("-an", args);
    }
}
