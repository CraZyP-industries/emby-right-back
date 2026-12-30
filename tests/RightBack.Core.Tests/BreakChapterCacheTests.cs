using System.Diagnostics;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class BreakChapterCacheTests
{
    [Fact]
    public void SameStamp_ReadsHostChaptersOnce()
    {
        var cache = new BreakChapterCache();
        int reads = 0;
        long stamp = BreakChapterCache.Stamp(new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc), 1320);
        List<double> Reader()
        {
            reads++;
            return new List<double> { 480, 960 };
        }

        var first = cache.GetOrRead("item-1", stamp, Reader);
        var second = cache.GetOrRead("item-1", stamp, Reader);
        Assert.Equal(1, reads);
        Assert.Equal(first, second);
        first[0] = 1;
        Assert.Equal(480, cache.GetOrRead("item-1", stamp, Reader)[0]);
    }

    [Fact]
    public void StampChange_ReadsAgain()
    {
        var cache = new BreakChapterCache();
        int reads = 0;
        List<double> Reader()
        {
            reads++;
            return new List<double> { reads };
        }

        cache.GetOrRead("item-2", 1, Reader);
        cache.GetOrRead("item-2", 2, Reader);
        Assert.Equal(2, reads);
    }

    [Fact]
    public void ConcurrentCallers_ShareOneHostRead()
    {
        var cache = new BreakChapterCache();
        int reads = 0;
        var started = new ManualResetEventSlim(false);
        List<double> Reader()
        {
            Interlocked.Increment(ref reads);
            started.Set();
            Thread.Sleep(40);
            return new List<double> { 12 };
        }

        var results = new List<double>[8];
        var threads = new Thread[8];
        for (int i = 0; i < threads.Length; i++)
        {
            int index = i;
            threads[i] = new Thread(() => results[index] = cache.GetOrRead("shared", 7, Reader));
            threads[i].Start();
        }
        foreach (var thread in threads)
        {
            thread.Join();
        }
        Assert.Equal(1, reads);
        Assert.All(results, r => Assert.Equal(new[] { 12.0 }, r));
    }

    [Fact]
    public void DifferentItems_DoNotSerializeOnOneGlobalIoLock()
    {
        var cache = new BreakChapterCache();
        int entered = 0;
        var bothInside = new ManualResetEventSlim(false);
        var failed = false;
        List<double> Reader()
        {
            if (Interlocked.Increment(ref entered) >= 2)
            {
                bothInside.Set();
            }
            if (!bothInside.Wait(TimeSpan.FromSeconds(5)))
            {
                failed = true;
            }
            return new List<double> { 1 };
        }

        Parallel.For(0, 2, i => cache.GetOrRead("item-" + i, 1, Reader));
        Assert.False(failed, "chapter readers ran one after another; reads for different items shared one lock");
        Assert.True(bothInside.IsSet);
    }
}
