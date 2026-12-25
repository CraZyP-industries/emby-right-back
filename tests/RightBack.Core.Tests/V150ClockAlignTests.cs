using RightBack.Core.LiveTv;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class V150ClockAlignTests
{
    private static DateTime Utc(int h, int m, int s = 0) => new DateTime(2026, 12, 19, h, m, s, DateTimeKind.Utc);

    [Fact]
    public void Plan_PadsToTheNextHalfHour_OnTheLocalClock()
    {
        // 17:22 UTC is 12:22 in the test zone (UTC-5): 8 minutes to 12:30.
        var plan = ClockAlignPacer.Plan(Utc(17, 22), Est, 30);
        Assert.Equal(PadDecision.Pad, plan.Decision);
        Assert.Equal(480, plan.PadSeconds, 3);
        Assert.Equal(Utc(17, 30), plan.TargetUtc);
    }

    [Theory]
    [InlineData(17, 30, 0)]   // exactly on the half hour
    [InlineData(18, 0, 0)]    // exactly on the hour
    [InlineData(17, 29, 55)]  // 5 seconds early: below the minimum pad, not worth a clip
    public void Plan_AlreadyAligned_NeedsNoPad(int h, int m, int s)
    {
        var plan = ClockAlignPacer.Plan(Utc(h, m, s), Est, 30);
        Assert.Equal(PadDecision.AlreadyAligned, plan.Decision);
        Assert.Equal(0, ClockAlignPacer.PadSeconds(Utc(h, m, s), Est, 30));
    }

    [Fact]
    public void Plan_QuarterHourGrid()
    {
        Assert.Equal(PadDecision.Pad, ClockAlignPacer.Plan(Utc(17, 38), Est, 15).Decision);
        Assert.Equal(420, ClockAlignPacer.PadSeconds(Utc(17, 38), Est, 15), 3);   // 12:38 -> 12:45
    }

    [Fact]
    public void Plan_MaxPad_NeverStretchesAShortShowIntoALongSlot()
    {
        // A 22-minute show that ends at 12:22 on an hourly grid would need 38 minutes of pad: refused.
        var hourly = ClockAlignPacer.Plan(Utc(17, 22), Est, 60);
        Assert.Equal(PadDecision.TooLong, hourly.Decision);
        Assert.Equal(0, ClockAlignPacer.PadSeconds(Utc(17, 22), Est, 60));

        // A 44-minute drama ends at 12:44: 16 minutes of pad is over the default 15-minute limit, fine with a bigger limit.
        Assert.Equal(PadDecision.TooLong, ClockAlignPacer.Plan(Utc(17, 44), Est, 30).Decision);
        Assert.Equal(PadDecision.Pad, ClockAlignPacer.Plan(Utc(17, 44), Est, 30, 15, 1200).Decision);
    }

    [Fact]
    public void Plan_MaxPadIsCappedAtTheGridSize()
    {
        // Even with a silly 5-hour limit, a 15-minute grid never pads more than 15 minutes.
        var plan = ClockAlignPacer.Plan(Utc(17, 1), Est, 15, 15, 5 * 3600);
        Assert.Equal(PadDecision.Pad, plan.Decision);
        Assert.True(plan.PadSeconds <= 15 * 60);
    }

    [Fact]
    public void Plan_Off_And_Normalization()
    {
        Assert.Equal(PadDecision.Off, ClockAlignPacer.Plan(Utc(17, 22), Est, 0).Decision);
        Assert.Equal(0, ClockAlignPacer.NormalizeAlignMinutes(-5));
        Assert.Equal(15, ClockAlignPacer.NormalizeAlignMinutes(10));
        Assert.Equal(30, ClockAlignPacer.NormalizeAlignMinutes(29));
        Assert.Equal(30, ClockAlignPacer.NormalizeAlignMinutes(44));
        Assert.Equal(60, ClockAlignPacer.NormalizeAlignMinutes(45));
        Assert.Equal(60, ClockAlignPacer.NormalizeAlignMinutes(120));
    }

    [Fact]
    public void Plan_ReadsTheGridOnTheLocalClock_EvenForOffsetsThatAreNotWholeHours()
    {
        // Nepal is UTC+5:45. 12:00 UTC is 17:45 local, so the next half hour is 18:00 local = 12:15 UTC.
        var nepal = TimeZoneInfo.CreateCustomTimeZone("TestNPT", new TimeSpan(5, 45, 0), "NPT", "NPT");
        var plan = ClockAlignPacer.Plan(Utc(12, 0), nepal, 30);
        Assert.Equal(PadDecision.Pad, plan.Decision);
        Assert.Equal(900, plan.PadSeconds, 3);
        Assert.Equal(Utc(12, 15), plan.TargetUtc);
    }

    [Fact]
    public void Plan_HandlesTheSpringForwardGap_InANamedZone()
    {
        var ny = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        // 2027-03-14 06:50 UTC = 01:50 EST. 02:00 does not exist that night; the next real half-hour line is 03:00 EDT = 07:00 UTC.
        var end = new DateTime(2027, 3, 14, 6, 50, 0, DateTimeKind.Utc);
        var plan = ClockAlignPacer.Plan(end, ny, 30);
        Assert.Equal(PadDecision.Pad, plan.Decision);
        Assert.Equal(new DateTime(2027, 3, 14, 7, 0, 0, DateTimeKind.Utc), plan.TargetUtc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(plan.TargetUtc, ny);
        Assert.Equal(0, local.Minute);
    }

    private static SchedulerOptions Align(int minutes, int maxPadSeconds = 900) => new SchedulerOptions { ClockAlignMinutes = minutes, ClockAlignMaxPadSeconds = maxPadSeconds, FillerCooldownCount = 0 };

    private static bool OnGrid(VirtualChannelScheduler s, DateTime utc, int minutes)
    {
        var l = s.ToLocal(utc);
        return l.Second == 0 && l.Minute % minutes == 0;
    }

    [Fact]
    public void Scheduler_LandsEveryProgramOnTheHalfHour_AndMeasuresThePad()
    {
        var scheduler = Scheduler(Commercials(45), Align(30));
        var items = Enumerable.Range(1, 6).Select(i => Ep("e" + i, "Show", 1, i)).ToList();
        var schedule = scheduler.BuildSchedule(Channel(), items, DayStartUtc, DayStartUtc.AddHours(6));
        Assert.True(schedule.Count >= 10);
        foreach (var p in schedule)
        {
            Assert.True(OnGrid(scheduler, p.StartUtc, 30), "start " + p.StartUtc);
            Assert.Equal(1800, (p.EndUtc - p.StartUtc).TotalSeconds, 3);
            Assert.Equal(480, p.PadSeconds, 3);
            Assert.Equal(p.TotalDurationSeconds, p.Segments.Sum(s => s.DurationSeconds), 3);
        }
        // The pad is filler, and the last pad clip was trimmed (45 s clips cannot add up to exactly 480 s).
        var firstPad = schedule[0].Segments.Where(s => s.Kind == SegmentKind.Filler).ToList();
        Assert.Equal(480, firstPad.Sum(s => s.DurationSeconds), 3);
        Assert.Contains(firstPad, s => s.DurationSeconds < 45);
    }

    [Fact]
    public void Scheduler_CountsMidRollBreaksBeforePadding()
    {
        var scheduler = Scheduler(Commercials(30), Align(30));
        var item = Ep("e1", "Show", 1, 1, "Ep", 1320, 660);          // one mid-roll break at 11:00
        var schedule = scheduler.BuildSchedule(Channel(), new[] { item }, DayStartUtc, DayStartUtc.AddHours(3));
        foreach (var p in schedule)
        {
            Assert.True(OnGrid(scheduler, p.StartUtc, 30));
            Assert.Equal(1800, (p.EndUtc - p.StartUtc).TotalSeconds, 3);
        }
        Assert.True(schedule[0].PadSeconds < 480);   // the mid-roll break already used some of the gap
    }

    [Fact]
    public void Scheduler_DoesNotStretchOrClip_WhenThePadIsTooLong()
    {
        // A 97-minute movie ends 7 minutes past the half hour; padding to the next line would be 23 minutes: skipped.
        var scheduler = Scheduler(Commercials(30), Align(30));
        var channel = Channel();
        channel.ContentType = "Movie";
        var schedule = scheduler.BuildSchedule(channel, new[] { Movie("film", 5820) }, DayStartUtc, DayStartUtc.AddHours(3));
        Assert.All(schedule, p => Assert.Equal(5820, (p.EndUtc - p.StartUtc).TotalSeconds - p.PadSeconds, 3));
        Assert.All(schedule, p => Assert.True(p.PadSeconds <= 900));
        // And a 22-minute show on an hourly grid is not stretched to 60 minutes: the first one (ends at :22) gets no pad,
        // and no pad is ever longer than the limit.
        var hourly = Scheduler(Commercials(30), Align(60)).BuildSchedule(Channel(), new[] { Ep("e1", "S", 1, 1) }, DayStartUtc, DayStartUtc.AddHours(3));
        var firstHourly = hourly.First(p => p.StartUtc >= DayStartUtc);
        Assert.True((firstHourly.EndUtc - firstHourly.StartUtc).TotalSeconds + 0.01 >= 1320);
        Assert.All(hourly, p => Assert.True(p.PadSeconds <= 900));
    }

    [Fact]
    public void Scheduler_NeverAddsDeadAir_WhenTheFillerLibraryIsEmpty()
    {
        FillerBreakProvider none = (c, i, t) => new List<Core.Models.FillerClip>();
        var schedule = Scheduler(none, Align(30)).BuildSchedule(Channel(), new[] { Ep("e1", "S", 1, 1) }, DayStartUtc, DayStartUtc.AddHours(2));
        Assert.All(schedule, p => Assert.Equal(0, p.PadSeconds));
        Assert.All(schedule, p => Assert.All(p.Segments, s => Assert.Equal(SegmentKind.Content, s.Kind)));
        // Without any filler provider at all the schedule is just the shows, back to back.
        var plain = Scheduler(null, Align(30)).BuildSchedule(Channel(), new[] { Ep("e1", "S", 1, 1) }, DayStartUtc, DayStartUtc.AddHours(2));
        Assert.All(plain, p => Assert.Equal(1320, (p.EndUtc - p.StartUtc).TotalSeconds, 3));
    }

    [Fact]
    public void Scheduler_ChannelSettingOverridesTheGlobalGrid()
    {
        var global = Align(0);
        var channel = Channel();
        var off = Scheduler(Commercials(30), global).BuildSchedule(channel, new[] { Ep("e1", "S", 1, 1) }, DayStartUtc, DayStartUtc.AddHours(2));
        Assert.All(off, p => Assert.Equal(1320, (p.EndUtc - p.StartUtc).TotalSeconds, 3));

        channel.ClockAlignMinutes = 30;
        var on = Scheduler(Commercials(30), global).BuildSchedule(channel, new[] { Ep("e1", "S", 1, 1) }, DayStartUtc, DayStartUtc.AddHours(2));
        Assert.All(on, p => Assert.Equal(1800, (p.EndUtc - p.StartUtc).TotalSeconds, 3));

        var onGlobal = Align(30);
        channel.ClockAlignMinutes = 0;           // channel says off, even though the global default is on
        var forcedOff = Scheduler(Commercials(30), onGlobal).BuildSchedule(channel, new[] { Ep("e1", "S", 1, 1) }, DayStartUtc, DayStartUtc.AddHours(2));
        Assert.All(forcedOff, p => Assert.Equal(1320, (p.EndUtc - p.StartUtc).TotalSeconds, 3));
    }

    [Fact]
    public void Scheduler_PadsOnlyAfterTheLastPartOfAMultiPartEpisode()
    {
        var scheduler = Scheduler(Commercials(30), Align(30, 1200));
        var items = new[] { Ep("p1", "Saga", 1, 1, "Epic, Part 1"), Ep("p2", "Saga", 1, 2, "Epic, Part 2") };
        var schedule = scheduler.BuildSchedule(Channel(), items, DayStartUtc, DayStartUtc.AddHours(3));
        Assert.Equal("p1", schedule[0].ProgramItemId);
        Assert.Equal(0, schedule[0].PadSeconds);                           // part 2 follows straight away
        Assert.Equal(schedule[0].EndUtc, schedule[1].StartUtc);
        Assert.Equal(1320, (schedule[0].EndUtc - schedule[0].StartUtc).TotalSeconds, 3);
        Assert.Equal(960, schedule[1].PadSeconds, 3);                      // the pair (44 min) is padded to the hour
        Assert.True(OnGrid(scheduler, schedule[2].StartUtc, 60));
        Assert.Equal(schedule[1].EndUtc, schedule[2].StartUtc);
    }

    [Fact]
    public void Scheduler_PadUsesLocalTimeZone_NotUtc()
    {
        // Same library in two zones: the half-hour line is the same in UTC and UTC-5, but not in a +5:45 zone.
        var nepal = TimeZoneInfo.CreateCustomTimeZone("TestNPT", new TimeSpan(5, 45, 0), "NPT", "NPT");
        var scheduler = Scheduler(Commercials(30), Align(30), nepal);
        var schedule = scheduler.BuildSchedule(Channel(), new[] { Ep("e1", "S", 1, 1) }, DayStartUtc.AddHours(10), DayStartUtc.AddHours(13));
        Assert.True(schedule.Count >= 2);
        foreach (var p in schedule.Skip(1))
        {
            Assert.True(OnGrid(scheduler, p.StartUtc, 30));
            Assert.NotEqual(0, p.StartUtc.Minute % 30);      // so it is NOT a UTC half-hour
        }
    }
}
