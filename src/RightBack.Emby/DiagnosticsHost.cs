using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using MediaBrowser.Controller;
using MediaBrowser.Controller.MediaEncoding;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;
using RightBack.Emby.Detection;
using RightBack.Emby.LiveTv;
using RightBack.Emby.Tasks;

namespace RightBack.Emby
{
    /// <summary>
    /// Emby-side helpers for opt-in diagnostics. Recording never throws and never opens a network connection
    /// except the local ffmpeg -version probe used when an administrator asks for a bundle.
    /// </summary>
    internal static class DiagnosticsHost
    {
        public static void Record(string component, Exception exception, string routePattern = null)
        {
            try
            {
                DiagnosticsCollector.Shared.Record(component, exception, routePattern);
            }
            catch (Exception)
            {
            }
        }

        public static DiagnosticsBundleInput BuildInput(IServerApplicationHost appHost, IMediaEncoder mediaEncoder)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var collector = DiagnosticsCollector.Shared;
            var crashes = collector.Snapshot();
            var now = DateTime.UtcNow;

            string ffmpegVersion;
            bool ffmpegAvailable = TryProbeFfmpeg(mediaEncoder, config, out ffmpegVersion);

            int channelCount = 0;
            int enabledChannels = 0;
            try
            {
                var channels = LiveTvScheduleSource.ChannelsWithSynthetic(config);
                channelCount = channels.Count;
                foreach (var c in channels)
                {
                    if (c != null && c.Enabled)
                    {
                        enabledChannels++;
                    }
                }
            }
            catch (Exception ex)
            {
                Record("diagnostics", ex, "/RightBack/Diagnostics");
            }

            int online = 0, offline = 0, unknown = 0;
            try
            {
                if (plugin != null)
                {
                    foreach (var s in plugin.GetStreamHealthTracker().GetAllSummaries())
                    {
                        online += s.Online;
                        offline += s.Offline;
                        unknown += s.Unknown;
                    }
                }
            }
            catch (Exception)
            {
            }

            int catalogCount = CountCatalogSources(config.EnabledCatalogSourceIds);
            var summary = new DiagnosticsConfigSummary
            {
                DryRunPreviewOnly = config.DryRunPreviewOnly,
                EnableDebugEndpoints = config.EnableDebugEndpoints,
                EnableDiagnosticsReporting = config.EnableDiagnosticsReporting,
                DiagnosticsMaxCrashEntries = config.DiagnosticsMaxCrashEntries,
                DiagnosticsIncludeZipRegion = config.DiagnosticsIncludeZipRegion,
                ScanEpisodes = config.ScanEpisodes,
                ScanMovies = config.ScanMovies,
                EnableLiveTvChannels = config.EnableLiveTvChannels,
                LiveTvMaxConcurrentStreams = config.LiveTvMaxConcurrentStreams,
                LiveTvHardwareAccelMode = config.LiveTvHardwareAccelMode,
                LiveTvEnableHardwareDecode = config.LiveTvEnableHardwareDecode,
                HdCrtResolutionMode = config.HdCrtResolutionMode,
                EnableLocalWeather = config.EnableLocalWeather,
                EnableWeatherChannel = config.EnableWeatherChannel,
                EnableTvGuideChannel = config.EnableTvGuideChannel,
                EnableClosedCaptions608 = config.EnableClosedCaptions608,
                EnableOvernightFillerConvert = config.EnableOvernightFillerConvert,
                FillerConvertDryRun = config.FillerConvertDryRun,
                FillerConvertProfile = config.FillerConvertProfile,
                EnablePeriodicStreamHealthCheck = config.EnablePeriodicStreamHealthCheck,
                ChannelCount = channelCount,
                EnabledCatalogSourceCount = catalogCount,
                HasCustomFfmpegPath = !string.IsNullOrWhiteSpace(config.FfmpegPath),
                HasZipConfigured = !string.IsNullOrWhiteSpace(config.DefaultZipCode),
                ZipRegion = config.DiagnosticsIncludeZipRegion ? (config.DefaultZipCode ?? string.Empty).Trim() : null
            };

            var health = new DiagnosticsHealthCounters
            {
                ChannelCount = channelCount,
                EnabledChannelCount = enabledChannels,
                ActiveLiveStreams = LiveTvStreamLimiter.Active,
                MaxLiveStreams = Math.Max(1, config.LiveTvMaxConcurrentStreams),
                OvernightScanRunning = OvernightBreakScanTask.IsRunning,
                LastScanUtc = plugin?.LastScanUtc.HasValue == true
                    ? plugin.LastScanUtc.Value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
                    : string.Empty,
                StreamHealthOnline = online,
                StreamHealthOffline = offline,
                StreamHealthUnknown = unknown,
                CrashEntryCount = crashes.Count,
                CrashBufferCapacity = collector.Capacity
            };

            string serverVersion = string.Empty;
            try
            {
                serverVersion = appHost?.ApplicationVersion?.ToString() ?? string.Empty;
            }
            catch (Exception)
            {
            }

            return new DiagnosticsBundleInput
            {
                GeneratedUtc = now,
                PluginVersion = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "0.0.0.0",
                PluginGuid = PluginGuid(),
                HostPlatform = "Emby",
                ServerVersion = serverVersion,
                OsDescription = RuntimeInformation.OSDescription,
                Architecture = RuntimeInformation.OSArchitecture.ToString(),
                Runtime = RuntimeInformation.FrameworkDescription,
                FfmpegAvailable = ffmpegAvailable,
                FfmpegVersion = ffmpegVersion,
                IncludeZipRegion = config.DiagnosticsIncludeZipRegion,
                ZipRegion = config.DefaultZipCode,
                ConfigSummary = DiagnosticsBundleBuilder.ConfigSummaryMap(summary),
                Health = DiagnosticsBundleBuilder.HealthMap(health),
                Crashes = crashes
            };
        }

        private static string PluginGuid()
        {
            try
            {
                return Plugin.Instance?.Id.ToString() ?? DiagnosticsBundleBuilder.PluginGuidDefault;
            }
            catch (Exception)
            {
                return DiagnosticsBundleBuilder.PluginGuidDefault;
            }
        }

        private static int CountCatalogSources(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return 0;
            }
            int n = 0;
            foreach (var part in raw.Split(new[] { ',', ';', ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Trim().Length > 0 && part.IndexOf('[') < 0 && part.IndexOf('{') < 0)
                {
                    n++;
                }
            }
            if (n == 0 && raw.IndexOf('[') >= 0)
            {
                // JSON array: count quoted tokens roughly without exposing ids.
                foreach (char ch in raw)
                {
                    if (ch == '"')
                    {
                        n++;
                    }
                }
                n = n / 2;
            }
            return n;
        }

        private static bool TryProbeFfmpeg(IMediaEncoder mediaEncoder, PluginConfiguration config, out string version)
        {
            version = string.Empty;
            string path = null;
            try
            {
                path = new EmbyFfmpegProber(mediaEncoder, null, config?.FfmpegPath, Plugin.Instance?.DebugLog).ResolveFfmpegPath();
            }
            catch (Exception)
            {
                path = null;
            }
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }
            try
            {
                if (!File.Exists(path) && path.IndexOf(Path.DirectorySeparatorChar) >= 0)
                {
                    return false;
                }
            }
            catch (Exception)
            {
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = path,
                    Arguments = "-hide_banner -version",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var process = Process.Start(psi))
                {
                    if (process == null)
                    {
                        return false;
                    }
                    string stdout = process.StandardOutput.ReadToEnd();
                    string stderr = process.StandardError.ReadToEnd();
                    if (!process.WaitForExit(4000))
                    {
                        try { process.Kill(); } catch (Exception) { }
                        return false;
                    }
                    string text = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
                    version = DiagnosticsBundleBuilder.StripPathFromVersion(FirstLine(text));
                    return process.ExitCode == 0 && !string.IsNullOrWhiteSpace(version);
                }
            }
            catch (Exception)
            {
                version = string.Empty;
                return false;
            }
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            int nl = text.IndexOfAny(new[] { '\r', '\n' });
            return nl < 0 ? text.Trim() : text.Substring(0, nl).Trim();
        }
    }
}
