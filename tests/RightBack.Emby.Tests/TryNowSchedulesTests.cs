using System.Reflection;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Tests;

[CollectionDefinition("EmbyLiveTvScheduleSource", DisableParallelization = true)]
public class EmbyLiveTvScheduleSourceCollection
{
}

[Collection("EmbyLiveTvScheduleSource")]
public class TryNowSchedulesTests : IDisposable
{
    public TryNowSchedulesTests()
    {
        LiveTvScheduleSource.InvalidateSchedules();
    }

    public void Dispose()
    {
        LiveTvScheduleSource.InvalidateSchedules();
    }

    [Fact]
    public async Task EmptyCache_SlowLibraryLoad_ReturnsWithinTheTwoSecondLimit()
    {
        using var host = new EmbyHost();
        var library = SlowLibrary.Create();
        library.HoldQueries();
        var source = Source(host, library);

        var call = Task.Run(() => source.TryNowSchedules(TimeSpan.FromSeconds(2)));
        Assert.True(library.QueryStarted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Same(call, await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(3))));
        library.ReleaseQueries();
        Assert.True(library.QueryFinished.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task ConcurrentCalls_StartOneLibraryLoad()
    {
        using var host = new EmbyHost();
        var library = SlowLibrary.Create();
        library.HoldQueries();
        var source = Source(host, library);

        var first = Task.Run(() => source.TryNowSchedules(TimeSpan.FromSeconds(2)));
        var second = Task.Run(() => source.TryNowSchedules(TimeSpan.FromSeconds(2)));
        Assert.True(library.QueryStarted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Same(first, await Task.WhenAny(first, Task.Delay(TimeSpan.FromSeconds(3))));
        Assert.Same(second, await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(3))));
        library.ReleaseQueries();
        Assert.True(library.QueryFinished.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, library.Hydrations);
    }

    [Fact]
    public async Task AfterTheLoadFinishes_TheNextLookupReturnsSchedules()
    {
        using var host = new EmbyHost();
        var library = SlowLibrary.Create();
        library.HoldQueries();
        var source = Source(host, library);

        var call = Task.Run(() => source.TryNowSchedules(TimeSpan.FromSeconds(2)));
        Assert.True(library.QueryStarted.Wait(TimeSpan.FromSeconds(5)));
        Assert.Same(call, await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(3))));
        library.ReleaseQueries();
        Assert.True(library.QueryFinished.Wait(TimeSpan.FromSeconds(5)));

        LineupSchedules? schedules = null;
        var until = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < until)
        {
            schedules = source.TryNowSchedules(TimeSpan.FromSeconds(2));
            if (schedules != null)
            {
                break;
            }
            await Task.Delay(50);
        }
        Assert.NotNull(schedules);
        Assert.Equal(1, library.Hydrations);
    }

    [Fact]
    public async Task FailedLoad_CanBeRetried()
    {
        using var host = new EmbyHost();
        var library = SlowLibrary.Create();
        library.FailNextHydration();
        var source = Source(host, library);

        var failed = Task.Run(() => source.TryNowSchedules(TimeSpan.FromSeconds(2)));
        Assert.Same(failed, await Task.WhenAny(failed, Task.Delay(TimeSpan.FromSeconds(3))));
        Assert.True(library.QueryFinished.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(library.Hydrations >= 1);

        LineupSchedules? schedules = null;
        var until = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < until)
        {
            schedules = source.TryNowSchedules(TimeSpan.FromSeconds(2));
            if (schedules != null)
            {
                break;
            }
            await Task.Delay(50);
        }
        Assert.NotNull(schedules);
        Assert.True(library.Hydrations >= 2);
    }

    private static LiveTvScheduleSource Source(EmbyHost host, SlowLibrary library)
    {
        var repo = DispatchProxy.Create<IItemRepository, FakeRepo>();
        ((FakeRepo)(object)repo).Chapters = host.Chapters;
        BaseItem.LibraryManager = library.Manager;
        BaseItem.ItemRepository = repo;
        return new LiveTvScheduleSource(library.Manager, repo);
    }
}

internal class SlowLibrary : DispatchProxy
{
    private readonly ManualResetEventSlim _hold = new ManualResetEventSlim(true);
    private int _hydrations;
    private int _failNext;
    private int _queriesInHydration;

    public ManualResetEventSlim QueryStarted { get; } = new ManualResetEventSlim(false);
    public ManualResetEventSlim QueryFinished { get; } = new ManualResetEventSlim(false);
    public int Hydrations => Volatile.Read(ref _hydrations);
    public ILibraryManager Manager => (ILibraryManager)(object)this;

    public static SlowLibrary Create()
    {
        var manager = DispatchProxy.Create<ILibraryManager, SlowLibrary>();
        return (SlowLibrary)(object)manager;
    }

    public void HoldQueries()
    {
        _hold.Reset();
    }

    public void ReleaseQueries()
    {
        _hold.Set();
    }

    public void FailNextHydration()
    {
        Interlocked.Exchange(ref _failNext, 1);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "GetItemList")
        {
            if (Interlocked.Increment(ref _queriesInHydration) == 1)
            {
                Interlocked.Increment(ref _hydrations);
                QueryStarted.Set();
                QueryFinished.Reset();
            }
            if (!_hold.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("library query was not released");
            }
            if (Volatile.Read(ref _failNext) == 1 && IsEpisodeQuery(args))
            {
                Interlocked.Exchange(ref _failNext, 0);
                QueryFinished.Set();
                Interlocked.Exchange(ref _queriesInHydration, 0);
                throw new InvalidOperationException("library unavailable");
            }
            if (Volatile.Read(ref _queriesInHydration) >= 3)
            {
                Interlocked.Exchange(ref _queriesInHydration, 0);
                QueryFinished.Set();
            }
            return Array.Empty<BaseItem>();
        }
        if (targetMethod?.Name == "GetVirtualFolders")
        {
            return new List<MediaBrowser.Model.Entities.VirtualFolderInfo>();
        }
        return FakeLibrary.Default(targetMethod?.ReturnType);
    }

    private static bool IsEpisodeQuery(object?[]? args)
    {
        if (args == null || args.Length == 0 || args[0] is not InternalItemsQuery query || query.IncludeItemTypes == null)
        {
            return false;
        }
        foreach (var type in query.IncludeItemTypes)
        {
            if (string.Equals(type, "Episode", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
