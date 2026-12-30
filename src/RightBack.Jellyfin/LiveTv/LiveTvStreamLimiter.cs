using System;
using RightBack.Core.LiveTv;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>
    /// One shared cap on simultaneous virtual Live TV streams (LiveTvMaxConcurrentStreams). Both the
    /// raw MPEG-TS endpoint (one slot per connection) and the native HLS endpoint (one slot per active
    /// channel session) take a slot from here.
    /// </summary>
    public static class LiveTvStreamLimiter
    {
        private static readonly StreamSlotLimiter Limiter = new StreamSlotLimiter();
        private static readonly object RawSync = new object();
        private static RawLiveStreamRegistry _rawStreams = new RawLiveStreamRegistry();
        private static TimeSpan _rawStallTimeout = RawLiveStreamPolicy.DefaultStallTimeout;
        private static Func<DateTime> _rawClock = () => DateTime.UtcNow;

        public static int Active => Limiter.Active;

        public static RawLiveStreamRegistry RawStreams
        {
            get
            {
                lock (RawSync)
                {
                    return _rawStreams;
                }
            }
        }

        /// <summary>Stall window for raw MPEG-TS readers. Tests may shorten it; production stays at the default.</summary>
        public static TimeSpan RawStallTimeout
        {
            get
            {
                lock (RawSync)
                {
                    return _rawStallTimeout;
                }
            }
            set
            {
                lock (RawSync)
                {
                    _rawStallTimeout = value < TimeSpan.Zero ? TimeSpan.Zero : value;
                    ReplaceRawStreams();
                }
            }
        }

        /// <summary>Clock used by the raw-stream watch. Tests may replace it; production stays on UTC now.</summary>
        public static Func<DateTime> RawClock
        {
            get
            {
                lock (RawSync)
                {
                    return _rawClock;
                }
            }
            set
            {
                lock (RawSync)
                {
                    _rawClock = value ?? (() => DateTime.UtcNow);
                    ReplaceRawStreams();
                }
            }
        }

        public static RawLiveStreamHandle WatchRawStream(Action close)
        {
            return RawStreams.Register(close);
        }

        private static void ReplaceRawStreams()
        {
            try { _rawStreams.Dispose(); } catch (Exception) { }
            _rawStreams = new RawLiveStreamRegistry(_rawStallTimeout, _rawClock);
        }

        /// <summary>
        /// Takes a slot if fewer than max are in use. When full, stalled raw MPEG-TS readers are closed first,
        /// then <paramref name="tryEvictIdle"/> may evict an idle or standby HLS session. Call the returned action once to give it back.
        /// </summary>
        public static bool TryAcquire(int max, out Action release, Func<bool> tryEvictIdle = null)
        {
            return Limiter.TryAcquire(max, out release, () =>
            {
                if (RawStreams.TryReclaimStalled(RawClock(), RawStallTimeout))
                {
                    return true;
                }
                return tryEvictIdle != null && tryEvictIdle();
            });
        }
    }
}
