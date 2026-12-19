using RightBack.Core.Filler;

namespace RightBack.Core.Tests;

public class RecentClipTrackerTests
{
    private sealed class Clock
    {
        public DateTimeOffset Now = new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero);
        public DateTimeOffset Get() => Now;
    }

    [Fact]
    public void Default_Cooldown_Is60Minutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(60), new InMemoryRecentClipTracker().Cooldown);
    }

    [Fact]
    public void ServedClip_IsOnCooldown_Until60MinutesPass()
    {
        var clock = new Clock();
        var tracker = new InMemoryRecentClipTracker(60, clock.Get);
        tracker.MarkServed(new[] { "a" });

        Assert.True(tracker.IsOnCooldown("a"));
        clock.Now = clock.Now.AddMinutes(59);
        Assert.True(tracker.IsOnCooldown("a"));
        clock.Now = clock.Now.AddMinutes(1);
        Assert.False(tracker.IsOnCooldown("a"));
        Assert.Null(tracker.LastServed("a"));
    }

    [Fact]
    public void UnknownClip_IsNotOnCooldown()
    {
        Assert.False(new InMemoryRecentClipTracker().IsOnCooldown("nope"));
        Assert.False(new InMemoryRecentClipTracker().IsOnCooldown(null!));
    }

    [Fact]
    public void Prune_RemovesExpiredEntries()
    {
        var clock = new Clock();
        var tracker = new InMemoryRecentClipTracker(60, clock.Get);
        tracker.MarkServed(new[] { "a", "b" });
        Assert.Equal(2, tracker.Count);
        clock.Now = clock.Now.AddMinutes(30);
        tracker.MarkServed(new[] { "c" });
        clock.Now = clock.Now.AddMinutes(31);
        tracker.Prune();
        Assert.Equal(1, tracker.Count);
        Assert.True(tracker.IsOnCooldown("c"));
    }

    [Fact]
    public void ZeroCooldown_DisablesTracking()
    {
        var tracker = new InMemoryRecentClipTracker(0);
        tracker.MarkServed(new[] { "a" });
        Assert.False(tracker.IsOnCooldown("a"));
    }

    [Fact]
    public void Configurable_Window_IsHonored()
    {
        var clock = new Clock();
        var tracker = new InMemoryRecentClipTracker(10, clock.Get);
        tracker.MarkServed(new[] { "a" });
        clock.Now = clock.Now.AddMinutes(11);
        Assert.False(tracker.IsOnCooldown("a"));
    }

    [Fact]
    public void Concurrent_Access_IsThreadSafe()
    {
        var tracker = new InMemoryRecentClipTracker(60);
        Parallel.For(0, 8, t =>
        {
            for (int i = 0; i < 500; i++)
            {
                tracker.MarkServed(new[] { "c" + (i % 50) });
                _ = tracker.IsOnCooldown("c" + (i % 50));
                tracker.Prune();
            }
        });
        Assert.Equal(50, tracker.Count);
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        var tracker = new InMemoryRecentClipTracker(60);
        tracker.MarkServed(new[] { "a" });
        tracker.Clear();
        Assert.Equal(0, tracker.Count);
    }
}
