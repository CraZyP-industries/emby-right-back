using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>Snapshot of one on-demand session considered for cap eviction.</summary>
    public sealed class OnDemandSessionCandidate
    {
        public string SessionId { get; set; }

        public DateTime LastAccessUtc { get; set; }

        /// <summary>True while a client is still reading the finite MPEG-TS body.</summary>
        public bool OpenMpegTs { get; set; }

        /// <summary>False when the session's HLS packager has already exited.</summary>
        public bool HlsAlive { get; set; } = true;
    }

    /// <summary>
    /// Remaining idle-tuner cleanup after the raw-reader stall net: drop dead HLS sessions
    /// on the next sweep, and free a stream slot by closing the oldest idle on-demand session
    /// before a new viewer is refused.
    /// </summary>
    public static class IdleTunerCleanup
    {
        /// <summary>
        /// A dead HLS packager is stopped on the next sweep. A live session still waits for the idle timeout
        /// so a brief pause does not kill ffmpeg.
        /// </summary>
        public static bool ShouldStopHlsSession(DateTime lastAccessUtc, TimeSpan idleTimeout, bool isAlive, DateTime nowUtc)
        {
            if (!isAlive)
            {
                return true;
            }
            if (idleTimeout < TimeSpan.Zero)
            {
                idleTimeout = TimeSpan.Zero;
            }
            return nowUtc - lastAccessUtc > idleTimeout;
        }

        /// <summary>
        /// Oldest on-demand session that is not being read. A session whose HLS packager has died is eligible
        /// even inside the idle window. An open MPEG-TS reader is never evicted.
        /// </summary>
        public static string SelectIdleOnDemandVictim(IEnumerable<OnDemandSessionCandidate> candidates, DateTime nowUtc, TimeSpan idleThreshold)
        {
            if (candidates == null)
            {
                return null;
            }
            if (idleThreshold < TimeSpan.Zero)
            {
                idleThreshold = TimeSpan.Zero;
            }

            OnDemandSessionCandidate bestDead = null;
            OnDemandSessionCandidate bestIdle = null;
            foreach (var c in candidates)
            {
                if (c == null || string.IsNullOrEmpty(c.SessionId) || c.OpenMpegTs)
                {
                    continue;
                }
                if (!c.HlsAlive)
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
            if (bestDead != null)
            {
                return bestDead.SessionId;
            }
            return bestIdle != null ? bestIdle.SessionId : null;
        }
    }
}
