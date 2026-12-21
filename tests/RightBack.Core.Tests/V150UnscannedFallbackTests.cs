using RightBack.Core.LiveTv;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class V150UnscannedFallbackTests
{
    [Fact]
    public void Plan_PutsABreakEveryInterval_ClearOfTheEnds()
    {
        Assert.Equal(new[] { 600.0, 1200.0 }, UnscannedBreakFallback.Plan(1800, 10).ToArray());
        Assert.Equal(new[] { 600.0, 1200.0 }, UnscannedBreakFallback.Plan(1320, 10).ToArray());     // 22-minute show: 10:00 and 20:00
        Assert.Equal(new[] { 480.0, 960.0, 1440.0 }, UnscannedBreakFallback.Plan(1800, 8).ToArray());
        // A break 1:59 before the end would be too close; one at 2:00 is allowed.
        Assert.Equal(new[] { 600.0 }, UnscannedBreakFallback.Plan(1319, 10).ToArray());
        Assert.Equal(new[] { 600.0, 1200.0 }, UnscannedBreakFallback.Plan(1320, 10).ToArray());
    }

    [Fact]
    public void Plan_IsOffByDefault_AndSkipsShortClips()
    {
        Assert.Empty(UnscannedBreakFallback.Plan(1800, 0));
        Assert.Empty(UnscannedBreakFallback.Plan(1800, -3));
        Assert.Empty(UnscannedBreakFallback.Plan(600, 10));                 // 10 minutes: a short clip
        Assert.Empty(UnscannedBreakFallback.Plan(11 * 60, 5));              // under the 12-minute floor
        Assert.NotEmpty(UnscannedBreakFallback.Plan(13 * 60, 5));
        Assert.Empty(UnscannedBreakFallback.Plan(1800, 10, 40));            // 30-minute show, floor raised to 40 minutes
    }

    [Fact]
    public void Plan_ClampsTheIntervalToSaneBounds()
    {
        Assert.Equal(0, UnscannedBreakFallback.NormalizeInterval(0));
        Assert.Equal(5, UnscannedBreakFallback.NormalizeInterval(1));
        Assert.Equal(12, UnscannedBreakFallback.NormalizeInterval(12));
        Assert.Equal(30, UnscannedBreakFallback.NormalizeInterval(500));
        // A 3-minute request is raised to 5 minutes, so a 30-minute show gets breaks at 5, 10, 15, 20 and 25.
        Assert.Equal(5, UnscannedBreakFallback.Plan(1800, 3).Count);
    }

    private static SchedulerOptions Fallback(int minutes) => new SchedulerOptions { UnscannedFallbackBreakIntervalMinutes = minutes, FillerCooldownCount = 0 };

    [Fact]
    public void Scheduler_CutsAnUnscannedEpisodeAtTheFixedInterval()
    {
        var item = Ep("e1", "Show", 1, 1, "Ep", 1800);
        var schedule = Scheduler(Commercials(30), Fallback(10)).BuildSchedule(Channel(), new[] { item }, DayStartUtc, DayStartUtc.AddHours(1));
        var p = schedule[0];
        Assert.True(p.UsedFallbackBreaks);
        var content = p.Segments.Where(s => s.Kind == SegmentKind.Content).ToList();
        Assert.Equal(3, content.Count);
        Assert.Equal(new[] { 0.0, 600.0, 1200.0 }, content.Select(s => s.StartOffsetSeconds).ToArray());
        Assert.Equal(1800, content.Sum(s => s.DurationSeconds), 3);
        Assert.Equal(6, p.Segments.Count(s => s.Kind == SegmentKind.Filler));         // 2 breaks of 3 spots
    }

    [Fact]
    public void Scheduler_KeepsRealBreakMarks_AndNeverCutsShortClipsMoviesOrWhenOff()
    {
        var scanned = Ep("scanned", "Show", 1, 1, "Ep", 1800, 900);
        var s1 = Scheduler(Commercials(30), Fallback(10)).BuildSchedule(Channel(), new[] { scanned }, DayStartUtc, DayStartUtc.AddHours(1))[0];
        Assert.False(s1.UsedFallbackBreaks);
        Assert.Equal(2, s1.Segments.Count(s => s.Kind == SegmentKind.Content));
        Assert.Equal(900, s1.Segments.First(s => s.Kind == SegmentKind.Content).DurationSeconds, 3);

        var shortClip = Ep("clip", "Show", 1, 1, "Clip", 8 * 60);
        var s2 = Scheduler(Commercials(30), Fallback(5)).BuildSchedule(Channel(), new[] { shortClip }, DayStartUtc, DayStartUtc.AddHours(1))[0];
        Assert.False(s2.UsedFallbackBreaks);
        Assert.Single(s2.Segments);

        var channel = Channel();
        channel.ContentType = "Movie";
        var s3 = Scheduler(Commercials(30), Fallback(10)).BuildSchedule(channel, new[] { Movie("film", 100 * 60) }, DayStartUtc, DayStartUtc.AddHours(2))[0];
        Assert.False(s3.UsedFallbackBreaks);
        Assert.Single(s3.Segments);

        var off = Scheduler(Commercials(30), Fallback(0)).BuildSchedule(Channel(), new[] { Ep("e1", "Show", 1, 1, "Ep", 1800) }, DayStartUtc, DayStartUtc.AddHours(1))[0];
        Assert.False(off.UsedFallbackBreaks);
        Assert.Single(off.Segments);
    }

    [Fact]
    public void Scheduler_ChannelIntervalOverridesTheGlobalOne_AndNoFillerMeansNoCuts()
    {
        var channel = Channel();
        channel.UnscannedFallbackBreakIntervalMinutes = 10;
        var item = Ep("e1", "Show", 1, 1, "Ep", 1800);
        var on = Scheduler(Commercials(30), Fallback(0)).BuildSchedule(channel, new[] { item }, DayStartUtc, DayStartUtc.AddHours(1))[0];
        Assert.True(on.UsedFallbackBreaks);

        // With no filler provider there is nothing to put in a break, so the episode is not chopped up.
        var noFiller = Scheduler(null, Fallback(10)).BuildSchedule(Channel(), new[] { item }, DayStartUtc, DayStartUtc.AddHours(1))[0];
        Assert.False(noFiller.UsedFallbackBreaks);
        Assert.Single(noFiller.Segments);
    }
}
