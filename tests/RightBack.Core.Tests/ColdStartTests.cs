using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class ColdStartTests
{
    private static readonly DateTime T0 = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

    private static List<LiveTvContentItem> Items(string id) => new() { new LiveTvContentItem { ItemId = id, MediaPath = "/m/" + id, DurationSeconds = 100 } };

    [Fact]
    public void HlsBurst_CoversTheSegmentsAPlayerWaitsFor_WithoutWaitingOnTheClock()
    {
        // The third segment is only closed by the keyframe that starts the fourth, up to one second later.
        double needed = HlsPlaylistReadiness.DefaultMinInitialSegments * LiveTvFfmpegArgs.DefaultHlsSegmentSeconds + 1;
        Assert.True(LiveTvFfmpegArgs.HlsBurstSeconds >= needed);
        Assert.Equal(4, LiveTvFfmpegArgs.DefaultBurstSeconds); // raw MPEG-TS viewers keep the short head start
    }

    [Fact]
    public void HlsWindow_KeepsAsMuchHistoryAsBeforeTheLongerBurst()
    {
        double behind = LiveTvFfmpegArgs.DefaultHlsListSize * LiveTvFfmpegArgs.DefaultHlsSegmentSeconds - LiveTvFfmpegArgs.HlsBurstSeconds;
        Assert.True(behind >= 6 * 2 - 4);
    }

    [Fact]
    public void ContentCache_WithinStaleWindow_AnswersAtOnce_AndReloadsOnceInTheBackground()
    {
        var now = T0;
        var work = new List<Action>();
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now, TimeSpan.FromMinutes(10), work.Add);
        int loads = 0;
        List<LiveTvContentItem> Load() => Items("v" + ++loads);

        Assert.Equal("v1", cache.GetOrLoad("a", Load)[0].ItemId);
        now = T0.AddSeconds(61);
        Assert.Equal("v1", cache.GetOrLoad("a", Load)[0].ItemId);
        Assert.Equal("v1", cache.GetOrLoad("a", Load)[0].ItemId);
        Assert.Equal(1, loads);
        Assert.Single(work);

        work[0]();
        Assert.Equal("v2", cache.GetOrLoad("a", Load)[0].ItemId);
        Assert.Single(work);
    }

    [Fact]
    public void ContentCache_FreshReaders_AndExpiredWindows_WaitForTheLoad()
    {
        var now = T0;
        var work = new List<Action>();
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now, TimeSpan.FromMinutes(10), work.Add);
        int loads = 0;
        List<LiveTvContentItem> Load() => Items("v" + ++loads);
        cache.GetOrLoad("a", Load);

        now = T0.AddSeconds(61);
        Assert.Equal("v2", cache.GetOrLoad("a", Load, allowStale: false)[0].ItemId);
        now = now.AddMinutes(12);
        Assert.Equal("v3", cache.GetOrLoad("a", Load)[0].ItemId);
        Assert.Empty(work);
    }

    [Fact]
    public void ContentCache_FailedBackgroundReload_KeepsTheOldList_AndTriesAgain()
    {
        var now = T0;
        var work = new List<Action>();
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now, TimeSpan.FromMinutes(10), work.Add);
        cache.GetOrLoad("a", () => Items("v1"));
        now = T0.AddSeconds(61);
        cache.GetOrLoad("a", () => throw new InvalidOperationException());
        work[0]();
        Assert.Equal("v1", cache.GetOrLoad("a", () => Items("v2"))[0].ItemId);
        Assert.Equal(2, work.Count);
    }

    [Fact]
    public void HardwareProbe_WithStaleWindow_NeverBlocksAStartAfterTheFirstProbe()
    {
        var now = T0;
        var work = new List<Action>();
        int probes = 0;
        var probe = new HardwareAccelProbe(_ => false, _ => { probes++; return string.Empty; }, () => false, () => now, TimeSpan.FromMinutes(5), TimeSpan.FromHours(24), work.Add);

        probe.Probe("ffmpeg");
        now = T0.AddMinutes(6);
        probe.Probe("ffmpeg");
        probe.Probe("ffmpeg");
        Assert.Equal(1, probes);
        Assert.Single(work);
        work[0]();
        Assert.Equal(2, probes);
        probe.Probe("ffmpeg");
        Assert.Single(work);

        now = now.AddHours(25);
        probe.Probe("ffmpeg");
        Assert.Equal(3, probes);
    }

    [Fact]
    public void LiveStreams_DoNotParkSharedPoolThreads()
    {
        // A blocking read per running ffmpeg on the thread pool made the next tune wait seconds for a free thread.
        var dir = Path.Combine(TestRepo.Root, "src", "RightBack.Emby", "LiveTv");
        foreach (var file in new[] { "EmbyLiveTvStreamer.cs", "LiveTvHlsSession.cs" })
        {
            Assert.DoesNotContain("Task.Run", File.ReadAllText(Path.Combine(dir, file)));
        }
    }
}

internal static class TestRepo
{
    public static readonly string Root = Find();

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "RightBack.Emby")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
