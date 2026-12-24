using System;
using MediaBrowser.Controller.Plugins;

namespace RightBack.Emby.LiveTv
{
    /// <summary>Emby calls Dispose on shutdown, so every HLS ffmpeg process and temp folder is cleaned up.</summary>
    public sealed class LiveTvHlsShutdown : IServerEntryPoint
    {
        public void Run()
        {
        }

        public void Dispose()
        {
            LiveTvHlsSessionManager.ShutdownShared();
            OnDemandSessionManager.ShutdownShared();
        }
    }
}
