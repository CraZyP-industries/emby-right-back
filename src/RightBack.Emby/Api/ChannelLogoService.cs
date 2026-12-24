using System;
using System.IO;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;

namespace RightBack.Emby.Api
{
    /// <summary>
    /// Built-in channel logo PNGs. Emby 4.8.0.37+ authenticates plugin routes by default, so this
    /// request is marked <see cref="UnauthenticatedAttribute"/> and Emby image loaders, XMLTV
    /// importers and Apple TV can fetch it without a token. A token still works when present.
    /// </summary>
    [Route("/RightBack/Logos/{Key}", "GET", Summary = "Built-in PNG channel logo (unauthenticated)")]
    [Route("/RightBack/Logos/{Key}.png", "GET", Summary = "Built-in PNG channel logo (unauthenticated)")]
    [Unauthenticated]
    public class GetRightBackChannelLogo
    {
        public string Key { get; set; }
    }

    public class ChannelLogoService : IService
    {
        public object Get(GetRightBackChannelLogo request)
        {
            EnsureDiskCache();
            var rawKey = request != null ? request.Key : null;
            if (!CustomChannelLogoStore.IsSafeRequestKey(rawKey))
            {
                return new StreamingHttpResult("{\"error\":\"Unknown logo key.\"}", "application/json", 404);
            }
            var key = ChannelLogoCatalog.NormalizeKey(rawKey);
            if (key == null)
            {
                return new StreamingHttpResult("{\"error\":\"Unknown logo key.\"}", "application/json", 404);
            }

            CustomChannelLogo custom;
            var customDir = Plugin.Instance?.Configuration?.CustomLogoDirectory;
            if (CustomChannelLogoStore.TryRead(customDir, rawKey, out custom) && custom != null && custom.Bytes != null && custom.Bytes.Length > 0)
            {
                var customResult = new StreamingHttpResult(new MemoryStream(custom.Bytes, writable: false), custom.ContentType ?? "image/png");
                customResult.Headers["Cache-Control"] = CustomChannelLogoStore.CacheControl;
                customResult.Headers["X-Content-Type-Options"] = "nosniff";
                return customResult;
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
