using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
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

        public int PausedForPlayback { get; set; }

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

        private TimeSpan ConvertTimeout => TimeSpan.FromMinutes(Math.Max(15, _config.PerItemTimeoutMinutes * 3));

        /// <summary>True when any Emby playback session or any plugin virtual Live TV stream is active.</summary>
        public bool IsAnyoneWatching()
        {
            if (LiveTvStreamLimiter.Active > 0)
            {
                return true;
            }
            try
            {
                var sessions = _sessionManager?.Sessions;
                if (sessions != null)
                {
                    foreach (var s in sessions)
                    {
                        if (s != null && s.NowPlayingItem != null)
                        {
                            return true;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return false;
        }

        /// <summary>Read-only audit of the selected libraries. Never modifies any file.</summary>
        public Task<LibraryAuditReport> AuditLibrariesAsync(IEnumerable<string> selectedLibraries, CancellationToken ct)
        {
            List<string> roots;
            return AuditLibrariesInternalAsync(selectedLibraries, ct, out roots);
        }

        private Task<LibraryAuditReport> AuditLibrariesInternalAsync(IEnumerable<string> selectedLibraries, CancellationToken ct, out List<string> libraryRoots)
        {
            var sw = Stopwatch.StartNew();
            libraryRoots = new List<string>();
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

                long? folderId = ResolveFolderId(vf);
                if (!folderId.HasValue)
                {
                    continue;
                }
                report.LibrariesAudited.Add(libName);
                if (vf.Locations != null)
                {
                    libraryRoots.AddRange(vf.Locations);
                }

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

            List<string> roots;
            var report = await AuditLibrariesInternalAsync(_config.LibraryOptimizerLibraries, ct, out roots).ConfigureAwait(false);
            run.AuditedFiles = report.TotalFiles;
            run.FlaggedFiles = report.FlaggedFiles;
            progress?.Report(25);

            if (!run.ConversionEnabled)
            {
                run.Summary = "Library Optimizer audit complete: " + run.AuditedFiles + " files audited, " + run.FlaggedFiles + " flagged (conversion switch is off).";
                _plugin.LastLibraryOptimizerSummary = run.Summary;
                progress?.Report(100);
                return run;
            }

            if (!run.DryRun && roots.Count > 0)
            {
                var cleanup = LibraryOptimizerFileSwapper.CleanupExpiredBackups(roots, _config.LibraryOptimizerBackupRetentionDays, DateTime.UtcNow);
                run.ExpiredBackupsDeleted = cleanup.DeletedCount;
                run.ReclaimedBackupBytes = cleanup.ReclaimedBytes;
                if (cleanup.DeletedCount > 0)
                {
                    _log?.Info("library-optimizer", "Cleaned up " + cleanup.DeletedCount + " expired backup(s), reclaiming " + (cleanup.ReclaimedBytes / (1024 * 1024)) + " MB.");
                }
            }

            var flagged = new List<LibraryAuditItem>();
            foreach (var it in report.Items)
            {
                if (it != null && it.IsFlaggedForConversion)
                {
                    flagged.Add(it);
                }
            }

            int maxPerNight = Math.Max(1, _config.LibraryOptimizerMaxItemsPerNight);
            int limit = Math.Min(flagged.Count, maxPerNight);
            var options = new LibraryOptimizerOptions
            {
                VideoCodec = LibraryOptimizerAuditor.ParseVideoCodec(_config.LibraryOptimizerVideoCodec),
                AudioCodec = LibraryOptimizerAuditor.ParseAudioCodec(_config.LibraryOptimizerAudioCodec),
                KeyframeIntervalSeconds = 2
            };

            var ffmpeg = new Detection.EmbyFfmpegProber(_mediaEncoder, null, _config.FfmpegPath, _log).ResolveFfmpegPath();

            for (int i = 0; i < limit; i++)
            {
                ct.ThrowIfCancellationRequested();

                // Pause while anyone is watching (active Emby playback or active plugin live streams).
                while (IsAnyoneWatching())
                {
                    run.PausedForPlayback++;
                    _log?.Info("library-optimizer", "Pausing Library Optimizer while playback or live stream is active.");
                    await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                }

                var item = flagged[i];
                run.Considered++;
                try
                {
                    var probe = await _ffprobe.ProbeAsync(item.Path, ProbeTimeout, ct).ConfigureAwait(false);
                    if (probe.ProbeFailed || !probe.FileExists || !probe.HasVideo)
                    {
                        run.FailedKeptOriginal++;
                        _log?.Warn("library-optimizer", "Skipping " + item.Path + ": ffprobe failed (" + probe.ProbeError + ").", item.ItemId);
                        continue;
                    }

                    var paths = LibraryOptimizerFileSwapper.Plan(item.Path, DateTime.UtcNow);
                    var args = LibraryOptimizerEncoder.BuildConvertArguments(probe, options, paths.TempPath);

                    if (run.DryRun)
                    {
                        run.DryRunPlanned++;
                        _log?.Info("library-optimizer", "Dry run planned for " + item.Path + ": " + FillerFormatAuditor.Quote(ffmpeg) + " " + args, item.ItemId);
                        continue;
                    }

                    TryDelete(paths.TempPath);
                    var enc = await LowPriorityProcess.RunAsync(ffmpeg, args, ConvertTimeout, belowNormal: true, ct).ConfigureAwait(false);
                    if (enc.StartFailed || enc.TimedOut || enc.ExitCode != 0)
                    {
                        TryDelete(paths.TempPath);
                        run.FailedKeptOriginal++;
                        _log?.Warn("library-optimizer", "Conversion failed for " + item.Path + " (exit " + enc.ExitCode + "); original untouched.", item.ItemId);
                        continue;
                    }

                    bool exists = File.Exists(paths.TempPath);
                    long size = exists ? new FileInfo(paths.TempPath).Length : 0;
                    var tempProbe = exists && size > 0 ? await _ffprobe.ProbeAsync(paths.TempPath, ProbeTimeout, ct).ConfigureAwait(false) : null;
                    if (tempProbe != null && !tempProbe.ProbeFailed)
                    {
                        tempProbe.MaxKeyframeIntervalSeconds = await _ffprobe.ProbeMaxKeyframeIntervalAsync(paths.TempPath, ProbeTimeout, ct).ConfigureAwait(false);
                    }

                    var verdict = LibraryOptimizerEncoder.Verify(exists, size, tempProbe, probe, options);
                    if (!verdict.Ok)
                    {
                        TryDelete(paths.TempPath);
                        run.FailedKeptOriginal++;
                        _log?.Warn("library-optimizer", "Verification failed for " + item.Path + ": " + verdict.Reason + " Original untouched.", item.ItemId);
                        continue;
                    }

                    var swap = LibraryOptimizerFileSwapper.SwapWithBackup(paths);
                    if (!swap.Success)
                    {
                        TryDelete(paths.TempPath);
                        run.FailedKeptOriginal++;
                        _log?.Warn("library-optimizer", "Swap failed for " + item.Path + ": " + swap.Message, item.ItemId);
                        continue;
                    }

                    run.Converted++;
                    _log?.Info("library-optimizer", swap.Message, item.ItemId);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    run.FailedKeptOriginal++;
                    _log?.Error("library-optimizer", ex, item.ItemId);
                }

                progress?.Report(25 + (75.0 * (i + 1) / Math.Max(1, limit)));
            }

            run.Summary = "Library Optimizer (" + (run.DryRun ? "dry run" : "apply") + "): audited " + run.AuditedFiles
                + ", flagged " + run.FlaggedFiles + ", planned " + run.DryRunPlanned + ", converted " + run.Converted
                + ", failed " + run.FailedKeptOriginal + ", backups cleaned " + run.ExpiredBackupsDeleted + ".";
            _plugin.LastLibraryOptimizerSummary = run.Summary;
            _log?.Info("library-optimizer", run.Summary);
            progress?.Report(100);
            return run;
        }

        private long? ResolveFolderId(MediaBrowser.Model.Entities.VirtualFolderInfo vf)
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
                var folder = _libraryManager.GetItemById(g);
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
