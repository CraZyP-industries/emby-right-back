using RightBack.Core.Models;
using RightBack.Jellyfin.Filler;

namespace RightBack.Jellyfin.Api
{
    [Route("/RightBack/Capabilities", "GET", Summary = "Plugin capabilities (any logged-in user)")]
    [Authenticated]
    public class GetRightBackCapabilities
    {
    }

    /// <summary>
    /// Reports safe plugin metadata to any logged-in Emby user. Never builds the filler index:
    /// it only reads the cached clip count (0 when not built yet), so it is always fast.
    /// </summary>
    public class CapabilitiesService 
    {
        public object Get(GetRightBackCapabilities request)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var version = typeof(Plugin).Assembly.GetName().Version?.ToString();
            int count = 0;
            try
            {
                var svc = JellyfinFillerIndexService.Instance;
                if (svc.LastRefreshUtc != System.DateTime.MinValue)
                {
                    count = svc.Index.GetSummary().Total;
                }
            }
            catch (System.Exception)
            {
                count = 0;
            }
            var prefix = string.IsNullOrWhiteSpace(config.BreakChapterLabel) ? null : config.BreakChapterLabel;
            var timeshift = config.GetLiveTvTimeshiftSettings();
            var info = CapabilitiesBuilder.Build(version, config.EnableDebugEndpoints, count, prefix, timeshift.Enabled, timeshift.WindowMinutes, false, config.EnableOnDemandBroadcast, config.EnableMpegTsHlsRemux, config.EnableCombinedSourceMerge);
            info.PluginId = Plugin.PluginId;
            info.Features.FillerFormatAudit = false;
            info.Features.FillerFormatConvert = false;
            info.Endpoints.FillerAudit = null;
            info.Endpoints.FillerConvert = null;
            info.Features.BreakMarkSharing = config.EnableBreakMarkSharing;
            return info;
        }
    }
}
