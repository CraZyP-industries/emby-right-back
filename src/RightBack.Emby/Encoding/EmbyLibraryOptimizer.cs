using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Encoding
{
    public sealed class LibraryOptimizeRunResult
    {
        public bool DryRun { get; set; }

        public bool ConversionEnabled { get; set; }

        public int AuditedFiles { get; set; }

        public int FlaggedFiles { get; set; }

        public int Considered { get; set; }

        public int DryRunPlanned { get; set; }

        public int Converted { get; set; }

        public int FailedKeptOriginal { get; set; }

        /// <summary>Flagged files left out because they failed on several earlier runs.</summary>
        public int SkippedKnownFailures { get; set; }

        public int PausedForPlayback { get; set; }

        /// <summary>Why the run ended before the nightly limit, or null.</summary>
        public string StoppedEarly { get; set; }

        public int ExpiredBackupsDeleted { get; set; }

        public long ReclaimedBackupBytes { get; set; }

        public string Summary { get; set; }
    }

    /// <summary>
    /// Audits admin-selected Emby libraries for legacy codecs and bloated H.264, and optionally
    /// converts flagged files at low priority while pausing for any active playback or plugin live stream.
    /// Always skips the Filler library.
    /// </summary>
    public sealed class EmbyLibraryOptimizer
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaSourceManager _mediaSources;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISessionManager _sessionManager;
        private readonly Plugin _plugin;
        private readonly PluginConfiguration _config;
        private readonly RollingDebugLog _log;
        private readonly EmbyFfprobeRunner _ffprobe;

        public EmbyLibraryOptimizer(
            ILibraryManager libraryManager,
            IMediaSourceManager mediaSources,
            IMediaEncoder mediaEncoder,
            ISessionManager sessionManager)
        {
            _libraryManager = libraryManager;
            _mediaSources = mediaSources;
            _mediaEncoder = mediaEncoder;
            _sessionManager = sessionManager;
            _plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            _config = _plugin.Configuration ?? new PluginConfiguration();
            _log = _plugin.DebugLog;
            _ffprobe = new EmbyFfprobeRunner(mediaEncoder, _config, _log);
        }

        private TimeSpan ProbeTimeout => TimeSpan.FromMinutes(2);

        // The keyframe check reads the whole converted file, which is slow on a network share.
        private static readonly TimeSpan KeyframeProbeTimeout = TimeSpan.FromMinutes(20);

        /// <summary>Longest wait for playback to end, per wait and per paused encode, before the run ends for the night.</summary>
        private static readonly TimeSpan MaxPlaybackWait = TimeSpan.FromHours(6);

        private const int MaxEncodeRestarts = 3;

        /// <summary>Grows with the length of the film: a long film on two threads needs more than a fixed limit. Paused time does not count.</summary>
        private TimeSpan ConvertTimeout(double durationSeconds)
        {
            return TimeSpan.FromMinutes(Math.Max(Math.Max(15, _config.PerItemTimeoutMinutes * 3), durationSeconds / 60.0 * 6));
        }

        /// <summary>
        /// True when any Emby playback session or any plugin virtual Live TV stream is active, or when Emby's sessions cannot be read.
        /// </summary>
        public bool IsAnyoneWatching()
        {
            string error;
            var watching = LibraryOptimizerPlayback.IsAnyoneWatching(
                LiveTvStreamLimiter.Active,
                () => _sessionManager?.Sessions?.Select(x => x != null && x.NowPlayingItem != null),
                out error);
            if (error != null && !_sessionErrorLogged)
            {
                _log?.Warn("library-optimizer", "Could not read Emby sessions (" + error + "); treating this as someone watching.");
            }
            _sessionErrorLogged = error != null;
            return watching;
        }

        private bool _sessionErrorLogged;

        /// <summary>Waits until nobody is watching. Returns false when that takes longer than MaxPlaybackWait.</summary>
        private async Task<bool> WaitUntilIdleAsync(LibraryOptimizeRunResult run, CancellationToken ct)
        {
            if (!IsAnyoneWatching())
            {
                return true;
            }
            run.PausedForPlayback++;
            _log?.Info("library-optimizer", "Pausing Library Optimizer while playback or live stream is active.");
            var waited = Stopwatch.StartNew();
            do
            {
                if (waited.Elapsed >= MaxPlaybackWait)
                {
                    return false;
                }
                await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            }
            while (IsAnyoneWatching());
            return true;
        }

        /// <summary>Read-only audit of the selected libraries. Never modifies any file.</summary>
        public Task<LibraryAuditReport> AuditLibrariesAsync(IEnumerable<string> selectedLibraries, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            var targetCodec = LibraryOptimizerAuditor.ParseVideoCodec(_config.LibraryOptimizerVideoCodec);
            var report = new LibraryAuditReport
            {
                GeneratedAtUtc = DateTime.UtcNow,
                TargetVideoCodec = LibraryOptimizerAuditor.FormatVideoCodec(targetCodec)
            };

            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedLibraries != null)
            {
                foreach (var name in selectedLibraries)
                {
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        wanted.Add(name.Trim());
                    }
                }
            }

            if (wanted.Count == 0)
            {
                report.Message = "No libraries selected for Library Optimizer.";
                sw.Stop();
                report.ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 3);
                _plugin.SaveLibraryOptimizerReport(report);
                return Task.FromResult(report);
            }

            foreach (var vf in _libraryManager.GetVirtualFolders() ?? new List<MediaBrowser.Model.Entities.VirtualFolderInfo>())
            {
                ct.ThrowIfCancellationRequested();
                if (vf == null || string.IsNullOrWhiteSpace(vf.Name))
                {
                    continue;
                }
                var libName = vf.Name.Trim();
                if (!wanted.Contains(libName))
                {
                    continue;
                }
                if (LibraryOptimizerAuditor.IsFillerLibrary(libName, _config.FillerLibraryName))
                {
                    _log?.Info("library-optimizer", "Skipping Filler library '" + libName + "' (handled by overnight filler converter).");
                    continue;
                }

                long? folderId = ResolveFolderId(_libraryManager, vf);
                if (!folderId.HasValue)
                {
                    continue;
                }
                report.LibrariesAudited.Add(libName);

                var items = _libraryManager.GetItemList(new InternalItemsQuery
                {
                    Recursive = true,
                    AncestorIds = new[] { folderId.Value },
                    MediaTypes = new[] { MediaBrowser.Model.Entities.MediaType.Video },
                    IsVirtualItem = false
                });

                foreach (var item in items)
                {
                    ct.ThrowIfCancellationRequested();
                    if (item == null || item.IsFolder || string.IsNullOrEmpty(item.Path))
                    {
                        continue;
                    }
                    if (LibraryOptimizerFileSwapper.IsWorkingOrBackupFile(item.Path) || FillerFileSwapPlanner.IsWorkingFile(item.Path))
                    {
                        continue;
                    }

                    var probe = FromEmby(item);
                    LibraryOptimizeFlag flag;
                    var auditItem = LibraryOptimizerAuditor.Audit(probe, targetCodec, item.GetClientId(), libName, item.Name, out flag);
                    report.AddItem(auditItem, flag);
                }
            }

            sw.Stop();
            report.ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 3);
            if (report.LibrariesAudited.Count == 0)
            {
                report.Message = "None of the selected libraries matched an eligible non-Filler Emby library.";
            }
            _plugin.SaveLibraryOptimizerReport(report);
            _log?.Info("library-optimizer", "Audit complete: " + report.TotalFiles + " files across " + report.LibrariesAudited.Count
                + " library(ies); flagged " + report.FlaggedFiles + " (" + report.LegacyVideoCount + " legacy, " + report.BloatedH264Count
                + " bloated H.264); est. savings " + (report.EstimatedSavingsBytes / (1024 * 1024)) + " MB.");
            return Task.FromResult(report);
        }

        /// <summary>Runs the read-only audit, optional backup cleanup, and optional flagged-file conversion.</summary>
        public async Task<LibraryOptimizeRunResult> RunAsync(CancellationToken ct, IProgress<double> progress = null)
        {
            var run = new LibraryOptimizeRunResult
            {
                DryRun = _config.LibraryOptimizerDryRun,
                ConversionEnabled = _config.LibraryOptimizerEnableConvert
            };

            var report = await AuditLibrariesAsync(_config.LibraryOptimizerLibraries, ct).ConfigureAwait(false);
            run.AuditedFiles = report.TotalFiles;
            run.FlaggedFiles = report.FlaggedFiles;
            CleanupExpiredBackups(run);
            progress?.Report(25);

            if (!run.ConversionEnabled)
            {
                run.Summary = "Library Optimizer audit complete: " + run.AuditedFiles + " files audited, " + run.FlaggedFiles
                    + " flagged (conversion switch is off), backups cleaned " + run.ExpiredBackupsDeleted + ".";
                _plugin.LastLibraryOptimizerSummary = run.Summary;
                progress?.Report(100);
                return run;
            }

            var options = new LibraryOptimizerOptions
            {
                VideoCodec = LibraryOptimizerAuditor.ParseVideoCodec(_config.LibraryOptimizerVideoCodec),
                AudioCodec = LibraryOptimizerAuditor.ParseAudioCodec(_config.LibraryOptimizerAudioCodec),
                KeyframeIntervalSeconds = 2
            };
            var failures = _plugin.LoadLibraryOptimizerFailures();
            int skipped;
            var candidates = failures.SelectCandidates(
                report.Items.Where(it => it != null && it.IsFlaggedForConversion),
                path => FileSignature(path, options), DateTime.UtcNow, out skipped);
            run.SkippedKnownFailures = skipped;
            int limit = Math.Min(candidates.Count, Math.Max(1, _config.LibraryOptimizerMaxItemsPerNight));

            var ffmpeg = new Detection.EmbyFfmpegProber(_mediaEncoder, null, _config.FfmpegPath, _log).ResolveFfmpegPath();

            foreach (var item in candidates)
            {
                ct.ThrowIfCancellationRequested();
                if (run.Considered >= limit || run.StoppedEarly != null)
                {
                    break;
                }
                if (!await WaitUntilIdleAsync(run, ct).ConfigureAwait(false))
                {
                    run.StoppedEarly = "someone was watching for too long";
                    break;
                }
                var signature = FileSignature(item.Path, options);
                if (signature == null)
                {
                    _log?.Warn("library-optimizer", "Skipping " + item.Path + ": the file cannot be read right now.", item.ItemId);
                    continue;
                }

                run.Considered++;
                string failure;
                await Plugin.FileReplaceLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    failure = await ProcessItemAsync(item, signature, ffmpeg, options, run, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log?.Error("library-optimizer", ex, item.ItemId);
                    failure = ex.Message;
                }
                finally
                {
                    Plugin.FileReplaceLock.Release();
                }
                if (failure != null)
                {
                    run.FailedKeptOriginal++;
                    int attempts = failures.RecordFailure(item.Path, signature, failure, DateTime.UtcNow);
                    _plugin.SaveLibraryOptimizerFailures(failures);
                    _log?.Warn("library-optimizer", item.Path + ": " + failure + " Failed attempt " + attempts
                        + (attempts >= LibraryOptimizerFailureHistory.MaxAttempts
                            ? "; skipped until the file or the target codecs change, or for " + LibraryOptimizerFailureHistory.RetryAfter.TotalDays + " days."
                            : "; files that have not failed go first."), item.ItemId);
                }

                progress?.Report(25 + (75.0 * run.Considered / Math.Max(1, limit)));
            }

            run.Summary = "Library Optimizer (" + (run.DryRun ? "dry run" : "apply") + "): audited " + run.AuditedFiles
                + ", flagged " + run.FlaggedFiles + ", planned " + run.DryRunPlanned + ", converted " + run.Converted
                + ", failed " + run.FailedKeptOriginal + ", skipped after repeated failures " + run.SkippedKnownFailures
                + ", backups cleaned " + run.ExpiredBackupsDeleted + "."
                + (run.StoppedEarly != null ? " Stopped early: " + run.StoppedEarly + "." : string.Empty);
            _plugin.LastLibraryOptimizerSummary = run.Summary;
            _log?.Info("library-optimizer", run.Summary);
            progress?.Report(100);
            return run;
        }

        /// <summary>
        /// Converts (or plans) one file. Returns why the file failed, or null when it did not. Problems that are not
        /// the file's fault end the run through StoppedEarly instead of counting as a failure.
        /// </summary>
        private async Task<string> ProcessItemAsync(LibraryAuditItem item, string signature, string ffmpeg, LibraryOptimizerOptions options, LibraryOptimizeRunResult run, CancellationToken ct)
        {
            if (FileSignature(item.Path, options) != signature)
            {
                _log?.Info("library-optimizer", item.Path + " was replaced by another job just now; leaving it for the next run.", item.ItemId);
                return null;
            }
            var probe = await _ffprobe.ProbeAsync(item.Path, ProbeTimeout, ct).ConfigureAwait(false);
            if (probe.ProbeToolMissing)
            {
                run.StoppedEarly = "ffprobe could not be started";
                return null;
            }
            if (probe.ProbeFailed || !probe.FileExists || !probe.HasVideo)
            {
                return "ffprobe failed (" + (probe.ProbeError ?? "no video stream") + ").";
            }

            var paths = LibraryOptimizerFileSwapper.Plan(item.Path, DateTime.UtcNow);
            if (!string.Equals(paths.FinalPath, item.Path, StringComparison.OrdinalIgnoreCase) && File.Exists(paths.FinalPath))
            {
                return "A different file already exists at " + paths.FinalPath + ".";
            }
            var args = LibraryOptimizerEncoder.BuildConvertArguments(probe, options, paths.TempPath);
            if (run.DryRun)
            {
                run.DryRunPlanned++;
                _log?.Info("library-optimizer", "Dry run planned for " + item.Path + ": " + FillerFormatAuditor.Quote(ffmpeg) + " " + args, item.ItemId);
                return null;
            }

            try
            {
                var pause = new ProcessPauseOptions
                {
                    ShouldPause = IsAnyoneWatching,
                    MaxPause = MaxPlaybackWait,
                    OnChange = paused =>
                    {
                        if (paused) run.PausedForPlayback++;
                        _log?.Info("library-optimizer", paused ? "Encode paused: someone is watching." : "Encode resumed.", item.ItemId);
                    }
                };
                ProcessRunResult enc;
                for (int restarts = 0; ; restarts++)
                {
                    TryDelete(paths.TempPath);
                    enc = await LowPriorityProcess.RunAsync(ffmpeg, args, ConvertTimeout(probe.DurationSeconds), belowNormal: true, ct, pause).ConfigureAwait(false);
                    if (!enc.StoppedByPause)
                    {
                        break;
                    }
                    // The encode could not be frozen, so it was ended. Start this file again once nobody is watching.
                    if (enc.PauseLimitReached || restarts >= MaxEncodeRestarts || !await WaitUntilIdleAsync(run, ct).ConfigureAwait(false))
                    {
                        run.StoppedEarly = "someone was watching for too long";
                        return null;
                    }
                }
                if (enc.StartFailed)
                {
                    run.StoppedEarly = "ffmpeg could not be started";
                    _log?.Warn("library-optimizer", enc.Error, item.ItemId);
                    return null;
                }
                if (enc.TimedOut || enc.ExitCode != 0)
                {
                    return enc.TimedOut ? "Conversion timed out." : "Conversion failed (ffmpeg exit " + enc.ExitCode + ").";
                }

                // Reading back and swapping a large file also disturbs playback.
                if (!await WaitUntilIdleAsync(run, ct).ConfigureAwait(false))
                {
                    run.StoppedEarly = "someone was watching for too long";
                    return null;
                }
                bool exists = File.Exists(paths.TempPath);
                long size = exists ? new FileInfo(paths.TempPath).Length : 0;
                var tempProbe = exists && size > 0 ? await _ffprobe.ProbeAsync(paths.TempPath, ProbeTimeout, ct).ConfigureAwait(false) : null;
                if (tempProbe != null && !tempProbe.ProbeFailed)
                {
                    tempProbe.MaxKeyframeIntervalSeconds = await _ffprobe.ProbeMaxKeyframeIntervalAsync(paths.TempPath, tempProbe.DurationSeconds, KeyframeProbeTimeout, ct).ConfigureAwait(false);
                }
                var verdict = LibraryOptimizerEncoder.Verify(exists, size, tempProbe, probe, options);
                if (!verdict.Ok)
                {
                    return "Verification failed: " + verdict.Reason;
                }
                if (!await WaitUntilIdleAsync(run, ct).ConfigureAwait(false))
                {
                    run.StoppedEarly = "someone was watching for too long";
                    return null;
                }
                if (FileSignature(item.Path, options) != signature)
                {
                    _log?.Warn("library-optimizer", item.Path + " changed while it was being converted; the converted copy was discarded.", item.ItemId);
                    return null;
                }

                var swap = LibraryOptimizerFileSwapper.SwapWithBackup(paths);
                if (!swap.Success)
                {
                    return "Swap failed: " + swap.Message;
                }
                run.Converted++;
                _log?.Info("library-optimizer", swap.Message, item.ItemId);
                return null;
            }
            finally
            {
                TryDelete(paths.TempPath);
            }
        }

        /// <summary>
        /// Runs whenever the task is enabled, also with conversion off or in dry run, and looks in every library:
        /// backups can be left in a library that is no longer selected.
        /// </summary>
        private void CleanupExpiredBackups(LibraryOptimizeRunResult run)
        {
            try
            {
                var roots = (_libraryManager.GetVirtualFolders() ?? new List<MediaBrowser.Model.Entities.VirtualFolderInfo>())
                    .Where(vf => vf?.Locations != null)
                    .SelectMany(vf => vf.Locations);
                var cleanup = LibraryOptimizerFileSwapper.CleanupExpiredBackups(roots, _config.LibraryOptimizerBackupRetentionDays, DateTime.UtcNow);
                run.ExpiredBackupsDeleted = cleanup.DeletedCount;
                run.ReclaimedBackupBytes = cleanup.ReclaimedBytes;
                if (cleanup.DeletedCount > 0)
                {
                    _log?.Info("library-optimizer", "Cleaned up " + cleanup.DeletedCount + " expired backup(s), reclaiming " + (cleanup.ReclaimedBytes / (1024 * 1024)) + " MB.");
                }
                if (cleanup.HiddenCount > 0)
                {
                    _log?.Info("library-optimizer", "Renamed " + cleanup.HiddenCount + " backup(s) so Emby does not list them.");
                }
                foreach (var kept in cleanup.KeptWithoutReplacement)
                {
                    _log?.Warn("library-optimizer", "Kept expired backup " + kept + ": the converted file is not next to it, so this may be the only copy.");
                }
            }
            catch (Exception ex)
            {
                _log?.Error("library-optimizer", ex);
            }
        }

        /// <summary>Null when the file cannot be read.</summary>
        private static string FileSignature(string path, LibraryOptimizerOptions options)
        {
            try
            {
                var fi = new FileInfo(path);
                return fi.Exists ? LibraryOptimizerFailureHistory.Signature(fi.Length, fi.LastWriteTimeUtc.Ticks, options.VideoCodec, options.AudioCodec) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static long? ResolveFolderId(ILibraryManager libraryManager, MediaBrowser.Model.Entities.VirtualFolderInfo vf)
        {
            var idText = !string.IsNullOrEmpty(vf.ItemId) ? vf.ItemId : vf.Id;
            long id;
            if (long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
            {
                return id;
            }
            Guid g;
            if (Guid.TryParse(idText, out g))
            {
                var folder = libraryManager.GetItemById(g);
                if (folder != null) return folder.InternalId;
            }
            return null;
        }

        private MediaProbeInfo FromEmby(BaseItem item)
        {
            var info = new MediaProbeInfo { Path = item.Path, Source = "emby" };
            try
            {
                var fi = new FileInfo(item.Path);
                info.FileExists = fi.Exists;
                if (fi.Exists)
                {
                    info.FileSizeBytes = fi.Length;
                    info.FileLastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks;
                }
            }
            catch (Exception)
            {
            }

            info.Container = item.Container;
            info.DurationSeconds = (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond;
            try
            {
                var streams = _mediaSources?.GetMediaStreams(item.InternalId);
                if (streams != null)
                {
                    foreach (var s in streams)
                    {
                        if (s == null || s.IsExternal)
                        {
                            continue;
                        }
                        if (!info.HasVideo && s.Type == MediaBrowser.Model.Entities.MediaStreamType.Video)
                        {
                            info.HasVideo = true;
                            info.HasStreamMetadata = true;
                            info.VideoCodec = s.Codec;
                            info.PixelFormat = s.PixelFormat;
                            info.IsInterlaced = s.IsInterlaced;
                            info.Width = s.Width ?? 0;
                            info.Height = s.Height ?? 0;
                            if (s.BitRate.HasValue && s.BitRate.Value > 0)
                            {
                                info.VideoBitrateBps = s.BitRate.Value;
                            }
                        }
                        else if (s.Type == MediaBrowser.Model.Entities.MediaStreamType.Audio)
                        {
                            info.AudioStreamCount++;
                            if (!string.IsNullOrWhiteSpace(s.Codec))
                            {
                                info.AudioCodecs.Add(s.Codec);
                            }
                            if (!info.HasAudio)
                            {
                                info.HasAudio = true;
                                info.AudioCodec = s.Codec;
                                info.AudioChannels = s.Channels;
                                info.AudioSampleRate = s.SampleRate;
                            }
                        }
                        else if (s.Type == MediaBrowser.Model.Entities.MediaStreamType.Subtitle)
                        {
                            info.SubtitleStreamCount++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _log?.Warn("library-optimizer", "Could not read Emby streams: " + ex.Message, item.GetClientId());
            }

            if (info.BitrateBps <= 0 && info.FileSizeBytes > 0 && info.DurationSeconds > 0)
            {
                info.BitrateBps = (long)(info.FileSizeBytes * 8.0 / info.DurationSeconds);
            }
            return info;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
