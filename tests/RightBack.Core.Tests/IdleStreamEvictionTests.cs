using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests
{
    public class IdleStreamEvictionTests
    {
        [Fact]
        public void SelectVictimKey_NeverEvictsActiveSessionsUnder8Seconds()
        {
            var now = new DateTime(2026, 12, 23, 12, 0, 10, DateTimeKind.Utc);
            var candidates = new[]
            {
                new HlsSessionCandidate { Key = "ch1", LastAccessUtc = now.AddSeconds(-1), IsAlive = true },
                new HlsSessionCandidate { Key = "ch2", LastAccessUtc = now.AddSeconds(-7.5), IsAlive = true }
            };

            var victim = IdleHlsEvictionPolicy.SelectVictimKey(candidates, now);
            Assert.Null(victim);
        }

        [Fact]
        public void SelectVictimKey_PicksLeastRecentlyUsedIdleSessionAtOrOver8Seconds()
        {
            var now = new DateTime(2026, 12, 23, 12, 0, 30, DateTimeKind.Utc);
            var candidates = new[]
            {
                new HlsSessionCandidate { Key = "active", LastAccessUtc = now.AddSeconds(-2), IsAlive = true },
                new HlsSessionCandidate { Key = "idle-10s", LastAccessUtc = now.AddSeconds(-10), IsAlive = true },
                new HlsSessionCandidate { Key = "idle-20s", LastAccessUtc = now.AddSeconds(-20), IsAlive = true },
                new HlsSessionCandidate { Key = "idle-8s", LastAccessUtc = now.AddSeconds(-8), IsAlive = true }
            };

            var victim = IdleHlsEvictionPolicy.SelectVictimKey(candidates, now);
            Assert.Equal("idle-20s", victim);
        }

        [Fact]
        public void SelectVictimKey_PrefersDeadSessionOverLiveIdleSession()
        {
            var now = new DateTime(2026, 12, 23, 12, 0, 30, DateTimeKind.Utc);
            var candidates = new[]
            {
                new HlsSessionCandidate { Key = "idle-25s", LastAccessUtc = now.AddSeconds(-25), IsAlive = true },
                new HlsSessionCandidate { Key = "dead-1s", LastAccessUtc = now.AddSeconds(-1), IsAlive = false }
            };

            var victim = IdleHlsEvictionPolicy.SelectVictimKey(candidates, now);
            Assert.Equal("dead-1s", victim);
        }

        [Fact]
        public void StreamSlotLimiter_EvictsIdleHlsForBothHlsAndRawMpegTs_AndNeverEvictsRawMpegTs()
        {
            var limiter = new StreamSlotLimiter();
            const int cap = 4;
            var now = new DateTime(2026, 12, 23, 12, 0, 30, DateTimeKind.Utc);

            // Simulate 2 raw MPEG-TS streams (never in HLS table) + 2 HLS streams (1 active, 1 idle 12s).
            Assert.True(limiter.TryAcquire(cap, out var raw1));
            Assert.True(limiter.TryAcquire(cap, out var raw2));
            Assert.True(limiter.TryAcquire(cap, out var hlsActiveRelease));
            Assert.True(limiter.TryAcquire(cap, out var hlsIdleRelease));
            Assert.Equal(4, limiter.Active);

            var hlsSessions = new Dictionary<string, (DateTime lastAccess, Action release)>
            {
                ["ch-active"] = (now.AddSeconds(-2), hlsActiveRelease),
                ["ch-idle"] = (now.AddSeconds(-12), hlsIdleRelease)
            };

            Func<bool> tryEvictIdle = () =>
            {
                var list = new List<HlsSessionCandidate>();
                foreach (var kv in hlsSessions)
                {
                    list.Add(new HlsSessionCandidate { Key = kv.Key, LastAccessUtc = kv.Value.lastAccess, IsAlive = true });
                }
                var victim = IdleHlsEvictionPolicy.SelectVictimKey(list, now);
                if (victim == null) return false;
                var rel = hlsSessions[victim].release;
                hlsSessions.Remove(victim);
                rel();
                return true;
            };

            // 5th stream (e.g. raw MPEG-TS or new HLS channel) evicts "ch-idle" and succeeds.
            Assert.True(limiter.TryAcquire(cap, out var newStreamRelease, tryEvictIdle));
            Assert.Equal(4, limiter.Active);
            Assert.False(hlsSessions.ContainsKey("ch-idle"));
            Assert.True(hlsSessions.ContainsKey("ch-active"));

            // Now all 4 slots are active (2 raw MPEG-TS + 1 active HLS + 1 new stream): 6th request is refused.
            Assert.False(limiter.TryAcquire(cap, out var refused, tryEvictIdle));
            Assert.Null(refused);
            Assert.Equal(4, limiter.Active);

            raw1();
            raw2();
            hlsActiveRelease();
            newStreamRelease();
            Assert.Equal(0, limiter.Active);
        }

        [Fact]
        public async Task StreamSlotLimiter_IsThreadSafeUnderConcurrentAcquireEvictRelease()
        {
            var limiter = new StreamSlotLimiter();
            const int cap = 4;
            int maxObserved = 0;
            var tasks = new List<Task>();

            for (int i = 0; i < 32; i++)
            {
                tasks.Add(Task.Run(() =>
                {
                    for (int j = 0; j < 100; j++)
                    {
                        if (limiter.TryAcquire(cap, out var release))
                        {
                            int cur = limiter.Active;
                            int prev;
                            do
                            {
                                prev = maxObserved;
                                if (cur <= prev) break;
                            } while (Interlocked.CompareExchange(ref maxObserved, cur, prev) != prev);

                            release();
                            release(); // idempotent double-release check
                        }
                    }
                }));
            }

            await Task.WhenAll(tasks);
            Assert.InRange(maxObserved, 1, cap);
            Assert.Equal(0, limiter.Active);
        }
    }
}
