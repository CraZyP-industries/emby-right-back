using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Models;
using RightBack.Core.Xtream;
using RightBack.Emby.Filler;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/Capabilities", "GET", Summary = "Plugin capabilities (any logged-in user)")]
    [Authenticated]
    public class GetRightBackCapabilities : IReturn<CapabilitiesInfo>
    {
    }

    /// <summary>
    /// Reports safe plugin metadata to any logged-in Emby user. Never builds the filler index:
    /// it only reads the cached clip count (0 when not built yet), so it is always fast.
    /// </summary>
    public class CapabilitiesService : IService
    {
        public object Get(GetRightBackCapabilities request)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var version = typeof(Plugin).Assembly.GetName().Version?.ToString();
            int count = 0;
            try
            {
                var svc = EmbyFillerIndexService.Instance;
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
            var xtream = config.EnableXtreamApi && config.EnableLiveTvChannels
                && XtreamCredentials.IsValidUsername(config.XtreamUsername)
                && XtreamCredentials.IsStoredHash(config.XtreamPasswordHash);
            var timeshift = config.GetLiveTvTimeshiftSettings();
            var info = CapabilitiesBuilder.Build(version, config.EnableDebugEndpoints, count, prefix, timeshift.Enabled, timeshift.WindowMinutes, xtream, config.EnableOnDemandBroadcast, config.EnableMpegTsHlsRemux, config.EnableCombinedSourceMerge);
            info.Features.BreakMarkSharing = config.EnableBreakMarkSharing;
            return info;
        }
    }
}
