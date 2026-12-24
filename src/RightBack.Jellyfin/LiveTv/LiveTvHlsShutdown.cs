using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>Stops every HLS ffmpeg process and removes temp folders when Jellyfin shuts down.</summary>
    public sealed class LiveTvHlsShutdown : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            LiveTvHlsSessionManager.ShutdownShared();
            OnDemandSessionManager.ShutdownShared();
            return Task.CompletedTask;
        }
    }
}
