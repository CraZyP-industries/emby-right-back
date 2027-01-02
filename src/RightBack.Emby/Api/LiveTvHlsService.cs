using System;
using System.Diagnostics;
using System.IO;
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
    /// <summary>
    /// Native HLS for WBRB virtual channels (for tvOS AVPlayer and any other HLS player). Both routes map to
    /// this one request type, so it works whichever route Emby matches: SegmentFile is empty or "live.m3u8"
    /// for the playlist, and a seg_NNNNN.ts name for a segment.
    /// </summary>
    [Route("/RightBack/LiveTv/hls/{ChannelId}/live.m3u8", "GET", Summary = "Native HLS playlist of a virtual channel (H.264/AAC, 2-second segments)")]
    [Route("/RightBack/LiveTv/hls/{ChannelId}/{SegmentFile}", "GET", Summary = "Native HLS segment of a virtual channel")]
    [Authenticated]
    public class GetRightBackLiveTvHls
    {
        public string ChannelId { get; set; }
        public string SegmentFile { get; set; }

        [ApiMember(Name = "Profile", Description = "default, crt (720x480 NTSC 4:3), hd-crt (1080i / 720p / 480p 16:9, alias crt-hd) or low-power (720x480 4:3 Constrained Baseline, never upscales)", DataType = "string", ParameterType = "query")]
        public string Profile { get; set; }

        [ApiMember(Name = "RbViewer", Description = "Optional opaque id of one player instance", DataType = "string", ParameterType = "query")]
        public string RbViewer { get; set; }

        [ApiMember(Name = "RbRole", Description = "standby (muted pre-warm player, may be closed when a foreground stream needs the slot) or active. No role means active", DataType = "string", ParameterType = "query")]
        public string RbRole { get; set; }

        [ApiMember(Name = "offAirLook", Description = "Optional stand-by screen look. Unknown or missing values are ignored.", DataType = "string", ParameterType = "query")]
        public string OffAirLook { get; set; }
    }

    [Route("/RightBack/LiveTv/hls/{ChannelId}/role", "POST", Summary = "Promote or demote one running HLS player between active and standby without changing its URL")]
    [Authenticated]
    public class PostRightBackLiveTvHlsRole : IReturn<LiveTvHlsRoleResponse>
    {
        public string ChannelId { get; set; }

        [ApiMember(Name = "Profile", Description = "Same value as the player's playlist URL; omit for default", DataType = "string", ParameterType = "query")]
        public string Profile { get; set; }

        [ApiMember(Name = "RbViewer", Description = "Same id as the player's playlist URL", DataType = "string", ParameterType = "query", IsRequired = true)]
        public string RbViewer { get; set; }

        [ApiMember(Name = "RbRole", Description = "standby or active", DataType = "string", ParameterType = "query", IsRequired = true)]
        public string RbRole { get; set; }
    }

    public sealed class LiveTvHlsRoleResponse
    {
        public string ChannelId { get; set; }
        public string RbViewer { get; set; }
        public string RbRole { get; set; }

        /// <summary>False when the stream is not running (for example already evicted). The role is remembered either way.</summary>
        public bool SessionActive { get; set; }
    }

    [Route("/RightBack/LiveTv/hls/{ChannelId}/release", "POST", Summary = "Release this viewer's HLS stream on one channel")]
    [Authenticated]
    public class PostRightBackLiveTvHlsRelease : IReturn<LiveTvHlsReleaseResponse>
    {
        public string ChannelId { get; set; }

        [ApiMember(Name = "Profile", Description = "Same value as the player's playlist URL; omit for default", DataType = "string", ParameterType = "query")]
        public string Profile { get; set; }

        [ApiMember(Name = "RbViewer", Description = "Same id as the player's playlist URL", DataType = "string", ParameterType = "query", IsRequired = true)]
        public string RbViewer { get; set; }
    }

    [Route("/RightBack/LiveTv/hls/release", "POST", Summary = "Release every HLS stream held by this viewer")]
    [Authenticated]
    public class PostRightBackLiveTvHlsReleaseAll : IReturn<LiveTvHlsReleaseResponse>
    {
        [ApiMember(Name = "RbViewer", Description = "Same id as the player's playlist URL", DataType = "string", ParameterType = "query", IsRequired = true)]
        public string RbViewer { get; set; }
    }

    public sealed class LiveTvHlsReleaseResponse
    {
        public string ChannelId { get; set; }
        public string RbViewer { get; set; }

        /// <summary>How many HLS sessions stopped because this viewer was the last one attached.</summary>
        public int StoppedSessions { get; set; }
    }

    public class LiveTvHlsService : IService, IRequiresRequest
    {

        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly IMediaEncoder _mediaEncoder;

        public IRequest Request { get; set; }

        public LiveTvHlsService(ILibraryManager libraryManager, IItemRepository itemRepository, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _mediaEncoder = mediaEncoder;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        private static object Error(string message, int status)
        {
            return new StreamingHttpResult("{\"error\":\"" + message + "\"}", "application/json", status);
        }

        public object Post(PostRightBackLiveTvHlsRole request)
        {
            if (!Config.EnableLiveTvChannels)
            {
                return Error("Live TV channels are disabled.", 404);
            }
            var channel = ResolveLiveChannel(request.ChannelId);
            if (channel == null)
            {
                return Error("Unknown channel.", 404);
            }
            var mark = HlsViewerMark.Parse(request.RbViewer, request.RbRole);
            if (mark.Viewer == null || mark.Role == null)
            {
                return Error("rbviewer and rbrole (standby or active) are required.", 400);
            }
            return new LiveTvHlsRoleResponse
            {
                ChannelId = channel.Id,
                RbViewer = mark.Viewer,
                RbRole = mark.Role,
                SessionActive = LiveTvHlsSessionManager.Instance.SetViewerRole(channel.Id, LiveTvFfmpegArgs.ParseProfile(request.Profile), mark.Viewer, mark.Standby)
            };
        }

        public object Post(PostRightBackLiveTvHlsRelease request)
        {
            return Release(request?.ChannelId, request?.Profile, request?.RbViewer);
        }

        public object Post(PostRightBackLiveTvHlsReleaseAll request)
        {
            return Release(null, null, request?.RbViewer);
        }

        private object Release(string channelId, string profile, string viewer)
        {
            if (!Config.EnableLiveTvChannels)
            {
                return Error("Live TV channels are disabled.", 404);
            }
            var mark = HlsViewerMark.Parse(viewer, null);
            if (mark.Viewer == null)
            {
                return Error("rbviewer is required.", 400);
            }
            string id = null;
            if (!string.IsNullOrWhiteSpace(channelId))
            {
                var channel = ResolveLiveChannel(channelId);
                if (channel == null)
                {
                    return Error("Unknown channel.", 404);
                }
                id = channel.Id;
            }
            return new LiveTvHlsReleaseResponse
            {
                ChannelId = id,
                RbViewer = mark.Viewer,
                StoppedSessions = LiveTvHlsSessionManager.Instance.ReleaseViewer(id, LiveTvFfmpegArgs.ParseProfile(profile), mark.Viewer, Plugin.Instance?.DebugLog)
            };
        }

        /// <summary>Same lookup the playlist uses: slug, channel number, or leftover lettered number.</summary>
        private VirtualChannelDefinition ResolveLiveChannel(string channelId)
        {
            var id = channelId?.Trim();
            if (!LiveTvHls.IsValidChannelId(id))
            {
                return null;
            }
            return new LiveTvScheduleSource(_libraryManager, _itemRepository).FindLiveChannel(Config, id);
        }

        public object Get(GetRightBackLiveTvHls request) => Serve(request, null);

        /// <param name="request">The channel, and a segment name or nothing for the playlist.</param>
        /// <param name="segmentFolder">Folder put in front of each segment name in the playlist ("123/"), or null when the segments are next to it.</param>
        internal object Serve(GetRightBackLiveTvHls request, string segmentFolder)
        {
            var config = Config;
            if (!config.EnableLiveTvChannels)
            {
                return Error("Live TV channels are disabled.", 404);
            }
            var channel = ResolveLiveChannel(request.ChannelId);
            if (channel == null)
            {
                return Error("Unknown channel.", 404);
            }
            var channelId = channel.Id;
            var profile = LiveTvFfmpegArgs.ParseProfile(request.Profile);
            var mark = HlsViewerMark.Parse(request.RbViewer, request.RbRole);
            var requestedLook = request.OffAirLook;
            if (string.IsNullOrWhiteSpace(requestedLook))
            {
                requestedLook = Request?.QueryString?[OffAirLookCatalog.QueryName] ?? Request?.QueryString?["OffAirLook"];
            }
            var file = request.SegmentFile;
            if (string.IsNullOrEmpty(file) || LiveTvHls.IsPlaylistFileName(file))
            {
                return GetPlaylist(channelId, config, profile, mark, segmentFolder, requestedLook);
            }
            return GetSegment(channelId, file, profile, mark, requestedLook);
        }

        private object GetPlaylist(string channelId, PluginConfiguration config, LiveTvStreamProfile profile, HlsViewerMark mark, string segmentFolder, string requestedLook)
        {
            var channel = new LiveTvScheduleSource(_libraryManager, _itemRepository).FindLiveChannel(config, channelId);
            if (channel == null)
            {
                return Error("Unknown channel.", 404);
            }
            if (channel.StandbyScreen)
            {
                return OffAirPlaylist(channel, profile, mark, segmentFolder, requestedLook);
            }

            var log = Plugin.Instance?.DebugLog;
            var source = new LiveTvScheduleSource(_libraryManager, _itemRepository);
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, log).ResolveFfmpegPath();
            var hwAccel = HardwareAccelProbe.Shared.Resolve(ffmpeg, config.LiveTvHardwareAccelMode, config.LiveTvVaapiDevicePath).WithHardwareDecode(config.LiveTvEnableHardwareDecode);
            LiveTvOverlaySettings overlaySettings;
            GpuOverlayResolution overlayGpu;
            RightBack.Core.Weather.LocalWeatherSnapshot weather;
            EmbyLiveTvOverlays.Resolve(config, ffmpeg, hwAccel, out overlaySettings, out overlayGpu, out weather);
            LiveTvHlsSession session;
            HlsStartStatus status;
            var timer = Stopwatch.StartNew();
            long contentMs = 0;
            bool cold = !LiveTvHlsSessionManager.Instance.IsRunning(channel.Id, profile);
            LivePlaybackPlan coldPlan = null;
            try
            {
                if (cold && !LiveTvScheduleSource.IsSyntheticChannel(channel.Id))
                {
                    // Build the plan once here: the session manager used to schedule the same channel again under its lock.
                    coldPlan = source.GetLivePlaybackPlan(channel, config, DateTime.UtcNow, 6 * 3600);
                    contentMs = timer.ElapsedMilliseconds;
                    if (channel.StandbyScreen || OffAirScreen.IsOffAirPlan(coldPlan))
                    {
                        return OffAirPlaylist(channel, profile, mark, segmentFolder, requestedLook);
                    }
                }
                status = LiveTvHlsSessionManager.Instance.GetOrStart(
                    channel.Id,
                    () => LiveTvScheduleSource.IsSyntheticChannel(channel.Id)
                        ? source.BuildSyntheticPlaybackPlan(channel, config, profile, DateTime.UtcNow)
                        : (coldPlan ?? source.GetLivePlaybackPlan(channel, config, DateTime.UtcNow, 6 * 3600)),
                    ffmpeg,
                    config.LiveTvMaxConcurrentStreams,
                    log,
                    out session,
                    hwAccel,
                    channel.Bug,
                    profile,
                    config.GetHdCrtSettings(),
                    config.GetFillerLoudnessSettings(),
                    LiveTvTrackOptions.FromChannel(channel, config.EnableClosedCaptions608),
                    mark,
                    overlaySettings,
                    overlayGpu,
                    weather,
                    config.DefaultZipCode,
                    config.WeatherRefreshMinutes,
                    config.GetLiveTvTimeshiftSettings(),
                    nextUtc =>
                    {
                        var latestConfig = Plugin.Instance?.Configuration ?? config;
                        return LiveTvScheduleSource.IsSyntheticChannel(channel.Id)
                            ? source.BuildSyntheticPlaybackPlan(channel, latestConfig, profile, nextUtc)
                            : source.GetLivePlaybackPlan(channel, latestConfig, nextUtc, 6 * 3600);
                    });
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("livetv-hls", ex, "/RightBack/LiveTv/hls/{channelId}/live.m3u8");
                log?.Error("livetv-hls", ex);
                return Error("Could not start the HLS stream.", 500);
            }
            switch (status)
            {
                case HlsStartStatus.TooManyStreams:
                    return Error("Too many live streams.", 503);
                case HlsStartStatus.NothingScheduled:
                    if (!channel.HideWhenEmpty)
                    {
                        channel.StandbyScreen = true;
                        return OffAirPlaylist(channel, profile, mark, segmentFolder, requestedLook);
                    }
                    return Error("Nothing scheduled on this channel.", 404);
                case HlsStartStatus.Failed:
                    return Error("Could not start the HLS stream.", 500);
            }

            long startedMs = timer.ElapsedMilliseconds;
            var text = WaitForPlaylist(session, mark);
            if (cold)
            {
                log?.Info("livetv-hls", "Cold start on " + channel.Id + ": " + (text == null ? "no playlist" : "first playlist") + " after " + timer.ElapsedMilliseconds
                    + " ms (library " + contentMs + ", schedule and session " + (startedMs - contentMs) + ", encoding " + (timer.ElapsedMilliseconds - startedMs) + ")");
            }
            if (text == null)
            {
                return Error("The stream is still starting. Try again.", 503);
            }
            LiveTvHlsSessionManager.Instance.Touch(session, mark);
            var apiKey = Request?.QueryString?["api_key"];
            var result = new StreamingHttpResult(LiveTvHls.PrefixSegmentLines(LiveTvHls.PreparePlaylist(text, apiKey, LiveTvFfmpegArgs.ProfileQueryValue(profile), mark), segmentFolder), LiveTvHls.PlaylistContentType);
            result.Headers["Cache-Control"] = "no-cache, no-store";
            return result;
        }

        /// <summary>
        /// Cold start: holds the first response until the playlist lists 6 fully written segments (Apple TV AVPlayer
        /// needs about three target durations of live hold-back), or until the safety timeout, then serves whatever
        /// valid playlist exists whose listed segments are on disk. A warm session already has 6 or more segments
        /// and answers on the first read.
        /// </summary>
        private static string WaitForPlaylist(LiveTvHlsSession session, HlsViewerMark mark)
        {
            var started = DateTime.UtcNow;
            while (true)
            {
                // A cold start can be held longer than the idle threshold, so the waiting viewer must keep the session in use.
                LiveTvHlsSessionManager.Instance.Touch(session, mark);
                var text = TryReadPlaylist(session.PlaylistPath);
                if (text != null)
                {
                    text = session.ReadServedPlaylist(text);
                }
                switch (HlsPlaylistReadiness.DecideServedPlaylist(text, session.WorkDirectory, DateTime.UtcNow - started, session.IsAlive))
                {
                    case HlsReadinessDecision.Serve:
                        return text;
                    case HlsReadinessDecision.GiveUp:
                        return null;
                }
                Thread.Sleep(HlsPlaylistReadiness.PollIntervalMilliseconds);
            }
        }

        private static string TryReadPlaylist(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private object OffAirPlaylist(VirtualChannelDefinition channel, LiveTvStreamProfile profile, HlsViewerMark mark, string segmentFolder, string requestedLook)
        {
            var config = Config;
            var look = OffAirLookCatalog.Resolve(channel, config.OffAirScreenStyle, requestedLook);
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, Plugin.Instance?.DebugLog).ResolveFfmpegPath();
            var path = OffAirMediaCache.EnsureTransportStream(OffAirMediaCache.CacheDirectory(Plugin.Instance?.DataFolderPath), ffmpeg, channel, profile, look);
            if (path == null)
            {
                return Error("Stand-by screen is not ready.", 503);
            }
            var apiKey = Request?.QueryString?["api_key"];
            var text = OffAirMediaCache.BuildHlsPlaylist(OffAirScreen.HlsSegmentFileName, DateTime.UtcNow);
            text = LiveTvHls.PreparePlaylist(text, apiKey, LiveTvFfmpegArgs.ProfileQueryValue(profile), mark);
            text = LiveTvHls.AppendQueryToSegmentLines(text, OffAirLookCatalog.QueryName, look);
            var result = new StreamingHttpResult(LiveTvHls.PrefixSegmentLines(text, segmentFolder), LiveTvHls.PlaylistContentType);
            result.Headers["Cache-Control"] = "no-cache, no-store";
            return result;
        }

        private object GetSegment(string channelId, string file, LiveTvStreamProfile profile, HlsViewerMark mark, string requestedLook)
        {
            if (!LiveTvHls.IsValidSegmentFileName(file))
            {
                return Error("Invalid segment name.", 400);
            }
            if (string.Equals(file, OffAirScreen.HlsSegmentFileName, StringComparison.OrdinalIgnoreCase))
            {
                return OffAirSegment(channelId, profile, requestedLook);
            }
            var session = LiveTvHlsSessionManager.Instance.Find(channelId, profile, mark);
            if (session == null)
            {
                Plugin.Instance?.DebugLog.Info("livetv-hls", LiveTvHls.SegmentMissMessage(channelId, file, "none", "no active session"));
                return Error("No active stream on this channel. Request live.m3u8 first.", 404);
            }
            var path = Path.Combine(session.WorkDirectory, file);
            try
            {
                if (!File.Exists(path))
                {
                    LogSegmentMiss(channelId, file, session.WorkDirectory, "missing");
                    return Error("Segment not found.", 404);
                }
                var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return new StreamingHttpResult(fs, LiveTvHls.SegmentContentType);
            }
            catch (IOException)
            {
                LogSegmentMiss(channelId, file, session.WorkDirectory, "read failed");
                return Error("Segment not found.", 404);
            }
        }

        private static void LogSegmentMiss(string channelId, string file, string workDirectory, string reason)
        {
            Plugin.Instance?.DebugLog.Info("livetv-hls", LiveTvHls.SegmentMissMessage(channelId, file, LiveTvHls.DescribeSegmentWindow(workDirectory), reason));
        }

        private object OffAirSegment(string channelId, LiveTvStreamProfile profile, string requestedLook)
        {
            var config = Config;
            var channel = new LiveTvScheduleSource(_libraryManager, _itemRepository).FindLiveChannel(config, channelId);
            if (channel == null)
            {
                return Error("Unknown channel.", 404);
            }
            var look = OffAirLookCatalog.Resolve(channel, config.OffAirScreenStyle, requestedLook);
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, Plugin.Instance?.DebugLog).ResolveFfmpegPath();
            var path = OffAirMediaCache.EnsureTransportStream(OffAirMediaCache.CacheDirectory(Plugin.Instance?.DataFolderPath), ffmpeg, channel, profile, look);
            if (path == null || !File.Exists(path))
            {
                return Error("Segment not found.", 404);
            }
            return new StreamingHttpResult(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), LiveTvHls.SegmentContentType);
        }
    }
}
