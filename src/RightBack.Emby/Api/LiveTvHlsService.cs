using System;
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
    }

    public class LiveTvHlsService : IService, IRequiresRequest
    {
        private static readonly TimeSpan PlaylistWait = TimeSpan.FromSeconds(5);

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

        public object Get(GetRightBackLiveTvHls request)
        {
            var config = Config;
            if (!config.EnableLiveTvChannels)
            {
                return Error("Live TV channels are disabled.", 404);
            }
            var channelId = request.ChannelId?.Trim();
            if (!LiveTvHls.IsValidChannelId(channelId))
            {
                return Error("Unknown channel.", 404);
            }
            var file = request.SegmentFile;
            if (string.IsNullOrEmpty(file) || LiveTvHls.IsPlaylistFileName(file))
            {
                return GetPlaylist(channelId, config);
            }
            return GetSegment(channelId, file);
        }

        private object GetPlaylist(string channelId, PluginConfiguration config)
        {
            VirtualChannelDefinition channel = null;
            foreach (var c in LiveTvScheduleSource.Channels(config))
            {
                if (c.Enabled && string.Equals(c.Id, channelId, StringComparison.OrdinalIgnoreCase))
                {
                    channel = c;
                    break;
                }
            }
            if (channel == null)
            {
                return Error("Unknown channel.", 404);
            }

            var log = Plugin.Instance?.DebugLog;
            var source = new LiveTvScheduleSource(_libraryManager, _itemRepository);
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, log).ResolveFfmpegPath();
            LiveTvHlsSession session;
            HlsStartStatus status;
            try
            {
                status = LiveTvHlsSessionManager.Instance.GetOrStart(
                    channel.Id,
                    () => source.CreateScheduler().GetCurrentPlaybackPlan(channel, source.LoadContent(channel, config), DateTime.UtcNow, 6 * 3600),
                    ffmpeg,
                    config.LiveTvMaxConcurrentStreams,
                    log,
                    out session);
            }
            catch (Exception ex)
            {
                log?.Error("livetv-hls", ex);
                return Error("Could not start the HLS stream.", 500);
            }
            switch (status)
            {
                case HlsStartStatus.TooManyStreams:
                    return Error("Too many live streams.", 503);
                case HlsStartStatus.NothingScheduled:
                    return Error("Nothing scheduled on this channel.", 404);
                case HlsStartStatus.Failed:
                    return Error("Could not start the HLS stream.", 500);
            }

            var text = WaitForPlaylist(session);
            if (text == null)
            {
                return Error("The stream is still starting. Try again.", 503);
            }
            session.Touch();
            var apiKey = Request?.QueryString?["api_key"];
            var result = new StreamingHttpResult(LiveTvHls.RewritePlaylist(text, apiKey), LiveTvHls.PlaylistContentType);
            result.Headers["Cache-Control"] = "no-cache, no-store";
            return result;
        }

        /// <summary>Waits (up to about 5 seconds on a cold start) for the first segments to be written.</summary>
        private static string WaitForPlaylist(LiveTvHlsSession session)
        {
            var started = DateTime.UtcNow;
            string last = null;
            while (DateTime.UtcNow - started < PlaylistWait)
            {
                var text = TryReadPlaylist(session.PlaylistPath);
                if (text != null)
                {
                    last = text;
                    int segments = CountSegments(text);
                    // Two segments is the comfortable minimum for a live player, but do not hold up a channel change for long.
                    if (segments >= 2 || (segments >= 1 && DateTime.UtcNow - started > TimeSpan.FromSeconds(2.5)))
                    {
                        return text;
                    }
                }
                if (!session.IsAlive && text == null && DateTime.UtcNow - started > TimeSpan.FromSeconds(1))
                {
                    break;
                }
                Thread.Sleep(100);
            }
            return last != null && CountSegments(last) >= 1 ? last : null;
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

        private static int CountSegments(string playlist)
        {
            int count = 0;
            foreach (var line in playlist.Split('\n'))
            {
                if (line.StartsWith("#EXTINF", StringComparison.Ordinal))
                {
                    count++;
                }
            }
            return count;
        }

        private object GetSegment(string channelId, string file)
        {
            if (!LiveTvHls.IsValidSegmentFileName(file))
            {
                return Error("Invalid segment name.", 400);
            }
            var session = LiveTvHlsSessionManager.Instance.Find(channelId);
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
