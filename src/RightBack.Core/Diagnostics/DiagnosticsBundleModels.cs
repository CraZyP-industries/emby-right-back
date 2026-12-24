using System;
using System.Collections.Generic;

namespace RightBack.Core.Diagnostics
{
    /// <summary>Host-supplied values used to build a redacted diagnostics bundle. Paths, secrets and titles must already be omitted.</summary>
    public sealed class DiagnosticsBundleInput
    {
        public DateTime GeneratedUtc { get; set; }

        public string PluginVersion { get; set; }

        public string PluginGuid { get; set; }

        public string HostPlatform { get; set; }

        public string ServerVersion { get; set; }

        public string OsDescription { get; set; }

        public string Architecture { get; set; }

        public string Runtime { get; set; }

        public bool FfmpegAvailable { get; set; }

        public string FfmpegVersion { get; set; }

        public bool IncludeZipRegion { get; set; }

        public string ZipRegion { get; set; }

        public Dictionary<string, object> ConfigSummary { get; set; }

        public Dictionary<string, object> Health { get; set; }

        public IReadOnlyList<DiagnosticsCrashEntry> Crashes { get; set; }
    }

    /// <summary>Sanitized plugin settings: booleans, enums and counts only.</summary>
    public sealed class DiagnosticsConfigSummary
    {
        public bool DryRunPreviewOnly { get; set; }
        public bool EnableDebugEndpoints { get; set; }
        public bool EnableDiagnosticsReporting { get; set; }
        public int DiagnosticsMaxCrashEntries { get; set; }
        public bool DiagnosticsIncludeZipRegion { get; set; }
        public bool ScanEpisodes { get; set; }
        public bool ScanMovies { get; set; }
        public bool EnableLiveTvChannels { get; set; }
        public int LiveTvMaxConcurrentStreams { get; set; }
        public string LiveTvHardwareAccelMode { get; set; }
        public bool LiveTvEnableHardwareDecode { get; set; }
        public string HdCrtResolutionMode { get; set; }
        public bool EnableLocalWeather { get; set; }
        public bool EnableWeatherChannel { get; set; }
        public bool EnableTvGuideChannel { get; set; }
        public bool EnableClosedCaptions608 { get; set; }
        public bool EnableOvernightFillerConvert { get; set; }
        public bool FillerConvertDryRun { get; set; }
        public string FillerConvertProfile { get; set; }
        public bool EnablePeriodicStreamHealthCheck { get; set; }
        public int ChannelCount { get; set; }
        public int EnabledCatalogSourceCount { get; set; }
        public bool HasCustomFfmpegPath { get; set; }
        public bool HasZipConfigured { get; set; }
        public string ZipRegion { get; set; }
    }

    /// <summary>Channel, tuner and scanner counters. No titles, URLs or file paths.</summary>
    public sealed class DiagnosticsHealthCounters
    {
        public int ChannelCount { get; set; }
        public int EnabledChannelCount { get; set; }
        public int ActiveLiveStreams { get; set; }
        public int MaxLiveStreams { get; set; }
        public bool OvernightScanRunning { get; set; }
        public string LastScanUtc { get; set; }
        public int StreamHealthOnline { get; set; }
        public int StreamHealthOffline { get; set; }
        public int StreamHealthUnknown { get; set; }
        public int CrashEntryCount { get; set; }
        public int CrashBufferCapacity { get; set; }
    }
}
