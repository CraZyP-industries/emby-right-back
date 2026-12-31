using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class GuideSyncTests
{
    private static readonly DateTime Now = V150TestKit.DayStartUtc.AddHours(12);

    private static List<LiveTvContentItem> Library(int count = 40) =>
        Enumerable.Range(0, count).Select(i => V150TestKit.Ep("e" + i, "Series " + i % 5, 1, i + 1, seconds: 1300 + 37 * (i % 11), breaks: new[] { 400.0, 800.0 })).ToList();

    private static string Text(BroadcastProgram p) => p.StartUtc.ToString("dd HH:mm:ss.fff") + "-" + p.EndUtc.ToString("HH:mm:ss.fff") + " " + p.ProgramItemId;

    [Fact]
    public void Guide_BuiltTheDayBefore_MatchesTheLiveScheduleAfterMidnight()
    {
        var channel = V150TestKit.Channel();
        var items = Library();
        var midnight = V150TestKit.DayStartUtc.AddDays(1);
        VirtualChannelScheduler S() => V150TestKit.Scheduler(V150TestKit.Commercials(30));

        var guide = S().BuildGuide(channel, items, midnight.AddHours(-5), midnight.AddHours(19));
        for (int hour = 0; hour < 19; hour++)
        {
            var at = midnight.AddHours(hour).AddMinutes(7);
            var live = S().GetCurrentPlaybackPlan(channel, items, at).CurrentProgram;
            Assert.Equal(Text(live), Text(guide.Single(p => p.StartUtc <= at && at < p.EndUtc)));
        }

        // Playback and the guide share one continuous timeline, including the evening program that runs past midnight.
        var schedule = S().BuildSchedule(channel, items, midnight.AddHours(-5), midnight.AddHours(19));
        Assert.Equal(guide.Select(Text), schedule.Select(Text));
        var spanning = guide.Single(p => p.StartUtc < midnight && p.EndUtc > midnight);
        Assert.True(spanning.EndUtc > midnight);
        var next = guide.First(p => p.StartUtc >= spanning.EndUtc);
        Assert.Equal(spanning.EndUtc, next.StartUtc);
    }

    [Fact]
    public void Guide_LetsTheLastEveningProgramFinishPastMidnight_WithNoGapOrOverlap()
    {
        var channel = V150TestKit.Channel();
        var guide = V150TestKit.Scheduler(V150TestKit.Commercials(30)).BuildGuide(channel, Library(), Now, Now.AddHours(48));
        var midnight = V150TestKit.DayStartUtc.AddDays(1);
        var spanning = guide.Single(p => p.StartUtc < midnight && p.EndUtc > midnight);
        var next = guide.First(p => p.StartUtc >= spanning.EndUtc);
        Assert.Equal(spanning.EndUtc, next.StartUtc);
        Assert.True(spanning.EndUtc > midnight);
        for (int i = 1; i < guide.Count; i++)
        {
            Assert.True((guide[i].StartUtc - guide[i - 1].EndUtc).Duration() < TimeSpan.FromSeconds(1), Text(guide[i]));
        }
        Assert.All(guide, p =>
        {
            Assert.Equal((p.EndUtc - p.StartUtc).TotalSeconds, p.TotalDurationSeconds, 2);
            Assert.Equal(p.TotalDurationSeconds, p.Segments.Sum(s => s.DurationSeconds), 2);
        });
    }

    [Fact]
    public void Guide_InsideOneDay_IsTheSchedule()
    {
        var channel = V150TestKit.Channel();
        var guide = V150TestKit.Scheduler().BuildGuide(channel, Library(), Now, Now.AddHours(6));
        var schedule = V150TestKit.Scheduler().BuildSchedule(channel, Library(), Now, Now.AddHours(6));
        Assert.Equal(schedule.Select(Text), guide.Select(Text));
    }

    [Fact]
    public void Xmltv_CanUseTheCombinedChannelIds()
    {
        var channel = V150TestKit.Channel("old");
        var map = new Dictionary<string, List<BroadcastProgram>> { ["old"] = V150TestKit.Scheduler().BuildGuide(channel, Library(), Now, Now.AddHours(2)) };
        var combined = XmltvGuideBuilder.Build(new[] { channel }, map, new XmltvGuideOptions { TvgIdPrefix = XmltvGuideOptions.CombinedTvgIdPrefix });
        Assert.Contains("<channel id=\"rightback.old\">", combined);
        Assert.Contains("channel=\"rightback.old\"", combined);
        Assert.DoesNotContain("wbrb.old", combined);
        Assert.Contains("channel=\"wbrb.old\"", XmltvGuideBuilder.Build(new[] { channel }, map));
    }

    private static GuideSnapshot Snap(DateTime from, List<LiveTvContentItem>? items = null, string name = "Test", int hours = 48)
    {
        var channel = V150TestKit.Channel();
        channel.Name = name;
        var map = new Dictionary<string, List<BroadcastProgram>> { [channel.Id] = V150TestKit.Scheduler().BuildGuide(channel, items ?? Library(), from, from.AddHours(hours)) };
        return GuideSnapshot.From(new[] { channel }, map, from, from.AddHours(hours));
    }

    [Fact]
    public void Snapshot_StaysEqualAsTimePasses_AndSeesRealChanges()
    {
        var imported = Snap(Now);
        for (int h = 0; h < 40; h += 3)
        {
            Assert.True(imported.Matches(Snap(Now.AddHours(h)), Now.AddHours(h)), "hour " + h);
        }
        Assert.False(imported.Matches(Snap(Now, Library(41)), Now));
        Assert.False(imported.Matches(Snap(Now, name: "Renamed"), Now));
        var longer = Library();
        longer[3].DurationSeconds += 60;
        Assert.False(imported.Matches(Snap(Now, longer), Now));
    }

    private static GuideSyncPlanner Imported(GuideSnapshot snapshot)
    {
        var planner = new GuideSyncPlanner();
        planner.ImportStarted();
        planner.GuideServed(snapshot);
        planner.ImportCompleted(true);
        return planner;
    }

    [Fact]
    public void Planner_DoesNothingWhileTheImportedGuideIsRight()
    {
        var planner = Imported(Snap(Now));
        Assert.False(planner.Decide(Snap(Now), Now).Refresh);
        Assert.False(planner.Decide(Snap(Now.AddHours(20)), Now.AddHours(20)).Refresh);
        Assert.True(planner.Decide(Snap(Now.AddHours(37)), Now.AddHours(37)).Refresh); // 11 hours of listings left
    }

    [Fact]
    public void Planner_AShortGuide_IsNotRefreshedInALoop()
    {
        var planner = Imported(Snap(Now, hours: 6));
        Assert.False(planner.Decide(Snap(Now.AddMinutes(20)), Now.AddMinutes(20)).Refresh);
        Assert.False(planner.Decide(Snap(Now.AddHours(2)), Now.AddHours(2)).Refresh);
        Assert.True(planner.Decide(Snap(Now.AddHours(4)), Now.AddHours(4)).Refresh);
    }

    [Fact]
    public void Planner_RefreshesOnceForAChange_ThenSettles()
    {
        var planner = Imported(Snap(Now));
        var changed = Snap(Now, Library(41));
        Assert.True(planner.Decide(changed, Now).Refresh);
        planner.ImportStarted();
        planner.GuideServed(changed);
        planner.ImportCompleted(true);
        Assert.False(planner.Decide(changed, Now.AddMinutes(1)).Refresh);

        var again = planner.Decide(Snap(Now, Library(42)), Now.AddMinutes(2));
        Assert.False(again.Refresh);
        Assert.Equal(Now + GuideSyncPlanner.MinRefreshInterval, again.RetryAtUtc);
        Assert.True(planner.Decide(Snap(Now, Library(42)), Now + GuideSyncPlanner.MinRefreshInterval).Refresh);
    }

    [Fact]
    public void Planner_RefreshesHourlyWhileABreakScanRuns_ThenCatchesUp()
    {
        var planner = Imported(Snap(Now));
        Assert.True(planner.Decide(Snap(Now, Library(41)), Now, breakScanRunning: true).Refresh);
        planner.ImportStarted();
        planner.GuideServed(Snap(Now, Library(41)));
        planner.ImportCompleted(true);

        var next = Snap(Now, Library(42));
        var wait = planner.Decide(next, Now.AddMinutes(30), breakScanRunning: true);
        Assert.False(wait.Refresh);
        Assert.Equal(Now.AddHours(1), wait.RetryAtUtc);
        Assert.True(planner.Decide(next, Now.AddMinutes(31)).Refresh); // the scan ended
    }

    [Fact]
    public void Planner_IgnoresGuideRequestsFromOtherClients()
    {
        var planner = Imported(Snap(Now));
        var changed = Snap(Now, Library(41));
        planner.GuideServed(changed); // for example a browser: Emby still has the old listings
        Assert.True(planner.Decide(changed, Now).Refresh);
    }

    [Fact]
    public void Planner_BacksOffWhenEmbyNeverFetchesTheGuide()
    {
        var planner = new GuideSyncPlanner();
        var current = Snap(Now);
        var at = Now;
        foreach (var hours in new[] { 1, 2, 4, 8, 16, 24, 24 })
        {
            Assert.True(planner.Decide(current, at).Refresh);
            planner.ImportStarted();
            planner.ImportCompleted(true);
            Assert.Equal(at.AddHours(hours), planner.Decide(current, at.AddMinutes(1)).RetryAtUtc);
            at = at.AddHours(hours);
        }
    }

    [Fact]
    public void Planner_AFailedImportDoesNotCount()
    {
        var planner = new GuideSyncPlanner();
        planner.ImportStarted();
        planner.GuideServed(Snap(Now));
        planner.ImportCompleted(false);
        Assert.True(planner.Decide(Snap(Now), Now).Refresh);
    }

    [Fact]
    public void Planner_DebouncesABurstOfChanges_ButNotForever()
    {
        var planner = new GuideSyncPlanner();
        var quiet = TimeSpan.FromMinutes(2);
        Assert.Equal(Now.AddMinutes(2), planner.RequestCheck(Now, quiet));
        Assert.Equal(Now.AddMinutes(7), planner.RequestCheck(Now.AddMinutes(5), quiet));
        Assert.Equal(Now.AddMinutes(15), planner.RequestCheck(Now.AddMinutes(14), quiet));
        planner.CheckStarted();
        Assert.Equal(Now.AddMinutes(18), planner.RequestCheck(Now.AddMinutes(16), quiet));
    }

    [Theory]
    [InlineData("http://nas:8096/RightBack/LiveTv/guide.xmltv?api_key=x", true)]
    [InlineData("http://nas:8096/emby/rightback/livetv/guide", true)]
    [InlineData("http://nas:8096/RightBack/LiveTv/Combined/guide.xmltv?api_key=x", true)]
    [InlineData("https://epg.example.com/guide.xml", false)]
    [InlineData("https://epg.example.com/guide.xml?next=/RightBack/LiveTv/guide", false)]
    [InlineData("/config/guide.xml", false)]
    [InlineData(null, false)]
    public void PluginGuidePath_IsRecognized(string? path, bool expected)
    {
        Assert.Equal(expected, GuideSyncPlanner.IsPluginGuidePath(path));
    }

    [Fact]
    public void AutoRefreshSetting_IsOnByDefault_AndOnTheSettingsPage()
    {
        var src = Path.Combine(TestRepo.Root, "src", "RightBack.Emby");
        Assert.Contains("public bool LiveTvGuideAutoRefresh { get; set; } = true;", File.ReadAllText(Path.Combine(src, "PluginConfiguration.cs")));
        Assert.Contains("id=\"chkLiveTvGuideAutoRefresh\"", File.ReadAllText(Path.Combine(src, "Configuration", "configPage.html")));
        Assert.Contains("config.LiveTvGuideAutoRefresh = page.querySelector('#chkLiveTvGuideAutoRefresh').checked;", File.ReadAllText(Path.Combine(src, "Configuration", "configPage.js")));
    }
}
