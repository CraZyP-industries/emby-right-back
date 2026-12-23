using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>Snapshot of one HLS session considered for eviction.</summary>
    public sealed class HlsSessionCandidate
    {
        public string Key { get; set; }

        public DateTime LastAccessUtc { get; set; }

        public bool IsAlive { get; set; } = true;

        /// <summary>True when viewer roles are known. False treats every request as active viewing.</summary>
        public bool HasViewerRoles { get; set; }

        /// <summary>Latest request from a viewer who is watching (not standby), or null when there was none.</summary>
        public DateTime? LastActiveUtc { get; set; }

        /// <summary>Orders standby sessions: when someone last watched it, or when it started if nobody has.</summary>
        public DateTime StandbyOrderUtc { get; set; }
    }

    /// <summary>
    /// Decides which HLS session (if any) may be closed to free a stream slot when the
    /// shared concurrent stream cap is full: dead, then idle, then standby-only.
    /// - Only HLS sessions are candidates; raw MPEG-TS connections are never evicted.
    /// - A session any viewer is watching (an active request within the threshold, default 8 seconds) is never evicted.
    /// - A session kept warm only by standby requests may be evicted, but only for a stream someone will watch. A standby
    ///   request never evicts another standby: the evicted player keeps polling, and the two would restart each other forever.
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

        public static string SelectVictimKey(IEnumerable<HlsSessionCandidate> candidates, DateTime nowUtc, TimeSpan idleThreshold, bool allowStandby = false)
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
            HlsSessionCandidate bestStandby = null;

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
                    continue;
                }
                if (allowStandby && c.HasViewerRoles
                    && (!c.LastActiveUtc.HasValue || nowUtc - c.LastActiveUtc.Value >= idleThreshold)
                    && (bestStandby == null || c.StandbyOrderUtc < bestStandby.StandbyOrderUtc))
                {
                    bestStandby = c;
                }
            }

            return (bestDead ?? bestIdle ?? bestStandby)?.Key;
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
