using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Services;
using RightBack.Core.Detection;
using RightBack.Core.LiveTv;
using RightBack.Emby.Detection;
using RightBack.Emby.Filler;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/OnDemand/Sessions", "POST", Summary = "Start a finite on-demand broadcast session")]
    [Authenticated]
    public class PostRightBackOnDemandSessions : IReturn<OnDemandSessionCreateResponse>
    {
        public string ItemId { get; set; }
        public string Channel { get; set; }
        public int? Decade { get; set; }
        public string Market { get; set; }
        public string Profile { get; set; }
        public int? BreakSeconds { get; set; }
    }

    [Route("/RightBack/OnDemand/{SessionId}", "GET", Summary = "On-demand broadcast session status")]
    [Authenticated]
    public class GetRightBackOnDemandSession : IReturn<OnDemandSessionStatusResponse>
    {
        public string SessionId { get; set; }
    }

    [Route("/RightBack/OnDemand/{SessionId}/stream", "GET", Summary = "Finite MPEG-TS of an on-demand broadcast")]
    [Authenticated]
    public class GetRightBackOnDemandStream
    {
        public string SessionId { get; set; }
        public string Profile { get; set; }
        public string Timeshift { get; set; }
    }

    [Route("/RightBack/OnDemand/{SessionId}/live.m3u8", "GET", Summary = "Live HLS playlist of an on-demand broadcast")]
    [Route("/RightBack/OnDemand/{SessionId}/{SegmentFile}", "GET", Summary = "HLS segment of an on-demand broadcast")]
    [Authenticated]
    public class GetRightBackOnDemandHls
    {
        public string SessionId { get; set; }
        public string SegmentFile { get; set; }
        public string Profile { get; set; }
        public string RbViewer { get; set; }
        public string RbRole { get; set; }
        public string Timeshift { get; set; }
    }

    [Route("/RightBack/OnDemand/{SessionId}/channels.m3u", "GET", Summary = "One-item tuner playlist for an on-demand broadcast")]
    [Authenticated]
    public class GetRightBackOnDemandM3u
    {
        public string SessionId { get; set; }
        public bool? IncludeToken { get; set; }
        public string Format { get; set; }
        public string Profile { get; set; }
        public string Timeshift { get; set; }
    }

    [Route("/RightBack/OnDemand/{SessionId}/Stop", "POST", Summary = "Stop an on-demand broadcast session")]
    [Authenticated]
    public class PostRightBackOnDemandStop
    {
        public string SessionId { get; set; }
    }

    /// <summary>
    /// Opt-in live-style playback of one library movie or episode. Any logged-in user or API key.
    /// Creating a session counts toward LiveTvMaxConcurrentStreams. Pause is allowed.
    /// </summary>
    public class OnDemandBroadcastService : IService, IRequiresRequest
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly IMediaEncoder _mediaEncoder;

        public IRequest Request { get; set; }

        public OnDemandBroadcastService(ILibraryManager libraryManager, IItemRepository itemRepository, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _mediaEncoder = mediaEncoder;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Post(PostRightBackOnDemandSessions request)
        {
            var disabled = Disabled();
            if (disabled != null)
            {
                return disabled;
            }
            List<Core.Models.ChapterEntry> chapters;
            var item = OnDemandItemLoader.Load(_libraryManager, _itemRepository, request?.ItemId, Config.BreakChapterLabel, out chapters);
            if (item == null)
            {
                return Error("Unknown item.", 404);
            }
            var options = BuildOptions(request);
            var filler = EmbyFillerIndexService.Instance.GetIndex(_libraryManager, false);
            var plan = OnDemandBroadcastPlanner.Build(item, chapters, filler, options);
            if (plan.Queue == null || plan.Queue.Count == 0)
            {
                return Error("Nothing to play.", 404);
            }
            OnDemandHostSession session;
            int status;
            if (!OnDemandSessionManager.Instance.TryCreate(item, plan, LiveTvFfmpegArgs.ParseProfile(request?.Profile), Math.Max(1, Config.LiveTvMaxConcurrentStreams), Plugin.Instance?.DebugLog, out session, out status))
            {
                return Error(status == 503 ? OnDemandBroadcast.CapError : "Could not start the session.", status);
            }
            return new OnDemandSessionCreateResponse
            {
                SessionId = session.SessionId,
                ItemId = item.ItemId,
                Title = item.Title,
                PlannedDurationSeconds = plan.CurrentProgram != null ? plan.CurrentProgram.TotalDurationSeconds : 0,
                BreakCount = OnDemandBroadcastPlanner.CountBreaks(plan),
                StreamPath = OnDemandBroadcast.StreamPath(session.SessionId),
                HlsPath = OnDemandBroadcast.PlaylistPath(session.SessionId),
                M3uPath = OnDemandBroadcast.M3uPath(session.SessionId),
                StatusPath = OnDemandBroadcast.StatusPath(session.SessionId),
                StopPath = OnDemandBroadcast.StopPath(session.SessionId)
            };
        }

        public object Get(GetRightBackOnDemandSession request)
        {
            var disabled = Disabled();
            if (disabled != null)
            {
                return disabled;
            }
            var session = OnDemandSessionManager.Instance.Find(request?.SessionId);
            if (session == null)
            {
                return Error("Unknown session.", 404);
            }
            var snap = OnDemandBroadcast.StatusAt(session.Plan, session.PositionSeconds());
            return new OnDemandSessionStatusResponse
            {
                SessionId = session.SessionId,
                ItemId = session.Item.ItemId,
                Title = session.Item.Title,
                CurrentSlice = snap.CurrentSlice,
                PositionSeconds = snap.PositionSeconds,
                RemainingSeconds = snap.RemainingSeconds,
                PlannedDurationSeconds = snap.PlannedDurationSeconds,
                Ended = snap.Ended
            };
        }

        public object Get(GetRightBackOnDemandStream request)
        {
            OnDemandBroadcast.IgnoreTimeshiftRequest(request?.Timeshift);
            var disabled = Disabled();
            if (disabled != null)
            {
                return disabled;
            }
            var session = OnDemandSessionManager.Instance.Find(request?.SessionId);
            if (session == null)
            {
                return Error("Unknown session.", 404);
            }
            try
            {
                var config = Config;
                var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, Plugin.Instance?.DebugLog).ResolveFfmpegPath();
                var hwAccel = HardwareAccelProbe.Shared.Resolve(ffmpeg, config.LiveTvHardwareAccelMode, config.LiveTvVaapiDevicePath).WithHardwareDecode(config.LiveTvEnableHardwareDecode);
                LiveTvOverlaySettings overlaySettings;
                GpuOverlayResolution overlayGpu;
                RightBack.Core.Weather.LocalWeatherSnapshot weather;
                EmbyLiveTvOverlays.Resolve(config, ffmpeg, hwAccel, out overlaySettings, out overlayGpu, out weather);
                var profile = string.IsNullOrWhiteSpace(request?.Profile) ? session.Profile : LiveTvFfmpegArgs.ParseProfile(request.Profile);
                var tracks = new LiveTvTrackOptions { EnableClosedCaptions608 = config.EnableClosedCaptions608 };
                var manager = OnDemandSessionManager.Instance;
                manager.BeginMpegTs(session);
                var token = Request?.CancellationToken ?? CancellationToken.None;
                try
                {
                    var stream = new LiveTvMpegTsStream(session.Plan, ffmpeg, token, null, Plugin.Instance?.DebugLog, profile, hwAccel, null, config.GetHdCrtSettings(), config.GetFillerLoudnessSettings(), tracks, LiveTvFfmpegArgs.DefaultBurstSeconds, overlaySettings, overlayGpu, weather, overlaySettings.Enabled ? EmbyLiveTvOverlays.CreateWorkDirectory() : null, config.DefaultZipCode, config.WeatherRefreshMinutes);
                    return new StreamingHttpResult(new OnDemandMpegTsStream(stream, session, manager), "video/mp2t", 200, flushEachChunk: true);
                }
                catch (Exception)
                {
                    manager.EndMpegTs(session);
                    throw;
                }
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("ondemand", ex, "/RightBack/OnDemand/{SessionId}/stream");
                Plugin.Instance?.DebugLog.Error("ondemand", ex);
                throw;
            }
        }

        public object Get(GetRightBackOnDemandHls request)
        {
            OnDemandBroadcast.IgnoreTimeshiftRequest(request?.Timeshift);
            var disabled = Disabled();
            if (disabled != null)
            {
                return disabled;
            }
            var session = OnDemandSessionManager.Instance.Find(request?.SessionId);
            if (session == null)
            {
                return Error("Unknown session.", 404);
            }
            var file = request.SegmentFile;
            if (string.IsNullOrEmpty(file) || LiveTvHls.IsPlaylistFileName(file))
            {
                return GetPlaylist(session, request);
            }
            return GetSegment(session, file);
        }

        public object Get(GetRightBackOnDemandM3u request)
        {
            OnDemandBroadcast.IgnoreTimeshiftRequest(request?.Timeshift);
            var disabled = Disabled();
            if (disabled != null)
            {
                return disabled;
            }
            var session = OnDemandSessionManager.Instance.Find(request?.SessionId);
            if (session == null)
            {
                return Error("Unknown session.", 404);
            }
            var format = (request?.Format ?? string.Empty).Trim().ToLowerInvariant();
            var path = format == "hls" ? OnDemandBroadcast.PlaylistPath(session.SessionId) : OnDemandBroadcast.StreamPath(session.SessionId);
            if (!string.IsNullOrWhiteSpace(request?.Profile))
            {
                path += "?profile=" + Uri.EscapeDataString(request.Profile.Trim());
            }
            if (request?.IncludeToken == true)
            {
                var key = Request?.QueryString?["api_key"];
                if (!string.IsNullOrWhiteSpace(key))
                {
                    path += (path.IndexOf('?') >= 0 ? "&" : "?") + "api_key=" + Uri.EscapeDataString(key);
                }
            }
            var url = path;
            try
            {
                var baseUrl = Request?.AbsoluteUri;
                if (!string.IsNullOrEmpty(baseUrl))
                {
                    var root = PublicRequestUrl.FromAbsoluteUri(baseUrl, Request?.Headers?["X-Forwarded-Proto"], Request?.Headers?["X-Forwarded-Host"]);
                    if (!string.IsNullOrEmpty(root))
                    {
                        url = root.TrimEnd('/') + path;
                    }
                }
            }
            catch (Exception)
            {
            }
            var result = new StreamingHttpResult(OnDemandBroadcast.BuildOneItemM3u(session.Item.Title, url, request?.Timeshift), "audio/x-mpegurl");
            result.Headers["Cache-Control"] = "no-cache, no-store";
            return result;
        }

        public object Post(PostRightBackOnDemandStop request)
        {
            var disabled = Disabled();
            if (disabled != null)
            {
                return disabled;
            }
            if (!OnDemandSessionManager.Instance.Stop(request?.SessionId))
            {
                return Error("Unknown session.", 404);
            }
            return new StreamingHttpResult("{\"stopped\":true}", "application/json");
        }

        private object GetPlaylist(OnDemandHostSession session, GetRightBackOnDemandHls request)
        {
            var config = Config;
            var log = Plugin.Instance?.DebugLog;
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, log).ResolveFfmpegPath();
            var hwAccel = HardwareAccelProbe.Shared.Resolve(ffmpeg, config.LiveTvHardwareAccelMode, config.LiveTvVaapiDevicePath).WithHardwareDecode(config.LiveTvEnableHardwareDecode);
            LiveTvOverlaySettings overlaySettings;
            GpuOverlayResolution overlayGpu;
            RightBack.Core.Weather.LocalWeatherSnapshot weather;
            EmbyLiveTvOverlays.Resolve(config, ffmpeg, hwAccel, out overlaySettings, out overlayGpu, out weather);
            var profile = string.IsNullOrWhiteSpace(request?.Profile) ? session.Profile : LiveTvFfmpegArgs.ParseProfile(request.Profile);
            session.Profile = profile;
            var tracks = new LiveTvTrackOptions { EnableClosedCaptions608 = config.EnableClosedCaptions608 };
            LiveTvHlsSession hls;
            try
            {
                hls = OnDemandSessionManager.Instance.GetOrStartHls(session, ffmpeg, hwAccel, config.GetHdCrtSettings(), config.GetFillerLoudnessSettings(), tracks, overlaySettings, overlayGpu, weather, config.DefaultZipCode, config.WeatherRefreshMinutes, log);
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("ondemand-hls", ex, "/RightBack/OnDemand/{SessionId}/live.m3u8");
                log?.Error("ondemand-hls", ex);
                return Error("Could not start the HLS stream.", 500);
            }
            if (hls == null)
            {
                return Error("Unknown session.", 404);
            }
            var text = WaitForPlaylist(session, hls);
            if (text == null)
            {
                return Error("The stream is still starting. Try again.", 503);
            }
            bool ended = hls == null || !hls.IsAlive;
            text = OnDemandBroadcast.PrepareHlsPlaylist(text, ended);
            var mark = HlsViewerMark.Parse(request?.RbViewer, request?.RbRole);
            var apiKey = Request?.QueryString?["api_key"];
            var result = new StreamingHttpResult(LiveTvHls.PreparePlaylist(text, apiKey, LiveTvFfmpegArgs.ProfileQueryValue(profile), mark), LiveTvHls.PlaylistContentType);
            result.Headers["Cache-Control"] = "no-cache, no-store";
            return result;
        }

        private static string WaitForPlaylist(OnDemandHostSession host, LiveTvHlsSession session)
        {
            var started = DateTime.UtcNow;
            string last = null;
            while (true)
            {
                host.Touch();
                var text = TryReadPlaylist(session.PlaylistPath);
                if (text != null)
                {
                    text = session.ReadServedPlaylist(text);
                    last = text;
                }
                switch (HlsPlaylistReadiness.DecideServedPlaylist(text, session.WorkDirectory, DateTime.UtcNow - started, session.IsAlive))
                {
                    case HlsReadinessDecision.Serve:
                        return text;
                    case HlsReadinessDecision.GiveUp:
                        return HlsPlaylistReadiness.ListedSegmentsAreReadable(last, session.WorkDirectory) ? last : null;
                }
                Thread.Sleep(HlsPlaylistReadiness.PollIntervalMilliseconds);
            }
        }

        private object GetSegment(OnDemandHostSession session, string file)
        {
            if (!LiveTvHls.IsValidSegmentFileName(file))
            {
                return Error("Invalid segment name.", 400);
            }
            var hls = session.Hls;
            if (hls == null)
            {
                return Error("No active stream on this session. Request live.m3u8 first.", 404);
            }
            session.Touch();
            var path = Path.Combine(hls.WorkDirectory, file);
            try
            {
                if (!File.Exists(path))
                {
                    return Error("Segment not found.", 404);
                }
                var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return new StreamingHttpResult(fs, LiveTvHls.SegmentContentType);
            }
            catch (IOException)
            {
                return Error("Segment not found.", 404);
            }
        }

        private OnDemandBroadcastOptions BuildOptions(PostRightBackOnDemandSessions request)
        {
            var config = Config;
            return new OnDemandBroadcastOptions
            {
                Channel = request?.Channel,
                Decade = request?.Decade,
                Market = request?.Market,
                BreakSeconds = OnDemandBroadcast.ResolveBreakSeconds(request?.BreakSeconds, config.LiveTvDefaultBreakSeconds),
                IncludeBumpers = true,
                IncludeClosingBumper = config.EnableOnDemandClosingBumper,
                UnscannedFallbackIntervalMinutes = config.UnscannedFallbackBreakIntervalMinutes,
                UnscannedFallbackMinDurationMinutes = config.UnscannedFallbackMinDurationMinutes,
                MovieFirstActSeconds = config.MovieFirstActSeconds > 0 ? config.MovieFirstActSeconds : MovieBreakOptions.DefaultFirstActSeconds,
                MovieBreakIntervalSeconds = config.MovieBreakIntervalSeconds > 0 ? config.MovieBreakIntervalSeconds : MovieBreakOptions.DefaultIntervalSeconds,
                MovieSnapWindowSeconds = config.MovieSnapWindowSeconds > 0 ? config.MovieSnapWindowSeconds : 120,
                MovieLateActIntervalSeconds = config.MovieLateActIntervalSeconds,
                MovieLateActWindowSeconds = config.MovieLateActWindowSeconds,
                EraWeight = config.FillerEraWeight,
                BreakChapterLabel = config.BreakChapterLabel
            };
        }

        private object Disabled()
        {
            if (!Config.EnableOnDemandBroadcast)
            {
                return Error(OnDemandBroadcast.DisabledError, OnDemandBroadcast.DisabledStatus);
            }
            return null;
        }

        private static object Error(string message, int status)
        {
            return new StreamingHttpResult("{\"error\":\"" + message + "\"}", "application/json", status);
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
    }
}
