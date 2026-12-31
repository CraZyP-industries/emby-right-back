using System;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests;

public class IdleTunerCleanupTests
{
    [Fact]
    public void ShouldStopHlsSession_DropsDeadPackagersImmediately_AndKeepsAFreshLivePause()
    {
        var now = new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc);
        var idle = TimeSpan.FromSeconds(30);

        Assert.True(IdleTunerCleanup.ShouldStopHlsSession(now.AddSeconds(-1), idle, false, now));
        Assert.False(IdleTunerCleanup.ShouldStopHlsSession(now.AddSeconds(-10), idle, true, now));
        Assert.True(IdleTunerCleanup.ShouldStopHlsSession(now.AddSeconds(-31), idle, true, now));
    }

    [Fact]
    public void SelectIdleOnDemandVictim_SkipsOpenMpegTs_AndPrefersDeadThenOldestIdle()
    {
        var now = new DateTime(2026, 12, 31, 18, 0, 20, DateTimeKind.Utc);
        var threshold = IdleHlsEvictionPolicy.DefaultIdleThreshold;
        var candidates = new[]
        {
            new OnDemandSessionCandidate { SessionId = "watching", LastAccessUtc = now.AddSeconds(-40), OpenMpegTs = true, HlsAlive = true },
            new OnDemandSessionCandidate { SessionId = "fresh", LastAccessUtc = now.AddSeconds(-2), OpenMpegTs = false, HlsAlive = true },
            new OnDemandSessionCandidate { SessionId = "idle-old", LastAccessUtc = now.AddSeconds(-20), OpenMpegTs = false, HlsAlive = true },
            new OnDemandSessionCandidate { SessionId = "idle-newer", LastAccessUtc = now.AddSeconds(-9), OpenMpegTs = false, HlsAlive = true }
        };

        Assert.Equal("idle-old", IdleTunerCleanup.SelectIdleOnDemandVictim(candidates, now, threshold));

        var withDead = new[]
        {
            candidates[0],
            candidates[2],
            new OnDemandSessionCandidate { SessionId = "dead-hls", LastAccessUtc = now.AddSeconds(-1), OpenMpegTs = false, HlsAlive = false }
        };
        Assert.Equal("dead-hls", IdleTunerCleanup.SelectIdleOnDemandVictim(withDead, now, threshold));
    }

    [Fact]
    public void SelectIdleOnDemandVictim_ReturnsNullWhenEverySessionIsActiveOrFresh()
    {
        var now = new DateTime(2026, 12, 31, 18, 0, 20, DateTimeKind.Utc);
        var candidates = new[]
        {
            new OnDemandSessionCandidate { SessionId = "watching", LastAccessUtc = now.AddSeconds(-40), OpenMpegTs = true, HlsAlive = true },
            new OnDemandSessionCandidate { SessionId = "fresh", LastAccessUtc = now.AddSeconds(-3), OpenMpegTs = false, HlsAlive = true }
        };
        Assert.Null(IdleTunerCleanup.SelectIdleOnDemandVictim(candidates, now, IdleHlsEvictionPolicy.DefaultIdleThreshold));
    }
}
