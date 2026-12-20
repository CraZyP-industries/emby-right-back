using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using RightBack.Core.Chapters;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Emby.Filler;

namespace RightBack.Emby.LiveTv
{
    /// <summary>Loads virtual channels, candidate programs and saved WBRB break marks from Emby's library.</summary>
    public sealed class LiveTvScheduleSource
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;

        public LiveTvScheduleSource(ILibraryManager libraryManager, IItemRepository itemRepository)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
        }

        public static List<VirtualChannelDefinition> Channels(PluginConfiguration config)
        {
            return VirtualChannelStore.Parse(config?.LiveTvChannelsJson);
        }

        /// <summary>Shared 60-second per-channel content cache (setting: LiveTvContentCacheSeconds).</summary>
        public static readonly ChannelContentCache ContentCache = new ChannelContentCache();

        public List<LiveTvContentItem> LoadContent(VirtualChannelDefinition channel, PluginConfiguration config)
        {
            ContentCache.Ttl = TimeSpan.FromSeconds(config?.LiveTvContentCacheSeconds ?? ChannelContentCache.DefaultTtlSeconds);
            var prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            var key = channel.Id + "|" + (channel.IncludesEpisodes ? "E" : "") + (channel.IncludesMovies ? "M" : "") + "|" + prefix;
            return ContentCache.GetOrLoad(key, () => LoadContentUncached(channel, config));
        }

        private List<LiveTvContentItem> LoadContentUncached(VirtualChannelDefinition channel, PluginConfiguration config)
        {
            var types = new List<string>();
            if (channel.IncludesEpisodes) types.Add("Episode");
            if (channel.IncludesMovies) types.Add("Movie");
            var result = new List<LiveTvContentItem>();
            if (types.Count == 0)
            {
                return result;
            }
            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                IncludeItemTypes = types.ToArray(),
                IsVirtualItem = false,
                MediaTypes = new[] { MediaType.Video }
            });
            var prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;

            foreach (var item in items)
            {
                if (item == null || item.IsFolder || string.IsNullOrEmpty(item.Path))
                {
                    continue;
                }
                double duration = (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond;
                if (duration <= 60)
                {
                    continue;
                }
                var c = new LiveTvContentItem
                {
                    ItemId = item.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Title = item.Name,
                    Overview = item.Overview,
                    MediaPath = item.Path,
                    DurationSeconds = duration
                };
                var ep = item as Episode;
                if (ep != null)
                {
                    c.SeriesName = ep.SeriesName;
                    c.EpisodeTitle = ep.Name;
                }
                try
                {
                    var chapters = _itemRepository.GetChapters(item);
                    if (chapters != null)
                    {
                        foreach (var ch in chapters)
                        {
                            if (ch != null && ch.Name != null && ch.MarkerType == MarkerType.Chapter
                                && ch.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            {
                                c.BreakSeconds.Add(ch.StartPositionTicks / (double)ChapterEntry.TicksPerSecond);
                            }
                        }
                    }
                }
                catch (Exception)
                {
                }
                result.Add(c);
            }
            return result;
        }

        public VirtualChannelScheduler CreateScheduler()
        {
            var index = EmbyFillerIndexService.Instance.GetIndex(_libraryManager, false);
            return new VirtualChannelScheduler(VirtualChannelScheduler.FromPlanner(index));
        }
    }
}
