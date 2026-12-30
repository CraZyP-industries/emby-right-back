using RightBack.Core.LiveTv;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Api
{
    public class GetRightBackChannelMatches
    {
    }

    public class PostRightBackChannelMatchOverride
    {
        public string Key { get; set; }
        public string ChannelId { get; set; }
        public string Title { get; set; }
    }

    public class PostRightBackChannelMatchAutomatic
    {
        public string Key { get; set; }
    }

    public class ChannelMatchService
    {
        private readonly MediaBrowser.Controller.Library.ILibraryManager _libraryManager;
        private readonly MediaBrowser.Controller.Chapters.IChapterManager _chapters;

        public ChannelMatchService(MediaBrowser.Controller.Library.ILibraryManager libraryManager, MediaBrowser.Controller.Chapters.IChapterManager chapters)
        {
            _libraryManager = libraryManager;
            _chapters = chapters;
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
            var source = new LiveTvScheduleSource(_libraryManager, _chapters);
            var library = source.LoadHolidayLibraryItems(config);
            var channels = LiveTvScheduleSource.Channels(config);
            return ChannelMatchBuilder.Build(library, channels);
        }
    }
}
