using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Bridge;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/FieldStation42/Export", "GET", Summary = "Preview or download FieldStation42 station configs (standard or streaming) built from the WBRB virtual channels. Nothing is written.")]
    [Authenticated]
    public class GetRightBackFs42StationExport
    {
        /// <summary>Only this channel id (blank = every enabled channel).</summary>
        public string ChannelId { get; set; }

        /// <summary>Return just this station file (for example nickelodeon.json) as plain JSON, ready to drop into confs/. Blank = the whole bundle.</summary>
        public string File { get; set; }

        /// <summary>v1.8.0: "standard" (default) or "streaming" (network_type: streaming pointing at WBRB HLS playlist URLs).</summary>
        public string Mode { get; set; }

        /// <summary>v1.8.0: optional Live TV stream profile for streaming mode ("crt", "hd-crt", "low-power", or "default"). Defaults to "crt".</summary>
        public string Profile { get; set; }

        /// <summary>v1.8.0: optional Emby server base URL for streaming mode (defaults to this request's origin).</summary>
        public string BaseUrl { get; set; }
    }

    [Route("/RightBack/LiveTv/FieldStation42/Sync", "POST", Summary = "Write the FieldStation42 station configs into the configured confs folder (admin). DryRun defaults to true: nothing is written unless DryRun=false.")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackFs42StationSync : IReturn<Fs42SyncResult>
    {
        /// <summary>Default true: report what would change and write nothing. Send false to write the files.</summary>
        public bool? DryRun { get; set; }

        /// <summary>Default false: a file that was not made by WBRB is never replaced. True replaces it and keeps a .bak copy.</summary>
        public bool? Overwrite { get; set; }

        public string ChannelId { get; set; }
    }

    [Route("/RightBack/FieldStation42/Push", "POST", Summary = "v1.8.0: Push station configs to FieldStation42's Station Configuration API (:4242) using X-API-Key (admin). DryRun defaults to true.")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackFs42StationPush
    {
        /// <summary>Default true: preview what would be pushed without making HTTP writes. Send false to push.</summary>
        public bool? DryRun { get; set; }

        /// <summary>"streaming" (default) or "standard".</summary>
        public string Mode { get; set; }

        /// <summary>Optional single channel id (blank = all enabled channels).</summary>
        public string ChannelId { get; set; }

        /// <summary>Optional stream profile for streaming stations ("crt", "hd-crt", "low-power", or "default"). Defaults to "crt".</summary>
        public string Profile { get; set; }

        /// <summary>Optional Emby server base URL override for streaming HLS links.</summary>
        public string EmbyBaseUrl { get; set; }
    }

    /// <summary>FieldStation42 station config preview / export, confs sync, and Station API push (v1.6 / v1.8.0).</summary>
    public class Fs42Service : IService, IRequiresRequest
    {
        public IRequest Request { get; set; }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public static Fs42ExportOptions BuildOptions(PluginConfiguration config, string channelId, string embyBaseUrl = null, string streamProfile = null)
        {
            var o = new Fs42ExportOptions
            {
                ContentRoot = Or(config.Fs42ContentRoot, "content"),
                CommercialDir = Or(config.Fs42CommercialDir, "commercials"),
                BumpDir = Or(config.Fs42BumpDir, "bumps"),
                SignOffVideo = config.Fs42SignOffVideo,
                OffAirVideo = config.Fs42OffAirVideo,
                ScheduleIncrement = config.Fs42ScheduleIncrement,
                DefaultMarathonBlockSize = config.MarathonBlockSize,
                GeneratorVersion = typeof(Plugin).Assembly.GetName().Version.ToString(3),
                EmbyBaseUrl = Or(embyBaseUrl, "http://localhost:8096"),
                StreamProfile = streamProfile == null ? "crt" : streamProfile.Trim()
            };
            if (config.EnableHolidayOverrides)
            {
                o.GlobalHolidays = HolidayOverrideStore.Parse(config.HolidayOverridesJson);
            }
            if (!string.IsNullOrWhiteSpace(channelId))
            {
                o.OnlyChannelIds = new List<string> { channelId.Trim() };
            }
            return o;
        }

        public static Fs42ExportBundle BuildBundle(PluginConfiguration config, string channelId)
        {
            return Fs42StationExporter.Build(LiveTvScheduleSource.Channels(config), BuildOptions(config, channelId), DateTime.UtcNow);
        }

        public static Fs42ExportBundle BuildStreamingBundle(PluginConfiguration config, string channelId, string embyBaseUrl, string streamProfile)
        {
            return Fs42StationExporter.BuildStreamingBundle(
                LiveTvScheduleSource.Channels(config),
                BuildOptions(config, channelId, embyBaseUrl, streamProfile),
                DateTime.UtcNow);
        }

        public object Get(GetRightBackFs42StationExport request)
        {
            bool streaming = string.Equals((request.Mode ?? string.Empty).Trim(), Fs42ApiPushOptions.ModeStreaming, StringComparison.OrdinalIgnoreCase);
            var bundle = streaming
                ? BuildStreamingBundle(Config, request.ChannelId, Or(request.BaseUrl, RequestBaseUrl()), request.Profile)
                : BuildBundle(Config, request.ChannelId);
            if (!string.IsNullOrWhiteSpace(request.File))
            {
                foreach (var s in bundle.Stations)
                {
                    if (string.Equals(s.FileName, request.File.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return new StreamingHttpResult(s.Json, "application/json; charset=utf-8");
                    }
                }
                return new StreamingHttpResult("{\"error\":\"No station file with that name. Call this endpoint without File to list them.\"}", "application/json; charset=utf-8", 404);
            }
            return new StreamingHttpResult(bundle.ToJson(), "application/json; charset=utf-8");
        }

        public object Post(PostRightBackFs42StationSync request)
        {
            var config = Config;
            bool dryRun = request.DryRun != false;
            var bundle = BuildBundle(config, request.ChannelId);
            var result = Fs42ConfSync.Sync(bundle, config.Fs42ConfDirectory, dryRun, request.Overwrite == true);
            Plugin.Instance?.DebugLog.Info("fs42", "FieldStation42 sync " + (dryRun ? "(dry run) " : string.Empty)
                + "files=" + result.Files.Count + " written=" + result.Written + " errors=" + result.Errors.Count);
            return result;
        }

        public async Task<object> Post(PostRightBackFs42StationPush request)
        {
            var config = Config;
            bool dryRun = request.DryRun != false;
            bool standard = string.Equals((request.Mode ?? string.Empty).Trim(), Fs42ApiPushOptions.ModeStandard, StringComparison.OrdinalIgnoreCase);
            var embyBase = Or(request.EmbyBaseUrl, RequestBaseUrl());
            var bundle = standard
                ? BuildBundle(config, request.ChannelId)
                : BuildStreamingBundle(config, request.ChannelId, embyBase, request.Profile);

            var pushOptions = new Fs42ApiPushOptions
            {
                BaseUrl = config.Fs42ApiBaseUrl,
                ApiKey = config.Fs42ApiKey,
                StationMode = standard ? Fs42ApiPushOptions.ModeStandard : Fs42ApiPushOptions.ModeStreaming,
                DryRun = dryRun
            };

            var client = new Fs42StationApiClient();
            var ct = Request?.CancellationToken ?? CancellationToken.None;
            var result = await client.PushStationsAsync(bundle, pushOptions, ct).ConfigureAwait(false);
            Plugin.Instance?.DebugLog.Info("fs42", "FieldStation42 Station API push "
                + (dryRun ? "(dry run) " : string.Empty)
                + "mode=" + result.StationMode + " created=" + result.Created + " updated=" + result.Updated + " planned=" + result.Planned + " failed=" + result.Failed);
            int statusCode = result.Success ? 200 : (result.Reachable ? 502 : 503);
            if (!result.Success && string.IsNullOrEmpty(result.BaseUrl))
            {
                statusCode = 400;
            }
            return new StreamingHttpResult(result.ToJson(), "application/json; charset=utf-8", statusCode);
        }

        private string RequestBaseUrl()
        {
            try
            {
                var url = Request?.AbsoluteUri;
                if (!string.IsNullOrWhiteSpace(url))
                {
                    var uri = new Uri(url);
                    return uri.GetLeftPart(UriPartial.Authority);
                }
            }
            catch (Exception)
            {
            }
            return "http://localhost:8096";
        }

        private static string Or(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }
    }
}
