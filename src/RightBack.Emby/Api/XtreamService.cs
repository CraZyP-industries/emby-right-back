using System;
using System.Collections.Generic;
using System.IO;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Core.Xtream;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    // Property names are the parameter names Xtream apps send. Every request type here is [Unauthenticated] for Emby, because these apps
    // cannot send an Emby token, so every handler below must call Login first.

    [Route("/player_api.php", "GET,POST,HEAD", Summary = "Xtream Codes API (off by default)")]
    [Route("/RightBack/xtream/player_api.php", "GET,POST,HEAD", Summary = "Xtream Codes API (off by default)")]
    [Unauthenticated]
    public class XtreamPlayerApi
    {
        public string username { get; set; }
        public string password { get; set; }
        public string action { get; set; }
        public string category_id { get; set; }
        public string stream_id { get; set; }
        public string limit { get; set; }
    }

    [Route("/get.php", "GET,HEAD", Summary = "Xtream M3U playlist (off by default)")]
    [Route("/RightBack/xtream/get.php", "GET,HEAD", Summary = "Xtream M3U playlist (off by default)")]
    [Unauthenticated]
    public class XtreamPlaylist
    {
        public string username { get; set; }
        public string password { get; set; }
        public string type { get; set; }
        public string output { get; set; }
    }

    [Route("/xmltv.php", "GET,HEAD", Summary = "Xtream XMLTV guide (off by default)")]
    [Route("/RightBack/xtream/xmltv.php", "GET,HEAD", Summary = "Xtream XMLTV guide (off by default)")]
    [Unauthenticated]
    public class XtreamGuide
    {
        public string username { get; set; }
        public string password { get; set; }
    }

    [Route("/live/{username}/{password}/{stream_id}", "GET,HEAD", Summary = "Xtream live stream: {id}.ts or {id}.m3u8 (off by default)")]
    [Route("/RightBack/xtream/live/{username}/{password}/{stream_id}", "GET,HEAD", Summary = "Xtream live stream: {id}.ts or {id}.m3u8 (off by default)")]
    [Unauthenticated]
    public class XtreamStream
    {
        public string username { get; set; }
        public string password { get; set; }

        /// <summary>Includes the extension: Emby does not split it off.</summary>
        public string stream_id { get; set; }
    }

    [Route("/live/{username}/{password}/{stream_id}/{segment}", "GET", Summary = "Xtream HLS segment (off by default)")]
    [Route("/RightBack/xtream/live/{username}/{password}/{stream_id}/{segment}", "GET", Summary = "Xtream HLS segment (off by default)")]
    [Unauthenticated]
    public class XtreamSegment
    {
        public string username { get; set; }
        public string password { get; set; }
        public string stream_id { get; set; }
        public string segment { get; set; }
    }

    /// <summary>
    /// Optional Xtream Codes API for IPTV apps. It checks its own username and password and then answers from the same channels, cached
    /// schedules and streams as the /RightBack/LiveTv routes.
    /// </summary>
    public class XtreamService : IService, IRequiresRequest
    {
        private const string Json = "application/json; charset=utf-8";

        private static readonly XtreamAuthenticator Authenticator = new XtreamAuthenticator();

        private static DateTime _lastRefusalLogged = DateTime.MinValue;

        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly IMediaEncoder _mediaEncoder;

        public XtreamService(ILibraryManager libraryManager, IItemRepository itemRepository, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _mediaEncoder = mediaEncoder;
        }

        public IRequest Request { get; set; }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(XtreamPlayerApi request)
        {
            var access = Login(request.username, request.password);
            if (access != XtreamAccess.Allowed)
            {
                return Private(XtreamResponses.Refused(access), Json, StatusOf(access));
            }
            return Private(PlayerApi(request), Json);
        }

        public object Post(XtreamPlayerApi request) => Get(request);

        public object Head(XtreamPlayerApi request) => HeadersOnly(Login(request.username, request.password), Json);

        private string PlayerApi(XtreamPlayerApi request)
        {
            var config = Config;
            var urls = Urls("/player_api.php");
            switch ((request.action ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "":
                    return XtreamResponses.Account(request.username, request.password, urls, LiveTvStreamLimiter.Active, config.LiveTvMaxConcurrentStreams, DateTime.UtcNow);
                case "get_live_categories":
                    return XtreamResponses.LiveCategories(Catalog(config));
                case "get_live_streams":
                    return XtreamResponses.LiveStreams(Catalog(config), urls, request.category_id);
                case "get_short_epg":
                    return Epg(request.stream_id, XtreamResponses.ShortEpgLimit(request.limit));
                case "get_simple_data_table":
                    return Epg(request.stream_id, 0);
                default:
                    // Movies, series and catch-up are not offered. Apps ask for them on every login and expect an empty list.
                    return XtreamResponses.EmptyList;
            }
        }

        /// <param name="streamId">The channel.</param>
        /// <param name="limit">Most programs to return. 0 = everything in the guide.</param>
        private string Epg(string streamId, int limit)
        {
            var channel = Catalog(Config).Find(streamId);
            if (channel == null)
            {
                return XtreamResponses.Epg(null, null, DateTime.UtcNow);
            }
            var source = new LiveTvScheduleSource(_libraryManager, _itemRepository);
            ClientCacheStatus cacheStatus;
            var schedules = limit > 0 ? source.NowSchedules(out cacheStatus) : source.GuideSchedules(out cacheStatus);
            List<BroadcastProgram> programs;
            schedules.Programs.TryGetValue(channel.Definition.Id, out programs);
            return XtreamResponses.Epg(channel, programs, DateTime.UtcNow, limit);
        }

        public object Get(XtreamPlaylist request)
        {
            var access = Login(request.username, request.password);
            if (access != XtreamAccess.Allowed)
            {
                return Refused(access);
            }
            return Private(XtreamResponses.Playlist(Catalog(Config), Urls("/get.php"), request.username, request.password, request.type, request.output), "audio/x-mpegurl");
        }

        public object Head(XtreamPlaylist request) => HeadersOnly(Login(request.username, request.password), "audio/x-mpegurl");

        public object Get(XtreamGuide request)
        {
            var access = Login(request.username, request.password);
            if (access != XtreamAccess.Allowed)
            {
                return Refused(access);
            }
            // Not reported to EmbyGuideSync: that keeps track of what Emby itself imported.
            ClientCacheStatus cacheStatus;
            var schedules = new LiveTvScheduleSource(_libraryManager, _itemRepository).GuideSchedules(out cacheStatus);
            var xml = schedules.GuideXml(Urls("/xmltv.php").EmbyBase);
            var result = new StreamingHttpResult(new MemoryStream(xml, writable: false), "application/xml; charset=utf-8");
            result.Headers[ClientCacheResult.HeaderName] = ClientCacheResult.HeaderValueOf(cacheStatus);
            result.Headers["Cache-Control"] = "no-store";
            return result;
        }

        public object Head(XtreamGuide request) => HeadersOnly(Login(request.username, request.password), "application/xml; charset=utf-8");

        public object Get(XtreamStream request)
        {
            var access = Login(request.username, request.password);
            if (access != XtreamAccess.Allowed)
            {
                return Refused(access);
            }
            string format;
            var channel = FindChannel(request.stream_id, out format);
            if (channel == null)
            {
                return UnknownStream();
            }
            if (format == XtreamStreamName.Hls)
            {
                // The playlist is served next to the segment folder: ".../123.m3u8" lists "123/seg_00001.ts".
                return Hls().Serve(new GetRightBackLiveTvHls { ChannelId = channel.Definition.Id }, channel.StreamId + "/");
            }
            return new LiveTvService(_libraryManager, _itemRepository, _mediaEncoder) { Request = Request }.Get(new GetRightBackLiveTvStream { ChannelId = channel.Definition.Id });
        }

        /// <summary>Some players look at a stream before they open it. That must not start ffmpeg or take a stream slot.</summary>
        public object Head(XtreamStream request)
        {
            var access = Login(request.username, request.password);
            string format = null;
            if (access == XtreamAccess.Allowed && FindChannel(request.stream_id, out format) == null)
            {
                return UnknownStream();
            }
            return HeadersOnly(access, format == XtreamStreamName.Hls ? LiveTvHls.PlaylistContentType : "video/mp2t");
        }

        public object Get(XtreamSegment request)
        {
            var access = Login(request.username, request.password);
            if (access != XtreamAccess.Allowed)
            {
                return Refused(access);
            }
            var channel = Catalog(Config).Find(request.stream_id);
            // Anything but a segment name would start the stream and answer with a playlist whose lines do not fit this address.
            if (channel == null || !LiveTvHls.IsValidSegmentFileName(request.segment))
            {
                return UnknownStream();
            }
            return Hls().Get(new GetRightBackLiveTvHls { ChannelId = channel.Definition.Id, SegmentFile = request.segment });
        }

        private LiveTvHlsService Hls() => new LiveTvHlsService(_libraryManager, _itemRepository, _mediaEncoder) { Request = Request };

        private static XtreamAccess Login(string username, string password)
        {
            var config = Config;
            var access = Authenticator.Check(config.EnableXtreamApi && config.EnableLiveTvChannels, config.XtreamUsername, config.XtreamPasswordHash, username, password);
            // At most one line a minute, so guessing cannot push everything else out of the log.
            if (access == XtreamAccess.Denied && DateTime.UtcNow - _lastRefusalLogged > TimeSpan.FromMinutes(1))
            {
                _lastRefusalLogged = DateTime.UtcNow;
                Plugin.Instance?.DebugLog.Warn("xtream", "Login refused: wrong username or password.");
            }
            return access;
        }

        private XtreamCatalog Catalog(PluginConfiguration config) => new XtreamCatalog(new LiveTvScheduleSource(_libraryManager, _itemRepository).LiveChannelsWithSynthetic(config));

        private XtreamChannel FindChannel(string name, out string format)
        {
            string id;
            return XtreamStreamName.TryParse(name, out id, out format) ? Catalog(Config).Find(id) : null;
        }

        private XtreamUrls Urls(string endpoint)
        {
            return XtreamUrls.FromRequest(Request?.AbsoluteUri, endpoint, Request?.Headers?["X-Forwarded-Proto"], Request?.Headers?["X-Forwarded-Host"]);
        }

        private static int StatusOf(XtreamAccess access)
        {
            return access == XtreamAccess.Allowed ? 200 : access == XtreamAccess.Disabled ? 403 : 401;
        }

        private static object Refused(XtreamAccess access) => Private(XtreamResponses.RefusedMessage(access), "text/plain; charset=utf-8", StatusOf(access));

        private static object UnknownStream() => Private("Unknown stream.", "text/plain; charset=utf-8", 404);

        private static object HeadersOnly(XtreamAccess access, string contentType) => Private(string.Empty, contentType, StatusOf(access));

        /// <summary>These answers can hold the password (stream links, account details), so nothing in between may keep them.</summary>
        private static object Private(string text, string contentType, int status = 200)
        {
            var result = new StreamingHttpResult(text, contentType, status);
            result.Headers["Cache-Control"] = "no-store";
            return result;
        }
    }
}
