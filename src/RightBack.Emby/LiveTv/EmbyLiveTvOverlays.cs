using System;
using System.IO;
using RightBack.Core.LiveTv;
using RightBack.Core.Weather;

namespace RightBack.Emby.LiveTv
{
    /// <summary>Resolves opt-in overlay settings, GPU overlay backend and a cached weather snapshot for one stream.</summary>
    internal static class EmbyLiveTvOverlays
    {
        public static void Resolve(
            PluginConfiguration config,
            string ffmpegPath,
            HardwareAccelResolution hwAccel,
            out LiveTvOverlaySettings settings,
            out GpuOverlayResolution overlayGpu,
            out LocalWeatherSnapshot weather)
        {
            settings = config != null ? config.GetLiveTvOverlaySettings() : LiveTvOverlaySettings.Default;
            overlayGpu = GpuOverlayResolution.SoftwareDefault;
            weather = null;
            if (settings == null || !settings.Enabled)
            {
                return;
            }

            var hwCaps = HardwareAccelProbe.Shared.Probe(ffmpegPath, config != null ? config.LiveTvVaapiDevicePath : null);
            var overlayCaps = GpuOverlayProbe.Shared.Probe(ffmpegPath);
            overlayGpu = GpuOverlayPlanner.Resolve(settings, hwAccel, hwCaps, overlayCaps);

            if (settings.EnableWeatherTicker)
            {
                try
                {
                    weather = LocalWeatherService.Shared.GetForecastAsync(
                        config.DefaultZipCode,
                        LocalWeatherService.ClampRefreshMinutes(config.WeatherRefreshMinutes))
                        .GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                    weather = null;
                }
            }
        }

        public static string CreateWorkDirectory()
        {
            var dir = Path.Combine(Path.GetTempPath(), "wbrb-overlays", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
