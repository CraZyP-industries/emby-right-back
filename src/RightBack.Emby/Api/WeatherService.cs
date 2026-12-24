using System;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Weather;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/Weather/Current", "GET", Summary = "Current local NOAA/NWS forecast for the configured or requested US ZIP code (free, no API key) with resolved Weather Channel era theme")]
    [Authenticated]
    public class GetRightBackWeatherCurrent : IReturn<LocalWeatherSnapshot>
    {
        public string Zip { get; set; }
        public bool? Refresh { get; set; }
        /// <summary>Optional OSD theme override (e.g. 80s-crt, 90s-cable, 2000s-digital, modern-hd, monochrome).</summary>
        public string OsdTheme { get; set; }
        /// <summary>Optional Weather Channel theme override (auto, weatherstar-3000, weatherstar-4000, intellistar, modern-hd).</summary>
        public string Theme { get; set; }
    }

    public class WeatherService : IService
    {
        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(GetRightBackWeatherCurrent request)
        {
            try
            {
                var config = Config;
                var zip = !string.IsNullOrWhiteSpace(request.Zip) ? request.Zip.Trim() : config.DefaultZipCode;
                int ttl = LocalWeatherService.ClampRefreshMinutes(config.WeatherRefreshMinutes);
                var snapshot = LocalWeatherService.Shared.GetForecastAsync(zip, ttl, request.Refresh == true)
                    .GetAwaiter()
                    .GetResult();
                if (snapshot != null)
                {
                    snapshot.WeatherTheme = config.GetResolvedWeatherTheme(request.Theme, request.OsdTheme);
                }
                return snapshot;
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("weather", ex, "/RightBack/Weather/Current");
                throw;
            }
        }
    }
}
