using System;
using System.IO;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;

namespace RightBack.Emby.Api
{
    /// <summary>
    /// Built-in channel logo PNGs. Unauthenticated GET so Emby clients, XMLTV importers and
    /// Apple TV AsyncImage / UIImage can load them over LAN/VPN the same way as other image URLs.
    /// </summary>
    [Route("/RightBack/Logos/{Key}", "GET", Summary = "Built-in PNG channel logo (unauthenticated)")]
    [Route("/RightBack/Logos/{Key}.png", "GET", Summary = "Built-in PNG channel logo (unauthenticated)")]
    public class GetRightBackChannelLogo
    {
        public string Key { get; set; }
    }

    public class ChannelLogoService : IService
    {
        public object Get(GetRightBackChannelLogo request)
        {
            EnsureDiskCache();
            var key = ChannelLogoCatalog.NormalizeKey(request != null ? request.Key : null);
            if (key == null)
            {
                return new StreamingHttpResult("{\"error\":\"Unknown logo key.\"}", "application/json", 404);
            }
            var png = ChannelLogoCache.GetPng(key);
            if (png == null || png.Length == 0)
            {
                return new StreamingHttpResult("{\"error\":\"Logo could not be generated.\"}", "application/json", 500);
            }
            var result = new StreamingHttpResult(new MemoryStream(png, writable: false), "image/png");
            result.Headers["Cache-Control"] = "public, max-age=86400";
            result.Headers["X-Content-Type-Options"] = "nosniff";
            return result;
        }

        private static void EnsureDiskCache()
        {
            try
            {
                var folder = Plugin.Instance?.DataFolderPath;
                if (!string.IsNullOrEmpty(folder))
                {
                    ChannelLogoCache.ConfigureDiskDirectory(Path.Combine(folder, "logos"));
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
