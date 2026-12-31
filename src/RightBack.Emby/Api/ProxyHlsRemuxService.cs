using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Emby.Detection;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/Proxy/hls/{SourceId}/{ChannelNumber}/live.m3u8", "GET", Summary = "Opt-in HLS remux of one proxied MPEG-TS channel")]
    [Route("/RightBack/LiveTv/Proxy/hls/{SourceId}/{ChannelNumber}/{SegmentFile}", "GET", Summary = "HLS segment of one remuxed proxy channel")]
    [Authenticated]
    public class GetRightBackProxyHlsRemux
    {
        public string SourceId { get; set; }
        public string ChannelNumber { get; set; }
        public string SegmentFile { get; set; }
    }

    public class ProxyHlsRemuxService : IService, IRequiresRequest
    {
        private readonly IMediaEncoder _mediaEncoder;

        public IRequest Request { get; set; }

        public ProxyHlsRemuxService(IMediaEncoder mediaEncoder)
        {
            _mediaEncoder = mediaEncoder;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        private static object Error(string message, int status)
        {
            return new StreamingHttpResult("{\"error\":\"" + message + "\"}", "application/json", status);
        }

        public object Get(GetRightBackProxyHlsRemux request)
        {
            var config = Config;
            if (!config.EnableMpegTsHlsRemux)
            {
                return Error("MPEG-TS HLS remux is off.", 404);
            }
            if (!MpegTsHlsRemux.IsValidSourceId(request.SourceId) || !MpegTsHlsRemux.IsValidChannelNumber(request.ChannelNumber))
            {
                return Error("Unknown channel.", 404);
            }
            var file = request.SegmentFile;
            if (string.IsNullOrEmpty(file) || LiveTvHls.IsPlaylistFileName(file))
            {
                return GetPlaylist(request.SourceId, request.ChannelNumber, config);
            }
            return GetSegment(request.SourceId, request.ChannelNumber, file);
        }

        private object GetPlaylist(string sourceId, string channelNumber, PluginConfiguration config)
        {
            string input;
            string error;
            int status;
            if (!M3uProxyService.TryResolveChannelStream(sourceId, channelNumber, out input, out error, out status))
            {
                return Error(error ?? "Unknown channel.", status);
            }
            if (MpegTsHlsRemux.LooksLikeHls(input))
            {
                return Error("This channel is already HLS.", 404);
            }

            var log = Plugin.Instance?.DebugLog;
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, log).ResolveFfmpegPath();
            var sessionId = MpegTsHlsRemux.SessionChannelId(sourceId, channelNumber);
            LiveTvHlsRemuxSession session;
            bool cold = !LiveTvHlsSessionManager.Instance.IsRemuxRunning(sessionId);
            var timer = Stopwatch.StartNew();
            HlsStartStatus start;
            try
            {
                start = LiveTvHlsSessionManager.Instance.GetOrStartRemux(sessionId, input, ffmpeg, config.LiveTvMaxConcurrentStreams, log, out session);
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("livetv-hls-remux", ex, "/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/live.m3u8");
                log?.Error("livetv-hls-remux", ex);
                return Error("Could not start the HLS remux.", 500);
            }
            if (start == HlsStartStatus.TooManyStreams)
            {
                return Error("Too many live streams.", 503);
            }
            if (start != HlsStartStatus.Ok || session == null)
            {
                return Error("Could not start the HLS remux.", 500);
            }

            var text = WaitForPlaylist(session);
            if (cold)
            {
                log?.Info("livetv-hls-remux", "Cold remux start on " + sessionId + ": " + (text == null ? "no playlist" : "first playlist") + " after " + timer.ElapsedMilliseconds + " ms");
            }
            if (text == null)
            {
                return PlaylistUnavailable(session);
            }
            session.Touch();
            var apiKey = IncomingApiKey();
            var result = new StreamingHttpResult(LiveTvHls.PreparePlaylist(text, apiKey), LiveTvHls.PlaylistContentType);
            result.Headers["Cache-Control"] = "no-cache, no-store";
            return result;
        }

        private static string WaitForPlaylist(LiveTvHlsRemuxSession session)
        {
            var started = DateTime.UtcNow;
            while (true)
            {
                session.Touch();
                session.EnsureRunning();
                var text = TryReadPlaylist(session.PlaylistPath);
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

        private object PlaylistUnavailable(LiveTvHlsRemuxSession session)
        {
            if (session != null && !session.IsAlive)
            {
                int status;
                string message;
                MpegTsHlsRemux.ClassifyPackagerFailure(session.LastPackagerError, out status, out message);
                return Error(message, status);
            }
            return Error("The stream is still starting. Try again.", 503);
        }

        private string IncomingApiKey()
        {
            try
            {
                var key = Request?.QueryString?["api_key"];
                if (string.IsNullOrWhiteSpace(key))
                {
                    key = Request?.QueryString?["ApiKey"];
                }
                return key;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private object GetSegment(string sourceId, string channelNumber, string file)
        {
            if (!LiveTvHls.IsValidSegmentFileName(file))
            {
                return Error("Invalid segment name.", 400);
            }
            var session = LiveTvHlsSessionManager.Instance.FindRemux(MpegTsHlsRemux.SessionChannelId(sourceId, channelNumber));
            if (session == null)
            {
                return Error("No active stream on this channel. Request live.m3u8 first.", 404);
            }
            var path = Path.Combine(session.WorkDirectory, file);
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
    }
}
