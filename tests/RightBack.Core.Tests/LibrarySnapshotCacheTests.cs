using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class LibrarySnapshotCacheTests
{
    private static readonly DateTime T0 = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ConcurrentCalls_CoalesceIntoOneHydration()
    {
        var cache = new LibrarySnapshotCache<string>();
        int loads = 0;
        var started = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        string Load()
        {
            Interlocked.Increment(ref loads);
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return "snap";
        }

        var tasks = new Task<string>[8];
        for (int i = 0; i < tasks.Length; i++)
        {
            tasks[i] = Task.Run(() => cache.Get("lib", Load, out _));
        }
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        await Task.Delay(50);
        release.Set();
        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, loads);
        Assert.All(results, value => Assert.Equal("snap", value));
    }

    [Fact]
    public void StaleSnapshot_ReturnsImmediately_WhileBackgroundRefreshRuns()
    {
        var now = T0;
        var work = new List<Action>();
        var cache = new LibrarySnapshotCache<string>(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(30), () => now, work.Add);
        int loads = 0;
        string Load() => "v" + Interlocked.Increment(ref loads);

        Assert.Equal("v1", cache.Get("lib", Load, out var first));
        Assert.Equal(LibrarySnapshotCacheStatus.Miss, first);

        now = T0.AddMinutes(21);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("v1", cache.Get("lib", Load, out var stale));
        sw.Stop();
        Assert.Equal(LibrarySnapshotCacheStatus.Stale, stale);
        Assert.True(sw.ElapsedMilliseconds < 500);
        Assert.Equal(1, loads);
        Assert.Single(work);

        work[0]();
        Assert.Equal("v2", cache.Get("lib", Load, out var hit));
        Assert.Equal(LibrarySnapshotCacheStatus.Hit, hit);
        Assert.Equal(2, loads);
    }

    [Fact]
    public void SnapshotReuse_SurvivesMoreThanSixtySeconds_AcrossChannels()
    {
        var now = T0;
        var cache = new LibrarySnapshotCache<string>(clock: () => now);
        int loads = 0;
        string Load() => "library-" + Interlocked.Increment(ref loads);

        Assert.Equal("library-1", cache.Get("break", Load, out _));
        now = T0.AddSeconds(61);
        Assert.Equal("library-1", cache.Get("break", Load, out var second));
        Assert.Equal(LibrarySnapshotCacheStatus.Hit, second);
        now = T0.AddSeconds(90);
        Assert.Equal("library-1", cache.Get("break", Load, out var third));
        Assert.Equal(LibrarySnapshotCacheStatus.Hit, third);
        Assert.Equal(1, loads);
    }

    [Fact]
    public async Task BeginRefresh_EmptyCache_ReturnsWithoutWaiting_AndCoalescesLoads()
    {
        var work = new List<Action>();
        var cache = new LibrarySnapshotCache<string>(runInBackground: work.Add);
        int loads = 0;
        var started = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        string Load()
        {
            Interlocked.Increment(ref loads);
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return "snap";
        }

        var first = cache.BeginRefresh("lib", Load);
        var second = cache.BeginRefresh("lib", Load);
        Assert.False(first.IsCompleted);
        Assert.Same(first, second);
        Assert.Single(work);
        var run = Task.Run(work[0]);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, loads);
        release.Set();
        Assert.Equal("snap", await first);
        await run;
        Assert.True(cache.HasValue);
    }

    [Fact]
    public async Task BeginRefresh_FailedLoad_CanBeRetried()
    {
        var work = new List<Action>();
        var cache = new LibrarySnapshotCache<string>(runInBackground: work.Add);
        int loads = 0;
        string Load()
        {
            if (Interlocked.Increment(ref loads) == 1)
            {
                throw new InvalidOperationException("library unavailable");
            }
            return "snap";
        }

        var failed = cache.BeginRefresh("lib", Load);
        work[0]();
        await Assert.ThrowsAsync<InvalidOperationException>(() => failed);
        Assert.False(cache.HasValue);

        var retry = cache.BeginRefresh("lib", Load);
        work[1]();
        Assert.Equal("snap", await retry);
        Assert.Equal(2, loads);
    }

    [Fact]
    public async Task BeginRefresh_LoadStartedBeforeInvalidate_DoesNotReplaceNewerState()
    {
        var work = new List<Action>();
        var cache = new LibrarySnapshotCache<string>(runInBackground: work.Add);
        var started = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        string Load()
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return "old";
        }

        var pending = cache.BeginRefresh("lib", Load);
        var run = Task.Run(work[0]);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));
        cache.Invalidate();
        release.Set();
        Assert.Equal("old", await pending);
        await run;
        Assert.False(cache.HasValue);
    }

    [Fact]
    public void Hosts_ShareTheCoreSnapshotCache()
    {
        var root = FindRoot();
        var emby = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "LiveTv", "LiveTvScheduleSource.cs"));
        var jellyfin = File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "LiveTv", "LiveTvScheduleSource.cs"));
        Assert.Contains("LibrarySnapshotCache<LibrarySnapshot>", emby);
        Assert.Contains("LibrarySnapshotCache<LibrarySnapshot>", jellyfin);
        Assert.Contains("query_ms=", emby);
        Assert.Contains("query_ms=", jellyfin);
        Assert.Contains("copy_ms=", emby);
        Assert.Contains("copy_ms=", jellyfin);
        Assert.Contains("collections_ms=", emby);
        Assert.Contains("collections_ms=", jellyfin);
        Assert.Contains("total_ms=", emby);
        Assert.Contains("total_ms=", jellyfin);
        Assert.DoesNotContain("ttl <= TimeSpan.Zero", emby);
        Assert.DoesNotContain("ttl <= TimeSpan.Zero", jellyfin);
        Assert.DoesNotContain("item.HasImage(ImageType.Primary)", emby);
        Assert.DoesNotContain("item.HasImage(ImageType.Primary)", jellyfin);
        var embyChannels = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        var jellyfinChannels = File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "Api", "LiveTvService.cs"));
        Assert.Contains("TryNowSchedules", embyChannels);
        Assert.Contains("TryNowSchedules", jellyfinChannels);
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
