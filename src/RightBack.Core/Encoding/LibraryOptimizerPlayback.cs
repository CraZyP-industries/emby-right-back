using System;
using System.Collections.Generic;

namespace RightBack.Core.Encoding
{
    public static class LibraryOptimizerPlayback
    {
        /// <summary>
        /// True when a plugin live stream is open or any session is playing. Also true when the sessions cannot be read:
        /// not knowing must hold work back, never let it start. <paramref name="error"/> then says why.
        /// </summary>
        public static bool IsAnyoneWatching(int activeLiveStreams, Func<IEnumerable<bool>> readSessionsPlaying, out string error)
        {
            error = null;
            if (activeLiveStreams > 0)
            {
                return true;
            }
            try
            {
                var sessions = readSessionsPlaying?.Invoke();
                if (sessions == null)
                {
                    error = "Emby returned no session list.";
                    return true;
                }
                foreach (var playing in sessions)
                {
                    if (playing)
                    {
                        return true;
                    }
                }
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return true;
            }
        }
    }
}
