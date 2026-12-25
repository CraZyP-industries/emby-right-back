using System.Diagnostics;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

[Collection("LiveTvTimeline")]
public class LiveTvGuideAndPlanPerfTests
{
    [Fact]
    public void TwentyEightChannels_GuideAndLivePlan_StayFast_OnChristmasDay()
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var library = Library(560);
        var channels = Channels(28);
        var at = new DateTime(2026, 12, 25, 1, 58, 0, DateTimeKind.Utc);
        Assert.True(library.Count >= 500);

        var coldGuide = Stopwatch.StartNew();
        var guides = new List<BroadcastProgram>[channels.Count];
        Parallel.For(0, channels.Count, i =>
        {
            var scheduler = Scheduler(Commercials(30));
            scheduler.TimelineSalt = "guide-perf";
            guides[i] = scheduler.BuildGuide(channels[i], Pool(library, channels[i], i), at, at.AddHours(48));
        });
        coldGuide.Stop();
        Assert.True(coldGuide.ElapsedMilliseconds < 3000, "cold 28-channel guide took " + coldGuide.ElapsedMilliseconds + " ms");
        Assert.All(guides, g => Assert.NotEmpty(g));

        var warmGuide = Stopwatch.StartNew();
        Parallel.For(0, channels.Count, i =>
        {
            var scheduler = Scheduler(Commercials(30));
            scheduler.TimelineSalt = "guide-perf";
            var again = scheduler.BuildGuide(channels[i], Pool(library, channels[i], i), at, at.AddHours(48));
            Assert.Equal(guides[i].Count, again.Count);
        });
        warmGuide.Stop();
        Assert.True(warmGuide.ElapsedMilliseconds < 100, "warm 28-channel guide took " + warmGuide.ElapsedMilliseconds + " ms");

        var moviePool = Pool(library, channels[0], 0);
        var nickPool = Pool(library, channels[1], 1);
        Assert.True(moviePool.Count + nickPool.Count >= 200);
        AssertPlan("movie-night", channels[0], moviePool, at);
        AssertPlan("nickelodeon", channels[1], nickPool, at);

        VirtualChannelScheduler.InvalidateTimelineCache();
        var wide = Channel("wide-library");
        wide.ContentType = "Mixed";
        var wideScheduler = Scheduler(Commercials(30));
        wideScheduler.TimelineSalt = "wide-perf";
        var wideCold = Stopwatch.StartNew();
        var wideGuide = wideScheduler.BuildGuide(wide, library, at, at.AddHours(48));
        wideCold.Stop();
        Assert.NotEmpty(wideGuide);
        Assert.True(wideCold.ElapsedMilliseconds < 3000, "cold 560-item channel guide took " + wideCold.ElapsedMilliseconds + " ms");
    }

    [Fact]
    public void CachedSchedule_LivePlan_MatchesAFreshBuild()
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var channel = Channel("movie-night");
        channel.ContentType = "Movie";
        var items = Library(80).Where(i => i.IsMovie).ToList();
        var at = new DateTime(2026, 12, 25, 1, 58, 0, DateTimeKind.Utc);
        var scheduler = Scheduler(Commercials(30));
        scheduler.TimelineSalt = "plan-match";
        var guide = scheduler.BuildGuide(channel, items, at.AddSeconds(-1), at.AddHours(6));
        var fromGuide = VirtualChannelScheduler.PlanFromSchedule(channel, guide, at);
        var fresh = scheduler.GetCurrentPlaybackPlan(channel, items, at, 6 * 3600);
        Assert.NotNull(fromGuide.CurrentProgram);
        Assert.Equal(fresh.CurrentProgram.ProgramItemId, fromGuide.CurrentProgram.ProgramItemId);
        Assert.Equal(fresh.CurrentProgram.StartUtc, fromGuide.CurrentProgram.StartUtc);
        Assert.Equal(fresh.SeekSeconds, fromGuide.SeekSeconds);
    }

    private static void AssertPlan(string name, VirtualChannelDefinition channel, List<LiveTvContentItem> items, DateTime at)
    {
        VirtualChannelScheduler.InvalidateTimelineCache();
        var scheduler = Scheduler(Commercials(30));
        scheduler.TimelineSalt = "plan-" + name;
        var cold = Stopwatch.StartNew();
        var first = scheduler.GetCurrentPlaybackPlan(channel, items, at, 6 * 3600);
        cold.Stop();
        Assert.True(cold.ElapsedMilliseconds < 2000, "cold " + name + " plan took " + cold.ElapsedMilliseconds + " ms");
        Assert.NotNull(first.CurrentProgram);

        var warm = Stopwatch.StartNew();
        var second = scheduler.GetCurrentPlaybackPlan(channel, items, at, 6 * 3600);
        var fromGuide = VirtualChannelScheduler.PlanFromSchedule(channel, scheduler.BuildGuide(channel, items, at.AddSeconds(-1), at.AddHours(6)), at);
        warm.Stop();
        Assert.True(warm.ElapsedMilliseconds < 200, "warm " + name + " plan took " + warm.ElapsedMilliseconds + " ms");
        Assert.Equal(first.CurrentProgram.ProgramItemId, second.CurrentProgram.ProgramItemId);
        Assert.Equal(first.SeekSeconds, second.SeekSeconds);
        Assert.Equal(first.CurrentProgram.ProgramItemId, fromGuide.CurrentProgram.ProgramItemId);
    }

    private static List<VirtualChannelDefinition> Channels(int count)
    {
        var list = new List<VirtualChannelDefinition>();
        for (int i = 0; i < count; i++)
        {
            var channel = Channel(i == 0 ? "movie-night" : i == 1 ? "nickelodeon" : "ch-" + i);
            channel.Number = (100 + i).ToString();
            channel.ContentType = i == 0 ? "Movie" : "Episode";
            channel.EnableBumpers = false;
            channel.EnableIdents = false;
            list.Add(channel);
        }
        return list;
    }

    private static List<LiveTvContentItem> Pool(List<LiveTvContentItem> library, VirtualChannelDefinition channel, int index)
    {
        var typed = new List<LiveTvContentItem>();
        foreach (var item in library)
        {
            if (channel.ContentType == "Movie" && !item.IsMovie) continue;
            if (channel.ContentType == "Episode" && item.IsMovie) continue;
            typed.Add(item);
        }
        if (index <= 1)
        {
            return typed;
        }
        var slice = new List<LiveTvContentItem>();
        for (int i = 0; i < typed.Count; i++)
        {
            if (i % 26 == index % 26)
            {
                slice.Add(typed[i]);
            }
        }
        return slice.Count > 0 ? slice : typed;
    }

    private static List<LiveTvContentItem> Library(int count)
    {
        var items = new List<LiveTvContentItem>(count);
        for (int i = 0; i < count; i++)
        {
            if (i % 4 == 0)
            {
                items.Add(Movie("m" + i, 88 * 60 + (i % 20) * 30));
            }
            else
            {
                items.Add(Ep("e" + i, "Series " + (i % 18), 1 + (i % 6), 1 + (i % 20), seconds: 22 * 60 + (i % 8) * 30, breaks: new[] { 8 * 60.0, 16 * 60.0 }));
            }
        }
        return items;
    }
}
