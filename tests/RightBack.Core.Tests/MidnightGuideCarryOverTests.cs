using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class MidnightGuideCarryOverTests
{
    [Fact]
    public void ProgramStartingLateEvening_SpansMidnightWithoutTruncation_InGuideAndLiveLookup()
    {
        var channel = V150TestKit.Channel();
        var items = Enumerable.Range(0, 24).Select(i =>
            V150TestKit.Ep("lh" + i, "Little House", 1, i + 1, seconds: 49 * 60, breaks: new[] { 12 * 60.0, 28 * 60.0 })).ToList();
        var scheduler = V150TestKit.Scheduler(V150TestKit.Commercials(30));
        var midnight = V150TestKit.DayStartUtc.AddDays(1);
        var from = midnight.AddHours(-2);
        var to = midnight.AddHours(3);

        var guide = scheduler.BuildGuide(channel, items, from, to);
        var schedule = scheduler.BuildSchedule(channel, items, from, to);
        Assert.Equal(schedule.Select(Key), guide.Select(Key));

        var late = guide.Last(p => p.StartUtc < midnight);
        Assert.True(late.StartUtc < midnight, "expected a program still running at midnight, started " + late.StartUtc.ToString("HH:mm:ss"));
        Assert.True(late.EndUtc > midnight, late.Title + " was truncated at midnight: " + late.StartUtc.ToString("HH:mm:ss") + "-" + late.EndUtc.ToString("HH:mm:ss"));
        Assert.True(late.TotalDurationSeconds >= 49 * 60, "expected the ~49-55m episode with breaks, got " + late.TotalDurationSeconds);
        Assert.NotEqual(midnight, late.EndUtc);

        var next = guide.First(p => p.StartUtc >= late.EndUtc);
        Assert.Equal(late.EndUtc, next.StartUtc);
        Assert.True(next.StartUtc > midnight);

        var before = midnight.AddSeconds(-4);
        var liveBefore = scheduler.GetCurrentPlaybackPlan(channel, items, before).CurrentProgram;
        Assert.Equal(late.ProgramItemId, liveBefore.ProgramItemId);
        Assert.Equal(late.StartUtc, liveBefore.StartUtc);
        Assert.Equal(late.EndUtc, liveBefore.EndUtc);

        var after = midnight.AddMinutes(1);
        if (after < late.EndUtc)
        {
            var liveAfter = scheduler.GetCurrentPlaybackPlan(channel, items, after).CurrentProgram;
            Assert.Equal(late.ProgramItemId, liveAfter.ProgramItemId);
            Assert.Equal(late.EndUtc, liveAfter.EndUtc);
            var guideAfter = guide.Single(p => p.StartUtc <= after && after < p.EndUtc);
            Assert.Equal(liveAfter.ProgramItemId, guideAfter.ProgramItemId);
            Assert.Equal(liveAfter.StartUtc, guideAfter.StartUtc);
            Assert.Equal(liveAfter.EndUtc, guideAfter.EndUtc);
        }

        var atNext = next.StartUtc;
        var liveNext = scheduler.GetCurrentPlaybackPlan(channel, items, atNext).CurrentProgram;
        Assert.Equal(next.ProgramItemId, liveNext.ProgramItemId);
        Assert.Equal(next.StartUtc, liveNext.StartUtc);
        Assert.True(liveNext.StartUtc >= late.EndUtc);
    }

    [Fact]
    public void GuideWindowEndingAfterMidnight_KeepsTheCarryOverProgramIntact()
    {
        var channel = V150TestKit.Channel();
        var items = Enumerable.Range(0, 24).Select(i =>
            V150TestKit.Ep("e" + i, "Little House", 1, i + 1, seconds: 49 * 60, breaks: new[] { 12 * 60.0, 28 * 60.0 })).ToList();
        var scheduler = V150TestKit.Scheduler(V150TestKit.Commercials(30));
        var midnight = V150TestKit.DayStartUtc.AddDays(1);
        var guide = scheduler.BuildGuide(channel, items, midnight.AddMinutes(-20), midnight.AddMinutes(20));
        var spanning = guide.Single(p => p.StartUtc < midnight && p.EndUtc > midnight);
        Assert.True(spanning.EndUtc > midnight);
        Assert.True(spanning.StartUtc < midnight);
        Assert.Equal(spanning.TotalDurationSeconds, spanning.Segments.Sum(s => s.DurationSeconds), 2);
        Assert.DoesNotContain(guide, p => p.EndUtc == midnight && p.StartUtc < midnight);
    }

    private static string Key(BroadcastProgram p) =>
        p.StartUtc.ToString("o") + "/" + p.EndUtc.ToString("o") + "/" + p.ProgramItemId;
}
