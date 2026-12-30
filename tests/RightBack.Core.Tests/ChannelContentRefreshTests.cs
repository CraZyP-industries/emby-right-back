using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class ChannelContentRefreshTests
{
    private static readonly DateTime T0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Snap
    {
        public string Tag = "";
    }

    private static LiveTvContentItem Item(string id, string tag)
    {
        return new LiveTvContentItem
        {
            ItemId = id,
            Title = id,
            MediaPath = "/m/" + id + ".mkv",
            DurationSeconds = 1320,
            Tags = string.IsNullOrEmpty(tag) ? new List<string>() : new List<string> { tag }
        };
    }

    private sealed class Harness
    {
        public DateTime Now = T0;
        public readonly List<Action> Work = new List<Action>();
        public readonly Snap Library = new Snap();
        public int SnapshotLoads;
        public int ChannelLoads;
        public int GuideLoads;
        public readonly LiveTvLibraryRefresh<Snap> Refresh;

        public Harness()
        {
            var snapshots = new LibrarySnapshotCache<Snap>(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(30), () => Now, Work.Add, TimeSpan.FromMinutes(2));
            var channels = new ChannelContentCache(TimeSpan.FromSeconds(60), () => Now, TimeSpan.FromMinutes(10), Work.Add);
            var guide = new RefreshingCache<LineupSchedules>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), () => Now, Work.Add);
            var now = new RefreshingCache<LineupSchedules>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), () => Now, Work.Add);
            Refresh = new LiveTvLibraryRefresh<Snap>(snapshots, channels, guide, now);
        }

        public Snap LoadSnapshot()
        {
            SnapshotLoads++;
            return new Snap { Tag = Library.Tag };
        }

        public List<LiveTvContentItem> Tune(string channel)
        {
            return Refresh.GetChannel(channel, "lib", LoadSnapshot, snap =>
            {
                ChannelLoads++;
                return new List<LiveTvContentItem> { Item(channel, snap.Tag) };
            });
        }

        public LineupSchedules Guide()
        {
            Refresh.GetSnapshot("lib", LoadSnapshot, out _);
            return Refresh.Guide.Get(() =>
            {
                GuideLoads++;
                var snap = Refresh.GetSnapshot("lib", LoadSnapshot, out _);
                var schedules = new LineupSchedules(Array.Empty<VirtualChannelDefinition>(), Now, Now.AddHours(1));
                schedules.Set("ch", new List<BroadcastProgram>(), string.IsNullOrEmpty(snap.Tag) ? 0 : 1);
                return schedules;
            }, out _);
        }

        public void TouchSnapshot()
        {
            Refresh.GetSnapshot("lib", LoadSnapshot, out _);
        }

        public void Drain()
        {
            int guard = 0;
            while (Work.Count > 0)
            {
                if (++guard > 30)
                {
                    throw new InvalidOperationException("background refresh did not settle");
                }
                var next = Work[0];
                Work.RemoveAt(0);
                next();
            }
        }
    }

    [Fact]
    public void PendingWindow_ManyTunesAndGuideReads_DoNotReloadChannelsOrGuideAgain()
    {
        var h = new Harness();
        h.Tune("a");
        h.Tune("b");
        h.Guide();
        Assert.Equal(1, h.SnapshotLoads);
        Assert.Equal(2, h.ChannelLoads);
        Assert.Equal(1, h.GuideLoads);

        h.Library.Tag = "wbrb-original-filler";
        h.Refresh.MarkLibraryChanged();
        int channelBefore = h.ChannelLoads;
        int guideBefore = h.GuideLoads;
        for (int i = 0; i < 8; i++)
        {
            Assert.Empty(h.Tune("a")[0].Tags);
            Assert.Empty(h.Tune("b")[0].Tags);
            h.Guide();
        }
        h.Drain();
        Assert.Equal(channelBefore, h.ChannelLoads);
        Assert.Equal(guideBefore, h.GuideLoads);
        Assert.Equal(1, h.SnapshotLoads);
    }

    [Fact]
    public void AfterChangeDelay_CachedCallersStillStartOneSnapshotRefresh()
    {
        var h = new Harness();
        h.Tune("a");
        h.Guide();
        h.Library.Tag = "wbrb-original-filler";
        h.Refresh.MarkLibraryChanged();

        h.Now = T0.AddMinutes(2);
        int channelBefore = h.ChannelLoads;
        h.TouchSnapshot();
        Assert.Equal(1, h.SnapshotLoads);
        Assert.Single(h.Work);
        Assert.Empty(h.Tune("a")[0].Tags);
        Assert.Equal(channelBefore, h.ChannelLoads);
        h.Drain();
        Assert.Equal(2, h.SnapshotLoads);
        Assert.Equal(channelBefore, h.ChannelLoads);

        h.TouchSnapshot();
        h.Drain();
        Assert.Equal(2, h.SnapshotLoads);
    }

    [Fact]
    public void AfterNewSnapshot_EachUsedChannelLoadsOnce_AndTagsArrive()
    {
        var h = new Harness();
        h.Tune("a");
        h.Tune("b");
        h.Guide();
        h.Library.Tag = "wbrb-original-filler";
        h.Refresh.MarkLibraryChanged();

        h.Now = T0.AddMinutes(2);
        h.Tune("a");
        h.Drain();
        Assert.True(h.SnapshotLoads >= 2);

        int channelBefore = h.ChannelLoads;
        Assert.Empty(h.Tune("a")[0].Tags);
        h.Drain();
        Assert.Contains("wbrb-original-filler", h.Tune("a")[0].Tags);
        Assert.Empty(h.Tune("b")[0].Tags);
        h.Drain();
        Assert.Contains("wbrb-original-filler", h.Tune("b")[0].Tags);
        Assert.Equal(channelBefore + 2, h.ChannelLoads);

        h.Library.Tag = "";
        h.Refresh.MarkLibraryChanged();
        h.Now = h.Now.AddMinutes(2);
        h.Tune("a");
        h.Drain();
        h.Tune("a");
        h.Drain();
        Assert.Empty(h.Tune("a")[0].Tags);
        h.Tune("b");
        h.Drain();
        Assert.Empty(h.Tune("b")[0].Tags);
        int channelAfterRemove = h.ChannelLoads;
        h.Tune("a");
        h.Tune("b");
        Assert.Equal(channelAfterRemove, h.ChannelLoads);
    }

    [Fact]
    public void CachedNowLookups_TouchTheLibrarySnapshot()
    {
        var root = FindRoot();
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var source = File.ReadAllText(Path.Combine(root, "src", host, "LiveTv", "LiveTvScheduleSource.cs"));
            int method = source.IndexOf("public LineupSchedules TryNowSchedules(TimeSpan wait)", StringComparison.Ordinal);
            Assert.True(method >= 0, host + " is missing TryNowSchedules");
            int next = source.IndexOf("public LineupSchedules RebuildGuideSchedules()", method, StringComparison.Ordinal);
            Assert.True(next > method, host + " TryNowSchedules bounds");
            Assert.Contains("TouchLibrarySnapshot();", source.Substring(method, next - method));
        }
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public async Task ChangeDuringSnapshotLoad_StaysPending()
    {
        var now = T0;
        var work = new List<Action>();
        var cache = new LibrarySnapshotCache<Snap>(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(30), () => now, work.Add, TimeSpan.FromMinutes(2));
        int loads = 0;
        var started = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        Snap Load()
        {
            int n = Interlocked.Increment(ref loads);
            if (n == 2)
            {
                started.Set();
                release.Wait(TimeSpan.FromSeconds(5));
            }
            return new Snap { Tag = "v" + n };
        }

        Assert.Equal("v1", cache.Get("lib", Load, out _).Tag);
        now = T0.AddMinutes(2);
        cache.MarkChanged();
        Assert.Equal("v1", cache.Get("lib", Load, out var stale).Tag);
        Assert.Equal(LibrarySnapshotCacheStatus.Stale, stale);
        Assert.Single(work);
        var refresh = Task.Run(work[0]);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        cache.MarkChanged();
        release.Set();
        await refresh;
        Assert.True(cache.ChangePending);
        Assert.Equal(2, loads);
    }

    [Fact]
    public void ContinuousLibraryEvents_StayBoundedByTheChangeDelay()
    {
        var h = new Harness();
        h.Tune("a");
        h.Guide();
        for (int minute = 0; minute < 6; minute++)
        {
            h.Refresh.MarkLibraryChanged();
            h.Tune("a");
            h.Guide();
            h.Drain();
            h.Now = h.Now.AddMinutes(1);
        }
        Assert.True(h.SnapshotLoads <= 4, "snapshot loads " + h.SnapshotLoads);
        Assert.True(h.ChannelLoads <= 4, "channel loads " + h.ChannelLoads);
        Assert.True(h.GuideLoads <= 8, "guide loads " + h.GuideLoads);
    }

    [Fact]
    public void LibraryChange_ReturnsTheOldListAtOnce_AndOneRefreshRunsForManyCallersAndEvents()
    {
        var now = T0;
        var work = new List<Action>();
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now, TimeSpan.FromMinutes(10), work.Add);
        int loads = 0;
        List<LiveTvContentItem> Load()
        {
            loads++;
            return new List<LiveTvContentItem> { Item("v" + loads, "") };
        }

        Assert.Equal("v1", cache.GetOrLoad("ch", Load)[0].ItemId);
        cache.MarkChanged();
        cache.MarkChanged();
        Assert.Equal("v1", cache.GetOrLoad("ch", Load)[0].ItemId);
        Assert.Equal("v1", cache.GetOrLoad("ch", Load)[0].ItemId);
        Assert.Equal(1, loads);
        Assert.Single(work);
        work[0]();
        Assert.Equal("v2", cache.GetOrLoad("ch", Load)[0].ItemId);
    }
}
