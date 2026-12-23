using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using RightBack.Core.Chapters;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Weather;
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

        /// <summary>v1.9.0: returns configured virtual channels plus any enabled synthetic channels (TV Guide, Local Weather).</summary>
        public static List<VirtualChannelDefinition> ChannelsWithSynthetic(PluginConfiguration config)
        {
            var list = Channels(config);
            if (config == null) return list;

            if (config.EnableTvGuideChannel && !ContainsChannelId(list, TvGuideChannelBuilder.ChannelId))
            {
                list.Add(TvGuideChannelBuilder.CreateChannelDefinition(config.TvGuideChannelNumber, config.TvGuideChannelName, list));
            }
            if (config.EnableLocalWeather && config.EnableWeatherChannel && !ContainsChannelId(list, WeatherSlideRenderer.WeatherChannelId))
            {
                list.Add(WeatherSlideRenderer.CreateChannelDefinition(config.WeatherChannelNumber, list));
            }
            return list;
        }

        /// <summary>
        /// Hours of listings in the XMLTV guides. Emby imports the guide once a day by default, so a single day would leave the end of its
        /// listings empty before the next import.
        /// </summary>
        public const int GuideHours = 48;

        /// <summary>Listings of every enabled channel, by channel id. A channel that fails gets an empty list, so it never breaks the others.</summary>
        public Dictionary<string, List<BroadcastProgram>> BuildGuidePrograms(IEnumerable<VirtualChannelDefinition> channels, PluginConfiguration config, DateTime fromUtc, DateTime toUtc)
        {
            var scheduler = CreateScheduler();
            var map = new Dictionary<string, List<BroadcastProgram>>(StringComparer.Ordinal);
            foreach (var c in channels)
            {
                if (!c.Enabled) continue;
                try
                {
                    map[c.Id] = IsSyntheticChannel(c.Id)
                        ? BuildSyntheticGuidePrograms(c, fromUtc, toUtc)
                        : scheduler.BuildGuide(c, LoadContent(c, config, allowStale: false), fromUtc, toUtc);
                }
                catch (Exception ex)
                {
                    Plugin.Instance?.DebugLog.Warn("livetv", "Guide failed for " + c.Id + ": " + ex.Message);
                    map[c.Id] = new List<BroadcastProgram>();
                }
            }
            return map;
        }

        public static bool IsSyntheticChannel(string channelId)
        {
            return string.Equals(channelId, TvGuideChannelBuilder.ChannelId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(channelId, WeatherSlideRenderer.WeatherChannelId, StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsChannelId(List<VirtualChannelDefinition> list, string id)
        {
            foreach (var c in list)
            {
                if (c != null && string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>v1.9.0: builds synthetic XMLTV programs (30-minute blocks) for TV Guide or Local Weather.</summary>
        public static List<BroadcastProgram> BuildSyntheticGuidePrograms(VirtualChannelDefinition channel, DateTime startUtc, DateTime endUtc)
        {
            var programs = new List<BroadcastProgram>();
            if (channel == null) return programs;
            bool isWeather = string.Equals(channel.Id, WeatherSlideRenderer.WeatherChannelId, StringComparison.OrdinalIgnoreCase);
            var cursor = new DateTime(startUtc.Year, startUtc.Month, startUtc.Day, startUtc.Hour, startUtc.Minute < 30 ? 0 : 30, 0, DateTimeKind.Utc);
            while (cursor < endUtc)
            {
                var next = cursor.AddMinutes(30);
                programs.Add(new BroadcastProgram
                {
                    ProgramItemId = channel.Id + "-" + cursor.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture),
                    Title = isWeather ? "Local on the 8s Weather" : "Live Channel Listings",
                    Overview = isWeather
                        ? "Current conditions and 3-day local forecast from NOAA/NWS."
                        : "Rolling Now & Next program guide across your We'll Be Right Back lineup.",
                    StartUtc = cursor,
                    EndUtc = next
                });
                cursor = next;
            }
            return programs;
        }

        /// <summary>v1.9.0: builds a continuous synthetic LivePlaybackPlan for tv-guide or weather-local.</summary>
        public LivePlaybackPlan BuildSyntheticPlaybackPlan(
            VirtualChannelDefinition channel,
            PluginConfiguration config,
            LiveTvStreamProfile profile,
            DateTime utcNow)
        {
            var hdCrt = config?.GetHdCrtSettings() ?? HdCrtSettings.Default;
            var localNow = utcNow.ToLocalTime();
            bool isWeather = string.Equals(channel.Id, WeatherSlideRenderer.WeatherChannelId, StringComparison.OrdinalIgnoreCase);
            double segSeconds = isWeather ? WeatherSlideRenderer.DefaultChannelSegmentSeconds : TvGuideChannelBuilder.DefaultSegmentSeconds;

            string ffmpegArgs;
            string segTitle;
            if (isWeather)
            {
                var snap = LocalWeatherService.Shared.GetForecastAsync(
                    config?.DefaultZipCode,
                    LocalWeatherService.ClampRefreshMinutes(config?.WeatherRefreshMinutes ?? LocalWeatherService.DefaultRefreshMinutes))
                    .GetAwaiter().GetResult();
                var weatherTheme = config != null ? config.GetResolvedWeatherTheme() : WeatherChannelThemeResolver.Default;
                ffmpegArgs = WeatherSlideRenderer.BuildWeatherStreamArguments(snap, localNow, segSeconds, 0, profile, hdCrt, null, weatherTheme);
                segTitle = "Local on the 8s Weather";
            }
            else
            {
                var rows = BuildTvGuideRows(config, utcNow);
                ffmpegArgs = TvGuideChannelBuilder.BuildFfmpegArguments(rows, localNow, segSeconds, 0, profile, hdCrt, null, channel.Name);
                segTitle = channel.Name ?? TvGuideChannelBuilder.DefaultChannelName;
            }

            var queue = new List<BroadcastSegment>();
            for (int i = 0; i < 60; i++)
            {
                queue.Add(new BroadcastSegment
                {
                    Kind = SegmentKind.Content,
                    ItemId = channel.Id + "-" + i,
                    Title = segTitle,
                    DurationSeconds = segSeconds,
                    StartOffsetSeconds = 0,
                    ChannelStartOffsetSeconds = i * segSeconds,
                    SyntheticFfmpegArgs = ffmpegArgs
                });
            }

            return new LivePlaybackPlan
            {
                CurrentSegment = queue[0],
                Queue = queue,
                SeekSeconds = 0,
                CurrentSegmentRemainingSeconds = segSeconds
            };
        }

        private List<TvGuideListingRow> BuildTvGuideRows(PluginConfiguration config, DateTime utcNow)
        {
            var rows = new List<TvGuideListingRow>();
            var scheduler = CreateScheduler();
            foreach (var c in Channels(config))
            {
                if (!c.Enabled) continue;
                string nowTitle = "On Air";
                string nextTitle = "Up Next";
                try
                {
                    var items = LoadContent(c, config);
                    var sched = scheduler.BuildGuide(c, items, utcNow, utcNow.AddHours(3));
                    int idx = sched.FindIndex(p => p.StartUtc <= utcNow && utcNow < p.EndUtc);
                    if (idx >= 0)
                    {
                        nowTitle = sched[idx].Title;
                        if (idx + 1 < sched.Count) nextTitle = sched[idx + 1].Title;
                    }
                    else if (sched.Count > 0)
                    {
                        nowTitle = sched[0].Title;
                        if (sched.Count > 1) nextTitle = sched[1].Title;
                    }
                }
                catch (Exception)
                {
                }
                rows.Add(new TvGuideListingRow
                {
                    ChannelId = c.Id,
                    ChannelNumber = c.Number,
                    ChannelName = c.Name,
                    NowPlaying = nowTitle,
                    NextUp = nextTitle
                });
            }
            return rows;
        }

        /// <summary>Shared 60-second per-channel content cache (setting: LiveTvContentCacheSeconds).</summary>
        public static readonly ChannelContentCache ContentCache = new ChannelContentCache(staleWindow: TimeSpan.FromMinutes(10));

        /// <param name="channel">The virtual channel.</param>
        /// <param name="config">Plugin settings.</param>
        /// <param name="allowStale">False (guide exports) to wait for a reload when the cached list has expired.</param>
        public List<LiveTvContentItem> LoadContent(VirtualChannelDefinition channel, PluginConfiguration config, bool allowStale = true)
        {
            ContentCache.Ttl = TimeSpan.FromSeconds(config?.LiveTvContentCacheSeconds ?? ChannelContentCache.DefaultTtlSeconds);
            var prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            var key = channel.Id + "|" + (channel.NeedsEpisodes ? "E" : "") + (channel.NeedsMovies ? "M" : "") + "|" + prefix + "|" + ChannelContentFilter.Signature(channel) + "|" + DaypartMatcher.Signature(channel);
            return ContentCache.GetOrLoad(key, () => LoadContentFiltered(channel, config), allowStale);
        }

        /// <summary>
        /// Loads the channel's content, then applies the genre / tag / studio filter (strict, or fallback to all when the channel allows it).
        /// A channel with dayparts gets everything it may need (episodes and movies, no channel filter): the scheduler applies the channel
        /// filter outside the blocks and each block's own filter inside them, so live playback and the guide agree.
        /// </summary>
        private List<LiveTvContentItem> LoadContentFiltered(VirtualChannelDefinition channel, PluginConfiguration config)
        {
            var all = LoadContentUncached(channel, config);
            if (channel.HasDayparts)
            {
                return all;
            }
            var filtered = ChannelContentFilter.Apply(all, channel);
            if (filtered.Note != null)
            {
                Plugin.Instance?.DebugLog.Info("livetv", filtered.Note);
            }
            return filtered.Items;
        }

        private List<LiveTvContentItem> LoadContentUncached(VirtualChannelDefinition channel, PluginConfiguration config)
        {
            var types = new List<string>();
            if (channel.NeedsEpisodes) types.Add("Episode");
            if (channel.NeedsMovies) types.Add("Movie");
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
            bool filterActive = channel.AnyContentFilter;
            var seriesCache = new Dictionary<string, BaseItem>(StringComparer.Ordinal);
            var sources = channel.HasSourceScope ? LoadSourceMembership(channel) : null;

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
                    DurationSeconds = duration,
                    IsMovie = item is Movie,
                    ProductionYear = item.ProductionYear ?? item.PremiereDate?.Year,
                    OfficialRating = string.IsNullOrWhiteSpace(item.OfficialRating) ? null : item.OfficialRating
                };
                c.Genres = ToList(item.Genres);
                c.Tags = ToList(item.Tags);
                c.Studios = ToList(item.Studios);
                var ep = item as Episode;
                if (ep != null)
                {
                    c.SeriesName = ep.SeriesName;
                    c.EpisodeTitle = ep.Name;
                    c.SeriesId = ep.SeriesId != 0 ? ep.SeriesId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                    c.SeasonNumber = ep.ParentIndexNumber;
                    c.EpisodeNumber = ep.IndexNumber;
                    c.EpisodeNumberEnd = ep.IndexNumberEnd;
                    if (c.ProductionYear == null || c.OfficialRating == null)
                    {
                        var parent = GetSeries(ep, seriesCache);
                        if (parent != null)
                        {
                            c.ProductionYear = c.ProductionYear ?? parent.ProductionYear;
                            c.OfficialRating = c.OfficialRating ?? (string.IsNullOrWhiteSpace(parent.OfficialRating) ? null : parent.OfficialRating);
                        }
                    }
                    if (filterActive)
                    {
                        var series = GetSeries(ep, seriesCache);
                        if (series != null)
                        {
                            c.SeriesGenres = ToList(series.Genres);
                            c.SeriesTags = ToList(series.Tags);
                            c.SeriesStudios = ToList(series.Studios);
                        }
                    }
                }
                c.ImagePath = ImagePathFor(item, ep, seriesCache);
                if (sources != null)
                {
                    sources.Tag(c, item, ep);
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

        /// <summary>Emby-relative thumbnail path (the guide builder adds the server address). Episodes without a picture use the series' one.</summary>
        private static string ImagePathFor(BaseItem item, Episode ep, Dictionary<string, BaseItem> seriesCache)
        {
            try
            {
                if (item.HasImage(ImageType.Primary))
                {
                    return "/Items/" + item.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/Images/Primary?maxWidth=400";
                }
                if (ep != null)
                {
                    var series = GetSeries(ep, seriesCache);
                    if (series != null && series.HasImage(ImageType.Primary))
                    {
                        return "/Items/" + series.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/Images/Primary?maxWidth=400";
                    }
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>
        /// v1.6: finds the Collections (BoxSets) and Playlists the channel points at, and which library items they hold.
        /// A Series inside a collection brings all of its episodes; a Season or other folder brings the movies and episodes under it.
        /// </summary>
        private SourceMembership LoadSourceMembership(VirtualChannelDefinition channel)
        {
            var result = new SourceMembership();
            var collectionNames = ToLowerSet(channel.CollectionNames);
            var playlistNames = ToLowerSet(channel.PlaylistNames);
            var ids = ToLowerSet(channel.SourceCollectionIds);
            try
            {
                var containers = _libraryManager.GetItemList(new InternalItemsQuery
                {
                    Recursive = true,
                    IncludeItemTypes = new[] { "BoxSet", "Playlist" }
                });
                foreach (var container in containers)
                {
                    var folder = container as Folder;
                    if (folder == null || string.IsNullOrWhiteSpace(container.Name))
                    {
                        continue;
                    }
                    bool isPlaylist = string.Equals(container.GetType().Name, "Playlist", StringComparison.Ordinal);
                    string internalId = container.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string name = container.Name.Trim().ToLowerInvariant();
                    bool wanted = (isPlaylist ? playlistNames : collectionNames).Contains(name)
                        || ids.Contains(internalId)
                        || ids.Contains(container.Id.ToString("N"))
                        || ids.Contains(container.Id.ToString("D"));
                    if (!wanted)
                    {
                        continue;
                    }
                    var set = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var child in GetMembers(_libraryManager, folder, isPlaylist))
                    {
                        if (child == null)
                        {
                            continue;
                        }
                        set.Add(child.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        if (child is Folder && !(child is Series))
                        {
                            foreach (var inner in _libraryManager.GetItemList(new InternalItemsQuery
                            {
                                Recursive = true,
                                ParentIds = new[] { child.InternalId },
                                IncludeItemTypes = new[] { "Episode", "Movie" }
                            }))
                            {
                                set.Add(inner.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            }
                        }
                    }
                    result.Add(new SourceContainer { Id = internalId, Name = container.Name.Trim(), IsPlaylist = isPlaylist, Members = set });
                }
            }
            catch (Exception ex)
            {
                Plugin.Instance?.DebugLog.Warn("livetv", "Collection / playlist lookup failed for " + channel.Id + ": " + ex.Message);
            }
            if (result.Count == 0)
            {
                Plugin.Instance?.DebugLog.Info("livetv", channel.Id + ": none of its collections / playlists were found in Emby.");
            }
            return result;
        }

        /// <summary>The items a Collection or Playlist holds. Collections are asked two ways (their children, and the CollectionIds query) because Emby versions differ.</summary>
        internal static List<BaseItem> GetMembers(ILibraryManager libraryManager, Folder folder, bool isPlaylist)
        {
            var list = new List<BaseItem>();
            var seen = new HashSet<long>();
            try
            {
                foreach (var child in folder.GetChildren(new InternalItemsQuery()))
                {
                    if (child != null && seen.Add(child.InternalId))
                    {
                        list.Add(child);
                    }
                }
            }
            catch (Exception)
            {
            }
            if (!isPlaylist)
            {
                try
                {
                    foreach (var child in libraryManager.GetItemList(new InternalItemsQuery
                    {
                        Recursive = true,
                        CollectionIds = new[] { folder.InternalId },
                        IncludeItemTypes = new[] { "Movie", "Series", "Episode", "Season", "Video", "MusicVideo" }
                    }))
                    {
                        if (child != null && seen.Add(child.InternalId))
                        {
                            list.Add(child);
                        }
                    }
                }
                catch (Exception)
                {
                }
            }
            return list;
        }

        private static HashSet<string> ToLowerSet(List<string> values)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (values != null)
            {
                foreach (var v in values)
                {
                    if (!string.IsNullOrWhiteSpace(v))
                    {
                        set.Add(v.Trim().ToLowerInvariant());
                    }
                }
            }
            return set;
        }

        private sealed class SourceContainer
        {
            public string Id;
            public string Name;
            public bool IsPlaylist;
            public HashSet<string> Members;
        }

        private sealed class SourceMembership
        {
            private readonly List<SourceContainer> _containers = new List<SourceContainer>();

            public int Count => _containers.Count;

            public void Add(SourceContainer c)
            {
                _containers.Add(c);
            }

            /// <summary>Records the collections / playlists that hold the item itself or (for an episode) its series.</summary>
            public void Tag(LiveTvContentItem c, BaseItem item, Episode ep)
            {
                string own = item.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string series = ep != null && ep.SeriesId != 0 ? ep.SeriesId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                foreach (var s in _containers)
                {
                    if (!s.Members.Contains(own) && (series == null || !s.Members.Contains(series)))
                    {
                        continue;
                    }
                    if (s.IsPlaylist)
                    {
                        c.PlaylistNames.Add(s.Name);
                        c.PlaylistIds.Add(s.Id);
                    }
                    else
                    {
                        c.CollectionNames.Add(s.Name);
                        c.CollectionIds.Add(s.Id);
                    }
                }
            }
        }

        private static List<string> ToList(string[] values)
        {
            var list = new List<string>();
            if (values != null)
            {
                foreach (var v in values)
                {
                    if (!string.IsNullOrWhiteSpace(v))
                    {
                        list.Add(v);
                    }
                }
            }
            return list;
        }

        private static BaseItem GetSeries(Episode ep, Dictionary<string, BaseItem> cache)
        {
            try
            {
                var key = ep.SeriesName ?? string.Empty;
                BaseItem series;
                if (!cache.TryGetValue(key, out series))
                {
                    series = ep.Series;
                    cache[key] = series;
                }
                return series;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public VirtualChannelScheduler CreateScheduler()
        {
            var index = EmbyFillerIndexService.Instance.GetIndex(_libraryManager, false);
            var pools = EmbyFillerIndexService.Instance.GetPools(_libraryManager);
            var config = Plugin.Instance?.Configuration;
            // Dayparts and the sign-off window use the configured time zone (blank = the server's own zone).
            var zone = VirtualChannelScheduler.ResolveZone(config?.LiveTvTimeZoneId);
            return new VirtualChannelScheduler(VirtualChannelScheduler.FromPlanner(index, pools: pools), VirtualChannelScheduler.FromSlotPlanner(index, pools), zone, BuildOptions(config), SignOffStepSelector.FromIndex(index));
        }

        /// <summary>The v1.5 scheduler options from the plugin settings (marathons, clock pacing, cooldown, break fallback, holidays).</summary>
        public static SchedulerOptions BuildOptions(PluginConfiguration config)
        {
            var o = new SchedulerOptions();
            if (config == null)
            {
                return o;
            }
            o.MarathonBlockSize = config.MarathonBlockSize;
            o.ClockAlignMinutes = config.ClockAlignMinutes;
            o.ClockAlignMaxPadSeconds = config.ClockAlignMaxPadMinutes * 60;
            o.FillerCooldownCount = config.FillerCooldownCount;
            o.FillerCooldownMinutes = config.FillerCooldownMinutes;
            o.FillerEraWeight = config.FillerEraWeight;
            o.UnscannedFallbackBreakIntervalMinutes = config.UnscannedFallbackBreakIntervalMinutes;
            o.UnscannedFallbackMinDurationMinutes = config.UnscannedFallbackMinDurationMinutes;
            o.KeepMultiPartEpisodesTogether = config.KeepMultiPartEpisodesTogether;
            o.HolidayOverridesEnabled = config.EnableHolidayOverrides;
            o.GlobalHolidayOverrides = HolidayOverrideStore.Parse(config.HolidayOverridesJson);
            return o;
        }
    }
}
