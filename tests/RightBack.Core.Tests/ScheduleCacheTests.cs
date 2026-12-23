using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class ScheduleCacheTests
{
    private DateTime _now = DayStartUtc.AddHours(12);
    private readonly List<Action> _background = new List<Action>();
    private int _builds;

    private RefreshingCache<string> Cache() => new RefreshingCache<string>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), () => _now, _background.Add);

    private string Build() => "v" + ++_builds;

    private void RunBackground()
    {
        var work = _background.ToArray();
        _background.Clear();
        foreach (var w in work) w();
    }

    [Fact]
    public void RepeatedCalls_DoNotBuildAgain()
    {
        var cache = Cache();
        Assert.False(cache.HasValue);
        Assert.Equal("v1", cache.Get(Build, out var first));
        Assert.Equal(ClientCacheStatus.Miss, first);
        _now = _now.AddMinutes(4);
        Assert.Equal("v1", cache.Get(Build, out var second));
        Assert.Equal(ClientCacheStatus.Hit, second);
        Assert.Equal(1, _builds);
        Assert.Empty(_background);
    }

    [Fact]
    public void AnOldValue_IsServedAtOnce_WhileOneBackgroundBuildReplacesIt()
    {
        var cache = Cache();
        cache.Get(Build);
        _now = _now.AddMinutes(6);
        Assert.Equal("v1", cache.Get(Build, out var status));
        Assert.Equal(ClientCacheStatus.Stale, status);
        Assert.Equal("v1", cache.Get(Build));
        Assert.Single(_background);
        RunBackground();
        Assert.Equal("v2", cache.Get(Build, out status));
        Assert.Equal(ClientCacheStatus.Hit, status);
    }

    [Fact]
    public void ATooOldValue_IsNotServed()
    {
        var cache = Cache();
        cache.Get(Build);
        _now = _now.AddMinutes(15);
        Assert.False(cache.HasValue);
        Assert.Equal("v2", cache.Get(Build, out var status));
        Assert.Equal(ClientCacheStatus.Miss, status);
    }

    [Fact]
    public void Invalidate_ForcesABuild_AndDropsTheResultOfAnOlderOne()
    {
        var cache = Cache();
        Assert.Equal("old settings", cache.Get(() => { cache.Invalidate(); return "old settings"; }));
        Assert.False(cache.HasValue);
        Assert.Equal("v1", cache.Get(Build));
        cache.Invalidate();
        Assert.Equal("v2", cache.Get(Build));
    }

    [Fact]
    public void MarkChanged_RebuildsOnceTheValueIsAMinuteOld()
    {
        var cache = Cache();
        cache.Get(Build);
        cache.MarkChanged();
        Assert.Equal("v1", cache.Get(Build, out var status));
        Assert.Equal(ClientCacheStatus.Hit, status);
        _now = _now.AddMinutes(1);
        Assert.Equal("v1", cache.Get(Build, out status));
        Assert.Equal(ClientCacheStatus.Stale, status);
        RunBackground();
        _now = _now.AddMinutes(1);
        Assert.Equal("v2", cache.Get(Build, out status));
        Assert.Equal(ClientCacheStatus.Hit, status);
    }

    [Fact]
    public void AChangeDuringABuild_StillCausesAnotherBuild()
    {
        var cache = Cache();
        cache.Get(() => { cache.MarkChanged(); return Build(); });
        _now = _now.AddMinutes(1);
        cache.Get(Build, out var status);
        Assert.Equal(ClientCacheStatus.Stale, status);
    }

    [Fact]
    public void FailedBuilds_AreNotKept_AndKeepTheOldValueInUse()
    {
        var cache = Cache();
        Assert.Throws<InvalidOperationException>(() => cache.Get(() => throw new InvalidOperationException()));
        Assert.Equal("v1", cache.Get(Build));
        _now = _now.AddMinutes(6);
        cache.Get(() => throw new InvalidOperationException());
        RunBackground();
        Assert.Equal("v1", cache.Get(Build));
        RunBackground();
        Assert.Equal("v2", cache.Get(Build));
    }

    [Fact]
    public void Rebuild_ReplacesAFreshValue()
    {
        var cache = Cache();
        cache.Get(Build);
        Assert.Equal("v2", cache.Rebuild(Build));
        Assert.Equal("v2", cache.Get(Build, out var status));
        Assert.Equal(ClientCacheStatus.Hit, status);
    }

    [Fact]
    public async Task CallersAtTheSameTime_ShareOneBuild()
    {
        var cache = new RefreshingCache<string>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));
        var started = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        int builds = 0;
        string Slow()
        {
            Interlocked.Increment(ref builds);
            started.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return "slow";
        }
        var first = Task.Run(() => cache.Get(Slow));
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
        var others = Enumerable.Range(0, 4).Select(_ => Task.Run(() => cache.Get(Slow))).ToArray();
        await Task.Delay(50);
        release.Set();
        Assert.Equal("slow", await first);
        Assert.All(await Task.WhenAll(others), v => Assert.Equal("slow", v));
        Assert.Equal(1, builds);
    }

    private static List<LiveTvContentItem> Items() => Enumerable.Range(1, 40).Select(i =>
    {
        var e = Ep("e" + i, "Show " + i % 4, 1, i, null, 1300 + i, 400, 800);
        e.ImagePath = "/Items/" + i + "/Images/Primary?maxWidth=400";
        return e;
    }).ToList();

    private static LineupSchedules Schedules(DateTime from, double hours, VirtualChannelDefinition channel)
    {
        var s = new LineupSchedules(new[] { channel }, from, from.AddHours(hours));
        s.Set(channel.Id, Scheduler(Commercials(30)).BuildGuide(channel, Items(), from, from.AddHours(hours)), 40);
        return s;
    }

    [Theory]
    [InlineData(6)]
    [InlineData(48)]
    public void AWindowOfACachedBuild_EqualsAFreshBuildForThatWindow(double hours)
    {
        var channel = Channel();
        var builtAt = DayStartUtc.AddHours(23.8);
        var cached = Schedules(builtAt, 48.5, channel);
        foreach (var minutes in new[] { 0, 7, 14.9 }) // crosses midnight UTC
        {
            var now = builtAt.AddMinutes(minutes);
            var fresh = Scheduler(Commercials(30)).BuildGuide(channel, Items(), now, now.AddHours(hours));
            var window = cached.Window(now, now.AddHours(hours))[channel.Id];
            Assert.Equal(fresh.Select(p => (p.ProgramItemId, p.StartUtc, p.EndUtc)), window.Select(p => (p.ProgramItemId, p.StartUtc, p.EndUtc)));
        }
    }

    [Fact]
    public void NowAndNext_FollowTheClock_AndAgreeWithPlayback()
    {
        var channel = Channel();
        var scheduler = Scheduler(Commercials(30));
        var cached = Schedules(_now, 6.5, channel);
        var seen = new HashSet<string>();
        for (int m = 0; m < 15 * 4; m++)
        {
            var at = _now.AddSeconds(m * 15 + 0.5);
            cached.NowAndNext(channel.Id, at, out var now, out var next);
            var plan = scheduler.GetCurrentPlaybackPlan(channel, Items(), at);
            Assert.Equal(plan.CurrentProgram.ProgramItemId, now.ProgramItemId);
            Assert.Equal(plan.CurrentSegment.Kind, now.SegmentAt(at).Kind);
            Assert.Equal(now.EndUtc, next.StartUtc);
            seen.Add(now.SegmentAt(at).Kind.ToString());
        }
        Assert.Equal(2, seen.Count);
        cached.NowAndNext("unknown", _now, out var none, out var noNext);
        Assert.Null(none);
        Assert.Null(noNext);
        Assert.Equal(40, cached.ContentCount(channel.Id));
        Assert.Equal(0, cached.ContentCount("unknown"));
    }

    [Fact]
    public void EachAddress_GetsItsOwnGuide_AndARepeatIsTheSameDocument()
    {
        var s = Schedules(_now, 6.5, Channel());
        var lan = s.GuideXml("http://192.168.1.5:8096/emby");
        var wan = s.GuideXml("https://tv.example.com");
        Assert.Same(lan, s.GuideXml("http://192.168.1.5:8096/emby"));
        Assert.Contains("http://192.168.1.5:8096/emby/Items/", System.Text.Encoding.UTF8.GetString(lan));
        Assert.DoesNotContain("example.com", System.Text.Encoding.UTF8.GetString(lan));
        Assert.Contains("https://tv.example.com/Items/", System.Text.Encoding.UTF8.GetString(wan));
        Assert.DoesNotContain("192.168.1.5", System.Text.Encoding.UTF8.GetString(wan));
        for (int i = 0; i < 20; i++)
        {
            Assert.Contains("http://h" + i + "/Items/", System.Text.Encoding.UTF8.GetString(s.GuideXml("http://h" + i)));
        }
    }

    [Fact]
    public void ContentCache_Store_IsUsedByTheNextTune()
    {
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => _now);
        cache.Store("a", Items());
        Assert.Equal(40, cache.GetOrLoad("a", () => throw new InvalidOperationException()).Count);
        cache.Ttl = TimeSpan.Zero;
        cache.Store("b", Items());
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void StationMatching_IsTheSame_WhenManyClipsShareAStation()
    {
        var index = new InMemoryFillerIndex();
        index.ReplaceAll(Enumerable.Range(0, 60).Select(i => new FillerClip
        {
            ItemId = "f" + i.ToString("00"), Name = i % 2 == 0 ? "Bumper brb" : "Spot", Type = i % 2 == 0 ? FillerClipType.Bump : FillerClipType.StationId,
            Channel = new[] { "ny_wnbc", "cbs", null }[i % 3], DurationSeconds = 5
        }));
        Assert.Equal(new[] { "ny_wnbc" }, index.ResolveChannelKeys("nbc"));
        for (int seed = 0; seed < 10; seed++)
        {
            Assert.Equal("ny_wnbc", BumperSelector.SelectBumperOut(index, "nbc", null, null, new Random(seed)).Clip.Channel);
            Assert.Equal(FillerClipType.StationId, BumperSelector.SelectIdent(index, "nbc", null, null, new Random(seed)).Clip.Type);
        }
        Assert.Equal(60, index.Query(new FillerQuery()).Count);
    }
}
