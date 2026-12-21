using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Bridge;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/FieldStation42/Export", "GET", Summary = "Preview or download FieldStation42 station configs (confs/<station>.json) built from the WBRB virtual channels. Nothing is written.")]
    [Authenticated]
    public class GetRightBackFs42StationExport
    {
        /// <summary>Only this channel id (blank = every enabled channel).</summary>
        public string ChannelId { get; set; }

        /// <summary>Return just this station file (for example nickelodeon.json) as plain JSON, ready to drop into confs/. Blank = the whole bundle.</summary>
        public string File { get; set; }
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

    /// <summary>FieldStation42 station config preview / export and safe sync (v1.6).</summary>
    public class Fs42Service : IService
    {
        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public static Fs42ExportOptions BuildOptions(PluginConfiguration config, string channelId)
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
                GeneratorVersion = typeof(Plugin).Assembly.GetName().Version.ToString(3)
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

        public object Get(GetRightBackFs42StationExport request)
        {
            var bundle = BuildBundle(Config, request.ChannelId);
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

        private static string Or(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }
    }
}
