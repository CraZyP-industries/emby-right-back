using RightBack.Core.Detection;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class MovieBreakSpacingTests
{
    private static readonly MovieBreakPlanner Planner = new MovieBreakPlanner();

    private static double[] Starts(double durationSeconds) =>
        Planner.Plan(durationSeconds, new List<BreakMark>()).Select(b => b.StartSeconds).ToArray();

    private static string Clock(double seconds)
    {
        int total = (int)Math.Round(seconds);
        return $"{total / 3600}:{(total % 3600) / 60:00}:{total % 60:00}";
    }

    [Theory]
    [InlineData(68 * 60, new[] { 1080.0, 1740, 2400, 2940, 3480 })]
    [InlineData(95 * 60, new[] { 1080.0, 1740, 2400, 3060, 3720, 4380, 4920, 5460 })]
    [InlineData(110 * 60, new[] { 1080.0, 1740, 2400, 3060, 3720, 4380, 5040, 5580, 6120 })]
    [InlineData(140 * 60, new[] { 1080.0, 1740, 2400, 3060, 3720, 4380, 5040, 5700, 6360, 7020, 7560, 8100 })]
    public void DefaultGrid_MatchesRuntimeExamples(double durationSeconds, double[] expected)
    {
        var starts = Starts(durationSeconds);
        Assert.Equal(expected, starts);
        Assert.All(starts, t => Assert.True(t >= MovieBreakOptions.DefaultFirstActSeconds));
        Assert.All(starts, t => Assert.True(t <= durationSeconds - 90));
        Assert.True(starts[0] > 900, "first act should be longer than the old 15-minute grid");
        for (int i = 1; i < starts.Length; i++)
        {
            Assert.True(starts[i] - starts[i - 1] <= 660 + 1e-6);
            Assert.True(starts[i] - starts[i - 1] >= 180);
        }
    }

    [Fact]
    public void BeforeAfter_Counts_AreDocumentedByRuntime()
    {
        // Old even 15-minute grid, kept here as the before snapshot for the same runtimes.
        Assert.Equal(4, EvenFifteenMinuteCount(68 * 60));
        Assert.Equal(6, EvenFifteenMinuteCount(95 * 60));
        Assert.Equal(7, EvenFifteenMinuteCount(110 * 60));
        Assert.Equal(9, EvenFifteenMinuteCount(140 * 60));

        Assert.Equal(5, Starts(68 * 60).Length);
        Assert.Equal(8, Starts(95 * 60).Length);
        Assert.Equal(9, Starts(110 * 60).Length);
        Assert.Equal(12, Starts(140 * 60).Length);
    }

    [Fact]
    public void LateAct_UsesTighterSpacing_InsideFinalWindow()
    {
        var starts = Starts(140 * 60);
        Assert.Equal(540.0, starts[^1] - starts[^2], 3);
        Assert.Equal(660.0, starts[1] - starts[0], 3);
    }

    [Fact]
    public void CreditsTail_AndOpeningAct_StayClear()
    {
        foreach (double minutes in new[] { 68.0, 95.0, 110.0, 140.0, 150.0 })
        {
            double duration = minutes * 60;
            var starts = Starts(duration);
            Assert.NotEmpty(starts);
            Assert.True(starts[0] >= 1080, Clock(starts[0]) + " is inside the opening act");
            Assert.True(starts[^1] <= duration - 90, Clock(starts[^1]) + " is inside the credits tail");
        }
    }

    [Fact]
    public void DryRunPreview_UsesSamePlannerMarks()
    {
        foreach (double minutes in new[] { 68.0, 95.0, 110.0, 140.0 })
        {
            double duration = minutes * 60;
            var marks = Planner.PlanMarks(duration, new List<BreakMark>());
            var starts = Starts(duration);
            Assert.Equal(starts.Length, marks.Count);
            Assert.Equal(starts, marks.Select(m => m.StartSeconds).ToArray());
            Assert.All(marks, m => Assert.True(m.StartSeconds >= 1080 && m.StartSeconds <= duration - 90));
        }
    }

    [Fact]
    public void TvEpisodeGuards_StayAtOriginalDefaults()
    {
        var episode = new BreakDetectionOptions();
        Assert.Equal(180.0, episode.MinSpacingSeconds);
        Assert.Equal(120.0, episode.IntroGuardSeconds);
        Assert.Equal(90.0, episode.OutroGuardSeconds);
    }

    private static int EvenFifteenMinuteCount(double durationSeconds)
    {
        int count = 0;
        for (double t = 900; t <= durationSeconds - 90 + 1e-6; t += 900)
        {
            count++;
        }
        return count;
    }
}
