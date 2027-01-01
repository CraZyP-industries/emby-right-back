using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/Combined/channels.m3u", "GET", Summary = "Unified M3U playlist combining WBRB virtual channels and enabled FAST/IPTV sources")]
    [Authenticated]
    public class GetRightBackCombinedM3u
    {
        public string Sources { get; set; }
        public bool? Dedupe { get; set; }
        public bool? HideOffline { get; set; }
        public int? MaxChannels { get; set; }

        /// <summary>Set true to add the caller's api_key to WBRB stream URLs (only when the tuner cannot send headers).</summary>
        public bool? IncludeToken { get; set; }

        /// <summary>Optional stream format for WBRB channels: hls, ts or mpegts (case-insensitive). Blank uses LiveTvM3uStreamFormat.</summary>
        [ApiMember(Name = "Format", Description = "hls, ts or mpegts. Blank uses the plugin default (MPEG-TS). Upstream channels are unchanged.", DataType = "string", ParameterType = "query")]
        public string Format { get; set; }

        /// <summary>Optional output profile copied onto every WBRB stream URL: crt, hd-crt (alias crt-hd) or low-power.</summary>
        [ApiMember(Name = "Profile", Description = "default, crt, hd-crt or low-power. Copied onto each WBRB stream URL. Upstream channels are unchanged.", DataType = "string", ParameterType = "query")]
        public string Profile { get; set; }
    }

    [Route("/RightBack/LiveTv/Combined/guide.xmltv", "GET", Summary = "Merged XMLTV guide for WBRB virtual channels and enabled FAST/IPTV sources")]
    [Authenticated]
    public class GetRightBackCombinedGuide
    {
        public string Sources { get; set; }
        public int? Hours { get; set; }
    }

    [Route("/RightBack/LiveTv/Combined/Preview", "GET", Summary = "Preview combined-source merge, group normalization, sports tags, and de-duplication (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackCombinedPreview
    {
        public string Sources { get; set; }
        public bool? Dedupe { get; set; }
    }

    [Route("/RightBack/Client/Lineup", "GET", Summary = "Fast JSON channel lineup with health and current/next program for native Apple TV and mobile clients")]
    [Authenticated]
    public class GetRightBackClientLineup
    {
        public string Sources { get; set; }
        public bool? Dedupe { get; set; }
        public bool? HideOffline { get; set; }
        public int? MaxChannels { get; set; }
    }

    [Route("/RightBack/Client/TopShelf", "GET", Summary = "Lightweight Top Shelf JSON payload of local and featured live channels with current program progress")]
    [Authenticated]
    public class GetRightBackClientTopShelf
    {
        public int? Limit { get; set; }
    }

    [Route("/RightBack/Client/Health", "GET", Summary = "Stream health summary per source and optional per-stream details")]
    [Authenticated]
    public class GetRightBackClientHealth
    {
        public string Source { get; set; }
        public bool? OnlyOffline { get; set; }
    }

    public sealed class ClientProgramDto
    {
        public string Title { get; set; }
        public string SubTitle { get; set; }
        public string Description { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public string IconUrl { get; set; }
        public double ProgressPercent { get; set; }

        /// <summary>v1.5: "Marathon 2 of 3" while a marathon block is on, otherwise null.</summary>
        public string MarathonLabel { get; set; }

        /// <summary>v1.5: "Part 1 of 2" for linked multi-part episodes, otherwise null.</summary>
        public string MultiPartLabel { get; set; }

        /// <summary>v1.5: active holiday / seasonal override name, otherwise null.</summary>
        public string ActiveHoliday { get; set; }

        public bool IsMarathon { get; set; }

        public bool IsMultiPart { get; set; }

        /// <summary>Display shape of the program's own file: "4:3", "16:9", or "2.40:1" style. Null when unknown.</summary>
        public string AspectRatio { get; set; }

        /// <summary>The same shape as a number (width / height), for example 1.333.</summary>
        public double? AspectRatioValue { get; set; }

        /// <summary>True when the program's own file is interlaced. Null when unknown.</summary>
        public bool? IsInterlaced { get; set; }
    }

    /// <summary>
    /// v1.6: live break / bumper / countdown state of a WBRB virtual channel. All fields are additive; clients that ignore them keep working.
    /// </summary>
    public sealed class ClientLiveStateDto
    {
        /// <summary>Program, CommercialBreak, BumperOut, BumperIn, Ident, SignOff or UpNext.</summary>
        public string PlaybackSegmentKind { get; set; }
        public bool IsInCommercialBreak { get; set; }
        public int? SecondsUntilNextBreak { get; set; }
        public int? BreakSecondsRemaining { get; set; }
        public int ProgramSecondsRemaining { get; set; }
        public int? MarathonEpisodeIndex { get; set; }
        public int? MarathonBlockSize { get; set; }
        public string UpNextTitle { get; set; }
        public DateTime? UpNextStartUtc { get; set; }
        /// <summary>For example "Commercial Break · Back in 0:45" or "Next Break in 4:12".</summary>
        public string StatusText { get; set; }
        /// <summary>For example "Nick at Nite · Marathon 2/3".</summary>
        public string BadgeText { get; set; }
    }

    public sealed class ClientChannelDto
    {
        public string Number { get; set; }
        public string Name { get; set; }
        public string Group { get; set; }
        public string Tier { get; set; }
        public string SourceId { get; set; }
        public string SourceName { get; set; }
        public string LogoUrl { get; set; }
        public string StreamUrl { get; set; }
        /// <summary>Native HLS playlist path of a WBRB virtual channel, or of a remuxed proxy channel when direct HLS is advertised (for AVPlayer). Null for other channels.</summary>
        public string HlsPath { get; set; }
        /// <summary>Absolute URL of the same playlist, without any api_key.</summary>
        public string HlsUrl { get; set; }
        /// <summary>Relative path of the CRT / analog NTSC stream (720x480, 4:3, 29.97 fps, ?profile=crt) of a WBRB virtual channel. Null for other channels.</summary>
        public string CrtStreamPath { get; set; }
        /// <summary>Absolute URL of the same CRT stream, without any api_key.</summary>
        public string CrtStreamUrl { get; set; }
        /// <summary>Relative path of the low-power stream (720x480 4:3, ?profile=low-power) of a WBRB virtual channel. Null for other channels.</summary>
        public string LowPowerStreamPath { get; set; }
        /// <summary>Absolute URL of the same low-power stream, without any api_key.</summary>
        public string LowPowerStreamUrl { get; set; }
        /// <summary>v1.3: true when this WBRB channel has daypart time blocks (Saturday Morning Cartoons, Prime Time, ...).</summary>
        public bool HasDayparts { get; set; }
        /// <summary>v1.3: the daypart on the air right now, or null.</summary>
        public string ActiveDaypart { get; set; }
        /// <summary>v1.4: true when this WBRB channel has an active on-screen channel bug / watermark.</summary>
        public bool HasBug { get; set; }
        /// <summary>v1.5: true when this WBRB channel has holiday / seasonal rules (its own or the global ones).</summary>
        public bool HasHolidayOverrides { get; set; }
        /// <summary>v1.5: the holiday / seasonal override on right now (for example "Christmas"), or null.</summary>
        public string ActiveHoliday { get; set; }
        /// <summary>v1.5: episodes per marathon block on this channel (1 = normal single episodes).</summary>
        public int MarathonBlockSize { get; set; } = 1;
        /// <summary>v1.5: clock-aligned break pacing grid in minutes (0 = off, 15, 30 or 60).</summary>
        public int ClockAlignMinutes { get; set; }
        public string TvgId { get; set; }
        public string Health { get; set; }
        public bool IsLocal { get; set; }
        public bool IsWbrbVirtual { get; set; }
        public ClientProgramDto CurrentProgram { get; set; }
        public ClientProgramDto NextProgram { get; set; }
        /// <summary>v1.6: live break / bumper / countdown state (WBRB virtual channels only; null for other channels).</summary>
        public ClientLiveStateDto Live { get; set; }
        /// <summary>v1.6: same as Live.PlaybackSegmentKind, flat for simple clients.</summary>
        public string PlaybackSegmentKind { get; set; }
        public bool IsInCommercialBreak { get; set; }
        public int? SecondsUntilNextBreak { get; set; }
        public int? BreakSecondsRemaining { get; set; }
        public int ProgramSecondsRemaining { get; set; }
        public int? MarathonEpisodeIndex { get; set; }
        public string UpNextTitle { get; set; }
        public DateTime? UpNextStartUtc { get; set; }

        /// <summary>Display shape of the picture on the air now, which during a break is the commercial's: "4:3", "16:9", or "2.40:1" style. Null when unknown and for proxy channels.</summary>
        public string AspectRatio { get; set; }
        /// <summary>The same shape as a number (width / height), for example 1.333.</summary>
        public double? AspectRatioValue { get; set; }
        /// <summary>True when the video on the air now is interlaced. Null when unknown and for proxy channels.</summary>
        public bool? IsInterlaced { get; set; }
        /// <summary>Decade set on the WBRB channel, always in the form "1980s". Null when none is set and for proxy channels.</summary>
        public string Decade { get; set; }
        /// <summary>True when combined-source merge tagged this channel as sports. False when merge is off.</summary>
        public bool IsSports { get; set; }
        /// <summary>Detected ISO 639-1 language for a proxy channel, or "unknown". Null for WBRB virtual channels.</summary>
        public string Language { get; set; }
        public string LanguageLabel { get; set; }
        /// <summary>playlist, epg, name_heuristic, or unknown.</summary>
        public string LanguageSource { get; set; }
        public int LanguageConfidence { get; set; }
    }

    public sealed class ClientLineupResponse
    {
        public DateTime GeneratedUtc { get; set; }
        public int TotalChannels { get; set; }
        public int VirtualChannels { get; set; }
        public int ProxyChannels { get; set; }
        public int DuplicatesRemoved { get; set; }
        public int OfflineExcluded { get; set; }
        public int LanguageExcluded { get; set; }
        public ChannelLanguageCountSummary LanguageCounts { get; set; }
        public bool TruncatedByMaxChannels { get; set; }
        /// <summary>Query parameter a client may send on a tune to choose a stand-by screen look.</summary>
        public string OffAirLookQuery { get; set; }
        /// <summary>Stand-by screen look keys accepted by OffAirLookQuery.</summary>
        public string[] OffAirLookKeys { get; set; }
        public List<ClientChannelDto> Channels { get; set; } = new List<ClientChannelDto>();
    }

    public sealed class ClientTopShelfItemDto
    {
        public string ChannelNumber { get; set; }
        public string ChannelName { get; set; }
        public string SourceId { get; set; }
        public bool IsLocal { get; set; }
        public bool IsWbrbVirtual { get; set; }
        public string LogoUrl { get; set; }
        public string StreamUrl { get; set; }
        public string ProgramTitle { get; set; }
        public string ProgramSubTitle { get; set; }
        public string ProgramDescription { get; set; }
        public DateTime? StartUtc { get; set; }
        public DateTime? EndUtc { get; set; }
        public double ProgressPercent { get; set; }
        public string ArtworkUrl { get; set; }
        public string DeepLink { get; set; }

        // ---- v1.6: live break / bumper / countdown state. Additive: every field above is unchanged. ----

        /// <summary>Program, CommercialBreak, BumperOut, BumperIn, Ident, SignOff or UpNext. Null for non-WBRB channels.</summary>
        public string PlaybackSegmentKind { get; set; }
        public bool IsInCommercialBreak { get; set; }
        public int? SecondsUntilNextBreak { get; set; }
        public int? BreakSecondsRemaining { get; set; }
        public int ProgramSecondsRemaining { get; set; }
        public string ActiveDaypart { get; set; }
        public string ActiveHoliday { get; set; }
        /// <summary>1-based position in the current marathon, or null when not in a marathon.</summary>
        public int? MarathonEpisodeIndex { get; set; }
        /// <summary>Episodes in the current marathon, or null when not in a marathon.</summary>
        public int? MarathonBlockSize { get; set; }
        public string UpNextTitle { get; set; }
        public DateTime? UpNextStartUtc { get; set; }
        /// <summary>For example "Commercial Break · Back in 0:45" or "Next Break in 4:12".</summary>
        public string StatusText { get; set; }
        /// <summary>For example "Nick at Nite · Marathon 2/3".</summary>
        public string BadgeText { get; set; }
    }

    public sealed class ClientTopShelfResponse
    {
        public DateTime GeneratedUtc { get; set; }
        public List<ClientTopShelfItemDto> Items { get; set; } = new List<ClientTopShelfItemDto>();
    }

    public sealed class ClientHealthSourceDto
    {
        public string SourceId { get; set; }
        public int Total { get; set; }
        public int Online { get; set; }
        public int Offline { get; set; }
        public int Unknown { get; set; }
        public DateTime? LastCheckedUtc { get; set; }
    }

    public sealed class ClientHealthStreamDto
    {
        public string SourceId { get; set; }
        public string ChannelName { get; set; }
        public string StreamUrl { get; set; }
        public string Status { get; set; }
        public int ConsecutiveFailures { get; set; }
        public DateTime? LastCheckedUtc { get; set; }
        public DateTime? LastOnlineUtc { get; set; }
        public int LastStatusCode { get; set; }
        public string LastError { get; set; }
    }

    public sealed class ClientHealthResponse
    {
        public DateTime GeneratedUtc { get; set; }
        public bool PeriodicCheckEnabled { get; set; }
        public bool AutoHideOfflineStreams { get; set; }
        public int FailureThreshold { get; set; }
        public DateTime? LastRunUtc { get; set; }
        public string LastRunSummary { get; set; }
        public List<ClientHealthSourceDto> Sources { get; set; } = new List<ClientHealthSourceDto>();
        public List<ClientHealthStreamDto> Streams { get; set; }
    }

    public sealed class CombinedPreviewChannelDto
    {
        public string Number { get; set; }
        public string Name { get; set; }
        public string SourceId { get; set; }
        public string Group { get; set; }
        public string OriginalGroup { get; set; }
        public string TvgId { get; set; }
        public string OriginalTvgId { get; set; }
        public bool IsSports { get; set; }
        public bool IsWbrbVirtual { get; set; }
    }

    public sealed class CombinedPreviewResponse
    {
        public bool MergeEnabled { get; set; }
        public bool Deduplicate { get; set; }
        public string PreferenceOrder { get; set; }
        public int GroupsNormalized { get; set; }
        public int SportsTagged { get; set; }
        public int DuplicatesRemoved { get; set; }
        public int TvgIdsRewritten { get; set; }
        public List<CombinedSourceMergeChange> Changes { get; set; }
        public List<string> Warnings { get; set; }
        public List<CombinedPreviewChannelDto> Channels { get; set; }
    }

    /// <summary>
    /// Serves unified M3U, merged XMLTV, and fast native client JSON endpoints (/RightBack/Client/*)
    /// for Apple TV and mobile clients.
    /// </summary>
    public class CombinedLiveTvService : IService, IRequiresRequest
    {
        /// <summary>v1.9.1: shared single-flight + stale-while-revalidate + gzip cache for /RightBack/Client/Lineup and /RightBack/Client/TopShelf.</summary>
        public static readonly ClientResponseCache ClientCache = new ClientResponseCache();

        /// <summary>Host-free cache of the expensive combined lineup JSON. URLs are bound per request.</summary>
        public static readonly ClientResponseCache UnboundLineupCache = new ClientResponseCache();

        private static volatile string _lastBaseUrl = string.Empty;
        private static volatile Action<string> _warmAction;
        private static int _warmupRunning;
        private static int _warmupAgain;

        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly IJsonSerializer _jsonSerializer;

        public IRequest Request { get; set; }

        public CombinedLiveTvService(ILibraryManager libraryManager, IItemRepository itemRepository, IJsonSerializer jsonSerializer)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _jsonSerializer = jsonSerializer;
            _warmAction = baseUrl => WarmClientCaches(baseUrl);
        }

        /// <summary>v1.9.1: fire-and-forget cache warmup for default Apple TV Lineup &amp; TopShelf keys.</summary>
        public static void TriggerBackgroundWarmup(string baseUrl = null)
        {
            var warm = _warmAction;
            if (warm == null) return;
            string targetBase = string.IsNullOrWhiteSpace(baseUrl) ? _lastBaseUrl : baseUrl.Trim();
            System.Threading.Interlocked.Exchange(ref _warmupAgain, 1);
            if (System.Threading.Interlocked.CompareExchange(ref _warmupRunning, 1, 0) != 0)
            {
                return;
            }
            Task.Run(() =>
            {
                try
                {
                    do
                    {
                        System.Threading.Interlocked.Exchange(ref _warmupAgain, 0);
                        warm(targetBase);
                    }
                    while (System.Threading.Interlocked.Exchange(ref _warmupAgain, 0) == 1);
                }
                catch (Exception) { /* best-effort background warmup */ }
                finally
                {
                    System.Threading.Interlocked.Exchange(ref _warmupRunning, 0);
                    if (System.Threading.Volatile.Read(ref _warmupAgain) == 1)
                    {
                        TriggerBackgroundWarmup(targetBase);
                    }
                }
            });
        }

        /// <summary>v1.9.1: warms default Client/Lineup and Client/TopShelf cache entries.</summary>
        public void WarmClientCaches(string baseUrl = "")
        {
            var config = Config;
            string effectiveBase = baseUrl ?? string.Empty;
            WarmUnboundLineup(config, null, null, null, null);
            WarmUnboundLineup(config, null, true, null, null);
            if (!string.IsNullOrEmpty(effectiveBase))
            {
                string lineupKey = ClientResponseCache.BuildLineupCacheKey(effectiveBase, null, null, null, null);
                ClientCache.GetOrAdd(lineupKey, () => SerializeJsonBytes(BindLineup(DeserializeLineup(UnboundLineupCache.GetOrAdd(
                    ClientResponseCache.BuildLineupQueryKey(null, null, null, null),
                    () => SerializeJsonBytes(BuildClientLineupResponse(config, string.Empty, null, null, null, null))).UncompressedBytes), effectiveBase)));
            }
            string topShelfKey = ClientResponseCache.BuildTopShelfCacheKey(effectiveBase, 12);
            ClientCache.GetOrAdd(topShelfKey, () => SerializeJsonBytes(BuildClientTopShelfResponse(config, effectiveBase, 12)));
        }

        /// <summary>Drops cached Client JSON and rebuilds the default lineup in the background.</summary>
        public static void InvalidateClientCache()
        {
            ClientCache.InvalidateAll();
            UnboundLineupCache.InvalidateAll();
            TriggerBackgroundWarmup();
        }

        private void WarmUnboundLineup(PluginConfiguration config, string sources, bool? dedupe, bool? hideOffline, int? maxChannels)
        {
            string queryKey = ClientResponseCache.BuildLineupQueryKey(sources, dedupe, hideOffline, maxChannels);
            UnboundLineupCache.GetOrAdd(queryKey, () => SerializeJsonBytes(BuildClientLineupResponse(config, string.Empty, sources, dedupe, hideOffline, maxChannels)));
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        private string BaseUrl()
        {
            try
            {
                var url = Request?.AbsoluteUri;
                if (!string.IsNullOrEmpty(url))
                {
                    return PublicRequestUrl.FromAbsoluteUri(url, GetRequestHeader("X-Forwarded-Proto"), GetRequestHeader("X-Forwarded-Host"));
                }
            }
            catch (Exception)
            {
            }
            return string.Empty;
        }

        private static HashSet<string> ParseSourceFilter(string sourcesParam)
        {
            if (string.IsNullOrWhiteSpace(sourcesParam)) return null;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in sourcesParam.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var slug = VirtualChannelStore.Slug(part);
                if (!string.IsNullOrEmpty(slug)) set.Add(slug);
            }
            return set.Count > 0 ? set : null;
        }

        private List<CombinedChannel> BuildVirtualChannels(PluginConfiguration config, string baseUrl, out Dictionary<string, XmltvChannelNowNext> virtualNowNext)
        {
            virtualNowNext = new Dictionary<string, XmltvChannelNowNext>(StringComparer.OrdinalIgnoreCase);
            var list = new List<CombinedChannel>();
            if (!config.EnableLiveTvChannels)
            {
                return list;
            }

            if (baseUrl == null) baseUrl = BaseUrl();
            var guideOptions = new XmltvGuideOptions { BaseUrl = baseUrl };
            var scheduleSource = new LiveTvScheduleSource(_libraryManager, _itemRepository);
            var scheduler = scheduleSource.CreateScheduler();
            var now = DateTime.UtcNow;

            var gatedChannels = scheduleSource.LiveChannelsWithSynthetic(config);
            // Client Lineup and TopShelf need live state on every WBRB channel. Waiting for the now-window
            // keeps PlaybackSegmentKind populated; GetChannels still uses the 2-second cap.
            ClientCacheStatus nowStatus;
            var schedules = scheduleSource.NowSchedules(out nowStatus);
            foreach (var c in gatedChannels)
            {
                if (!ChannelMediaGate.IsLive(c) || LiveTvScheduleSource.IsSyntheticChannel(c.Id)) continue;
                string tvgId = XmltvGuideOptions.CombinedTvgIdPrefix + c.Id;
                string streamUrl = baseUrl + "/RightBack/LiveTv/stream/" + c.Id;
                list.Add(new CombinedChannel
                {
                    Number = c.Number,
                    Name = c.Name,
                    Group = ChannelGroupResolver.Resolve(c),
                    SourceId = "wbrb",
                    SourceName = "We'll Be Right Back",
                    TvgId = tvgId,
                    StreamUrl = streamUrl,
                    Health = StreamHealthStatus.Online.ToString(),
                    IsWbrbVirtual = true,
                    HasEpg = true,
                    LogoUrl = ClientPublicUrl.ResolveOrKeepRelative(baseUrl, ChannelLogoResolver.EffectiveLogoUrl(c)),
                    ChannelId = c.Id,
                    Tier = c.EffectiveTier,
                    IsLocal = c.EffectiveTier == "local",
                    HlsPath = LiveTvHls.BuildPlaylistPath(c.Id),
                    CrtStreamPath = LiveTvFfmpegArgs.BuildStreamPath(c.Id, LiveTvStreamProfile.CrtNtsc),
                    LowPowerStreamPath = LiveTvFfmpegArgs.BuildStreamPath(c.Id, LiveTvStreamProfile.LowPower),
                    HasDayparts = c.HasDayparts,
                    ActiveDaypart = scheduler.ResolveDaypart(c, now)?.Name,
                    HasBug = c.HasBug,
                    HasHolidayOverrides = scheduler.HasHolidayOverrides(c),
                    ActiveHoliday = scheduler.ResolveHoliday(c, now)?.Name,
                    MarathonBlockSize = scheduler.Options.ResolveMarathonBlockSize(c, null),
                    ClockAlignMinutes = scheduler.Options.ResolveClockAlignMinutes(c),
                    Decade = c.DecadeLabel
                });

                try
                {
                    List<BroadcastProgram> schedule = null;
                    if (schedules == null || !schedules.Programs.TryGetValue(c.Id, out schedule) || schedule == null)
                    {
                        schedule = new List<BroadcastProgram>();
                    }
                    int idx = schedule.FindIndex(p => p.StartUtc <= now && now < p.EndUtc);
                    if (idx >= 0)
                    {
                        var cur = schedule[idx];
                        var next = idx + 1 < schedule.Count ? schedule[idx + 1] : null;
                        var onAir = cur.SegmentAt(now);
                        var nn = new XmltvChannelNowNext
                        {
                            Current = ToSnippet(cur, now, guideOptions),
                            Next = next != null ? ToSnippet(next, now, guideOptions) : null,
                            Live = ChannelLiveStateCalculator.Compute(schedule, now),
                            OnAirPicture = onAir != null ? EmbyPictureFormats.Get(_libraryManager, onAir.ItemId, onAir.MediaPath) : null
                        };
                        nn.Current.Picture = ProgramPicture(cur);
                        if (next != null)
                        {
                            nn.Next.Picture = ProgramPicture(next);
                        }
                        virtualNowNext[tvgId] = nn;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Instance?.DebugLog.Warn("combined-livetv", "Virtual schedule failed for " + c.Id + ": " + ex.Message);
                }
            }
            return list;
        }

        private PictureFormat ProgramPicture(BroadcastProgram p)
        {
            return p.IsSignOff ? null : EmbyPictureFormats.Get(_libraryManager, p.ProgramItemId, null);
        }

        private static XmltvProgramSnippet ToSnippet(BroadcastProgram p, DateTime now, XmltvGuideOptions guideOptions = null)
        {
            double totalSec = (p.EndUtc - p.StartUtc).TotalSeconds;
            double progress = totalSec > 0 && now > p.StartUtc
                ? Math.Max(0, Math.Min(100, (now - p.StartUtc).TotalSeconds * 100.0 / totalSec))
                : 0;
            bool isEp = !string.IsNullOrEmpty(p.SeriesName);
            return new XmltvProgramSnippet
            {
                Title = isEp ? p.SeriesName : p.Title,
                SubTitle = isEp ? (p.EpisodeTitle ?? p.Title) : null,
                Description = p.Overview,
                StartUtc = p.StartUtc,
                EndUtc = p.EndUtc,
                IconUrl = ClientPublicUrl.ResolveOrKeepRelative(guideOptions?.BaseUrl, p.ImagePath),
                ProgressPercent = Math.Round(progress, 1),
                MarathonLabel = p.MarathonLabel,
                MultiPartLabel = p.MultiPartLabel,
                ActiveHoliday = p.ActiveHoliday
            };
        }

        private CombinedLineupResult BuildCombinedLineup(
            PluginConfiguration config,
            string sourcesParam,
            bool? dedupeOverride,
            bool? hideOfflineOverride,
            int? maxChannelsOverride,
            out Dictionary<string, XmltvChannelNowNext> virtualNowNext,
            out List<M3uProxySource> includedProxySources,
            string baseUrl = null,
            bool skipMerge = false)
        {
            var filter = ParseSourceFilter(sourcesParam);
            var activeNumbers = M3uProxyService.ActiveNumbers(config);
            var tracker = Plugin.Instance?.GetStreamHealthTracker();
            var virtualChannels = BuildVirtualChannels(config, baseUrl, out virtualNowNext);

            var proxyInputs = new List<CombinedSourceInput>();
            includedProxySources = new List<M3uProxySource>();
            bool fetchEpg = M3uProxyService.LanguageSettings(config).IsActive;

            foreach (var eff in FastIptvCatalog.ResolveEffectiveSources(config.M3uProxySourcesJson, config.EnabledCatalogSourceIds))
            {
                var src = eff.Source;
                if (src == null || !src.Enabled) continue;
                if (filter != null && !filter.Contains(src.Id)) continue;

                bool cached;
                string error;
                string rawM3u = M3uProxyService.FetchUpstreamCached(src, out cached, out error);
                if (rawM3u == null) continue;

                var rewritten = M3uProxyRewriter.Rewrite(rawM3u, src, activeNumbers);
                M3uProxyService.LogRewriteWarnings(rewritten);
                var parsed = M3uProxyService.LoadEpgParsed(src, fetchEpg);
                proxyInputs.Add(new CombinedSourceInput
                {
                    Source = src,
                    RewrittenM3u = rewritten.RewrittenM3u,
                    EpgLanguages = parsed.Languages,
                    EpgText = parsed.Text
                });
                includedProxySources.Add(src);
            }

            bool dedupe = dedupeOverride.HasValue ? dedupeOverride.Value : config.EnableCombinedChannelDeduplication;
            var options = new CombinedLineupOptions
            {
                // Safer merge de-duplication runs after the lineup is built, so the name-only pass stays off.
                Deduplicate = config.EnableCombinedSourceMerge ? false : dedupe,
                HideOffline = hideOfflineOverride.HasValue ? hideOfflineOverride.Value : config.AutoHideOfflineStreams,
                MaxChannels = maxChannelsOverride.HasValue && maxChannelsOverride.Value > 0 ? maxChannelsOverride.Value : 0,
                SourceFilter = filter,
                IncludeWbrbVirtual = true,
                LanguageFilter = M3uProxyService.LanguageSettings(config),
                LanguageOverrides = M3uProxyService.LanguageOverrides(config),
                LanguageTags = M3uProxyService.LanguageTags(config)
            };

            var lineup = CombinedLineupBuilder.Build(virtualChannels, proxyInputs, tracker, options);
            if (config.EnableCombinedSourceMerge && !skipMerge)
            {
                CombinedSourceMerge.Apply(lineup, new CombinedSourceMergeOptions
                {
                    Enabled = true,
                    Deduplicate = dedupe,
                    PreferenceOrder = config.CombinedSourcePreferenceOrder
                });
            }
            return lineup;
        }

        private static string FilterGuideXmlForLanguage(PluginConfiguration config, M3uProxySource src, string xml)
        {
            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string epgUrl = src != null && src.HasSafeEpgUrl ? src.EpgUrl.Trim() : null;
            var parsed = M3uProxyService.ParseEpgCached(epgUrl, xml);
            var activeNumbers = M3uProxyService.ActiveNumbers(config);
            foreach (var eff in FastIptvCatalog.ResolveEffectiveSources(config.M3uProxySourcesJson, config.EnabledCatalogSourceIds))
            {
                var other = eff.Source;
                if (other == null || !other.Enabled) continue;
                if (epgUrl != null && other.HasSafeEpgUrl && !string.Equals(other.EpgUrl.Trim(), epgUrl, StringComparison.OrdinalIgnoreCase) && !string.Equals(other.Id, src.Id, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (epgUrl == null && (src == null || !string.Equals(other.Id, src.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                bool cached;
                string error;
                string rawM3u = M3uProxyService.FetchUpstreamCached(other, out cached, out error);
                if (rawM3u == null) continue;
                var rewritten = M3uProxyRewriter.Rewrite(rawM3u, other, activeNumbers);
                M3uProxyService.LogRewriteWarnings(rewritten);
                var language = M3uProxyService.ApplyLanguageFilter(rewritten.RewrittenM3u, other, config, parsed);
                foreach (var id in language.ExcludedTvgIds)
                {
                    excluded.Add(id);
                }
                foreach (var pair in ChannelLanguageTags.LanguageMap(language.Channels))
                {
                    languages[pair.Key] = pair.Value;
                }
            }
            if (excluded.Count == 0 && languages.Count == 0)
            {
                return xml;
            }
            string filtered = excluded.Count == 0 ? xml : ChannelLanguageFilter.FilterXmltv(xml, excluded);
            return languages.Count == 0 ? filtered : ChannelLanguageTags.StampXmltv(filtered, languages);
        }

        public object Get(GetRightBackCombinedM3u request)
        {
            try
            {
                var config = Config;
                Dictionary<string, XmltvChannelNowNext> virtualNowNext;
                List<M3uProxySource> includedSources;
                var lineup = BuildCombinedLineup(
                    config,
                    request.Sources,
                    request.Dedupe,
                    request.HideOffline,
                    request.MaxChannels,
                    out virtualNowNext,
                    out includedSources);

                string token = null;
                if (request.IncludeToken == true)
                {
                    token = IncomingApiKey();
                }
                var format = M3uStreamFormats.Resolve(request.Format, config.LiveTvM3uStreamFormat);
                M3uStreamFormats.ApplyToCombinedChannels(lineup.Channels, BaseUrl(), format, request.Profile, token, request.IncludeToken == true);
                string remuxToken = IncomingApiKey();
                MpegTsHlsRemux.ApplyToCombinedChannels(lineup.Channels, BaseUrl(), config.EnableMpegTsHlsRemux, remuxToken, !string.IsNullOrWhiteSpace(remuxToken));
                string m3u = CombinedLineupBuilder.BuildM3u(lineup.Channels);
                m3u = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(m3u, IncomingApiKey(), BaseUrl());
                return new StreamingHttpResult(m3u, "audio/x-mpegurl; charset=utf-8");
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("guide-m3u", ex, "/RightBack/LiveTv/Combined/channels.m3u");
                throw;
            }
        }

        public object Get(GetRightBackCombinedGuide request)
        {
            var config = Config;
            var filter = ParseSourceFilter(request.Sources);
            int hours = request.Hours.HasValue ? Math.Max(1, Math.Min(72, request.Hours.Value)) : LiveTvScheduleSource.GuideHours;
            var xmlSources = new List<XmltvSourceInput>();

            // 1. WBRB virtual channels XMLTV first.
            if (config.EnableLiveTvChannels)
            {
                try
                {
                    var scheduleSource = new LiveTvScheduleSource(_libraryManager, _itemRepository);
                    ClientCacheStatus cacheStatus;
                    var schedules = hours <= LiveTvScheduleSource.GuideHours
                        ? scheduleSource.GuideSchedules(out cacheStatus)
                        : scheduleSource.BuildSchedules(TimeSpan.FromHours(hours));
                    var channels = schedules.Channels;
                    var now = hours <= LiveTvScheduleSource.GuideHours ? DateTime.UtcNow : schedules.FromUtc;
                    var map = schedules.Window(now, now.AddHours(hours));
                    // The combined M3U names these channels rightback.<id>. The wbrb.<id> copy stays for guides already mapped to it by hand.
                    foreach (var prefix in new[] { XmltvGuideOptions.CombinedTvgIdPrefix, null })
                    {
                        xmlSources.Add(new XmltvSourceInput
                        {
                            SourceId = "wbrb",
                            XmlContent = XmltvGuideBuilder.Build(channels, map, new XmltvGuideOptions { BaseUrl = BaseUrl(), TvgIdPrefix = prefix })
                        });
                    }
                    EmbyGuideSync.NoteGuideServed(channels, map, now, now.AddHours(hours));
                }
                catch (Exception ex)
                {
                    DiagnosticsHost.Record("guide-m3u", ex, "/RightBack/LiveTv/Combined/guide.xmltv");
                    Plugin.Instance?.DebugLog.Warn("combined-xmltv", "WBRB guide build failed: " + ex.Message);
                }
            }

            // 2. Upstream XMLTV guides (deduplicating shared EPG URLs like epg.kanya.io).
            var fetchedUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var eff in FastIptvCatalog.ResolveEffectiveSources(config.M3uProxySourcesJson, config.EnabledCatalogSourceIds))
            {
                var src = eff.Source;
                if (src == null || !src.Enabled || !src.HasSafeEpgUrl) continue;
                if (filter != null && !filter.Contains(src.Id)) continue;
                if (!fetchedUrls.Add(src.EpgUrl.Trim())) continue;

                bool cached;
                string error;
                string xml = M3uProxyService.FetchXmltvCached(src.EpgUrl, out cached, out error);
                if (!string.IsNullOrWhiteSpace(xml))
                {
                    xml = FilterGuideXmlForLanguage(config, src, xml);
                    xmlSources.Add(new XmltvSourceInput
                    {
                        SourceId = src.Id,
                        XmlContent = xml
                    });
                }
            }

            if (config.EnableCombinedSourceMerge)
            {
                xmlSources = RewriteGuidesForMerge(config, request.Sources, xmlSources);
            }

            var merged = XmltvMerger.Merge(xmlSources);
            var mergedXml = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(merged.MergedXml, IncomingApiKey(), BaseUrl());
            return new StreamingHttpResult(mergedXml, "application/xml; charset=utf-8");
        }

        public object Get(GetRightBackCombinedPreview request)
        {
            var config = Config;
            Dictionary<string, XmltvChannelNowNext> virtualNowNext;
            List<M3uProxySource> includedSources;
            bool dedupe = request.Dedupe.HasValue ? request.Dedupe.Value : config.EnableCombinedChannelDeduplication;
            var lineup = BuildCombinedLineup(
                config,
                request.Sources,
                false,
                null,
                null,
                out virtualNowNext,
                out includedSources,
                null,
                skipMerge: true);
            var report = CombinedSourceMerge.Apply(lineup, new CombinedSourceMergeOptions
            {
                Enabled = true,
                Deduplicate = dedupe,
                PreferenceOrder = config.CombinedSourcePreferenceOrder
            });
            var channels = new List<CombinedPreviewChannelDto>();
            foreach (var ch in lineup.Channels)
            {
                if (ch == null) continue;
                channels.Add(new CombinedPreviewChannelDto
                {
                    Number = ch.Number,
                    Name = ch.Name,
                    SourceId = ch.SourceId,
                    Group = ch.Group,
                    OriginalGroup = ch.OriginalGroup,
                    TvgId = ch.TvgId,
                    OriginalTvgId = ch.OriginalTvgId,
                    IsSports = ch.IsSports,
                    IsWbrbVirtual = ch.IsWbrbVirtual
                });
            }
            return new CombinedPreviewResponse
            {
                MergeEnabled = config.EnableCombinedSourceMerge,
                Deduplicate = dedupe,
                PreferenceOrder = config.CombinedSourcePreferenceOrder ?? string.Empty,
                GroupsNormalized = report.GroupsNormalized,
                SportsTagged = report.SportsTagged,
                DuplicatesRemoved = report.DuplicatesRemoved,
                TvgIdsRewritten = report.TvgIdsRewritten,
                Changes = report.Changes,
                Warnings = report.Warnings,
                Channels = channels
            };
        }

        private List<XmltvSourceInput> RewriteGuidesForMerge(PluginConfiguration config, string sources, List<XmltvSourceInput> xmlSources)
        {
            Dictionary<string, XmltvChannelNowNext> virtualNowNext;
            List<M3uProxySource> includedSources;
            var lineup = BuildCombinedLineup(config, sources, null, null, null, out virtualNowNext, out includedSources);
            var map = CombinedSourceMerge.BuildTvgIdMap(lineup);
            var sports = CombinedSourceMerge.SportsTvgIds(lineup);
            var rewritten = new List<XmltvSourceInput>();
            foreach (var src in xmlSources)
            {
                if (src == null) continue;
                rewritten.Add(new XmltvSourceInput
                {
                    SourceId = src.SourceId,
                    XmlContent = CombinedSourceMerge.RewriteXmltv(src.XmlContent, src.SourceId, map, sports)
                });
            }
            return rewritten;
        }

        private string IncomingApiKey()
        {
            try
            {
                return Request?.QueryString?["api_key"];
            }
            catch (Exception)
            {
                return null;
            }
        }

        public object Get(GetRightBackClientLineup request)
        {
            var timer = Stopwatch.StartNew();
            var config = Config;
            string lineupBaseUrl = BaseUrl();
            if (!string.IsNullOrEmpty(lineupBaseUrl)) _lastBaseUrl = lineupBaseUrl;

            string queryKey = ClientResponseCache.BuildLineupQueryKey(
                request.Sources,
                request.Dedupe,
                request.HideOffline,
                request.MaxChannels);
            string cacheKey = ClientResponseCache.BuildLineupCacheKey(
                lineupBaseUrl,
                request.Sources,
                request.Dedupe,
                request.HideOffline,
                request.MaxChannels);

            ClientCacheStatus unboundStatus = ClientCacheStatus.Miss;
            var cached = ClientCache.GetOrAdd(cacheKey, () =>
            {
                var unbound = UnboundLineupCache.GetOrAdd(queryKey, () =>
                    SerializeJsonBytes(BuildClientLineupResponse(
                        config,
                        string.Empty,
                        request.Sources,
                        request.Dedupe,
                        request.HideOffline,
                        request.MaxChannels)));
                unboundStatus = unbound.Status;
                return SerializeJsonBytes(BindLineup(DeserializeLineup(unbound.UncompressedBytes), lineupBaseUrl));
            });

            var status = cached.Status == ClientCacheStatus.Miss && unboundStatus != ClientCacheStatus.Miss
                ? unboundStatus
                : cached.Status;
            Plugin.Instance?.DebugLog.Info("client-lineup", "Client/Lineup " + timer.ElapsedMilliseconds + " ms cache=" + ClientCacheResult.HeaderValueOf(status));
            return BuildCachedJsonResult(cached);
        }

        public object Get(GetRightBackClientTopShelf request)
        {
            var config = Config;
            string baseUrl = BaseUrl();
            if (!string.IsNullOrEmpty(baseUrl)) _lastBaseUrl = baseUrl;
            int limit = request.Limit.HasValue ? Math.Max(1, Math.Min(30, request.Limit.Value)) : 12;

            string cacheKey = ClientResponseCache.BuildTopShelfCacheKey(baseUrl, limit);
            var cached = ClientCache.GetOrAdd(cacheKey, () =>
                SerializeJsonBytes(BuildClientTopShelfResponse(config, baseUrl, limit)));

            return BuildCachedJsonResult(cached);
        }

        private ClientLineupResponse BuildClientLineupResponse(
            PluginConfiguration config,
            string lineupBaseUrl,
            string sources,
            bool? dedupe,
            bool? hideOffline,
            int? maxChannels)
        {
            var now = DateTime.UtcNow;
            Dictionary<string, XmltvChannelNowNext> virtualNowNext;
            List<M3uProxySource> includedSources;
            var lineup = BuildCombinedLineup(
                config,
                sources,
                dedupe,
                hideOffline,
                maxChannels,
                out virtualNowNext,
                out includedSources,
                lineupBaseUrl);
            MpegTsHlsRemux.ApplyToCombinedChannels(lineup.Channels, lineupBaseUrl, config.EnableMpegTsHlsRemux);
            MpegTsHlsRemux.ApplyDirectHlsToClientChannels(lineup.Channels, config.EnableMpegTsHlsRemux, config.AdvertiseRemuxDirectHls);

            // Attach cached Now/Next EPG without blocking on uncached EPG downloads.
            var epgNowNext = new Dictionary<string, XmltvChannelNowNext>(virtualNowNext, StringComparer.OrdinalIgnoreCase);
            var seenEpgUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in includedSources)
            {
                if (!src.HasSafeEpgUrl || !seenEpgUrls.Add(src.EpgUrl.Trim())) continue;
                string cachedXml = M3uProxyService.GetCachedXmltvIfPresent(src.EpgUrl);
                if (string.IsNullOrWhiteSpace(cachedXml)) continue;
                foreach (var kvp in XmltvMerger.ExtractNowNext(cachedXml, now))
                {
                    if (!epgNowNext.ContainsKey(kvp.Key))
                    {
                        epgNowNext[kvp.Key] = kvp.Value;
                    }
                }
            }

            var response = new ClientLineupResponse
            {
                GeneratedUtc = now,
                TotalChannels = lineup.Channels.Count,
                VirtualChannels = lineup.TotalVirtualChannels,
                ProxyChannels = lineup.TotalProxyChannels,
                DuplicatesRemoved = lineup.DuplicatesRemoved,
                OfflineExcluded = lineup.OfflineExcluded,
                LanguageExcluded = lineup.LanguageExcluded,
                LanguageCounts = lineup.LanguageCounts,
                TruncatedByMaxChannels = lineup.TruncatedByMaxChannels,
                OffAirLookQuery = OffAirLookCatalog.QueryName,
                OffAirLookKeys = OffAirLookCatalog.LookKeys
            };

            foreach (var ch in lineup.Channels)
            {
                XmltvChannelNowNext nn = null;
                if (!string.IsNullOrWhiteSpace(ch.TvgId))
                {
                    epgNowNext.TryGetValue(ch.TvgId, out nn);
                }
                response.Channels.Add(new ClientChannelDto
                {
                    Number = ch.Number,
                    Name = ch.Name,
                    Group = ch.Group,
                    Tier = ch.Tier,
                    SourceId = ch.SourceId,
                    SourceName = ch.SourceName,
                    LogoUrl = ch.LogoUrl,
                    StreamUrl = ch.StreamUrl,
                    HlsPath = ch.HlsPath,
                    HlsUrl = string.IsNullOrEmpty(ch.HlsPath) ? null : lineupBaseUrl + ch.HlsPath,
                    CrtStreamPath = ch.CrtStreamPath,
                    CrtStreamUrl = string.IsNullOrEmpty(ch.CrtStreamPath) ? null : lineupBaseUrl + ch.CrtStreamPath,
                    LowPowerStreamPath = ch.LowPowerStreamPath,
                    LowPowerStreamUrl = string.IsNullOrEmpty(ch.LowPowerStreamPath) ? null : lineupBaseUrl + ch.LowPowerStreamPath,
                    HasDayparts = ch.HasDayparts,
                    ActiveDaypart = ch.ActiveDaypart,
                    HasBug = ch.HasBug,
                    HasHolidayOverrides = ch.HasHolidayOverrides,
                    ActiveHoliday = ch.ActiveHoliday,
                    MarathonBlockSize = ch.MarathonBlockSize,
                    ClockAlignMinutes = ch.ClockAlignMinutes,
                    TvgId = ch.TvgId,
                    IsSports = ch.IsSports,
                    Health = ch.Health,
                    IsLocal = ch.IsLocal,
                    IsWbrbVirtual = ch.IsWbrbVirtual,
                    AspectRatio = nn?.OnAirPicture?.AspectRatio,
                    AspectRatioValue = nn?.OnAirPicture?.AspectRatioValue,
                    IsInterlaced = nn?.OnAirPicture?.IsInterlaced,
                    Decade = ch.Decade,
                    Language = ch.Language,
                    LanguageLabel = ch.LanguageLabel,
                    LanguageSource = ch.LanguageSource,
                    LanguageConfidence = ch.LanguageConfidence,
                    CurrentProgram = ToProgramDto(nn?.Current),
                    NextProgram = ToProgramDto(nn?.Next)
                });
                ApplyLive(response.Channels[response.Channels.Count - 1], nn, now);
            }

            return response;
        }

        private ClientTopShelfResponse BuildClientTopShelfResponse(PluginConfiguration config, string baseUrl, int limit)
        {
            var now = DateTime.UtcNow;
            Dictionary<string, XmltvChannelNowNext> virtualNowNext;
            List<M3uProxySource> includedSources;
            var lineup = BuildCombinedLineup(
                config,
                null,
                true,
                true,
                limit * 3,
                out virtualNowNext,
                out includedSources);

            var response = new ClientTopShelfResponse { GeneratedUtc = now };
            foreach (var ch in lineup.Channels)
            {
                if (response.Items.Count >= limit) break;
                XmltvChannelNowNext nn = null;
                if (!string.IsNullOrWhiteSpace(ch.TvgId))
                {
                    virtualNowNext.TryGetValue(ch.TvgId, out nn);
                }
                var cur = nn?.Current;
                var item = new ClientTopShelfItemDto
                {
                    ChannelNumber = ch.Number,
                    ChannelName = ch.Name,
                    SourceId = ch.SourceId,
                    IsLocal = ch.IsLocal,
                    IsWbrbVirtual = ch.IsWbrbVirtual,
                    LogoUrl = ch.LogoUrl,
                    StreamUrl = ch.StreamUrl,
                    ProgramTitle = cur?.Title ?? ch.Name,
                    ProgramSubTitle = cur?.SubTitle,
                    ProgramDescription = cur?.Description,
                    StartUtc = cur?.StartUtc,
                    EndUtc = cur?.EndUtc,
                    ProgressPercent = cur?.ProgressPercent ?? 0,
                    ArtworkUrl = !string.IsNullOrWhiteSpace(cur?.IconUrl) ? cur.IconUrl : ch.LogoUrl,
                    DeepLink = "wbrb://channel/" + Uri.EscapeDataString(ch.Number ?? string.Empty)
                };
                var live = nn?.Live;
                item.ActiveDaypart = live?.ActiveDaypart ?? ch.ActiveDaypart;
                item.ActiveHoliday = live?.ActiveHoliday ?? ch.ActiveHoliday;
                if (cur != null)
                {
                    item.ProgramSecondsRemaining = (int)Math.Max(0, Math.Ceiling((cur.EndUtc - now).TotalSeconds));
                }
                if (live != null)
                {
                    item.PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName;
                    item.IsInCommercialBreak = live.IsInCommercialBreak;
                    item.SecondsUntilNextBreak = live.SecondsUntilNextBreak;
                    item.BreakSecondsRemaining = live.BreakSecondsRemaining;
                    item.ProgramSecondsRemaining = live.ProgramSecondsRemaining;
                    item.ProgressPercent = live.ProgressPercent;
                    item.MarathonEpisodeIndex = live.IsMarathon ? live.MarathonEpisodeIndex : (int?)null;
                    item.MarathonBlockSize = live.IsMarathon ? live.MarathonBlockSize : (int?)null;
                    item.UpNextTitle = live.UpNextTitle;
                    item.UpNextStartUtc = live.UpNextStartUtc;
                    item.StatusText = live.StatusText;
                    item.BadgeText = live.BadgeText;
                }
                response.Items.Add(item);
            }

            return response;
        }

        private byte[] SerializeJsonBytes(object dto)
        {
            if (_jsonSerializer != null)
            {
                using (var ms = new MemoryStream())
                {
                    _jsonSerializer.SerializeToStream(dto, ms);
                    return ms.ToArray();
                }
            }
            return System.Text.Encoding.UTF8.GetBytes("{}");
        }

        private ClientLineupResponse DeserializeLineup(byte[] bytes)
        {
            if (_jsonSerializer == null || bytes == null || bytes.Length == 0)
            {
                return new ClientLineupResponse();
            }
            using (var ms = new MemoryStream(bytes, writable: false))
            {
                return _jsonSerializer.DeserializeFromStream<ClientLineupResponse>(ms) ?? new ClientLineupResponse();
            }
        }

        private static ClientLineupResponse BindLineup(ClientLineupResponse response, string baseUrl)
        {
            if (response?.Channels == null)
            {
                return response ?? new ClientLineupResponse();
            }
            foreach (var ch in response.Channels)
            {
                if (ch == null) continue;
                ch.LogoUrl = ClientPublicUrl.Bind(baseUrl, ch.LogoUrl);
                ch.StreamUrl = ClientPublicUrl.Bind(baseUrl, ch.StreamUrl);
                ch.HlsUrl = ClientPublicUrl.Bind(baseUrl, string.IsNullOrEmpty(ch.HlsUrl) ? ch.HlsPath : ch.HlsUrl);
                ch.CrtStreamUrl = ClientPublicUrl.Bind(baseUrl, string.IsNullOrEmpty(ch.CrtStreamUrl) ? ch.CrtStreamPath : ch.CrtStreamUrl);
                ch.LowPowerStreamUrl = ClientPublicUrl.Bind(baseUrl, string.IsNullOrEmpty(ch.LowPowerStreamUrl) ? ch.LowPowerStreamPath : ch.LowPowerStreamUrl);
                BindProgram(ch.CurrentProgram, baseUrl);
                BindProgram(ch.NextProgram, baseUrl);
            }
            return response;
        }

        private static void BindProgram(ClientProgramDto program, string baseUrl)
        {
            if (program != null)
            {
                program.IconUrl = ClientPublicUrl.Bind(baseUrl, program.IconUrl);
            }
        }

        private StreamingHttpResult BuildCachedJsonResult(ClientCacheResult cached)
        {
            string acceptEncoding = GetRequestHeader("Accept-Encoding");
            bool wantsGzip = ClientResponseCache.AcceptsGzip(acceptEncoding) && cached.GzipBytes.Length > 0;
            byte[] payload = wantsGzip ? cached.GzipBytes : cached.UncompressedBytes;

            var res = new StreamingHttpResult(new MemoryStream(payload, writable: false), "application/json; charset=utf-8");
            res.Headers["Vary"] = "Accept-Encoding";
            res.Headers["Cache-Control"] = "private, max-age=15";
            res.Headers["X-Wbrb-Cache"] = cached.CacheHeaderValue;
            if (wantsGzip)
            {
                res.Headers["Content-Encoding"] = "gzip";
            }
            return res;
        }

        private string GetRequestHeader(string name)
        {
            try
            {
                var req = Request;
                if (req == null || req.Headers == null) return null;
                return req.Headers[name];
            }
            catch (Exception)
            {
                return null;
            }
        }

        public object Get(GetRightBackClientHealth request)
        {
            var plugin = Plugin.Instance;
            var config = Config;
            var tracker = plugin?.GetStreamHealthTracker() ?? new StreamHealthTracker();

            var response = new ClientHealthResponse
            {
                GeneratedUtc = DateTime.UtcNow,
                PeriodicCheckEnabled = config.EnablePeriodicStreamHealthCheck,
                AutoHideOfflineStreams = config.AutoHideOfflineStreams,
                FailureThreshold = config.StreamHealthFailureThreshold,
                LastRunUtc = plugin?.LastStreamHealthUtc,
                LastRunSummary = plugin?.LastStreamHealthSummary
            };

            foreach (var s in tracker.GetAllSummaries())
            {
                if (!string.IsNullOrWhiteSpace(request.Source)
                    && !string.Equals(s.SourceId, request.Source.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                response.Sources.Add(new ClientHealthSourceDto
                {
                    SourceId = s.SourceId,
                    Total = s.Total,
                    Online = s.Online,
                    Offline = s.Offline,
                    Unknown = s.Unknown,
                    LastCheckedUtc = s.LastCheckedUtc
                });
            }

            if (!string.IsNullOrWhiteSpace(request.Source) || request.OnlyOffline == true)
            {
                response.Streams = new List<ClientHealthStreamDto>();
                foreach (var rec in tracker.GetRecords(request.Source, request.OnlyOffline == true))
                {
                    response.Streams.Add(new ClientHealthStreamDto
                    {
                        SourceId = rec.SourceId,
                        ChannelName = rec.ChannelName,
                        StreamUrl = M3uProxySourceStore.MaskUrl(rec.StreamUrl),
                        Status = rec.Status.ToString(),
                        ConsecutiveFailures = rec.ConsecutiveFailures,
                        LastCheckedUtc = rec.LastCheckedUtc,
                        LastOnlineUtc = rec.LastOnlineUtc,
                        LastStatusCode = rec.LastStatusCode,
                        LastError = rec.LastError
                    });
                }
            }

            return response;
        }

        private static void ApplyLive(ClientChannelDto dto, XmltvChannelNowNext nn, DateTime now)
        {
            var live = nn?.Live;
            if (live == null)
            {
                if (nn?.Current != null)
                {
                    dto.ProgramSecondsRemaining = (int)Math.Max(0, Math.Ceiling((nn.Current.EndUtc - now).TotalSeconds));
                }
                return;
            }
            dto.PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName;
            dto.IsInCommercialBreak = live.IsInCommercialBreak;
            dto.SecondsUntilNextBreak = live.SecondsUntilNextBreak;
            dto.BreakSecondsRemaining = live.BreakSecondsRemaining;
            dto.ProgramSecondsRemaining = live.ProgramSecondsRemaining;
            dto.MarathonEpisodeIndex = live.IsMarathon ? live.MarathonEpisodeIndex : (int?)null;
            dto.UpNextTitle = live.UpNextTitle;
            dto.UpNextStartUtc = live.UpNextStartUtc;
            dto.Live = new ClientLiveStateDto
            {
                PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName,
                IsInCommercialBreak = live.IsInCommercialBreak,
                SecondsUntilNextBreak = live.SecondsUntilNextBreak,
                BreakSecondsRemaining = live.BreakSecondsRemaining,
                ProgramSecondsRemaining = live.ProgramSecondsRemaining,
                MarathonEpisodeIndex = live.IsMarathon ? live.MarathonEpisodeIndex : (int?)null,
                MarathonBlockSize = live.IsMarathon ? live.MarathonBlockSize : (int?)null,
                UpNextTitle = live.UpNextTitle,
                UpNextStartUtc = live.UpNextStartUtc,
                StatusText = live.StatusText,
                BadgeText = live.BadgeText
            };
        }

        private static ClientProgramDto ToProgramDto(XmltvProgramSnippet s)
        {
            if (s == null) return null;
            return new ClientProgramDto
            {
                Title = s.Title,
                SubTitle = s.SubTitle,
                Description = s.Description,
                StartUtc = s.StartUtc,
                EndUtc = s.EndUtc,
                IconUrl = s.IconUrl,
                ProgressPercent = s.ProgressPercent,
                MarathonLabel = s.MarathonLabel,
                MultiPartLabel = s.MultiPartLabel,
                ActiveHoliday = s.ActiveHoliday,
                IsMarathon = s.IsMarathon,
                IsMultiPart = s.IsMultiPart,
                AspectRatio = s.Picture?.AspectRatio,
                AspectRatioValue = s.Picture?.AspectRatioValue,
                IsInterlaced = s.Picture?.IsInterlaced
            };
        }
    }
}
