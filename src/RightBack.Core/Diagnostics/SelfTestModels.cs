using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using RightBack.Core.Bridge;

namespace RightBack.Core.Diagnostics
{
    /// <summary>Status strings used by the v1.6.1 server-side self test.</summary>
    public static class SelfTestStatus
    {
        public const string Pass = "pass";
        public const string Warn = "warn";
        public const string Fail = "fail";
    }

    /// <summary>Names of the six built-in self test checks, in run order.</summary>
    public static class SelfTestNames
    {
        public const string HardwareAccelProbe = "HardwareAccelProbe";
        public const string FfmpegFiltergraphDryRun = "FfmpegFiltergraphDryRun";
        public const string CollectionsAndPlaylistsLoader = "CollectionsAndPlaylistsLoader";
        public const string FillerIndexHealth = "FillerIndexHealth";
        public const string FieldStation42MountAccess = "FieldStation42MountAccess";
        public const string ChannelsAndStreams = "ChannelsAndStreams";
        public const string BreakPacingAudit = "BreakPacingAudit";

        public static readonly string[] All =
        {
            HardwareAccelProbe, FfmpegFiltergraphDryRun, CollectionsAndPlaylistsLoader,
            FillerIndexHealth, FieldStation42MountAccess, ChannelsAndStreams, BreakPacingAudit
        };
    }

    /// <summary>What one check decided, before the runner adds its name and timing.</summary>
    public sealed class SelfTestOutcome
    {
        public string Status { get; set; } = SelfTestStatus.Pass;
        public string Message { get; set; } = string.Empty;
        public Dictionary<string, object> Details { get; set; } = new Dictionary<string, object>();

        public static SelfTestOutcome Pass(string message, Dictionary<string, object> details = null)
        {
            return Make(SelfTestStatus.Pass, message, details);
        }

        public static SelfTestOutcome Warn(string message, Dictionary<string, object> details = null)
        {
            return Make(SelfTestStatus.Warn, message, details);
        }

        public static SelfTestOutcome Fail(string message, Dictionary<string, object> details = null)
        {
            return Make(SelfTestStatus.Fail, message, details);
        }

        private static SelfTestOutcome Make(string status, string message, Dictionary<string, object> details)
        {
            return new SelfTestOutcome { Status = status, Message = message ?? string.Empty, Details = details ?? new Dictionary<string, object>() };
        }
    }

    /// <summary>One finished self test check.</summary>
    public sealed class SelfTestCheck
    {
        public string Name { get; set; }

        /// <summary>"pass", "warn" or "fail".</summary>
        public string Status { get; set; } = SelfTestStatus.Pass;

        public long DurationMs { get; set; }
        public string Message { get; set; } = string.Empty;
        public Dictionary<string, object> Details { get; set; } = new Dictionary<string, object>();
    }

    /// <summary>The whole self test result. Warnings never fail the run; only a failed check does.</summary>
    public sealed class SelfTestReport
    {
        public bool OverallPass { get; set; }
        public int PassedCount { get; set; }
        public int WarningCount { get; set; }
        public int FailedCount { get; set; }
        public long DurationMs { get; set; }
        public string PluginVersion { get; set; }
        public DateTime ServerTimeUtc { get; set; }
        public List<SelfTestCheck> Checks { get; set; } = new List<SelfTestCheck>();

        /// <summary>Counts the checks. OverallPass is true when no check failed (warnings are allowed).</summary>
        public static SelfTestReport Build(IEnumerable<SelfTestCheck> checks, string pluginVersion, DateTime serverTimeUtc, long durationMs)
        {
            var list = (checks ?? Enumerable.Empty<SelfTestCheck>()).Where(c => c != null).ToList();
            var report = new SelfTestReport
            {
                PluginVersion = pluginVersion ?? string.Empty,
                ServerTimeUtc = serverTimeUtc.Kind == DateTimeKind.Utc ? serverTimeUtc : serverTimeUtc.ToUniversalTime(),
                DurationMs = Math.Max(0, durationMs),
                Checks = list
            };
            foreach (var c in list)
            {
                switch ((c.Status ?? string.Empty).ToLowerInvariant())
                {
                    case SelfTestStatus.Pass: report.PassedCount++; break;
                    case SelfTestStatus.Warn: report.WarningCount++; break;
                    default: report.FailedCount++; break;
                }
            }
            report.OverallPass = report.FailedCount == 0;
            return report;
        }

        /// <summary>camelCase JSON: overallPass, passedCount, warningCount, failedCount, durationMs, pluginVersion, serverTimeUtc, checks[].</summary>
        public string ToJson()
        {
            var root = new Fs42Json.Obj();
            root.Add("overallPass", OverallPass);
            root.Add("passedCount", PassedCount);
            root.Add("warningCount", WarningCount);
            root.Add("failedCount", FailedCount);
            root.Add("durationMs", Num(DurationMs));
            root.Add("pluginVersion", PluginVersion);
            root.Add("serverTimeUtc", ServerTimeUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            var list = new List<object>();
            foreach (var c in Checks)
            {
                var o = new Fs42Json.Obj();
                o.Add("name", c.Name);
                o.Add("status", c.Status);
                o.Add("durationMs", Num(c.DurationMs));
                o.Add("message", c.Message);
                var d = new Fs42Json.Obj();
                if (c.Details != null)
                {
                    foreach (var kv in c.Details)
                    {
                        d.Add(kv.Key, Normalize(kv.Value));
                    }
                }
                o.Add("details", d);
                list.Add(o);
            }
            root.Add("checks", list);
            return Fs42Json.Write(root);
        }

        private static object Num(long value)
        {
            return value >= int.MinValue && value <= int.MaxValue ? (object)(int)value : (double)value;
        }

        private static object Normalize(object value)
        {
            if (value is long) { return Num((long)value); }
            if (value is float) { return (double)(float)value; }
            if (value is DateTime) { return ((DateTime)value).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture); }
            var strings = value as IEnumerable<string>;
            if (strings != null)
            {
                return Fs42Json.StringList(strings);
            }
            return value;
        }
    }

    /// <summary>Runs named checks one by one, times them and turns an exception into a failed check.</summary>
    public static class SelfTestRunner
    {
        public static SelfTestReport Run(IEnumerable<KeyValuePair<string, Func<SelfTestOutcome>>> checks, string pluginVersion, DateTime serverTimeUtc)
        {
            var total = Stopwatch.StartNew();
            var done = new List<SelfTestCheck>();
            foreach (var entry in checks ?? Enumerable.Empty<KeyValuePair<string, Func<SelfTestOutcome>>>())
            {
                var sw = Stopwatch.StartNew();
                SelfTestOutcome outcome;
                try
                {
                    outcome = entry.Value() ?? SelfTestOutcome.Fail("The check returned no result.");
                }
                catch (Exception ex)
                {
                    outcome = SelfTestOutcome.Fail(ex.GetType().Name + ": " + ex.Message);
                }
                sw.Stop();
                done.Add(new SelfTestCheck
                {
                    Name = entry.Key,
                    Status = outcome.Status,
                    DurationMs = sw.ElapsedMilliseconds,
                    Message = outcome.Message,
                    Details = outcome.Details
                });
            }
            total.Stop();
            return SelfTestReport.Build(done, pluginVersion, serverTimeUtc, total.ElapsedMilliseconds);
        }
    }

    /// <summary>Host-free pass / warn / fail decisions for each self test check. The Emby host gathers the facts and these decide.</summary>
    public static class SelfTestRules
    {
        public const int FfmpegDryRunTimeoutMs = 3000;

        /// <summary>The exact ffmpeg arguments of the null-output dry run (no file is ever written).</summary>
        public const string FfmpegDryRunArguments =
            "-hide_banner -loglevel error -f lavfi -i testsrc=duration=0.2:size=640x360:rate=25 -vf scale=640:360 -c:v libx264 -preset ultrafast -f null -";

        public static SelfTestOutcome EvaluateHardwareAccel(string configuredMode, string effectiveMode, bool fellBackToSoftware, string ffmpegPath,
            bool hasVaapiDevice, bool hasNvidiaDevice, IEnumerable<string> detectedEncoders)
        {
            var encoders = (detectedEncoders ?? Enumerable.Empty<string>()).ToList();
            var d = new Dictionary<string, object>
            {
                { "ConfiguredMode", configuredMode },
                { "EffectiveMode", effectiveMode },
                { "FellBackToSoftware", fellBackToSoftware },
                { "FfmpegPath", ffmpegPath },
                { "HasVaapiDevice", hasVaapiDevice },
                { "HasNvidiaDevice", hasNvidiaDevice },
                { "DetectedEncoders", encoders }
            };
            if (string.IsNullOrWhiteSpace(ffmpegPath))
            {
                return SelfTestOutcome.Fail("No ffmpeg path could be resolved.", d);
            }
            if (string.IsNullOrWhiteSpace(effectiveMode))
            {
                return SelfTestOutcome.Fail("The probe returned no effective mode.", d);
            }
            bool wantedHardware = !string.Equals(configuredMode, "Auto", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(configuredMode, "Software", StringComparison.OrdinalIgnoreCase);
            if (wantedHardware && fellBackToSoftware)
            {
                return SelfTestOutcome.Warn("Configured " + configuredMode + " but fell back to " + effectiveMode + ".", d);
            }
            return SelfTestOutcome.Pass("Configured " + configuredMode + ", running " + effectiveMode + ".", d);
        }

        public static SelfTestOutcome EvaluateFfmpegDryRun(string ffmpegPath, bool started, bool timedOut, int exitCode, string stderr, long elapsedMs, int filesWritten)
        {
            var err = (stderr ?? string.Empty).Trim();
            if (err.Length > 300)
            {
                err = err.Substring(0, 300);
            }
            var d = new Dictionary<string, object>
            {
                { "FfmpegPath", ffmpegPath },
                { "Arguments", FfmpegDryRunArguments },
                { "ExitCode", started && !timedOut ? (object)exitCode : null },
                { "TimedOut", timedOut },
                { "ElapsedMs", elapsedMs },
                { "FilesWritten", filesWritten },
                { "Encoder", "libx264" }
            };
            if (!started)
            {
                return SelfTestOutcome.Fail("ffmpeg could not be started: " + err, d);
            }
            if (timedOut)
            {
                return SelfTestOutcome.Warn("ffmpeg did not finish within " + (FfmpegDryRunTimeoutMs / 1000) + " s (server may be busy).", d);
            }
            if (exitCode != 0)
            {
                d["Stderr"] = err;
                return SelfTestOutcome.Fail("ffmpeg exited with code " + exitCode.ToString(CultureInfo.InvariantCulture) + ": " + err, d);
            }
            if (filesWritten != 0)
            {
                return SelfTestOutcome.Fail("The dry run wrote " + filesWritten + " file(s); it should write none.", d);
            }
            return SelfTestOutcome.Pass("ffmpeg encoded H.264 (libx264) to the null output in " + elapsedMs.ToString(CultureInfo.InvariantCulture) + " ms, 0 files written.", d);
        }

        public static SelfTestOutcome EvaluateCollectionsAndPlaylists(int collectionCount, int playlistCount, IEnumerable<string> missingCollectionNames, IEnumerable<string> missingPlaylistNames, int channelsUsingSources)
        {
            var missingC = (missingCollectionNames ?? Enumerable.Empty<string>()).ToList();
            var missingP = (missingPlaylistNames ?? Enumerable.Empty<string>()).ToList();
            var d = new Dictionary<string, object>
            {
                { "CollectionCount", collectionCount },
                { "PlaylistCount", playlistCount },
                { "ChannelsUsingSources", channelsUsingSources },
                { "MissingCollections", missingC },
                { "MissingPlaylists", missingP }
            };
            string counts = collectionCount + " collection(s), " + playlistCount + " playlist(s)";
            if (missingC.Count + missingP.Count > 0)
            {
                return SelfTestOutcome.Warn("Query ran cleanly (" + counts + ") but " + (missingC.Count + missingP.Count) + " channel source name(s) were not found.", d);
            }
            return SelfTestOutcome.Pass("Query ran cleanly: " + counts + ".", d);
        }

        public static SelfTestOutcome EvaluateFillerIndex(int total, int commercials, int bumpers, int idents, int signOffs, string indexStatus)
        {
            var d = new Dictionary<string, object>
            {
                { "Commercials", commercials },
                { "Bumpers", bumpers },
                { "Idents", idents },
                { "SignOffs", signOffs },
                { "Total", total },
                { "IndexStatus", indexStatus }
            };
            if (total <= 0)
            {
                return SelfTestOutcome.Warn("The filler index is empty. Breaks fall back to no filler.", d);
            }
            if (commercials <= 0)
            {
                return SelfTestOutcome.Warn(total + " clip(s) indexed but no commercials.", d);
            }
            return SelfTestOutcome.Pass("Filler index healthy: " + commercials + " commercial(s), " + bumpers + " bumper(s), " + idents + " ident(s), " + signOffs + " sign-off(s), " + total + " total.", d);
        }

        public static SelfTestOutcome EvaluateFs42Mount(string configuredPath, bool directoryExists, bool writeOk, string error)
        {
            var d = new Dictionary<string, object>
            {
                { "Path", configuredPath ?? string.Empty },
                { "DirectoryExists", directoryExists },
                { "WriteTestPassed", writeOk }
            };
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                return SelfTestOutcome.Warn("Not configured", d);
            }
            if (!directoryExists)
            {
                return SelfTestOutcome.Fail("The FieldStation42 folder does not exist: " + configuredPath, d);
            }
            if (!writeOk)
            {
                d["Error"] = error;
                return SelfTestOutcome.Fail("The FieldStation42 folder is not writable: " + (error ?? "unknown error"), d);
            }
            return SelfTestOutcome.Pass("Folder exists and a temporary test file could be written and removed.", d);
        }

        public static SelfTestOutcome EvaluateChannelsAndStreams(int channelCount, int daypartCount, int holidayPresetCount, int holidayRuleCount, int activeStreams, int maxStreams)
        {
            var d = new Dictionary<string, object>
            {
                { "ChannelCount", channelCount },
                { "DaypartCount", daypartCount },
                { "HolidayPresetCount", holidayPresetCount },
                { "GlobalHolidayRuleCount", holidayRuleCount },
                { "ActiveStreams", activeStreams },
                { "MaxConcurrentStreams", maxStreams }
            };
            if (activeStreams > maxStreams)
            {
                return SelfTestOutcome.Fail("Active streams (" + activeStreams + ") exceed the limit (" + maxStreams + ").", d);
            }
            if (channelCount <= 0)
            {
                return SelfTestOutcome.Warn("No virtual channels are configured.", d);
            }
            if (activeStreams >= maxStreams)
            {
                return SelfTestOutcome.Warn(channelCount + " channel(s); all " + maxStreams + " stream slot(s) are in use.", d);
            }
            return SelfTestOutcome.Pass(channelCount + " channel(s), " + daypartCount + " daypart(s), " + holidayPresetCount + " holiday preset(s), " + activeStreams + "/" + maxStreams + " stream(s) active.", d);
        }
    }
}
