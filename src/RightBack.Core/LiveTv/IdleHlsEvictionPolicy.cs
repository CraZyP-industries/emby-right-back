using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>Snapshot of one HLS session considered for idle eviction.</summary>
    public sealed class HlsSessionCandidate
    {
        public string Key { get; set; }

        public DateTime LastAccessUtc { get; set; }

        public bool IsAlive { get; set; } = true;
    }

    /// <summary>
    /// Decides which idle HLS session (if any) may be closed to free a stream slot when the
    /// shared concurrent stream cap is full.
    /// - Only HLS sessions are candidates; raw MPEG-TS connections are never evicted.
    /// - Active sessions (accessed within IdleEvictionThreshold, default 8 seconds) are never evicted.
    /// - Among eligible idle sessions, the least recently used (oldest LastAccessUtc) is chosen.
    /// - Dead sessions (IsAlive == false) are always eligible first.
    /// </summary>
    public static class IdleHlsEvictionPolicy
    {
        public static readonly TimeSpan DefaultIdleThreshold = TimeSpan.FromSeconds(8);

        public static string SelectVictimKey(IEnumerable<HlsSessionCandidate> candidates, DateTime nowUtc)
        {
            return SelectVictimKey(candidates, nowUtc, DefaultIdleThreshold);
        }

        public static string SelectVictimKey(IEnumerable<HlsSessionCandidate> candidates, DateTime nowUtc, TimeSpan idleThreshold)
        {
            if (candidates == null)
            {
                return null;
            }
            if (idleThreshold < TimeSpan.Zero)
            {
                idleThreshold = TimeSpan.Zero;
            }

            HlsSessionCandidate bestDead = null;
            HlsSessionCandidate bestIdle = null;

            foreach (var c in candidates)
            {
                if (c == null || string.IsNullOrEmpty(c.Key))
                {
                    continue;
                }
                if (!c.IsAlive)
                {
                    if (bestDead == null || c.LastAccessUtc < bestDead.LastAccessUtc)
                    {
                        bestDead = c;
                    }
                    continue;
                }
                if (nowUtc - c.LastAccessUtc >= idleThreshold)
                {
                    if (bestIdle == null || c.LastAccessUtc < bestIdle.LastAccessUtc)
                    {
                        bestIdle = c;
                    }
                }
            }

            return bestDead != null ? bestDead.Key : bestIdle?.Key;
        }
    }

    /// <summary>
    /// Thread-safe shared stream slot counter with optional idle-eviction callback.
    /// Never invokes the eviction callback while holding its internal lock, preventing lock-order deadlocks.
    /// </summary>
    public sealed class StreamSlotLimiter
    {
        private readonly object _sync = new object();
        private int _active;

        public int Active
        {
            get
            {
                lock (_sync)
                {
                    return _active;
                }
            }
        }

        /// <summary>
        /// Takes a slot if fewer than <paramref name="max"/> are in use. When full and
        /// <paramref name="tryEvictIdle"/> is provided, invokes it outside the lock and retries
        /// until a slot is acquired or no idle session can be evicted.
        /// </summary>
        public bool TryAcquire(int max, out Action release, Func<bool> tryEvictIdle = null)
        {
            int cap = Math.Max(1, max);
            int maxAttempts = cap + 2;
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                lock (_sync)
                {
                    if (_active < cap)
                    {
                        _active++;
                        release = CreateRelease();
                        return true;
                    }
                }

                if (tryEvictIdle == null || !tryEvictIdle())
                {
                    release = null;
                    return false;
                }
            }

            release = null;
            return false;
        }

        private Action CreateRelease()
        {
            bool released = false;
            return () =>
            {
                lock (_sync)
                {
                    if (!released)
                    {
                        released = true;
                        _active--;
                    }
                }
            };
        }
    }
}
