using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/ChannelMatches", "GET", Summary = "List automatic channel matches and titles that need a channel")]
    [Authenticated]
    public class GetRightBackChannelMatches : IReturn<ChannelMatchReport>
    {
    }

    [Route("/RightBack/LiveTv/ChannelMatches/Override", "POST", Summary = "Save an owner channel choice")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackChannelMatchOverride : IReturn<ChannelMatchReport>
    {
        public string Key { get; set; }
        public string ChannelId { get; set; }
        public string Title { get; set; }
    }

    [Route("/RightBack/LiveTv/ChannelMatches/Automatic", "POST", Summary = "Return a title to automatic matching")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackChannelMatchAutomatic : IReturn<ChannelMatchReport>
    {
        public string Key { get; set; }
    }

    public class ChannelMatchService : IService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;

        public ChannelMatchService(ILibraryManager libraryManager, IItemRepository itemRepository)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
        }

        public object Get(GetRightBackChannelMatches request)
        {
            return Build();
        }

        public object Post(PostRightBackChannelMatchOverride request)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            ChannelMatchStore.LoadJson(config.ChannelMatchOverridesJson);
            if (request != null)
            {
                ChannelMatchStore.Set(request.Key, request.ChannelId, request.Title);
            }
            config.ChannelMatchOverridesJson = ChannelMatchStore.ToJson();
            plugin?.SaveConfiguration();
            CombinedLiveTvService.ClientCache.InvalidateAll();
            LiveTvScheduleSource.MarkSchedulesChanged();
            return Build();
        }

        public object Post(PostRightBackChannelMatchAutomatic request)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            ChannelMatchStore.LoadJson(config.ChannelMatchOverridesJson);
            if (request != null)
            {
                ChannelMatchStore.Clear(request.Key);
            }
            config.ChannelMatchOverridesJson = ChannelMatchStore.ToJson();
            plugin?.SaveConfiguration();
            CombinedLiveTvService.ClientCache.InvalidateAll();
            LiveTvScheduleSource.MarkSchedulesChanged();
            return Build();
        }

        private ChannelMatchReport Build()
        {
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            ChannelMatchStore.LoadJson(config.ChannelMatchOverridesJson);
            var source = new LiveTvScheduleSource(_libraryManager, _itemRepository);
            var library = source.LoadHolidayLibraryItems(config);
            var channels = LiveTvScheduleSource.Channels(config);
            return ChannelMatchBuilder.Build(library, channels);
        }
    }
}
