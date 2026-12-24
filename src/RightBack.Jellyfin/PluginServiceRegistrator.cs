using MediaBrowser.Controller;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using RightBack.Jellyfin.Api;
using RightBack.Jellyfin.LiveTv;
using RightBack.Jellyfin.MediaSegments;

namespace RightBack.Jellyfin
{
    public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
    {
        public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
        {
            serviceCollection.AddSingleton<HostJson>();
            serviceCollection.AddSingleton<IMediaSegmentProvider, RightBackMediaSegmentProvider>();
            serviceCollection.AddHostedService<JellyfinGuideSync>();
            serviceCollection.AddHostedService<LiveTvHlsShutdown>();
        }
    }
}
