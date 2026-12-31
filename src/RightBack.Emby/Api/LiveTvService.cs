using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Emby.Detection;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/Channels", "GET", Summary = "List virtual Live TV channels and what is on now")]
    [Authenticated]
    public class GetRightBackLiveTvChannels : IReturn<LiveTvChannelsResponse>
    {
    }

    [Route("/RightBack/LiveTv/HardwareAccel", "GET", Summary = "Hardware transcoding probe and active mode diagnostics")]
    [Authenticated]
    public class GetRightBackLiveTvHardwareAccel : IReturn<HardwareAccelStatusDto>
    {
        /// <summary>Set true to bypass the 5-minute probe cache and re-check ffmpeg encoders and GPU devices.</summary>
        public bool? Refresh { get; set; }
    }

    public sealed class HardwareAccelStatusDto
    {
        public string ConfiguredMode { get; set; }
        public string EffectiveMode { get; set; }
        public bool FellBackToSoftware { get; set; }
        public string Reason { get; set; }
        public string VaapiDevicePath { get; set; }
        public bool HasVaapiDevice { get; set; }
        public bool HasNvidiaDevice { get; set; }
        public List<string> DetectedEncoders { get; set; } = new List<string>();
        public string FfmpegPath { get; set; }
        public DateTime ProbedAtUtc { get; set; }
    }

    [Route("/RightBack/LiveTv/channels.m3u", "GET", Summary = "M3U playlist of virtual Live TV channels")]
    [Authenticated]
    public class GetRightBackLiveTvM3u
    {
        /// <summary>Set true to add the caller's api_key to stream URLs (only when the tuner cannot send headers).</summary>
        public bool? IncludeToken { get; set; }

        /// <summary>Optional stream format: hls, ts or mpegts (case-insensitive). Blank uses LiveTvM3uStreamFormat.</summary>
        [ApiMember(Name = "Format", Description = "hls, ts or mpegts. Blank uses the plugin default (MPEG-TS).", DataType = "string", ParameterType = "query")]
        public string Format { get; set; }

        /// <summary>Optional output profile copied onto every stream URL: crt, hd-crt (alias crt-hd) or low-power.</summary>
        [ApiMember(Name = "Profile", Description = "default, crt, hd-crt or low-power. Copied onto each WBRB stream URL.", DataType = "string", ParameterType = "query")]
        public string Profile { get; set; }
    }

    [Route("/RightBack/LiveTv/guide.xml", "GET", Summary = "XMLTV guide for the next 48 hours")]
    [Route("/RightBack/LiveTv/guide", "GET", Summary = "XMLTV guide for the next 48 hours")]
    [Route("/RightBack/LiveTv/guide.xmltv", "GET", Summary = "XMLTV guide for the next 48 hours")]
    [Authenticated]
    public class GetRightBackLiveTvGuide
    {
    }

    [Route("/RightBack/LiveTv/stream/{ChannelId}", "GET", Summary = "Live MPEG-TS stream of a virtual channel")]
    [Authenticated]
    public class GetRightBackLiveTvStream
    {
        public string ChannelId { get; set; }

        /// <summary>Optional output profile. Blank or "default": normal stream. "crt": 720x480 NTSC 4:3 29.97 fps feed for a CRT / analog RF board (Raspberry Pi Zero 2 W). "hd-crt" (alias "crt-hd"): 16:9 HD CRT feed, size set by HdCrtResolutionMode (1080i, 720p or 480p). "low-power": 720x480 4:3 Constrained Baseline ~1.5 Mbps for small clients; never upscales.</summary>
        [ApiMember(Name = "Profile", Description = "default, crt (720x480 NTSC 4:3, 29.97 fps, H.264 Main L3.1, AAC 48 kHz), hd-crt (1080i / 720p / 480p 16:9, AAC 48 kHz 192 kbps) or low-power (720x480 4:3, Constrained Baseline L3.1, ~1.5 Mbps, AAC 48 kHz 128 kbps, never upscales)", DataType = "string", ParameterType = "query")]
        public string Profile { get; set; }

        [ApiMember(Name = "offAirLook", Description = "Optional stand-by screen look. Unknown or missing values are ignored.", DataType = "string", ParameterType = "query")]
        public string OffAirLook { get; set; }
    }

    public sealed class LiveTvNowPlaying
    {
        public string Title { get; set; }
        public string SeriesName { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public string CurrentSegmentKind { get; set; }

        /// <summary>v1.5: "Marathon 2 of 3" while a marathon block is on, otherwise null.</summary>
        public string MarathonLabel { get; set; }

        /// <summary>v1.5: "Part 1 of 2" for linked multi-part episodes, otherwise null.</summary>
        public string MultiPartLabel { get; set; }

        /// <summary>v1.5: holiday / seasonal override that was on when this program was scheduled, or null.</summary>
        public string ActiveHoliday { get; set; }

        /// <summary>v1.5: seconds of filler added after the program to land the next one on the clock grid.</summary>
        public double PadSeconds { get; set; }
    }

    public sealed class LiveTvChannelDto
    {
        public string Id { get; set; }
        public string Number { get; set; }
        public string Name { get; set; }
        public string ContentType { get; set; }
        public string StationAlias { get; set; }
        public string Decade { get; set; }
        public int BreakTargetSeconds { get; set; }
        public string StreamPath { get; set; }
        /// <summary>"local", "cable" or "custom".</summary>
        public string Tier { get; set; }
        /// <summary>Relative path of the CRT / analog NTSC stream (720x480, 4:3, 29.97 fps): the stream path plus ?profile=crt.</summary>
        public string CrtStreamPath { get; set; }
        /// <summary>Absolute URL of the CRT stream, without any api_key.</summary>
        public string CrtStreamUrl { get; set; }
        /// <summary>v1.7.0: relative path of the HD CRT stream (16:9, size from HdCrtResolutionMode): the stream path plus ?profile=hd-crt.</summary>
        public string HdCrtStreamPath { get; set; }
        /// <summary>v1.7.0: absolute URL of the HD CRT stream, without any api_key.</summary>
        public string HdCrtStreamUrl { get; set; }
        /// <summary>Relative path of the low-power stream (720x480 4:3, Constrained Baseline, never upscales): the stream path plus ?profile=low-power.</summary>
        public string LowPowerStreamPath { get; set; }
        /// <summary>Absolute URL of the low-power stream, without any api_key.</summary>
        public string LowPowerStreamUrl { get; set; }
        /// <summary>Native HLS playlist path (H.264/AAC, 2-second segments) for players such as tvOS AVPlayer.</summary>
        public string HlsPath { get; set; }
        /// <summary>Native HLS playlist path for the low-power profile: HlsPath plus ?profile=low-power.</summary>
        public string LowPowerHlsPath { get; set; }
        public int ProgramCount { get; set; }
        /// <summary>v1.3: true when the channel has at least one valid daypart (time block).</summary>
        public bool HasDayparts { get; set; }
        /// <summary>v1.3: name of the daypart on the air right now (for example "Prime Time"), or null.</summary>
        public string ActiveDaypart { get; set; }
        /// <summary>v1.3: guide label of the active daypart, or null.</summary>
        public string ActiveDaypartLabel { get; set; }
        /// <summary>v1.3: one line per daypart, e.g. "Prime Time: Every day 20:00-23:00". Empty when the channel has none.</summary>
        public List<string> Dayparts { get; set; } = new List<string>();
        /// <summary>v1.3: "We'll be right back" / "Now back to our show" bumpers on (when the Filler library has them).</summary>
        public bool EnableBumpers { get; set; }
        /// <summary>v1.3: station idents between programs on (when the Filler library has them).</summary>
        public bool EnableIdents { get; set; }
        /// <summary>v1.4: true when the channel has an active on-screen channel bug / watermark.</summary>
        public bool HasBug { get; set; }

        /// <summary>v1.5: true when the channel has holiday / seasonal rules (its own or the global ones).</summary>
        public bool HasHolidayOverrides { get; set; }

        /// <summary>v1.5: name of the holiday / seasonal override on right now (for example "Christmas"), or null.</summary>
        public string ActiveHoliday { get; set; }

        /// <summary>v1.5: episodes per marathon block on this channel (1 = normal single episodes).</summary>
        public int MarathonBlockSize { get; set; } = 1;

        /// <summary>v1.5: clock-aligned break pacing grid in minutes (0 = off, 15, 30 or 60).</summary>
        public int ClockAlignMinutes { get; set; }

        /// <summary>v1.5: commercials are not repeated until this many other clips have played (0 = off).</summary>
        public int FillerCooldownCount { get; set; }

        /// <summary>v1.5: fixed mid-roll break interval for unscanned episodes in minutes (0 = off).</summary>
        public int UnscannedFallbackBreakIntervalMinutes { get; set; }
        public string PreferredAudioLanguage { get; set; }
        public string PreferredSubtitleLanguage { get; set; }
        public bool BurnInSubtitles { get; set; }
        public int? MinYear { get; set; }
        public int? MaxYear { get; set; }
        public bool IsSynthetic { get; set; }

        /// <summary>Manual enabled flag from channel JSON.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>False when the channel is manually disabled or a media threshold is not met.</summary>
        public bool EffectivelyEnabled { get; set; } = true;

        /// <summary>"needs more media", "manually disabled", or null when the channel is live.</summary>
        public string AvailabilityReason { get; set; }

        public int? MinimumItemCount { get; set; }
        public int? MinimumRuntimeMinutes { get; set; }
        public int MatchingItemCount { get; set; }
        public double MatchingRuntimeMinutes { get; set; }

        /// <summary>Library items that fit this channel's programming rules.</summary>
        public int FittingItemCount { get; set; }

        /// <summary>True when a branded channel has fewer than 8 fitting items and will repeat them.</summary>
        public bool ThinProgramming { get; set; }

        /// <summary>Resolved network or cable brand used for programming fit, or null for generic channels.</summary>
        public string ProgrammingBrand { get; set; }

        /// <summary>Absolute channel logo URL (custom logoUrl, or the plugin's built-in PNG).</summary>
        public string LogoUrl { get; set; }

        /// <summary>True when <see cref="LogoUrl"/> is set, matching Emby Live TV channel image flags.</summary>
        public bool HasImage { get; set; }

        /// <summary>Alias of <see cref="LogoUrl"/> for clients that look for ImageUrl.</summary>
        public string ImageUrl { get; set; }

        public LiveTvNowPlaying NowPlaying { get; set; }
        public LiveTvNowPlaying Next { get; set; }
    }

    public sealed class LiveTvChannelsResponse
    {
        public bool Enabled { get; set; }
        public List<LiveTvChannelDto> Channels { get; set; } = new List<LiveTvChannelDto>();
        public string M3uPath { get; set; } = "/RightBack/LiveTv/channels.m3u";
        public string GuidePath { get; set; } = "/RightBack/LiveTv/guide.xml";
    }

    public class LiveTvService : IService, IRequiresRequest
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly IMediaEncoder _mediaEncoder;

        public IRequest Request { get; set; }

        public LiveTvService(ILibraryManager libraryManager, IItemRepository itemRepository, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _mediaEncoder = mediaEncoder;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        private object Disabled()
        {
            return new StreamingHttpResult("{\"error\":\"Live TV channels are disabled.\"}", "application/json", 404);
        }

        private string BaseUrl()
        {
            try
            {
                var url = Request?.AbsoluteUri;
                if (!string.IsNullOrEmpty(url))
                {
                    return PublicRequestUrl.FromAbsoluteUri(url, RequestHeader("X-Forwarded-Proto"), RequestHeader("X-Forwarded-Host"));
                }
            }
            catch (Exception)
            {
            }
            return string.Empty;
        }

        private string RequestHeader(string name)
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

        public object Get(GetRightBackLiveTvHardwareAccel request)
        {
            var config = Config;
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, Plugin.Instance?.DebugLog).ResolveFfmpegPath();
            var caps = HardwareAccelProbe.Shared.Probe(ffmpeg, config.LiveTvVaapiDevicePath, request.Refresh == true);
            var mode = HardwareAccelPlanner.ParseMode(config.LiveTvHardwareAccelMode);
            var resolved = HardwareAccelPlanner.Resolve(mode, caps);
            return new HardwareAccelStatusDto
            {
                ConfiguredMode = HardwareAccelPlanner.FormatMode(resolved.ConfiguredMode),
                EffectiveMode = HardwareAccelPlanner.FormatMode(resolved.EffectiveMode),
                FellBackToSoftware = resolved.FellBackToSoftware,
                Reason = resolved.Reason,
                VaapiDevicePath = resolved.VaapiDevicePath,
                HasVaapiDevice = caps.HasVaapiDevice,
                HasNvidiaDevice = caps.HasNvidiaDevice,
                DetectedEncoders = new List<string>(caps.DetectedEncoders),
                FfmpegPath = ffmpeg,
                ProbedAtUtc = caps.ProbedAtUtc
            };
        }

        public object Get(GetRightBackLiveTvChannels request)
        {
            var config = Config;
            var response = new LiveTvChannelsResponse { Enabled = config.EnableLiveTvChannels };
            if (!config.EnableLiveTvChannels)
            {
                return response;
            }
            var source = new LiveTvScheduleSource(_libraryManager, _itemRepository);
            var scheduler = source.CreateScheduler();
            var channels = source.LiveChannelsWithSynthetic(config);
            var schedules = source.TryNowSchedules(TimeSpan.FromSeconds(2));
            AddCacheHeader(schedules == null ? ClientCacheStatus.Miss : ClientCacheStatus.Hit);
            // Read the clock after a possible build. "Now" is worked out for every request, so it is right even when the schedules are cached.
            var now = DateTime.UtcNow;
            var baseUrl = BaseUrl();
            var guideOptions = new XmltvGuideOptions { BaseUrl = baseUrl };
            foreach (var c in channels)
            {
                if (!c.Enabled) continue;
                var logoUrl = guideOptions.ResolveUrl(ChannelLogoResolver.EffectiveLogoUrl(c));
                var dto = new LiveTvChannelDto
                {
                    Id = c.Id,
                    Number = c.Number,
                    Name = c.Name,
                    ContentType = c.ContentType,
                    StationAlias = c.StationAlias,
                    Decade = c.Decade,
                    BreakTargetSeconds = c.BreakTargetSeconds,
                    StreamPath = "/RightBack/LiveTv/stream/" + c.Id,
                    Tier = c.EffectiveTier,
                    CrtStreamPath = LiveTvFfmpegArgs.BuildStreamPath(c.Id, LiveTvStreamProfile.CrtNtsc),
                    CrtStreamUrl = baseUrl + LiveTvFfmpegArgs.BuildStreamPath(c.Id, LiveTvStreamProfile.CrtNtsc),
                    HdCrtStreamPath = LiveTvFfmpegArgs.BuildStreamPath(c.Id, LiveTvStreamProfile.HdCrt),
                    HdCrtStreamUrl = baseUrl + LiveTvFfmpegArgs.BuildStreamPath(c.Id, LiveTvStreamProfile.HdCrt),
                    LowPowerStreamPath = LiveTvFfmpegArgs.BuildStreamPath(c.Id, LiveTvStreamProfile.LowPower),
                    LowPowerStreamUrl = baseUrl + LiveTvFfmpegArgs.BuildStreamPath(c.Id, LiveTvStreamProfile.LowPower),
                    HlsPath = LiveTvHls.BuildPlaylistPath(c.Id),
                    LowPowerHlsPath = LiveTvFfmpegArgs.BuildHlsPlaylistPath(c.Id, LiveTvStreamProfile.LowPower),
                    HasDayparts = c.HasDayparts,
                    Dayparts = DaypartPresets.Summarize(c.Dayparts),
                    EnableBumpers = c.EnableBumpers,
                    EnableIdents = c.EnableIdents,
                    HasBug = c.HasBug,
                    HasHolidayOverrides = scheduler.HasHolidayOverrides(c),
                    MarathonBlockSize = scheduler.Options.ResolveMarathonBlockSize(c, null),
                    ClockAlignMinutes = scheduler.Options.ResolveClockAlignMinutes(c),
                    FillerCooldownCount = scheduler.Options.ResolveCooldownCount(c),
                    UnscannedFallbackBreakIntervalMinutes = scheduler.Options.ResolveFallbackIntervalMinutes(c),
                    PreferredAudioLanguage = c.PreferredAudioLanguage,
                    PreferredSubtitleLanguage = c.PreferredSubtitleLanguage,
                    BurnInSubtitles = c.BurnInSubtitles,
                    MinYear = c.MinYear,
                    MaxYear = c.MaxYear,
                    IsSynthetic = LiveTvScheduleSource.IsSyntheticChannel(c.Id),
                    LogoUrl = logoUrl,
                    ImageUrl = logoUrl,
                    HasImage = !string.IsNullOrWhiteSpace(logoUrl),
                    Enabled = c.Enabled,
                    EffectivelyEnabled = ChannelMediaGate.IsLive(c),
                    AvailabilityReason = ChannelMediaGate.IsLive(c) && !c.StandbyScreen ? null : (c.AvailabilityReason ?? (c.HiddenForEmptyPbs || c.StandbyScreen ? (ChannelProgrammingFit.IsPbs(c) ? ChannelMediaGate.ReasonNoFittingPbs : ChannelMediaGate.ReasonNoFittingProgramming) : ChannelMediaGate.ReasonNeedsMoreMedia)),
                    MinimumItemCount = c.MinimumItemCount,
                    MinimumRuntimeMinutes = c.MinimumRuntimeMinutes,
                    MatchingItemCount = c.ObservedItemCount,
                    MatchingRuntimeMinutes = c.ObservedRuntimeMinutes,
                    FittingItemCount = schedules != null ? schedules.ContentCount(c.Id) : 0,
                    ThinProgramming = ChannelProgrammingFit.AppliesTo(c) && (schedules != null ? schedules.ContentCount(c.Id) : 0) < ChannelProgrammingFit.ThinItemThreshold,
                    ProgrammingBrand = ChannelProgrammingFit.Resolve(c).Brand
                };
                try
                {
                    dto.ActiveHoliday = scheduler.ResolveHoliday(c, now)?.Name;
                    var active = scheduler.ResolveDaypart(c, now);
                    dto.ActiveDaypart = active?.Name;
                    dto.ActiveDaypartLabel = active?.EffectiveLabel;
                    dto.ProgramCount = schedules != null ? schedules.ContentCount(c.Id) : 0;
                    BroadcastProgram current = null;
                    BroadcastProgram next = null;
                    if (schedules != null)
                    {
                        schedules.NowAndNext(c.Id, now, out current, out next);
                    }
                    if (current != null)
                    {
                        dto.NowPlaying = ToNow(current);
                        dto.NowPlaying.CurrentSegmentKind = current.SegmentAt(now)?.Kind.ToString();
                    }
                    if (next != null)
                    {
                        dto.Next = ToNow(next);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Instance?.DebugLog.Warn("livetv", "Channel listing failed for " + c.Id + ": " + ex.Message);
                }
                response.Channels.Add(dto);
            }
            return response;
        }

        private static LiveTvNowPlaying ToNow(BroadcastProgram p)
        {
            return new LiveTvNowPlaying
            {
                Title = string.IsNullOrEmpty(p.SeriesName) ? p.Title : p.SeriesName + " - " + (p.EpisodeTitle ?? p.Title),
                SeriesName = p.SeriesName,
                StartUtc = p.StartUtc,
                EndUtc = p.EndUtc,
                MarathonLabel = p.MarathonLabel,
                MultiPartLabel = p.MultiPartLabel,
                ActiveHoliday = p.ActiveHoliday,
                PadSeconds = p.PadSeconds
            };
        }

        /// <summary>HIT, STALE (answered from the cache while it is rebuilt) or MISS, as on /RightBack/Client/*.</summary>
        private void AddCacheHeader(ClientCacheStatus status)
        {
            try
            {
                Request?.Response?.AddHeader(ClientCacheResult.HeaderName, ClientCacheResult.HeaderValueOf(status));
            }
            catch (Exception)
            {
            }
        }

        public object Get(GetRightBackLiveTvM3u request)
        {
            var config = Config;
            if (!config.EnableLiveTvChannels)
            {
                return Disabled();
            }
            string token = null;
            if (request.IncludeToken == true)
            {
                token = Request?.QueryString?["api_key"];
            }
            try
            {
                var format = M3uStreamFormats.Resolve(request.Format, config.LiveTvM3uStreamFormat);
                var m3u = M3uPlaylistBuilder.Build(new LiveTvScheduleSource(_libraryManager, _itemRepository).LiveChannelsWithSynthetic(config), BaseUrl(), token, request.IncludeToken == true, format, request.Profile);
                m3u = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(m3u, IncomingApiKey(), BaseUrl());
                return new StreamingHttpResult(m3u, "audio/x-mpegurl");
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("guide-m3u", ex, "/RightBack/LiveTv/channels.m3u");
                throw;
            }
        }

        public object Get(GetRightBackLiveTvGuide request)
        {
            var config = Config;
            if (!config.EnableLiveTvChannels)
            {
                return Disabled();
            }
            try
            {
                ClientCacheStatus cacheStatus;
                var guideStarted = DateTime.UtcNow;
                var schedules = new LiveTvScheduleSource(_libraryManager, _itemRepository).GuideSchedules(out cacheStatus);
                EmbyGuideSync.NoteGuideServed(schedules.Channels, schedules.Programs, schedules.FromUtc, schedules.UntilUtc);
                var xmlStarted = DateTime.UtcNow;
                var xmlBytes = GuideXmlForCaller(schedules.GuideXml(BaseUrl()));
                Plugin.Instance?.DebugLog.Info("livetv", "guide.xml cache=" + cacheStatus.ToString().ToLowerInvariant() + " xml_ms=" + (int)(DateTime.UtcNow - xmlStarted).TotalMilliseconds + " total_ms=" + (int)(DateTime.UtcNow - guideStarted).TotalMilliseconds);
                var result = new StreamingHttpResult(new MemoryStream(xmlBytes, writable: false), "application/xml; charset=utf-8");
                result.Headers[ClientCacheResult.HeaderName] = ClientCacheResult.HeaderValueOf(cacheStatus);
                return result;
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("guide-m3u", ex, "/RightBack/LiveTv/guide.xmltv");
                throw;
            }
        }

        /// <summary>
        /// Cached XMLTV never stores an api_key. When this caller fetched the guide with ?api_key=,
        /// plugin-hosted logo URLs on the response get that same key so Emby's image downloader can load them.
        /// </summary>
        private byte[] GuideXmlForCaller(byte[] cachedXml)
        {
            var apiKey = IncomingApiKey();
            if (cachedXml == null || cachedXml.Length == 0 || string.IsNullOrWhiteSpace(apiKey))
            {
                return cachedXml;
            }
            var xml = System.Text.Encoding.UTF8.GetString(cachedXml);
            var rewritten = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(xml, apiKey, BaseUrl());
            if (string.Equals(xml, rewritten, StringComparison.Ordinal))
            {
                return cachedXml;
            }
            return System.Text.Encoding.UTF8.GetBytes(rewritten);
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

        public object Get(GetRightBackLiveTvStream request)
        {
            var config = Config;
            if (!config.EnableLiveTvChannels)
            {
                return Disabled();
            }
            var channel = new LiveTvScheduleSource(_libraryManager, _itemRepository).FindLiveChannel(config, request.ChannelId);
            if (channel == null)
            {
                return new StreamingHttpResult("{\"error\":\"Unknown channel.\"}", "application/json", 404);
            }
            var requestedLook = request.OffAirLook;
            if (string.IsNullOrWhiteSpace(requestedLook))
            {
                requestedLook = Request?.QueryString?[OffAirLookCatalog.QueryName] ?? Request?.QueryString?["OffAirLook"];
            }
            return OpenStream(channel, LiveTvFfmpegArgs.ParseProfile(request.Profile), requestedLook);
        }

        /// <summary>Starts the live MPEG-TS stream of a channel. The caller has already checked access and that Live TV is on.</summary>
        internal StreamingHttpResult OpenStream(VirtualChannelDefinition channel, LiveTvStreamProfile profile, string requestedLook = null)
        {
            var config = Config;
            if (channel.StandbyScreen)
            {
                return OpenOffAir(channel, profile, requestedLook);
            }
            int max = Math.Max(1, config.LiveTvMaxConcurrentStreams);
            Action release;
            if (!LiveTvStreamLimiter.TryAcquire(max, out release, () => OnDemandSessionManager.TryFreeSlot(Plugin.Instance?.DebugLog)))
            {
                Plugin.Instance?.DebugLog.Warn("livetv", "Live stream refused: " + LiveTvStreamLimiter.Active + " of " + max + " streams active after stalled-reader, idle HLS, and idle on-demand eviction");
                return new StreamingHttpResult("{\"error\":\"Too many live streams.\"}", "application/json", 503);
            }

            try
            {
                var source = new LiveTvScheduleSource(_libraryManager, _itemRepository);
                var planStarted = DateTime.UtcNow;
                var plan = LiveTvScheduleSource.IsSyntheticChannel(channel.Id)
                    ? source.BuildSyntheticPlaybackPlan(channel, config, profile, DateTime.UtcNow)
                    : source.GetLivePlaybackPlan(channel, config, DateTime.UtcNow, 6 * 3600);
                Plugin.Instance?.DebugLog.Info("livetv", "Live stream plan ready for " + channel.Id + " in " + (int)(DateTime.UtcNow - planStarted).TotalMilliseconds + " ms");
                if (channel.StandbyScreen || plan.CurrentSegment == null || plan.Queue.Count == 0)
                {
                    release();
                    if (channel.HideWhenEmpty)
                    {
                        return new StreamingHttpResult("{\"error\":\"Nothing scheduled on this channel.\"}", "application/json", 404);
                    }
                    return OpenOffAir(channel, profile, requestedLook);
                }
                var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, Plugin.Instance?.DebugLog).ResolveFfmpegPath();
                var hwAccel = HardwareAccelProbe.Shared.Resolve(ffmpeg, config.LiveTvHardwareAccelMode, config.LiveTvVaapiDevicePath).WithHardwareDecode(config.LiveTvEnableHardwareDecode);
                LiveTvOverlaySettings overlaySettings;
                GpuOverlayResolution overlayGpu;
                RightBack.Core.Weather.LocalWeatherSnapshot weather;
                EmbyLiveTvOverlays.Resolve(config, ffmpeg, hwAccel, out overlaySettings, out overlayGpu, out weather);
                var token = Request?.CancellationToken ?? CancellationToken.None;
                var trackOptions = LiveTvTrackOptions.FromChannel(channel, config.EnableClosedCaptions608);
                var programTitle = plan.CurrentProgram != null ? (plan.CurrentProgram.SeriesName ?? plan.CurrentProgram.Title ?? plan.CurrentSegment.Title ?? "") : (plan.CurrentSegment.Title ?? "");
                var itemId = plan.CurrentProgram != null ? (plan.CurrentProgram.ProgramItemId ?? plan.CurrentSegment.ItemId ?? "") : (plan.CurrentSegment.ItemId ?? "");
                Plugin.Instance?.DebugLog.Info("livetv", "Live stream started on channel " + channel.Id + " program \"" + programTitle + "\" item " + itemId + " offset " + plan.SeekSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "s" + LiveTvFfmpegArgs.ProfileLogTag(profile, config.GetHdCrtSettings()) + " [" + HardwareAccelPlanner.FormatMode(hwAccel.EffectiveMode) + (hwAccel.EnableHardwareDecode ? "+hwdec" : "") + (channel.HasBug ? "+bug" : "") + (config.EnableClosedCaptions608 ? "+cc608" : "") + (overlaySettings.Enabled ? "+ovl/" + LiveTvOverlaySettings.FormatBackend(overlayGpu.EffectiveBackend) : "") + "] into " + plan.CurrentSegment.Kind);
                Func<DateTime, LivePlaybackPlan> refillPlan = nextUtc =>
                {
                    var latestConfig = Plugin.Instance?.Configuration ?? config;
                    return LiveTvScheduleSource.IsSyntheticChannel(channel.Id)
                        ? source.BuildSyntheticPlaybackPlan(channel, latestConfig, profile, nextUtc)
                        : source.GetLivePlaybackPlan(channel, latestConfig, nextUtc, 6 * 3600);
                };
                var stream = new LiveTvMpegTsStream(plan, ffmpeg, token, release, Plugin.Instance?.DebugLog, profile, hwAccel, channel.Bug, config.GetHdCrtSettings(), config.GetFillerLoudnessSettings(), trackOptions, LiveTvFfmpegArgs.DefaultBurstSeconds, overlaySettings, overlayGpu, weather, overlaySettings.Enabled ? EmbyLiveTvOverlays.CreateWorkDirectory() : null, config.DefaultZipCode, config.WeatherRefreshMinutes, refillPlan);
                return new StreamingHttpResult(stream, "video/mp2t", 200, flushEachChunk: true, watchStalledReader: true);
            }
            catch (Exception ex)
            {
                release();
                DiagnosticsHost.Record("livetv", ex, "/RightBack/LiveTv/stream/{channelId}");
                Plugin.Instance?.DebugLog.Error("livetv", ex);
                throw;
            }
        }

        private StreamingHttpResult OpenOffAir(VirtualChannelDefinition channel, LiveTvStreamProfile profile, string requestedLook)
        {
            var config = Config;
            var look = OffAirLookCatalog.Resolve(channel, config.OffAirScreenStyle, requestedLook);
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, Plugin.Instance?.DebugLog).ResolveFfmpegPath();
            var path = OffAirMediaCache.EnsureTransportStream(OffAirMediaCache.CacheDirectory(Plugin.Instance?.DataFolderPath), ffmpeg, channel, profile, look);
            if (path == null)
            {
                return new StreamingHttpResult("{\"error\":\"Stand-by screen is not ready.\"}", "application/json", 503);
            }
            var token = Request?.CancellationToken ?? CancellationToken.None;
            return new StreamingHttpResult(new OffAirLoopStream(path, token), "video/mp2t", 200, flushEachChunk: true);
        }
    }
}
