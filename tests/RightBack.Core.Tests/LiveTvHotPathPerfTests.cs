using System.Diagnostics;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

[Collection("LiveTvTimeline")]
public class LiveTvHotPathPerfTests
{
    [Fact]
    public void MidnightCarryOver_StillHolds_AfterTimelineCheckpoints()
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var channel = HolidayChannel();
        var items = HolidayLineup(80);
        var scheduler = Scheduler(Commercials(30), HolidayOptions());
        scheduler.TimelineSalt = "perf";
        var midnight = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
        var guide = scheduler.BuildGuide(channel, items, midnight.AddHours(-2), midnight.AddHours(3));
        var spanning = guide.Last(p => p.StartUtc < midnight);
        Assert.True(spanning.EndUtc > midnight, spanning.Title + " was truncated at midnight");
        var live = scheduler.GetCurrentPlaybackPlan(channel, items, midnight.AddMinutes(1)).CurrentProgram;
        if (midnight.AddMinutes(1) < spanning.EndUtc)
        {
            Assert.Equal(spanning.ProgramItemId, live.ProgramItemId);
            Assert.Equal(spanning.StartUtc, live.StartUtc);
            Assert.Equal(spanning.EndUtc, live.EndUtc);
        }
    }

    [Theory]
    [InlineData(2026, 12, 25)]
    [InlineData(2028, 12, 25)]
    public void BuildScheduleGuideAndLiveSlot_StayFast_OnLateDecember(int year, int month, int day)
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var channel = HolidayChannel();
        var items = HolidayLineup(200);
        var scheduler = Scheduler(Commercials(30), HolidayOptions());
        scheduler.TimelineSalt = "perf";
        var at = new DateTime(year, month, day, 1, 58, 0, DateTimeKind.Utc);

        var cold = Stopwatch.StartNew();
        var firstGuide = scheduler.BuildGuide(channel, items, at, at.AddHours(48));
        cold.Stop();
        Assert.True(cold.ElapsedMilliseconds < 15000, "cold hot path took " + cold.ElapsedMilliseconds + " ms on " + at.ToString("yyyy-MM-dd"));
        Assert.NotEmpty(firstGuide);

        var warm = Stopwatch.StartNew();
        var firstPlan = scheduler.GetCurrentPlaybackPlan(channel, items, at, 6 * 3600);
        var firstSchedule = scheduler.BuildSchedule(channel, items, at, at.AddHours(6));
        var secondGuide = scheduler.BuildGuide(channel, items, at, at.AddHours(48));
        var secondPlan = scheduler.GetCurrentPlaybackPlan(channel, items, at, 6 * 3600);
        var secondSchedule = scheduler.BuildSchedule(channel, items, at, at.AddHours(6));
        warm.Stop();
        Assert.True(warm.ElapsedMilliseconds < 100, "warm hot path took " + warm.ElapsedMilliseconds + " ms on " + at.ToString("yyyy-MM-dd"));
        Assert.NotNull(firstPlan.CurrentProgram);
        Assert.NotEmpty(firstSchedule);
        Assert.Equal(Keys(firstGuide), Keys(secondGuide));
        Assert.Equal(Keys(firstSchedule), Keys(secondSchedule));
        Assert.Equal(firstPlan.CurrentProgram.ProgramItemId, secondPlan.CurrentProgram.ProgramItemId);
        Assert.Equal(firstPlan.CurrentProgram.StartUtc, secondPlan.CurrentProgram.StartUtc);
        Assert.Equal(firstPlan.SeekSeconds, secondPlan.SeekSeconds);
    }

    [Fact]
    public void CheckpointedWindow_MatchesAFreshEpochWalk()
    {
        var channel = HolidayChannel();
        var items = HolidayLineup(120);
        var at = new DateTime(2026, 12, 25, 1, 58, 0, DateTimeKind.Utc);
        VirtualChannelScheduler.InvalidateTimelineCache();
        var walkedScheduler = Scheduler(Commercials(30), HolidayOptions());
        walkedScheduler.TimelineSalt = "perf-match";
        var walked = walkedScheduler.BuildGuide(channel, items, at, at.AddHours(6));
        var cachedScheduler = Scheduler(Commercials(30), HolidayOptions());
        cachedScheduler.TimelineSalt = "perf-match";
        var cached = cachedScheduler.BuildGuide(channel, items, at, at.AddHours(6));
        Assert.Equal(Keys(walked), Keys(cached));
    }

    [Fact]
    public void HolidayFilters_OverA6922ItemLibrary_FinishQuickly()
    {
        var library = Library6922();
        var channels = new List<VirtualChannelDefinition>();
        foreach (var preset in HolidayChannelCatalog.All())
        {
            channels.Add(HolidayChannelCatalog.CreateChannel(preset, "301"));
        }
        foreach (var preset in HolidaySubChannelCatalog.Selectable())
        {
            channels.Add(HolidaySubChannelCatalog.CreateChannel(preset, "401"));
        }

        // The first pass pays for JIT and catalog setup. Time the warmed filter,
        // and keep the 1 s budget so a real slowdown still fails.
        int matched = 0;
        foreach (var channel in channels)
        {
            var filtered = ChannelContentFilter.Apply(library, channel);
            matched += filtered.Items.Count;
            ChannelMediaGate.Measure(filtered.Items);
        }

        var sw = Stopwatch.StartNew();
        matched = 0;
        foreach (var channel in channels)
        {
            var filtered = ChannelContentFilter.Apply(library, channel);
            matched += filtered.Items.Count;
            ChannelMediaGate.Measure(filtered.Items);
        }
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 1000, "filtering " + library.Count + " items across " + channels.Count + " holiday channels took " + sw.ElapsedMilliseconds + " ms");
        Assert.True(matched > 0);
    }

    private static SchedulerOptions HolidayOptions() => new SchedulerOptions
    {
        HolidayOverridesEnabled = true,
        GlobalHolidayOverrides = HolidayPresets.Classic()
    };

    private static VirtualChannelDefinition HolidayChannel()
    {
        return new VirtualChannelDefinition
        {
            Id = "holiday-christmas",
            Number = "301",
            Name = "Christmas",
            ContentType = "Mixed",
            IncludeKeywords = new List<string> { "christmas", "xmas", "holiday" },
            EnableBumpers = false,
            EnableIdents = false,
            UseHolidayOverrides = true,
            HolidayOverrides = HolidayPresets.Classic(),
            MinimumItemCount = 8,
            MinimumRuntimeMinutes = 240
        };
    }

    private static List<LiveTvContentItem> HolidayLineup(int count)
    {
        var items = new List<LiveTvContentItem>();
        for (int i = 0; i < count; i++)
        {
            if (i % 5 == 0)
            {
                items.Add(Movie("m" + i, 70 * 60 + (i % 40) * 60));
                items[items.Count - 1].Title = "Christmas Movie " + i;
                items[items.Count - 1].Tags = new List<string> { "christmas", "holiday" };
            }
            else
            {
                var ep = Ep("e" + i, "Holiday Show " + (i % 12), 1, i + 1, seconds: 22 * 60 + (i % 20) * 60, breaks: new[] { 8 * 60.0, 16 * 60.0 });
                ep.Title = "Christmas Episode " + i;
                ep.EpisodeTitle = ep.Title;
                ep.Tags = new List<string> { "christmas" };
                items.Add(ep);
            }
        }
        return items;
    }

    private static List<LiveTvContentItem> Library6922()
    {
        var items = new List<LiveTvContentItem>(6922);
        for (int i = 0; i < 6922; i++)
        {
            bool xmas = i % 40 == 0;
            if (i % 6 == 0)
            {
                var movie = Movie("libm" + i, 90 * 60);
                movie.Title = xmas ? "Christmas Movie " + i : "Movie " + i;
                movie.Tags = xmas ? new List<string> { "christmas" } : new List<string>();
                items.Add(movie);
            }
            else
            {
                var ep = Ep("libe" + i, "Series " + (i % 80), 1 + (i % 10), 1 + (i % 24), seconds: 24 * 60);
                ep.Title = xmas ? "Christmas Episode " + i : ep.Title;
                ep.EpisodeTitle = ep.Title;
                ep.Tags = xmas ? new List<string> { "christmas" } : new List<string>();
                items.Add(ep);
            }
        }
        return items;
    }

    private static string Keys(IEnumerable<BroadcastProgram> programs) =>
        string.Join("|", programs.Select(p => p.StartUtc.ToString("o") + "/" + p.EndUtc.ToString("o") + "/" + p.ProgramItemId));
}
