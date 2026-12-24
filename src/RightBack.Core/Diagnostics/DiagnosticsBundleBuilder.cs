using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.Bridge;

namespace RightBack.Core.Diagnostics
{
    /// <summary>Builds the redacted diagnostics JSON bundle. Never includes file paths, secrets, titles or IPTV URLs.</summary>
    public static class DiagnosticsBundleBuilder
    {
        public const int SchemaVersion = 1;

        public const string PluginGuidDefault = "b7d484d4-4e2a-45b2-af81-be8376a07cee";

        public static string BuildJson(DiagnosticsBundleInput input)
        {
            input = input ?? new DiagnosticsBundleInput();
            bool includeZip = input.IncludeZipRegion;
            string zip = (input.ZipRegion ?? string.Empty).Trim();

            var root = new Fs42Json.Obj();
            root.Add("schemaVersion", SchemaVersion);
            root.Add("generatedUtc", FormatUtc(input.GeneratedUtc == default(DateTime) ? DateTime.UtcNow : input.GeneratedUtc));
            root.Add("pluginVersion", Safe(input.PluginVersion, includeZip, zip));
            root.Add("pluginGuid", string.IsNullOrWhiteSpace(input.PluginGuid) ? PluginGuidDefault : input.PluginGuid.Trim());
            root.Add("hostPlatform", Safe(input.HostPlatform, includeZip, zip));
            root.Add("embyServerVersion", Safe(input.ServerVersion, includeZip, zip));
            root.Add("os", Safe(input.OsDescription, includeZip, zip));
            root.Add("architecture", Safe(input.Architecture, includeZip, zip));
            root.Add("dotnetRuntime", Safe(input.Runtime, includeZip, zip));

            var ffmpeg = new Fs42Json.Obj();
            ffmpeg.Add("available", input.FfmpegAvailable);
            ffmpeg.Add("version", Safe(StripPathFromVersion(input.FfmpegVersion), includeZip, zip));
            root.Add("ffmpeg", ffmpeg);

            root.Add("configSummary", WriteMap(input.ConfigSummary, includeZip, zip));
            root.Add("health", WriteMap(input.Health, includeZip, zip));

            var crashes = new List<object>();
            if (input.Crashes != null)
            {
                foreach (var c in input.Crashes)
                {
                    if (c == null)
                    {
                        continue;
                    }
                    var o = new Fs42Json.Obj();
                    o.Add("timestampUtc", FormatUtc(c.TimestampUtc));
                    o.Add("component", DiagnosticsRedactor.SanitizeToken(c.Component, 64));
                    o.Add("exceptionType", DiagnosticsRedactor.SanitizeToken(c.ExceptionType, 120));
                    o.Add("message", DiagnosticsRedactor.RedactAndTrim(c.Message, 500, includeZip, includeZip ? null : zip));
                    o.Add("stackTrace", DiagnosticsRedactor.RedactAndTrim(c.StackTrace, 4000, includeZip, includeZip ? null : zip));
                    if (!string.IsNullOrEmpty(c.RoutePattern))
                    {
                        o.Add("routePattern", DiagnosticsRedactor.SanitizeToken(c.RoutePattern, 120));
                    }
                    crashes.Add(o);
                }
            }
            root.Add("crashes", crashes);
            root.Add("privacy", "Opt-in local diagnostics only. This bundle was built on the server after an administrator asked for it. Nothing is sent automatically.");
            root.Add("githubIssueUrl", DiagnosticsGitHubIssueUrlBuilder.Build(input, DownloadFileName(input.GeneratedUtc == default(DateTime) ? DateTime.UtcNow : input.GeneratedUtc)));
            return Fs42Json.Write(root);
        }

        public static Dictionary<string, object> ConfigSummaryMap(DiagnosticsConfigSummary s)
        {
            s = s ?? new DiagnosticsConfigSummary();
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            map["dryRunPreviewOnly"] = s.DryRunPreviewOnly;
            map["enableDebugEndpoints"] = s.EnableDebugEndpoints;
            map["enableDiagnosticsReporting"] = s.EnableDiagnosticsReporting;
            map["diagnosticsMaxCrashEntries"] = s.DiagnosticsMaxCrashEntries;
            map["diagnosticsIncludeZipRegion"] = s.DiagnosticsIncludeZipRegion;
            map["scanEpisodes"] = s.ScanEpisodes;
            map["scanMovies"] = s.ScanMovies;
            map["enableLiveTvChannels"] = s.EnableLiveTvChannels;
            map["liveTvMaxConcurrentStreams"] = s.LiveTvMaxConcurrentStreams;
            map["liveTvHardwareAccelMode"] = s.LiveTvHardwareAccelMode ?? string.Empty;
            map["liveTvEnableHardwareDecode"] = s.LiveTvEnableHardwareDecode;
            map["hdCrtResolutionMode"] = s.HdCrtResolutionMode ?? string.Empty;
            map["enableLocalWeather"] = s.EnableLocalWeather;
            map["enableWeatherChannel"] = s.EnableWeatherChannel;
            map["enableTvGuideChannel"] = s.EnableTvGuideChannel;
            map["enableClosedCaptions608"] = s.EnableClosedCaptions608;
            map["enableOvernightFillerConvert"] = s.EnableOvernightFillerConvert;
            map["fillerConvertDryRun"] = s.FillerConvertDryRun;
            map["fillerConvertProfile"] = s.FillerConvertProfile ?? string.Empty;
            map["enablePeriodicStreamHealthCheck"] = s.EnablePeriodicStreamHealthCheck;
            map["channelCount"] = s.ChannelCount;
            map["enabledCatalogSourceCount"] = s.EnabledCatalogSourceCount;
            map["hasCustomFfmpegPath"] = s.HasCustomFfmpegPath;
            map["hasZipConfigured"] = s.HasZipConfigured;
            if (s.DiagnosticsIncludeZipRegion && !string.IsNullOrWhiteSpace(s.ZipRegion))
            {
                map["zipRegion"] = s.ZipRegion.Trim();
            }
            return map;
        }

        public static Dictionary<string, object> HealthMap(DiagnosticsHealthCounters h)
        {
            h = h ?? new DiagnosticsHealthCounters();
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            map["channelCount"] = h.ChannelCount;
            map["enabledChannelCount"] = h.EnabledChannelCount;
            map["activeLiveStreams"] = h.ActiveLiveStreams;
            map["maxLiveStreams"] = h.MaxLiveStreams;
            map["overnightScanRunning"] = h.OvernightScanRunning;
            map["lastScanUtc"] = h.LastScanUtc ?? string.Empty;
            map["streamHealthOnline"] = h.StreamHealthOnline;
            map["streamHealthOffline"] = h.StreamHealthOffline;
            map["streamHealthUnknown"] = h.StreamHealthUnknown;
            map["crashEntryCount"] = h.CrashEntryCount;
            map["crashBufferCapacity"] = h.CrashBufferCapacity;
            return map;
        }

        public static string DownloadFileName(DateTime utc)
        {
            var t = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
            return "wbrb-diagnostics-" + t.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json";
        }

        /// <summary>Keeps the ffmpeg version token and drops any local path that a version probe might have included.</summary>
        public static string StripPathFromVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                return string.Empty;
            }
            string redacted = DiagnosticsRedactor.Redact(version.Trim());
            int nl = redacted.IndexOfAny(new[] { '\r', '\n' });
            if (nl >= 0)
            {
                redacted = redacted.Substring(0, nl);
            }
            return DiagnosticsRedactor.RedactAndTrim(redacted, 120);
        }

        private static Fs42Json.Obj WriteMap(Dictionary<string, object> map, bool includeZip, string zip)
        {
            var o = new Fs42Json.Obj();
            if (map == null)
            {
                return o;
            }
            foreach (var kv in map)
            {
                o.Add(kv.Key, Normalize(kv.Value, includeZip, zip));
            }
            return o;
        }

        private static object Normalize(object value, bool includeZip, string zip)
        {
            if (value == null)
            {
                return null;
            }
            if (value is bool || value is int || value is long)
            {
                return value;
            }
            if (value is double)
            {
                return value;
            }
            return Safe(Convert.ToString(value, CultureInfo.InvariantCulture), includeZip, zip);
        }

        private static string Safe(string value, bool includeZip, string zip)
        {
            return DiagnosticsRedactor.Redact(value ?? string.Empty, includeZip, includeZip ? null : zip);
        }

        private static string FormatUtc(DateTime value)
        {
            var utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
            return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }
    }
}
