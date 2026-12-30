using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class ChannelContentRefreshTests
{
    private static readonly DateTime T0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    private static LiveTvContentItem Item(string id, params string[] tags)
    {
        return new LiveTvContentItem
        {
            ItemId = id,
            Title = id,
            MediaPath = "/m/" + id + ".mkv",
            DurationSeconds = 1320,
            Tags = tags.ToList()
        };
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
            return new List<LiveTvContentItem> { Item("v" + loads) };
        }

        Assert.Equal("v1", cache.GetOrLoad("ch", Load)[0].ItemId);
        cache.MarkChanged();
        cache.MarkChanged();
        cache.MarkChanged();

        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("v1", cache.GetOrLoad("ch", Load)[0].ItemId);
        Assert.Equal("v1", cache.GetOrLoad("ch", Load)[0].ItemId);
        Assert.Equal("v1", cache.GetOrLoad("ch", Load)[0].ItemId);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 500);
        Assert.Equal(1, loads);
        Assert.Single(work);

        work[0]();
        Assert.Equal("v2", cache.GetOrLoad("ch", Load)[0].ItemId);
        Assert.Equal(2, loads);
    }

    [Fact]
    public void ChangeDuringRefresh_StartsAnotherRefresh()
    {
        var now = T0;
        var work = new List<Action>();
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now, TimeSpan.FromMinutes(10), work.Add);
        int loads = 0;
        List<LiveTvContentItem> Load()
        {
            loads++;
            return new List<LiveTvContentItem> { Item("v" + loads) };
        }

        cache.GetOrLoad("ch", Load);
        cache.MarkChanged();
        cache.GetOrLoad("ch", Load);
        Assert.Single(work);

        cache.MarkChanged();
        work[0]();
        Assert.Equal(2, work.Count);
        work[1]();
        Assert.Equal("v3", cache.GetOrLoad("ch", Load)[0].ItemId);
        Assert.Equal(3, loads);
    }

    [Fact]
    public void FailedRefresh_KeepsTheOldList()
    {
        var now = T0;
        var work = new List<Action>();
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now, TimeSpan.FromMinutes(10), work.Add);
        cache.GetOrLoad("ch", () => new List<LiveTvContentItem> { Item("old") });
        cache.MarkChanged();
        Assert.Equal("old", cache.GetOrLoad("ch", () => throw new InvalidOperationException("library down"))[0].ItemId);
        work[0]();
        Assert.Equal("old", cache.GetOrLoad("ch", () => new List<LiveTvContentItem> { Item("new") })[0].ItemId);
        Assert.Equal(2, work.Count);
        work[1]();
        Assert.Equal("new", cache.GetOrLoad("ch", () => new List<LiveTvContentItem> { Item("new") })[0].ItemId);
    }

    [Fact]
    public void TagAddAndRemove_ReachTheChannelList_EvenWhenTheLibrarySnapshotWasStale()
    {
        var now = T0;
        var work = new List<Action>();
        var snapshots = new LibrarySnapshotCache<List<LiveTvContentItem>>(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(30), () => now, work.Add, TimeSpan.FromMinutes(2));
        var channels = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now, TimeSpan.FromMinutes(10), work.Add);
        var library = new List<LiveTvContentItem> { Item("ep1") };
        int snapshotLoads = 0;

        List<LiveTvContentItem> LoadSnapshot()
        {
            snapshotLoads++;
            return library.Select(i => i.Clone()).ToList();
        }

        List<LiveTvContentItem> LoadChannel()
        {
            return snapshots.Get("lib", LoadSnapshot, out _);
        }

        List<LiveTvContentItem> Tune()
        {
            return channels.GetOrLoad("ch", LoadChannel, () => snapshots.ChangePending);
        }

        Assert.Empty(Tune()[0].Tags);
        library[0].Tags = new List<string> { "wbrb-original-filler" };
        snapshots.MarkChanged();
        channels.MarkChanged();

        Assert.Empty(Tune()[0].Tags);
        Assert.NotEmpty(work);
        Drain(work);
        Assert.Empty(Tune()[0].Tags);

        now = T0.AddMinutes(2);
        Tune();
        Drain(work);
        Tune();
        Drain(work);
        var tagged = Tune();
        Assert.Contains("wbrb-original-filler", tagged[0].Tags);

        library[0].Tags = new List<string>();
        snapshots.MarkChanged();
        channels.MarkChanged();
        Assert.Contains("wbrb-original-filler", Tune()[0].Tags);
        now = now.AddMinutes(2);
        Tune();
        Drain(work);
        Tune();
        Drain(work);
        Assert.Empty(Tune()[0].Tags);
        Assert.True(snapshotLoads >= 2);
    }

    private static void Drain(List<Action> work)
    {
        int guard = 0;
        while (work.Count > 0)
        {
            if (++guard > 20)
            {
                throw new InvalidOperationException("background refresh did not settle");
            }
            var next = work[0];
            work.RemoveAt(0);
            next();
        }
    }
}
