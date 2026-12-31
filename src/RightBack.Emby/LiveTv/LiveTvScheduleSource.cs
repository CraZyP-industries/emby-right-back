using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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
            ChannelMatchStore.LoadJson(config != null ? config.ChannelMatchOverridesJson : null);
            var channels = VirtualChannelStore.Parse(config?.LiveTvChannelsJson, config?.LiveTvDefaultBreakSeconds ?? 90);
            SavedChannelNumbers.EnsureMigrated(config, channels);
            return channels;
        }

        /// <summary>v1.9.0: returns configured virtual channels plus any enabled synthetic channels (TV Guide, Local Weather).</summary>
        /// <summary>Configured + synthetic channels with media-threshold gates applied from the current library.</summary>
        public List<VirtualChannelDefinition> LiveChannelsWithSynthetic(PluginConfiguration config)
        {
            var list = ChannelsWithSynthetic(config);
            ApplyMediaGates(list, config);
            return list;
        }

        /// <summary>Looks up one live channel without evaluating media gates for the rest of the lineup.</summary>
        public VirtualChannelDefinition FindLiveChannel(PluginConfiguration config, string channelId)
        {
            if (string.IsNullOrWhiteSpace(channelId))
            {
                return null;
            }
            var channels = ChannelsWithSynthetic(config);
            var canonical = LiveTvHls.ResolveCanonicalChannelId(channels, channelId);
            if (string.IsNullOrEmpty(canonical))
            {
                return null;
            }
            VirtualChannelDefinition match = null;
            foreach (var c in channels)
            {
                if (c != null && string.Equals(c.Id, canonical, StringComparison.OrdinalIgnoreCase))
                {
                    match = c;
                    break;
                }
            }
            if (match == null)
            {
                return null;
            }
            ApplyMediaGates(new[] { match }, config);
            return ChannelMediaGate.IsLive(match) ? match : null;
        }

        /// <summary>Loads movies and episodes once so the setup wizard can count holiday matches.</summary>
        public List<LiveTvContentItem> LoadHolidayLibraryItems(PluginConfiguration config)
        {
            var scan = new VirtualChannelDefinition
            {
                Id = "holiday-scan",
                Name = "Holiday scan",
                ContentType = "Mixed",
                IncludeKeywords = new List<string> { "holiday-scan" }
            };
            return CloneAll(GetLibrarySnapshot(config ?? new PluginConfiguration()).Mixed);
        }

        /// <summary>Evaluates optional media thresholds against the current library. Manual enabled:false still wins.</summary>
        public void ApplyMediaGates(IList<VirtualChannelDefinition> channels, PluginConfiguration config)
        {
            if (channels == null)
            {
                return;
            }
            LibrarySnapshot snapshot = null;
            foreach (var c in channels)
            {
                if (c == null)
                {
                    continue;
                }
                c.HideWhenEmpty = config != null && config.HideEmptyChannels;
                c.StandbyScreen = false;
                if (!ChannelMediaGate.HasThreshold(c))
                {
                    c.MediaGateEvaluated = true;
                    c.MediaThresholdSatisfied = c.Enabled;
                    c.AvailabilityReason = c.Enabled ? null : ChannelMediaGate.ReasonManuallyDisabled;
                    c.HiddenForEmptyPbs = false;
                }
                else if (!c.Enabled)
                {
                    ChannelMediaGate.Apply(c, new ChannelMediaStats());
                    c.HiddenForEmptyPbs = false;
                    continue;
                }
                else
                {
                    try
                    {
                        if (snapshot == null)
                        {
                            snapshot = GetLibrarySnapshot(config);
                        }
                        ChannelMediaGate.Apply(c, ChannelMediaGate.Measure(LoadGateItems(c, config, snapshot)));
                    }
                    catch (Exception)
                    {
                        ChannelMediaGate.Apply(c, new ChannelMediaStats());
                    }
                }
                ApplyEmptyPbsHide(c, config, ref snapshot);
                MarkGenericEmpty(c, config, ref snapshot);
            }
        }

        private void MarkGenericEmpty(VirtualChannelDefinition channel, PluginConfiguration config, ref LibrarySnapshot snapshot)
        {
            if (channel == null || !channel.Enabled || channel.StandbyScreen || ChannelProgrammingFit.AppliesTo(channel) || ChannelMediaGate.HasThreshold(channel) || IsSyntheticChannel(channel.Id))
            {
                return;
            }
            try
            {
                if (snapshot == null)
                {
                    snapshot = GetLibrarySnapshot(config);
                }
                var items = LoadGateItems(channel, config, snapshot);
                if (items == null || items.Count == 0)
                {
                    ChannelMediaGate.MarkEmptySchedule(channel);
                }
            }
            catch (Exception)
            {
                ChannelMediaGate.MarkEmptySchedule(channel);
            }
        }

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
            VirtualChannelNumbering.Sort(list);
            return list;
        }

        /// <summary>
        /// Hours of listings in the XMLTV guides. Emby imports the guide once a day by default, so a single day would leave the end of its
        /// listings empty before the next import.
        /// </summary>
        public const int GuideHours = 48;

        // A little longer than what is served, so a cached build still covers the full window when it is a few minutes old.
        private static readonly TimeSpan WindowMargin = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan NowHours = TimeSpan.FromHours(6);

        /// <summary>Schedules for the guides. Host-free and shared by all callers.</summary>
        private static readonly RefreshingCache<LineupSchedules> GuideCache = NewScheduleCache();

        /// <summary>A shorter build for the channel list, used while no guide is cached, so the first list does not wait for two days of schedules.</summary>
        private static readonly RefreshingCache<LineupSchedules> NowCache = NewScheduleCache();

        private static RefreshingCache<LineupSchedules> NewScheduleCache()
        {
            // Fresh + stale must stay below WindowMargin.
            return new RefreshingCache<LineupSchedules>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));
        }

        /// <summary>Settings were saved: cached schedules are wrong.</summary>
        public static void InvalidateSchedules()
        {
            GuideCache.Invalidate();
            NowCache.Invalidate();
            InvalidateLibrarySnapshot();
            ContentCache.Clear();
            BreakChapterCache.Shared.Clear();
            VirtualChannelScheduler.InvalidateTimelineCache();
        }

        /// <summary>The library or break marks changed: cached schedules are replaced soon.</summary>
        public static void MarkSchedulesChanged()
        {
            MarkLibraryChanged();
            BreakChapterCache.Shared.Clear();
            VirtualChannelScheduler.InvalidateTimelineCache();
        }

        /// <summary>Schedules from now to at least <see cref="GuideHours"/> ahead, normally from the cache.</summary>
        public LineupSchedules GuideSchedules(out ClientCacheStatus status)
        {
            TouchLibrarySnapshot();
            return GuideCache.Get(BuildGuideWindow, out status);
        }

        /// <summary>Schedules from now to at least 6 hours ahead, normally from the cache.</summary>
        public LineupSchedules NowSchedules(out ClientCacheStatus status)
        {
            TouchLibrarySnapshot();
            return RefreshingCacheCoordinator.GetPreferred(GuideCache, BuildGuideWindow, NowCache, () => BuildSchedules(NowHours + WindowMargin), out status);
        }

        /// <summary>
        /// Like <see cref="NowSchedules"/>, but gives up after <paramref name="wait"/> and returns null. The build goes on in the background,
        /// so a later call finds it done.
        /// </summary>
        public LineupSchedules TryNowSchedules(TimeSpan wait)
        {
            BeginLibrarySnapshotRefresh();
            return RefreshingCacheCoordinator.TryGetPreferred(GuideCache, BuildGuideWindow, NowCache, () => BuildSchedules(NowHours + WindowMargin), wait);
        }

        /// <summary>Builds the guide schedules again from the library as it is now, and keeps them for the next guide request.</summary>
        public LineupSchedules RebuildGuideSchedules() => GuideCache.Rebuild(BuildGuideWindow);

        private LineupSchedules BuildGuideWindow() => BuildSchedules(TimeSpan.FromHours(GuideHours) + WindowMargin);

        /// <summary>Builds every enabled channel's schedule from a new read of the library. A channel that fails gets an empty list, so it never breaks the others.</summary>
        public LineupSchedules BuildSchedules(TimeSpan length)
        {
            var started = DateTime.UtcNow;
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            var channels = ChannelsWithSynthetic(config);
            ApplyMediaGates(channels, config);
            var fromUtc = DateTime.UtcNow;
            var toUtc = fromUtc + length;
            var schedules = new LineupSchedules(channels, fromUtc, toUtc);
            var contentStarted = DateTime.UtcNow;
            var library = GetLibrarySnapshot(config);
            int contentMs = (int)(DateTime.UtcNow - contentStarted).TotalMilliseconds;
            var fillerStarted = DateTime.UtcNow;
            var scheduler = CreateScheduler();
            int fillerMs = (int)(DateTime.UtcNow - fillerStarted).TotalMilliseconds;
            int[] chaptersMs = { 0 };
            int[] scheduleMs = { 0 };
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, Environment.ProcessorCount)) };
            Parallel.ForEach(channels, parallelOptions, c =>
            {
                if (c == null || !c.Enabled) return;
                if (!ChannelMediaGate.IsLive(c))
                {
                    schedules.Set(c.Id, new List<BroadcastProgram>(), 0);
                    return;
                }
                if (c.StandbyScreen)
                {
                    schedules.Set(c.Id, OffAirScreen.GuideForChannel(c, null, fromUtc, toUtc), 0);
                    return;
                }
                if (ChannelMediaGate.HasThreshold(c) && !IsSyntheticChannel(c.Id))
                {
                    try
                    {
                        int gateChaptersMs = 0;
                        var gatedItems = LoadContentFiltered(c, config, library, ref gateChaptersMs);
                        ChannelMediaGate.Apply(c, ChannelMediaGate.Measure(gatedItems));
                        if (!ChannelMediaGate.IsLive(c) || c.StandbyScreen)
                        {
                            schedules.Set(c.Id, OffAirScreen.GuideForChannel(c, null, fromUtc, toUtc), gatedItems.Count);
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        ChannelMediaGate.Apply(c, new ChannelMediaStats());
                        DiagnosticsHost.Record("guide-m3u", ex, "/RightBack/LiveTv/guide.xmltv");
                        Plugin.Instance?.DebugLog.Warn("livetv", "Media threshold failed for " + c.Id + ": " + ex.Message);
                        schedules.Set(c.Id, OffAirScreen.GuideForChannel(c, null, fromUtc, toUtc), 0);
                        return;
                    }
                }
                try
                {
                    if (IsSyntheticChannel(c.Id))
                    {
                        schedules.Set(c.Id, BuildSyntheticGuidePrograms(c, fromUtc, toUtc), 1);
                        return;
                    }
                    var items = LoadContentFiltered(c, config, library, ref chaptersMs[0]);
                    ContentCache.Ttl = ContentTtl(config);
                    LibraryRefresh.StoreChannel(ContentKey(c, config), items);
                    var scheduleStarted = DateTime.UtcNow;
                    schedules.Set(c.Id, OffAirScreen.GuideForChannel(c, scheduler.BuildGuide(c, items, fromUtc, toUtc), fromUtc, toUtc), items.Count);
                    Interlocked.Add(ref scheduleMs[0], (int)(DateTime.UtcNow - scheduleStarted).TotalMilliseconds);
                }
                catch (Exception ex)
                {
                    DiagnosticsHost.Record("guide-m3u", ex, "/RightBack/LiveTv/guide.xmltv");
                    Plugin.Instance?.DebugLog.Warn("livetv", "Schedule failed for " + c.Id + ": " + ex.Message);
                    schedules.Set(c.Id, new List<BroadcastProgram>(), 0);
                }
            });
            int totalMs = (int)(DateTime.UtcNow - started).TotalMilliseconds;
            Plugin.Instance?.DebugLog.Info("livetv", "Guide build channels=" + channels.Count + " content_ms=" + contentMs + " chapters_ms=" + chaptersMs[0] + " schedule_ms=" + scheduleMs[0] + " filler_ms=" + fillerMs + " total_ms=" + totalMs);
            return schedules;
        }

        /// <summary>
        /// Library items and break marks read so far in one build. Channels mostly draw from the same episodes and movies, and reading the
        /// chapters of every item again for each channel was most of the time a guide spent loading.
        /// </summary>
        private sealed class LibraryRead
        {
            public readonly Dictionary<string, BaseItem[]> ItemsByType = new Dictionary<string, BaseItem[]>(StringComparer.Ordinal);
            public readonly Dictionary<string, BaseItem> Series = new Dictionary<string, BaseItem>(StringComparer.Ordinal);
            public readonly Dictionary<long, BaseItem> SeriesById = new Dictionary<long, BaseItem>();
        }

        private sealed class LibrarySnapshot
        {
            public DateTime LoadedUtc;
            public string Prefix;
            public readonly List<LiveTvContentItem> Episodes = new List<LiveTvContentItem>();
            public readonly List<LiveTvContentItem> Movies = new List<LiveTvContentItem>();
            public readonly List<LiveTvContentItem> Mixed = new List<LiveTvContentItem>();
            public readonly Dictionary<string, BaseItem> HostItems = new Dictionary<string, BaseItem>(StringComparer.Ordinal);
            public readonly Dictionary<string, List<double>> BreakSeconds = new Dictionary<string, List<double>>(StringComparer.Ordinal);
            public readonly object BreakSync = new object();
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
            var guideChannels = Channels(config);
            ApplyMediaGates(guideChannels, config);
            foreach (var c in guideChannels)
            {
                if (!ChannelMediaGate.IsLive(c)) continue;
                string nowTitle = "On Air";
                string nextTitle = "Up Next";
                try
                {
                    if (c.StandbyScreen)
                    {
                        nowTitle = OffAirScreen.GuideTitle;
                        nextTitle = OffAirScreen.GuideTitle;
                    }
                    else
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
        public List<LiveTvContentItem> LoadContent(VirtualChannelDefinition channel, PluginConfiguration config)
        {
            ContentCache.Ttl = ContentTtl(config);
            int chaptersMs = 0;
            var prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            return LibraryRefresh.GetChannel(ContentKey(channel, config), prefix, () => HydrateSnapshot(config, new LibraryRead()), snapshot => LoadContentFiltered(channel, config, snapshot, ref chaptersMs));
        }

        /// <summary>
        /// Live slot lookup. Reuses a cached guide or now-window when it still covers the lookahead, so a tune
        /// does not re-read chapters for the whole channel. Falls back to a content load and schedule build.
        /// </summary>
        public LivePlaybackPlan GetLivePlaybackPlan(VirtualChannelDefinition channel, PluginConfiguration config, DateTime nowUtc, double lookaheadSeconds = 6 * 3600)
        {
            var started = DateTime.UtcNow;
            int contentMs = 0;
            int chaptersMs = 0;
            int scheduleMs = 0;
            int fillerMs = 0;
            nowUtc = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            if (channel.StandbyScreen)
            {
                return OffAirScreen.BuildPlaybackPlan(channel, nowUtc);
            }
            TouchLibrarySnapshot();
            var cached = TryGetCachedSchedules();
            List<BroadcastProgram> programs;
            if (cached != null
                && cached.UntilUtc >= nowUtc.AddSeconds(Math.Max(600, lookaheadSeconds))
                && cached.Programs.TryGetValue(channel.Id, out programs)
                && programs != null
                && programs.Count > 0)
            {
                var cachedPlan = VirtualChannelScheduler.PlanFromSchedule(channel, programs, nowUtc);
                if (cachedPlan.CurrentSegment != null && cachedPlan.Queue.Count > 0 && !OffAirScreen.IsOffAirPlan(cachedPlan))
                {
                    int cachedTotal = (int)(DateTime.UtcNow - started).TotalMilliseconds;
                    Plugin.Instance?.DebugLog.Info("livetv", "Live plan " + channel.Id + " cache=hit content_ms=0 chapters_ms=0 schedule_ms=0 filler_ms=0 total_ms=" + cachedTotal);
                    return cachedPlan;
                }
            }

            var contentStarted = DateTime.UtcNow;
            ContentCache.Ttl = ContentTtl(config);
            var prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            var items = LibraryRefresh.GetChannel(ContentKey(channel, config), prefix, () => HydrateSnapshot(config, new LibraryRead()), snapshot => LoadContentFiltered(channel, config, snapshot, ref chaptersMs));
            contentMs = (int)(DateTime.UtcNow - contentStarted).TotalMilliseconds;
            var fillerStarted = DateTime.UtcNow;
            var scheduler = CreateScheduler();
            fillerMs = (int)(DateTime.UtcNow - fillerStarted).TotalMilliseconds;
            var scheduleStarted = DateTime.UtcNow;
            var plan = scheduler.GetCurrentPlaybackPlan(channel, items, nowUtc, lookaheadSeconds);
            scheduleMs = (int)(DateTime.UtcNow - scheduleStarted).TotalMilliseconds;
            int totalMs = (int)(DateTime.UtcNow - started).TotalMilliseconds;
            Plugin.Instance?.DebugLog.Info("livetv", "Live plan " + channel.Id + " cache=miss content_ms=" + contentMs + " chapters_ms=" + chaptersMs + " schedule_ms=" + scheduleMs + " filler_ms=" + fillerMs + " total_ms=" + totalMs);
            if (plan == null || plan.CurrentSegment == null || plan.Queue == null || plan.Queue.Count == 0)
            {
                ChannelMediaGate.MarkEmptySchedule(channel);
                return channel.HideWhenEmpty ? (plan ?? new LivePlaybackPlan()) : OffAirScreen.BuildPlaybackPlan(channel, nowUtc);
            }
            channel.StandbyScreen = false;
            return plan;
        }

        private LineupSchedules TryGetCachedSchedules()
        {
            ClientCacheStatus status;
            if (GuideCache.HasValue)
            {
                return GuideCache.Get(BuildGuideWindow, out status);
            }
            if (NowCache.HasValue)
            {
                return NowCache.Get(() => BuildSchedules(NowHours + WindowMargin), out status);
            }
            return null;
        }

        private static TimeSpan ContentTtl(PluginConfiguration config) => TimeSpan.FromSeconds(config?.LiveTvContentCacheSeconds ?? ChannelContentCache.DefaultTtlSeconds);

        private static string ContentKey(VirtualChannelDefinition channel, PluginConfiguration config)
        {
            var prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            return channel.Id + "|" + (channel.NeedsEpisodes ? "E" : "") + (channel.NeedsMovies ? "M" : "") + "|" + prefix + "|" + ChannelContentFilter.Signature(channel) + "|" + DaypartMatcher.Signature(channel);
        }

        /// <summary>
        /// Loads the channel's content, then applies the genre / tag / studio filter (strict, or fallback to all when the channel allows it).
        /// A channel with dayparts gets everything it may need (episodes and movies, no channel filter): the scheduler applies the channel
        /// filter outside the blocks and each block's own filter inside them, so live playback and the guide agree.
        /// </summary>
        private List<LiveTvContentItem> LoadContentFiltered(VirtualChannelDefinition channel, PluginConfiguration config, LibrarySnapshot library)
        {
            int chaptersMs = 0;
            return LoadContentFiltered(channel, config, library, ref chaptersMs);
        }

        private List<LiveTvContentItem> LoadContentFiltered(VirtualChannelDefinition channel, PluginConfiguration config, LibrarySnapshot library, ref int chaptersMs)
        {
            var all = LoadContentUncached(channel, config, library);
            List<LiveTvContentItem> chosen;
            if (channel.HasDayparts)
            {
                chosen = ChannelProgrammingFit.FilterItems(channel, all);
            }
            else
            {
                var filtered = ChannelContentFilter.Apply(all, channel);
                if (filtered.Note != null)
                {
                    Plugin.Instance?.DebugLog.Info("livetv", filtered.Note);
                }
                chosen = filtered.Items;
            }
            var fit = ChannelProgrammingFit.Measure(channel, all, chosen);
            if (fit.Thin && fit.Note != null)
            {
                Plugin.Instance?.DebugLog.Warn("livetv", fit.Note);
            }
            var chaptersStarted = DateTime.UtcNow;
            AttachBreakSeconds(chosen, library);
            Interlocked.Add(ref chaptersMs, (int)(DateTime.UtcNow - chaptersStarted).TotalMilliseconds);
            return chosen;
        }

        /// <summary>Channel items for media-threshold counts. Break chapters are not needed for the gate.</summary>
        private void ApplyEmptyPbsHide(VirtualChannelDefinition channel, PluginConfiguration config, ref LibrarySnapshot snapshot)
        {
            if (channel == null || !channel.Enabled || !ChannelProgrammingFit.AppliesTo(channel))
            {
                return;
            }
            try
            {
                if (snapshot == null)
                {
                    snapshot = GetLibrarySnapshot(config);
                }
                var fitting = LoadGateItems(channel, config, snapshot);
                ChannelProgrammingFit.ApplyEmptyPbsHide(channel, fitting != null ? fitting.Count : 0);
            }
            catch (Exception)
            {
                ChannelProgrammingFit.ApplyEmptyPbsHide(channel, 0);
            }
        }

        private List<LiveTvContentItem> LoadGateItems(VirtualChannelDefinition channel, PluginConfiguration config, LibrarySnapshot library)
        {
            var all = LoadContentUncached(channel, config, library);
            if (channel != null && channel.HasDayparts)
            {
                return ChannelProgrammingFit.FilterItems(channel, all);
            }
            return ChannelContentFilter.Apply(all, channel).Items;
        }

        private List<LiveTvContentItem> LoadContentUncached(VirtualChannelDefinition channel, PluginConfiguration config, LibrarySnapshot library)
        {
            var result = new List<LiveTvContentItem>();
            if (channel == null || library == null)
            {
                return result;
            }
            bool cloneAll = channel.HasDayparts || channel.HasSourceScope || !ChannelContentFilter.HasFilters(channel) || channel.FallbackToAllWhenEmpty;
            if (channel.IncludesEpisodes || DaypartNeedsEpisodes(channel))
            {
                AddChannelItems(result, library.Episodes, channel, cloneAll);
            }
            else if (channel.HasTitleKeywords)
            {
                AddTitleKeywordItems(result, library.Episodes, channel);
            }
            if (channel.IncludesMovies || DaypartNeedsMovies(channel))
            {
                AddChannelItems(result, library.Movies, channel, cloneAll);
            }
            else if (channel.HasTitleKeywords)
            {
                AddTitleKeywordItems(result, library.Movies, channel);
            }
            if (channel.HasSourceScope)
            {
                var sources = LoadSourceMembership(channel);
                foreach (var item in result)
                {
                    sources.Tag(item);
                }
            }
            return result;
        }

        private static bool DaypartNeedsEpisodes(VirtualChannelDefinition channel)
        {
            if (channel == null || !channel.HasDayparts)
            {
                return false;
            }
            foreach (var d in channel.Dayparts)
            {
                if (d != null && d.IsValid && d.IncludesEpisodes) return true;
            }
            return false;
        }

        private static bool DaypartNeedsMovies(VirtualChannelDefinition channel)
        {
            if (channel == null || !channel.HasDayparts)
            {
                return false;
            }
            foreach (var d in channel.Dayparts)
            {
                if (d != null && d.IsValid && d.IncludesMovies) return true;
            }
            return false;
        }

        private static void AddTitleKeywordItems(List<LiveTvContentItem> result, List<LiveTvContentItem> source, VirtualChannelDefinition channel)
        {
            if (source == null)
            {
                return;
            }
            foreach (var item in source)
            {
                if (item != null && ChannelContentFilter.Matches(item, channel)
                    && ChannelContentFilter.MatchesTitleKeywords(item, channel))
                {
                    result.Add(item.Clone());
                }
            }
        }

        private static void AddChannelItems(List<LiveTvContentItem> result, List<LiveTvContentItem> source, VirtualChannelDefinition channel, bool cloneAll)
        {
            foreach (var item in source)
            {
                if (item == null)
                {
                    continue;
                }
                if (!cloneAll && !ChannelContentFilter.Matches(item, channel))
                {
                    continue;
                }
                result.Add(item.Clone());
            }
        }

        private void AttachBreakSeconds(List<LiveTvContentItem> items, LibrarySnapshot library)
        {
            if (items == null || library == null)
            {
                return;
            }
            var pending = new List<LiveTvContentItem>();
            foreach (var item in items)
            {
                if (item == null || string.IsNullOrEmpty(item.ItemId))
                {
                    continue;
                }
                pending.Add(item);
            }
            if (pending.Count == 0)
            {
                return;
            }
            var prefix = library.Prefix;
            var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, Environment.ProcessorCount)) };
            Parallel.ForEach(pending, options, item =>
            {
                long stamp = BreakChapterCache.Stamp(item.DateModifiedUtc, item.DurationSeconds);
                var breaks = BreakChapterCache.Shared.GetOrRead(item.ItemId, stamp, () =>
                {
                    BaseItem host;
                    return library.HostItems.TryGetValue(item.ItemId, out host) ? ReadBreakSeconds(host, prefix) : new List<double>();
                });
                item.BreakSeconds = breaks;
            });
        }

        /// <summary>Shared 20-minute library snapshot. Longer than the per-channel content cache so Live TV requests reuse one hydrate.</summary>
        private static readonly LibrarySnapshotCache<LibrarySnapshot> LibrarySnapshots = new LibrarySnapshotCache<LibrarySnapshot>();

        /// <summary>Same snapshot, channel, guide, and now wiring the tests exercise.</summary>
        private static readonly LiveTvLibraryRefresh<LibrarySnapshot> LibraryRefresh = new LiveTvLibraryRefresh<LibrarySnapshot>(LibrarySnapshots, ContentCache, GuideCache, NowCache);

        private LibrarySnapshot GetLibrarySnapshot(PluginConfiguration config)
        {
            ChannelMatchStore.LoadJson(config != null ? config.ChannelMatchOverridesJson : null);
            var prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            LibrarySnapshotCacheStatus status;
            var snapshot = LibraryRefresh.GetSnapshot(prefix, () => HydrateSnapshot(config, new LibraryRead()), out status);
            if (status != LibrarySnapshotCacheStatus.Miss)
            {
                Plugin.Instance?.DebugLog.Info("livetv", "Library snapshot " + status.ToString().ToLowerInvariant() + " " + (snapshot != null ? snapshot.Mixed.Count : 0) + " items");
            }
            return snapshot;
        }

        private static void InvalidateLibrarySnapshot()
        {
            LibraryRefresh.Invalidate();
        }

        private static void MarkLibraryChanged()
        {
            LibraryRefresh.MarkLibraryChanged();
        }

        private void TouchLibrarySnapshot()
        {
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            GetLibrarySnapshot(config);
        }

        /// <summary>Starts a snapshot refresh without waiting, so a cached now lookup stays inside its time limit.</summary>
        private void BeginLibrarySnapshotRefresh()
        {
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            var prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            var refresh = LibraryRefresh.BeginSnapshotRefresh(prefix, () => HydrateSnapshot(config, new LibraryRead()));
            refresh.ContinueWith(finished =>
            {
                if (!finished.IsFaulted)
                {
                    return;
                }
                var error = finished.Exception == null ? null : finished.Exception.GetBaseException();
                Plugin.Instance?.DebugLog.Error("livetv", "Library snapshot refresh failed");
                if (error != null)
                {
                    Plugin.Instance?.DebugLog.Error("livetv", error);
                }
            }, TaskContinuationOptions.ExecuteSynchronously);
        }

        private static List<LiveTvContentItem> CloneAll(List<LiveTvContentItem> items)
        {
            var list = new List<LiveTvContentItem>();
            if (items == null)
            {
                return list;
            }
            foreach (var item in items)
            {
                if (item != null)
                {
                    list.Add(item.Clone());
                }
            }
            return list;
        }

        private LibrarySnapshot HydrateSnapshot(PluginConfiguration config, LibraryRead library)
        {
            var snapshot = new LibrarySnapshot
            {
                Prefix = string.IsNullOrWhiteSpace(config?.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel
            };
            var started = DateTime.UtcNow;
            int queryMs = 0;
            int copyMs = 0;
            int collectionsMs = 0;
            try
            {
                var queryStarted = DateTime.UtcNow;
                PrefetchLibrary(library);
                queryMs = (int)(DateTime.UtcNow - queryStarted).TotalMilliseconds;
                var copyStarted = DateTime.UtcNow;
                HydrateType("Episode", snapshot.Episodes, snapshot, library);
                HydrateType("Movie", snapshot.Movies, snapshot, library);
                copyMs = (int)(DateTime.UtcNow - copyStarted).TotalMilliseconds;
                var collectionsStarted = DateTime.UtcNow;
                snapshot.Mixed.AddRange(snapshot.Episodes);
                snapshot.Mixed.AddRange(snapshot.Movies);
                collectionsMs = (int)(DateTime.UtcNow - collectionsStarted).TotalMilliseconds;
                snapshot.LoadedUtc = DateTime.UtcNow;
                int totalMs = (int)(DateTime.UtcNow - started).TotalMilliseconds;
                Plugin.Instance?.DebugLog.Info("livetv", "Library snapshot hydrated " + snapshot.Mixed.Count + " items query_ms=" + queryMs + " copy_ms=" + copyMs + " collections_ms=" + collectionsMs + " total_ms=" + totalMs);
                return snapshot;
            }
            catch (Exception ex)
            {
                int totalMs = (int)(DateTime.UtcNow - started).TotalMilliseconds;
                Plugin.Instance?.DebugLog.Error("livetv", "Library snapshot hydrate failed query_ms=" + queryMs + " copy_ms=" + copyMs + " collections_ms=" + collectionsMs + " total_ms=" + totalMs);
                Plugin.Instance?.DebugLog.Error("livetv", ex);
                throw;
            }
        }

        private void PrefetchLibrary(LibraryRead library)
        {
            if (!library.ItemsByType.ContainsKey("Episode"))
            {
                library.ItemsByType["Episode"] = QueryItems("Episode");
            }
            if (!library.ItemsByType.ContainsKey("Movie"))
            {
                library.ItemsByType["Movie"] = QueryItems("Movie");
            }
            if (library.SeriesById.Count == 0)
            {
                foreach (var series in QueryItems("Series") ?? new BaseItem[0])
                {
                    if (series == null)
                    {
                        continue;
                    }
                    library.SeriesById[series.InternalId] = series;
                    var name = series.Name ?? string.Empty;
                    if (name.Length > 0 && !library.Series.ContainsKey(name))
                    {
                        library.Series[name] = series;
                    }
                }
            }
        }

        private BaseItem[] QueryItems(string type)
        {
            try
            {
                // Series are folders. Leave MediaTypes as an empty array so RecursiveTaggedItems
                // never reads a null array. Movies and episodes stay video-only.
                return _libraryManager.GetItemList(new InternalItemsQuery
                {
                    Recursive = true,
                    IncludeItemTypes = new[] { type },
                    IsVirtualItem = false,
                    MediaTypes = type == "Series" ? new string[0] : new[] { MediaType.Video }
                }) ?? new BaseItem[0];
            }
            catch (Exception ex)
            {
                Plugin.Instance?.DebugLog.Error("livetv", "Library query failed for " + type);
                Plugin.Instance?.DebugLog.Error("livetv", ex);
                throw;
            }
        }

        private void HydrateType(string type, List<LiveTvContentItem> target, LibrarySnapshot snapshot, LibraryRead library)
        {
            BaseItem[] ofType;
            if (!library.ItemsByType.TryGetValue(type, out ofType))
            {
                ofType = QueryItems(type);
                library.ItemsByType[type] = ofType;
            }
            foreach (var item in ofType)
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
                    Title = GuideTitle.Choose(item.Name, item.OriginalTitle, (item as Episode)?.SeriesName, item.Name, item.Path),
                    Overview = item.Overview,
                    MediaPath = item.Path,
                    DurationSeconds = duration,
                    DateModifiedUtc = item.DateModified.UtcDateTime,
                    IsMovie = item is Movie,
                    ProductionYear = item.ProductionYear ?? item.PremiereDate?.Year,
                    PremiereDate = item.PremiereDate?.UtcDateTime,
                    OfficialRating = string.IsNullOrWhiteSpace(item.OfficialRating) ? null : item.OfficialRating
                };
                c.Genres = ToList(item.Genres);
                c.Tags = ToList(item.Tags);
                c.Studios = ToList(item.Studios);
                c.ProviderIds = CopyProviderIds(item.ProviderIds);
                var ep = item as Episode;
                if (ep != null)
                {
                    c.SeriesName = ep.SeriesName;
                    c.EpisodeTitle = ep.Name;
                    c.SeriesId = ep.SeriesId != 0 ? ep.SeriesId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                    c.SeasonNumber = ep.ParentIndexNumber;
                    c.EpisodeNumber = ep.IndexNumber;
                    c.EpisodeNumberEnd = ep.IndexNumberEnd;
                    var series = GetSeries(ep, library);
                    if (series != null)
                    {
                        c.ProductionYear = c.ProductionYear ?? series.ProductionYear;
                        c.OfficialRating = c.OfficialRating ?? (string.IsNullOrWhiteSpace(series.OfficialRating) ? null : series.OfficialRating);
                        c.GuideSeriesGenres = ToList(series.Genres);
                        c.SeriesGenres = ToList(series.Genres);
                        c.SeriesTags = ToList(series.Tags);
                        c.SeriesStudios = ToList(series.Studios);
                        MergeProviderIds(c.ProviderIds, series.ProviderIds);
                    }
                    c.SeasonTags = OriginalFillerHost.ToList(OriginalFillerHost.SeasonOf(ep)?.Tags);
                }
                OriginalFillerPolicy.Stamp(c);
                c.ImagePath = ImagePathFor(item, ep, library);
                snapshot.HostItems[c.ItemId] = item;
                target.Add(c);
            }
        }

        private List<double> ReadBreakSeconds(BaseItem item, string prefix)
        {
            var breaks = new List<double>();
            try
            {
                foreach (var ch in _itemRepository.GetChapters(item) ?? new List<ChapterInfo>())
                {
                    if (ch != null && ch.Name != null && ch.MarkerType == MarkerType.Chapter
                        && ch.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        breaks.Add(ch.StartPositionTicks / (double)ChapterEntry.TicksPerSecond);
                    }
                }
            }
            catch (Exception)
            {
            }
            return breaks;
        }

        /// <summary>Emby-relative thumbnail path (the guide builder adds the server address). Episodes without a picture use the series' one.</summary>
        private static string ImagePathFor(BaseItem item, Episode ep, LibraryRead library)
        {
            try
            {
                if (HasPrimaryImage(item))
                {
                    return "/Items/" + item.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/Images/Primary?maxWidth=400";
                }
                if (ep != null)
                {
                    var series = GetSeries(ep, library);
                    if (series != null && HasPrimaryImage(series))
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

        private static bool HasPrimaryImage(BaseItem item)
        {
            if (item == null)
            {
                return false;
            }
            var infos = item.ImageInfos;
            if (infos == null)
            {
                return false;
            }
            foreach (var info in infos)
            {
                if (info != null && info.Type == ImageType.Primary)
                {
                    return true;
                }
            }
            return false;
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
            public void Tag(LiveTvContentItem c)
            {
                if (c == null)
                {
                    return;
                }
                Tag(c, c.ItemId, c.SeriesId);
            }

            /// <summary>Records the collections / playlists that hold the item itself or (for an episode) its series.</summary>
            public void Tag(LiveTvContentItem c, BaseItem item, Episode ep)
            {
                string own = item.InternalId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string series = ep != null && ep.SeriesId != 0 ? ep.SeriesId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
                Tag(c, own, series);
            }

            private void Tag(LiveTvContentItem c, string own, string series)
            {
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

        private static Dictionary<string, string> CopyProviderIds(IDictionary<string, string> values)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            MergeProviderIds(map, values);
            return map;
        }

        private static void MergeProviderIds(Dictionary<string, string> target, IDictionary<string, string> values)
        {
            if (target == null || values == null)
            {
                return;
            }
            foreach (var kv in values)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value) && !target.ContainsKey(kv.Key))
                {
                    target[kv.Key] = kv.Value;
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

        private static BaseItem GetSeries(Episode ep, LibraryRead library)
        {
            try
            {
                if (ep.SeriesId != 0)
                {
                    BaseItem byId;
                    if (library.SeriesById.TryGetValue(ep.SeriesId, out byId))
                    {
                        return byId;
                    }
                }
                var key = ep.SeriesName ?? string.Empty;
                BaseItem series;
                if (library.Series.TryGetValue(key, out series))
                {
                    return series;
                }
                return null;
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
            return new VirtualChannelScheduler(VirtualChannelScheduler.FromPlanner(index, pools: pools), VirtualChannelScheduler.FromSlotPlanner(index, pools), zone, BuildOptions(config), SignOffStepSelector.FromIndex(index))
            {
                ShowPromoIndex = index,
                TimelineSalt = index != null ? index.ContentStamp : "0"
            };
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
