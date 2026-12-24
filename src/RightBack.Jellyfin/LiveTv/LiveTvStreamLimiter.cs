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

        public static int Active => Limiter.Active;

        /// <summary>
        /// Takes a slot if fewer than max are in use. When full and <paramref name="tryEvictIdle"/> is provided,
        /// attempts to evict an idle HLS session outside the lock and retry. Call the returned action once to give it back.
        /// </summary>
        public static bool TryAcquire(int max, out Action release, Func<bool> tryEvictIdle = null)
        {
            return Limiter.TryAcquire(max, out release, tryEvictIdle);
        }
    }
}
