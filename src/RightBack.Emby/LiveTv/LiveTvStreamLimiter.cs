using System;

namespace RightBack.Emby.LiveTv
{
    /// <summary>
    /// One shared cap on simultaneous virtual Live TV streams (LiveTvMaxConcurrentStreams). Both the
    /// raw MPEG-TS endpoint (one slot per connection) and the native HLS endpoint (one slot per active
    /// channel session) take a slot from here.
    /// </summary>
    public static class LiveTvStreamLimiter
    {
        private static readonly object Sync = new object();
        private static int _active;

        public static int Active
        {
            get
            {
                lock (Sync)
                {
                    return _active;
                }
            }
        }

        /// <summary>Takes a slot if fewer than max are in use. Call the returned action once to give it back.</summary>
        public static bool TryAcquire(int max, out Action release)
        {
            lock (Sync)
            {
                if (_active >= Math.Max(1, max))
                {
                    release = null;
                    return false;
                }
                _active++;
            }
            bool released = false;
            release = () =>
            {
                lock (Sync)
                {
                    if (!released)
                    {
                        released = true;
                        _active--;
                    }
                }
            };
            return true;
        }
    }
}
