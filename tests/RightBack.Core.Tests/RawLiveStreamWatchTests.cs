using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class RawLiveStreamWatchTests
{
    [Fact]
    public void DefaultStallTimeout_Is90Seconds_LongerThanHlsIdleEviction()
    {
        Assert.Equal(TimeSpan.FromSeconds(90), RawLiveStreamPolicy.DefaultStallTimeout);
        Assert.True(RawLiveStreamPolicy.DefaultStallTimeout > IdleHlsEvictionPolicy.DefaultIdleThreshold);
        Assert.True(RawLiveStreamPolicy.DefaultStallTimeout > TimeSpan.FromSeconds(16),
            "A 32 KiB flush at 16 kbit/s takes about 16 seconds; the stall window must be longer.");
    }

    [Fact]
    public void StalledReader_IsClosedOnce_AndSlotReleaseRunsOnce()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        var limiter = new StreamSlotLimiter();
        Assert.True(limiter.TryAcquire(1, out var release));
        int closes = 0;
        var handle = registry.Register(() =>
        {
            closes++;
            release();
            release();
        });
        handle.BeginWrite();

        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.False(registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.Equal(1, limiter.Active);

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.Equal(1, closes);
        Assert.Equal(1, handle.CloseCount);
        Assert.Equal(0, limiter.Active);
        Assert.Equal(0, registry.ActiveCount);

        handle.Complete();
        handle.NoteProgress();
        Assert.False(registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.Equal(1, closes);
        Assert.Equal(0, limiter.Active);
    }

    [Fact]
    public void ActiveAndSlowReaders_ThatKeepCompletingWrites_AreNotClosed()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        int closes = 0;
        var active = registry.Register(() => closes++);
        var slow = registry.Register(() => closes++);

        for (int i = 0; i < 8; i++)
        {
            active.BeginWrite();
            slow.BeginWrite();
            clock.Advance(TimeSpan.FromSeconds(2));
            active.NoteProgress();
            slow.NoteProgress();
        }

        Assert.Equal(0, registry.SweepStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.Equal(0, closes);
        Assert.Equal(2, registry.ActiveCount);
        active.Complete();
        slow.Complete();
    }

    [Fact]
    public void PausedReader_ThatResumesBeforeTimeout_IsNotClosed()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        int closes = 0;
        var handle = registry.Register(() => closes++);
        handle.BeginWrite();
        clock.Advance(TimeSpan.FromSeconds(4));
        handle.NoteProgress();
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.False(registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.Equal(0, closes);
        handle.Complete();
    }

    [Fact]
    public void ResumeDuringReclaimCheck_DoesNotCloseTheStream()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        int closes = 0;
        var handle = registry.Register(() => closes++);
        handle.BeginWrite();
        clock.Advance(TimeSpan.FromSeconds(5));
        handle.NoteProgress();
        Assert.False(registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.Equal(0, closes);
        handle.Complete();
    }

    [Fact]
    public void DrainingReader_WithOngoingProgress_IsNotTreatedAsDead()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        int closes = 0;
        var handle = registry.Register(() => closes++);
        for (int i = 0; i < 10; i++)
        {
            handle.BeginWrite();
            clock.Advance(TimeSpan.FromMilliseconds(200));
            handle.NoteProgress();
        }
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(0, registry.SweepStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.Equal(0, closes);
        handle.Complete();
    }

    [Fact]
    public void CapFull_ReclaimsStalledRawBeforeRefusing_AndKeeps503WhenAllAreActive()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        var limiter = new StreamSlotLimiter();
        const int cap = 4;
        var handles = new List<RawLiveStreamHandle>();
        for (int i = 0; i < cap; i++)
        {
            Assert.True(limiter.TryAcquire(cap, out var release));
            var handle = registry.Register(() => release());
            handle.BeginWrite();
            handles.Add(handle);
        }
        Assert.Equal(cap, limiter.Active);

        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.True(limiter.TryAcquire(cap, out var newRelease, () => registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5))));
        Assert.Equal(cap, limiter.Active);
        Assert.Equal(cap - 1, registry.ActiveCount);

        foreach (var left in handles.Where(h => !h.IsClosed))
        {
            left.NoteProgress();
        }
        Assert.False(limiter.TryAcquire(cap, out var refused, () => registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5))));
        Assert.Null(refused);
        Assert.Equal(cap, limiter.Active);

        newRelease();
        foreach (var left in handles.Where(h => !h.IsClosed))
        {
            left.Complete();
        }
    }

    [Fact]
    public void StandbyHlsPolicy_IsUnchanged_AndRawWatchDoesNotSelectHlsVictims()
    {
        var now = new DateTime(2026, 12, 30, 12, 0, 10, DateTimeKind.Utc);
        var candidates = new[]
        {
            new HlsSessionCandidate
            {
                Key = "standby",
                LastAccessUtc = now.AddSeconds(-1),
                IsAlive = true,
                HasViewerRoles = true,
                LastActiveUtc = null,
                StandbyOrderUtc = now.AddSeconds(-20)
            },
            new HlsSessionCandidate
            {
                Key = "watched",
                LastAccessUtc = now.AddSeconds(-1),
                IsAlive = true,
                HasViewerRoles = true,
                LastActiveUtc = now.AddSeconds(-1),
                StandbyOrderUtc = now.AddSeconds(-1)
            }
        };

        Assert.Null(IdleHlsEvictionPolicy.SelectVictimKey(candidates, now, IdleHlsEvictionPolicy.DefaultIdleThreshold, allowStandby: false));
        Assert.Equal("standby", IdleHlsEvictionPolicy.SelectVictimKey(candidates, now, IdleHlsEvictionPolicy.DefaultIdleThreshold, allowStandby: true));
    }

    [Fact]
    public void NeverStartedWriter_IsClosedAfterStallTimeout()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        int closes = 0;
        var handle = registry.Register(() => closes++);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(1, registry.SweepStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.Equal(1, closes);
        Assert.True(handle.IsClosed);
    }

    [Fact]
    public void SilentSource_WithReadyReader_IsNotClosedOrReclaimed_ThenResumes()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        var limiter = new StreamSlotLimiter();
        Assert.True(limiter.TryAcquire(1, out var release));
        int closes = 0;
        var handle = registry.Register(() =>
        {
            closes++;
            release();
        });
        handle.NoteBodyStarted();
        handle.BeginWrite();
        handle.NoteProgress();
        clock.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal(0, registry.SweepStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.False(registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5)));
        Assert.False(limiter.TryAcquire(1, out _, () => registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5))));
        Assert.Equal(0, closes);
        Assert.Equal(1, limiter.Active);
        Assert.Equal(1, registry.ActiveCount);

        handle.BeginWrite();
        handle.NoteProgress();
        Assert.Equal(0, closes);
        Assert.False(handle.IsClosed);
        handle.Complete();
        release();
    }

    [Fact]
    public void PendingWrite_PastTimeout_IsClosedAndReclaimedAtTheCap()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        using var registry = new RawLiveStreamRegistry(TimeSpan.FromSeconds(5), clock.Now, startTimer: false);
        var limiter = new StreamSlotLimiter();
        Assert.True(limiter.TryAcquire(1, out var release));
        int closes = 0;
        var handle = registry.Register(() =>
        {
            closes++;
            release();
        });
        handle.NoteBodyStarted();
        handle.BeginWrite();
        clock.Advance(TimeSpan.FromSeconds(5));

        Assert.True(limiter.TryAcquire(1, out var next, () => registry.TryReclaimStalled(clock.Now(), TimeSpan.FromSeconds(5))));
        Assert.Equal(1, closes);
        Assert.Equal(1, handle.CloseCount);
        Assert.Equal(1, limiter.Active);
        next();
    }

    private sealed class ManualClock
    {
        private DateTime _now;
        public ManualClock(DateTime now) { _now = now; }
        public DateTime Now() => _now;
        public void Advance(TimeSpan delta) { _now += delta; }
    }
}
