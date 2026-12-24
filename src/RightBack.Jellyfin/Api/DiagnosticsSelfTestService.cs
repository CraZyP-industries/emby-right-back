using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.MediaEncoding;
using global::Jellyfin.Data.Enums;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Jellyfin.Detection;
using RightBack.Jellyfin.Filler;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Api
{
    // Admin only, and also gated by EnableDebugEndpoints exactly like /RightBack/Debug/* (403 when it is off).
    [Route("/RightBack/Diagnostics/SelfTest", "POST", Summary = "Run seven fast, read-only self tests inside Emby's process (admin, needs EnableDebugEndpoints)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackDiagnosticsSelfTest
    {
    }

    [Route("/RightBack/Diagnostics/BreakAudit", "GET", Summary = "v1.8.0: Run the break-pacing and dead-air audit across all enabled virtual channels (admin).")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackDiagnosticsBreakAudit
    {
    }

    public class DebugErrorResponse
    {
        public string Error { get; set; }
    }

    /// <summary>v1.6.1: server-side self test. Nothing is changed except one short-lived temp file in the FieldStation42 folder (removed right away).</summary>
    public class DiagnosticsSelfTestService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly IChapterManager _itemRepository;

        public HostCall Call { get; set; }

        public DiagnosticsSelfTestService(ILibraryManager libraryManager, IMediaEncoder mediaEncoder, IChapterManager itemRepository)
        {
            _libraryManager = libraryManager;
            _mediaEncoder = mediaEncoder;
            _itemRepository = itemRepository;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Post(PostRightBackDiagnosticsSelfTest request)
        {
            var config = Config;
            if (!config.EnableDebugEndpoints)
            {
                Plugin.Instance?.DebugLog.Warn("debug", "SelfTest called while EnableDebugEndpoints is false");
                if (Call?.Response != null)
                {
                    Call.Response.StatusCode = 403;
                }
                return new DebugErrorResponse { Error = "RightBack debug endpoints are disabled (EnableDebugEndpoints = false)." };
            }

            var checks = new List<KeyValuePair<string, Func<SelfTestOutcome>>>
            {
                Check(SelfTestNames.HardwareAccelProbe, () => HardwareAccel(config)),
                Check(SelfTestNames.FfmpegFiltergraphDryRun, () => FfmpegDryRun(config)),
                Check(SelfTestNames.CollectionsAndPlaylistsLoader, () => CollectionsAndPlaylists(config)),
                Check(SelfTestNames.FillerIndexHealth, FillerIndex),
                Check(SelfTestNames.FieldStation42MountAccess, () => Fs42Mount(config)),
                Check(SelfTestNames.ChannelsAndStreams, () => ChannelsAndStreams(config)),
                Check(SelfTestNames.BreakPacingAudit, () => BuildBreakAuditReport(config).ToSelfTestOutcome())
            };
            var version = typeof(Plugin).Assembly.GetName().Version.ToString();
            var report = SelfTestRunner.Run(checks, version, DateTime.UtcNow);
            Plugin.Instance?.DebugLog.Info("debug", "SelfTest: pass=" + report.PassedCount + " warn=" + report.WarningCount + " fail=" + report.FailedCount + " in " + report.DurationMs + " ms");
            return new StreamingHttpResult(report.ToJson(), "application/json; charset=utf-8");
        }

        public object Get(GetRightBackDiagnosticsBreakAudit request)
        {
            var report = BuildBreakAuditReport(Config);
            return new StreamingHttpResult(report.ToJson(), "application/json; charset=utf-8");
        }

        private BreakAuditReport BuildBreakAuditReport(PluginConfiguration config)
        {
            var channels = LiveTvScheduleSource.Channels(config);
            var source = new LiveTvScheduleSource(_libraryManager, _itemRepository);
            var fillerPools = JellyfinFillerIndexService.Instance.GetPools(_libraryManager);
            var options = BreakAuditOptions.Default;
            var schedulerOptions = LiveTvScheduleSource.BuildOptions(config);
            var inputs = new List<BreakAuditChannelInput>();

            foreach (var c in channels)
            {
                if (c == null || !c.Enabled) continue;
                var items = source.LoadContent(c, config);
                BreakPacingAuditor.AnalyzeProgramBreaks(
                    items,
                    options.MaxUnbrokenMinutes,
                    out int scanned,
                    out int unscanned,
                    out int longUnbroken,
                    out double longestMinutes);

                var fillerIndex = fillerPools.For(c);
                int? decade = c.DecadeValue;
                string alias = c.StationAlias;
                int commercials = fillerIndex.FindClips(alias, FillerKind.Commercial, decade).Count;
                if (commercials == 0 && (!string.IsNullOrEmpty(alias) || decade.HasValue))
                {
                    commercials = fillerIndex.FindClips(null, FillerKind.Commercial, null).Count;
                }
                int bumpers = fillerIndex.FindClips(alias, FillerKind.Bump, decade).Count
                    + fillerIndex.FindClips(alias, FillerKind.PreBump, decade).Count
                    + fillerIndex.FindClips(alias, FillerKind.PostBump, decade).Count;
                if (bumpers == 0 && (!string.IsNullOrEmpty(alias) || decade.HasValue))
                {
                    bumpers = fillerIndex.FindClips(null, FillerKind.Bump, null).Count
                        + fillerIndex.FindClips(null, FillerKind.PreBump, null).Count
                        + fillerIndex.FindClips(null, FillerKind.PostBump, null).Count;
                }
                int idents = fillerIndex.FindClips(alias, FillerKind.StationId, decade).Count;
                int signOffs = fillerIndex.FindClips(alias, FillerKind.SignOff, decade).Count
                    + fillerIndex.FindClips(alias, FillerKind.OffAir, decade).Count;
                if (signOffs == 0 && (!string.IsNullOrEmpty(alias) || decade.HasValue))
                {
                    signOffs = fillerIndex.FindClips(null, FillerKind.SignOff, null).Count
                        + fillerIndex.FindClips(null, FillerKind.OffAir, null).Count;
                }

                inputs.Add(new BreakAuditChannelInput
                {
                    ChannelId = c.Id,
                    ChannelNumber = c.Number,
                    ChannelName = c.Name,
                    Enabled = c.Enabled,
                    ProgramCount = items.Count,
                    ScannedProgramCount = scanned,
                    UnscannedProgramCount = unscanned,
                    LongUnbrokenCount = longUnbroken,
                    LongestUnbrokenMinutes = longestMinutes,
                    HasFallbackBreaks = schedulerOptions.ResolveFallbackIntervalMinutes(c) > 0,
                    CommercialPoolCount = commercials,
                    BumperPoolCount = bumpers,
                    IdentPoolCount = idents,
                    SignOffPoolCount = signOffs,
                    HasSignOffWindow = c.HasSignOffWindow,
                    MaxScheduleGapMinutes = 0,
                    EmptyFillerPools = fillerPools.EmptyPools(c)
                });
            }

            return BreakPacingAuditor.Audit(inputs, options, DateTime.UtcNow);
        }

        private static KeyValuePair<string, Func<SelfTestOutcome>> Check(string name, Func<SelfTestOutcome> run)
        {
            return new KeyValuePair<string, Func<SelfTestOutcome>>(name, run);
        }

        private string FfmpegPath(PluginConfiguration config)
        {
            return new JellyfinFfmpegProber(_mediaEncoder, null, config.FfmpegPath, Plugin.Instance?.DebugLog).ResolveFfmpegPath();
        }

        private SelfTestOutcome HardwareAccel(PluginConfiguration config)
        {
            var ffmpeg = FfmpegPath(config);
            var caps = HardwareAccelProbe.Shared.Probe(ffmpeg, config.LiveTvVaapiDevicePath, false);
            var mode = HardwareAccelPlanner.ParseMode(config.LiveTvHardwareAccelMode);
            var resolved = HardwareAccelPlanner.Resolve(mode, caps);
            return SelfTestRules.EvaluateHardwareAccel(
                HardwareAccelPlanner.FormatMode(resolved.ConfiguredMode),
                HardwareAccelPlanner.FormatMode(resolved.EffectiveMode),
                resolved.FellBackToSoftware,
                ffmpeg,
                caps.HasVaapiDevice,
                caps.HasNvidiaDevice,
                caps.DetectedEncoders);
        }

        private SelfTestOutcome FfmpegDryRun(PluginConfiguration config)
        {
            var ffmpeg = FfmpegPath(config);
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = SelfTestRules.FfmpegDryRunArguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            var stderr = new StringBuilder();
            var sw = Stopwatch.StartNew();
            Process process;
            try
            {
                process = Process.Start(psi);
            }
            catch (Exception ex)
            {
                return SelfTestRules.EvaluateFfmpegDryRun(ffmpeg, false, false, -1, ex.Message, sw.ElapsedMilliseconds, 0);
            }
            if (process == null)
            {
                return SelfTestRules.EvaluateFfmpegDryRun(ffmpeg, false, false, -1, "Process.Start returned null.", sw.ElapsedMilliseconds, 0);
            }
            using (process)
            {
                process.ErrorDataReceived += (s, e) => { if (e.Data != null) { lock (stderr) { stderr.AppendLine(e.Data); } } };
                process.OutputDataReceived += (s, e) => { };
                process.BeginErrorReadLine();
                process.BeginOutputReadLine();
                bool exited = process.WaitForExit(SelfTestRules.FfmpegDryRunTimeoutMs);
                if (!exited)
                {
                    try { process.Kill(); } catch (Exception) { }
                    try { process.WaitForExit(1000); } catch (Exception) { }
                }
                else
                {
                    process.WaitForExit();
                }
                sw.Stop();
                string text;
                lock (stderr) { text = stderr.ToString(); }
                return SelfTestRules.EvaluateFfmpegDryRun(ffmpeg, true, !exited, exited ? process.ExitCode : -1, text, sw.ElapsedMilliseconds, 0);
            }
        }

        private SelfTestOutcome CollectionsAndPlaylists(PluginConfiguration config)
        {
            // Same query the v1.6.0 channel sources use (LiveTvScheduleSource.LoadSourceMembership), counts only.
            var containers = _libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                IncludeItemTypes = new[] { BaseItemKind.BoxSet, BaseItemKind.Playlist }
            });
            var collections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var playlists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int collectionCount = 0;
            int playlistCount = 0;
            foreach (var c in containers)
            {
                if (c == null)
                {
                    continue;
                }
                bool isPlaylist = string.Equals(c.GetType().Name, "Playlist", StringComparison.Ordinal);
                if (isPlaylist) { playlistCount++; } else { collectionCount++; }
                if (!string.IsNullOrWhiteSpace(c.Name))
                {
                    (isPlaylist ? playlists : collections).Add(c.Name.Trim());
                }
            }
            var missingC = new List<string>();
            var missingP = new List<string>();
            int withSources = 0;
            foreach (var channel in LiveTvScheduleSource.Channels(config))
            {
                bool any = false;
                foreach (var n in channel.CollectionNames ?? new List<string>())
                {
                    any = true;
                    if (!string.IsNullOrWhiteSpace(n) && !collections.Contains(n.Trim()) && !missingC.Contains(n.Trim())) { missingC.Add(n.Trim()); }
                }
                foreach (var n in channel.PlaylistNames ?? new List<string>())
                {
                    any = true;
                    if (!string.IsNullOrWhiteSpace(n) && !playlists.Contains(n.Trim()) && !missingP.Contains(n.Trim())) { missingP.Add(n.Trim()); }
                }
                if (any) { withSources++; }
            }
            return SelfTestRules.EvaluateCollectionsAndPlaylists(collectionCount, playlistCount, missingC, missingP, withSources);
        }

        private SelfTestOutcome FillerIndex()
        {
            var svc = JellyfinFillerIndexService.Instance;
            var index = svc.GetIndex(_libraryManager, false, false);
            var summary = index.GetSummary();
            int Of(params string[] keys)
            {
                int n = 0;
                foreach (var k in keys)
                {
                    int v;
                    if (summary.ByType.TryGetValue(k, out v)) { n += v; }
                }
                return n;
            }
            return SelfTestRules.EvaluateFillerIndex(
                summary.Total,
                Of("commercial"),
                Of("bump", "prebump", "postbump"),
                Of("stationid"),
                Of("signoff", "offair"),
                svc.LastStatus);
        }

        private static SelfTestOutcome Fs42Mount(PluginConfiguration config)
        {
            var path = (config.Fs42ConfDirectory ?? string.Empty).Trim();
            if (path.Length == 0)
            {
                return SelfTestRules.EvaluateFs42Mount(path, false, false, null);
            }
            bool exists = Directory.Exists(path);
            if (!exists)
            {
                return SelfTestRules.EvaluateFs42Mount(path, false, false, null);
            }
            string testFile = Path.Combine(path, ".wbrb-selftest-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool ok = false;
            string error = null;
            try
            {
                File.WriteAllText(testFile, "wbrb selftest");
                ok = File.Exists(testFile);
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                try
                {
                    if (File.Exists(testFile))
                    {
                        File.Delete(testFile);
                    }
                }
                catch (Exception)
                {
                }
            }
            return SelfTestRules.EvaluateFs42Mount(path, true, ok, error);
        }

        private static SelfTestOutcome ChannelsAndStreams(PluginConfiguration config)
        {
            var channels = LiveTvScheduleSource.Channels(config);
            int dayparts = 0;
            foreach (var c in channels)
            {
                dayparts += c.Dayparts?.Count ?? 0;
            }
            return SelfTestRules.EvaluateChannelsAndStreams(
                channels.Count,
                dayparts,
                HolidayPresets.Classic().Count,
                HolidayOverrideStore.Parse(config.HolidayOverridesJson).Count,
                LiveTvStreamLimiter.Active,
                Math.Max(1, config.LiveTvMaxConcurrentStreams));
        }
    }
}
