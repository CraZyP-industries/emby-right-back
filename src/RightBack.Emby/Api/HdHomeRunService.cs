using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Services;
using RightBack.Core.HdHomeRun;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    // Emby removes a .json or .xml ending from the address before it looks for a route, so a route that includes the ending never matches.
    // These answer /discover.json, /lineup.json and so on. Every route also works behind /emby.
    //
    // HDHomeRun clients cannot send an Emby login, so each request is [Unauthenticated] and HdHomeRunService.Refuse is the only gate.

    [Route("/discover", "GET", Summary = "HDHomeRun emulation: discover.json (off by default, local network only)")]
    [Route("/RightBack/hdhr/discover", "GET", Summary = "HDHomeRun emulation: discover.json (off by default, local network only)")]
    [Unauthenticated]
    public class GetHdHomeRunDiscover
    {
    }

    [Route("/lineup_status", "GET", Summary = "HDHomeRun emulation: lineup_status.json (off by default, local network only)")]
    [Route("/RightBack/hdhr/lineup_status", "GET", Summary = "HDHomeRun emulation: lineup_status.json (off by default, local network only)")]
    [Unauthenticated]
    public class GetHdHomeRunLineupStatus
    {
    }

    [Route("/lineup", "GET", Summary = "HDHomeRun emulation: lineup.json (off by default, local network only)")]
    [Route("/RightBack/hdhr/lineup", "GET", Summary = "HDHomeRun emulation: lineup.json (off by default, local network only)")]
    [Unauthenticated]
    public class GetHdHomeRunLineup
    {
    }

    [Route("/lineup.post", "POST", Summary = "HDHomeRun emulation: channel scan request, answered without doing anything (off by default, local network only)")]
    [Route("/RightBack/hdhr/lineup.post", "POST", Summary = "HDHomeRun emulation: channel scan request, answered without doing anything (off by default, local network only)")]
    [Unauthenticated]
    public class PostHdHomeRunScan
    {
    }

    [Route("/device", "GET", Summary = "HDHomeRun emulation: device.xml (off by default, local network only)")]
    [Route("/RightBack/hdhr/device", "GET", Summary = "HDHomeRun emulation: device.xml (off by default, local network only)")]
    [Unauthenticated]
    public class GetHdHomeRunDeviceXml
    {
    }

    [Route("/auto/{Channel}", "GET", Summary = "HDHomeRun emulation: live MPEG-TS stream by channel number, for example /auto/v101 (off by default, local network only)")]
    [Route("/RightBack/hdhr/auto/{Channel}", "GET", Summary = "HDHomeRun emulation: live MPEG-TS stream by channel number, for example /auto/v101 (off by default, local network only)")]
    [Unauthenticated]
    public class GetHdHomeRunStream
    {
        public string Channel { get; set; }
    }

    /// <summary>Makes the virtual channels available as an HDHomeRun network tuner (EnableHdHomeRunEmulation).</summary>
    public class HdHomeRunService : IService, IRequiresRequest
    {
        private const string ErrorHeader = "X-HDHomeRun-Error";

        /// <summary>Clients give up on a slow lineup, and the HD flag is not worth that.</summary>
        private static readonly TimeSpan HdLookupWait = TimeSpan.FromSeconds(2);

        private const int HdSamplePrograms = 6;

        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly INetworkManager _networkManager;
        private readonly IServerApplicationHost _host;

        public IRequest Request { get; set; }

        public HdHomeRunService(ILibraryManager libraryManager, IItemRepository itemRepository, IMediaEncoder mediaEncoder, INetworkManager networkManager, IServerApplicationHost host)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _mediaEncoder = mediaEncoder;
            _networkManager = networkManager;
            _host = host;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(GetHdHomeRunDiscover request)
        {
            return Refuse() ?? Json(HdHomeRunDevice.Discover(_host.SystemId, BaseUrl(), Config.LiveTvMaxConcurrentStreams));
        }

        public object Get(GetHdHomeRunLineupStatus request)
        {
            return Refuse() ?? Json(HdHomeRunDevice.LineupStatus());
        }

        public object Get(GetHdHomeRunLineup request)
        {
            return Refuse() ?? Json(HdHomeRunLineup.Build(new LiveTvScheduleSource(_libraryManager, _itemRepository).LiveChannelsWithSynthetic(Config), BaseUrl(), HdLookup()));
        }

        public object Post(PostHdHomeRunScan request)
        {
            return Refuse() ?? new StreamingHttpResult(string.Empty, "text/plain");
        }

        public object Get(GetHdHomeRunDeviceXml request)
        {
            return Refuse() ?? NoCache(new StreamingHttpResult(HdHomeRunDevice.DeviceXml(_host.SystemId, BaseUrl()), "application/xml; charset=utf-8"));
        }

        public object Get(GetHdHomeRunStream request)
        {
            var refused = Refuse();
            if (refused != null)
            {
                return refused;
            }
            var channel = HdHomeRunLineup.Find(new LiveTvScheduleSource(_libraryManager, _itemRepository).LiveChannelsWithSynthetic(Config), request.Channel);
            if (channel == null)
            {
                var unknown = Error("Unknown channel.", 404);
                unknown.Headers[ErrorHeader] = "801 Unknown Channel";
                return unknown;
            }
            var result = new LiveTvService(_libraryManager, _itemRepository, _mediaEncoder) { Request = Request }.OpenStream(channel, LiveTvStreamProfile.Default);
            if (result.Status == 503)
            {
                result.Headers[ErrorHeader] = "805 All Tuners In Use";
            }
            return result;
        }

        /// <summary>The answer for a request that must not be served, or null when it may be. While the feature is off, it looks like any unknown address.</summary>
        private StreamingHttpResult Refuse()
        {
            var config = Config;
            if (!config.EnableHdHomeRunEmulation || !config.EnableLiveTvChannels)
            {
                return Error("Not found.", 404);
            }
            if (!HdHomeRunAccess.IsAllowed(ConnectionAddress(), Header("X-Forwarded-For"), Header("X-Real-IP"), _networkManager.IsInLocalNetwork))
            {
                Plugin.Instance?.DebugLog.Warn("hdhr", "HDHomeRun request refused: not from the local network (" + Request?.RemoteIp + ")");
                return Error("HDHomeRun emulation only answers clients on the local network.", 403);
            }
            return null;
        }

        /// <summary>
        /// Address of the actual connection. Emby's RemoteIp is not enough: when there is a proxy header, it is whatever that header says.
        /// The real address is not public in Emby's API. If it cannot be read, RemoteIp is used only when no proxy header could have changed it.
        /// </summary>
        private IPAddress ConnectionAddress()
        {
            var request = Request;
            if (request == null)
            {
                return null;
            }
            for (var type = request.GetType(); type != null; type = type.BaseType)
            {
                var property = type.GetProperty("RemoteSocketIpAddress", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (property != null)
                {
                    return property.GetValue(request) as IPAddress;
                }
            }
            return Header("X-Forwarded-For") == null && Header("X-Real-IP") == null ? request.RemoteIp : null;
        }

        private string BaseUrl()
        {
            return HdHomeRunUrls.FromRequest(Request?.AbsoluteUri, Header("X-Forwarded-Proto"), Header("X-Forwarded-Host"));
        }

        private string Header(string name) => Request?.Headers?[name];

        /// <summary>
        /// Streams keep the size of the file that is playing, so a channel counts as HD when most of its next programs are.
        /// </summary>
        private Func<VirtualChannelDefinition, bool?> HdLookup()
        {
            var schedules = new LiveTvScheduleSource(_libraryManager, _itemRepository).TryNowSchedules(HdLookupWait);
            var now = DateTime.UtcNow;
            return channel =>
            {
                if (LiveTvScheduleSource.IsSyntheticChannel(channel.Id))
                {
                    return true; // drawn at 1280x720
                }
                List<BroadcastProgram> programs;
                if (schedules == null || !schedules.Programs.TryGetValue(channel.Id, out programs))
                {
                    return null;
                }
                return HdHomeRunLineup.MostlyHd(programs
                    .Where(p => p.EndUtc > now && !p.IsSignOff)
                    .Take(HdSamplePrograms)
                    .Select(p => EmbyPictureFormats.Get(_libraryManager, p.ProgramItemId, null)?.IsHd));
            };
        }

        private static StreamingHttpResult Json<T>(T value) => NoCache(new StreamingHttpResult(HdHomeRunJson.Serialize(value), "application/json; charset=utf-8"));

        /// <summary>The addresses in an answer depend on who asked, so a proxy must not hand it to someone else.</summary>
        private static StreamingHttpResult NoCache(StreamingHttpResult result)
        {
            result.Headers["Cache-Control"] = "no-store";
            return result;
        }

        private static StreamingHttpResult Error(string message, int status) => new StreamingHttpResult("{\"error\":\"" + message + "\"}", "application/json", status);
    }
}
