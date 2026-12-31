using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using global::Jellyfin.Data.Enums;
using System.IO;
using System.Threading;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Chapters;
using Microsoft.Extensions.Logging;
using MediaBrowser.Model.Tasks;
using RightBack.Core.Chapters;
using RightBack.Core.Detection;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;
using RightBack.Jellyfin.Detection;
using RightBack.Jellyfin.LiveTv;
using RightBack.Jellyfin.Scanning;

namespace RightBack.Jellyfin.Tasks
{
    /// <summary>
    /// Overnight, low-priority scan. One item at a time.
    /// Preview mode (default) writes a report only. Write mode snapshots first, then saves labeled break chapters.
    /// </summary>
    public sealed class OvernightBreakScanTask : IScheduledTask
    {
        private static volatile bool _isRunning;

        /// <summary>True while a scan runs. It can save break marks for hours, so the guide sync refreshes less often meanwhile.</summary>
        internal static bool IsRunning => _isRunning;

        private readonly ILibraryManager _libraryManager;
        private readonly IChapterManager _itemRepository;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ILogger _logger;

        public OvernightBreakScanTask(ILibraryManager libraryManager, IChapterManager itemRepository, IMediaEncoder mediaEncoder, ILogger<OvernightBreakScanTask> logger)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _mediaEncoder = mediaEncoder;
            _logger = logger;
        }

        public string Name => "We'll Be Right Back: overnight break scan";

        public string Key => "RightBackOvernightBreakScan";

        public string Description => "Finds commercial-break points one item at a time. In preview mode it only writes a report. The schedule is set here on first registration; change it later in Scheduled Tasks.";

        public string Category => "We'll Be Right Back";

        /// <summary>
        /// Default schedule: daily at OvernightScanHour (clamped to 0-23). Jellyfin reads these triggers only
        /// when the task is first registered. Changing OvernightScanHour later does not move an
        /// already-registered task; change the time in Dashboard > Scheduled Tasks instead.
        /// </summary>
        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            var hour = Plugin.Instance?.Configuration?.OvernightScanHour ?? 3;
            hour = Math.Max(0, Math.Min(23, hour));
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfoType.DailyTrigger,
                    TimeOfDayTicks = TimeSpan.FromHours(hour).Ticks
                }
            };
        }

        public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        {
            await Plugin.ScanLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                _isRunning = true;
                await ExecuteCore(cancellationToken, progress).ConfigureAwait(false);
            }
            finally
            {
                _isRunning = false;
                Plugin.ScanLock.Release();
                LiveTv.JellyfinGuideSync.BreakMarksChanged();
            }
        }

        private async Task ExecuteCore(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;
            var dataFolder = plugin.DataFolderPath;
            var snapshotDir = string.IsNullOrWhiteSpace(config.SnapshotDirectory)
                ? FileChapterSnapshotStore.DefaultDirectory(dataFolder)
                : config.SnapshotDirectory;

            var log = plugin.DebugLog;
            log.Info("scan", "Overnight scan started. Mode: " + (config.DryRunPreviewOnly ? "preview only" : "write") + ". Snapshots: " + snapshotDir);
            var chapterStore = new JellyfinChapterStore(_itemRepository, _libraryManager, log);
            var snapshots = plugin.GetSnapshotStore();
            var ledgerPath = Path.Combine(dataFolder ?? string.Empty, "scanned-ledger.json");
            var ledger = ScanLedger.Load(ledgerPath);
            var fillerRoots = FillerLibraryRoots(_libraryManager, config.FillerLibraryName);
            var writeOptions = new ChapterWriteOptions
            {
                BreakLabelPrefix = string.IsNullOrWhiteSpace(config.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel,
                StripUniformAutoChapters = config.StripUniformAutoChapters,
                UniformFilter = new UniformChapterFilterOptions
                {
                    IntervalSeconds = config.AutoChapterIntervalSeconds > 0 ? config.AutoChapterIntervalSeconds : 300,
                    ToleranceSeconds = Math.Max(0, config.AutoChapterToleranceSeconds)
                }
            };
            var planner = new ChapterMergePlanner(writeOptions);
            var coordinator = new ChapterWriteCoordinator(chapterStore, snapshots, planner)
            {
                IdentityProvider = id => ItemIdentity.IdentityOf(_libraryManager, id),
                Warn = (category, message, id) => log.Warn(category, message, id)
            };

            var detection = new BreakDetectionOptions
            {
                BlackMinDurationSeconds = config.BlackMinDurationSeconds,
                BlackPixelThreshold = config.BlackPixelThreshold,
                BlackPictureRatioThreshold = config.BlackPictureRatioThreshold,
                SilenceNoiseDb = config.SilenceNoiseDb,
                SilenceMinDurationSeconds = config.SilenceMinDurationSeconds,
                SceneChangeThreshold = config.SceneChangeThreshold,
                MinSpacingSeconds = config.MinSpacingSeconds,
                IntroGuardSeconds = config.IntroGuardSeconds,
                OutroGuardSeconds = config.OutroGuardSeconds,
                OverlapWindowSeconds = config.OverlapWindowSeconds,
                MinConfidenceScore = config.MinConfidenceScore
            };
            var scorer = new BreakPointScorer(detection);
            var prober = new JellyfinFfmpegProber(_mediaEncoder, _logger, config.FfmpegPath, log);

            var report = new PreviewReport { StartedUtc = DateTime.UtcNow, DryRunPreviewOnly = config.DryRunPreviewOnly };

            var types = new List<string>();
            if (config.ScanEpisodes) types.Add("Episode");
            if (config.ScanMovies) types.Add("Movie");
            if (types.Count == 0)
            {
                _logger.LogInformation("We'll Be Right Back: nothing to scan (episodes and movies are both disabled).");
                log.Warn("scan", "Nothing to scan: episodes and movies are both disabled.");
                return;
            }

            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                IncludeItemTypes = ScanTypes(types),
                IsVirtualItem = false
            });

            int analyzed = 0;
            for (int i = 0; i < items.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(100.0 * i / Math.Max(1, items.Count));

                if (config.OvernightMaxItems > 0 && analyzed >= config.OvernightMaxItems)
                {
                    break;
                }

                var item = items[i];
                if (item == null || string.IsNullOrEmpty(item.Path) || !File.Exists(item.Path))
                {
                    continue;
                }

                if (IsUnderAny(item.Path, fillerRoots))
                {
                    continue;
                }

                var itemId = item.Id.ToString("D");
                var entry = new PreviewItem
                {
                    ItemId = itemId,
                    Name = item.Name,
                    Path = item.Path,
                    DurationSeconds = (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond
                };

                try
                {
                    var chapters = chapterStore.GetChapters(itemId);
                    entry.ExistingChapters = Summarize(chapters);

                    if (OriginalFillerScanRunner.ShouldSkipScan(OriginalFillerHost.ToScanItem(_libraryManager, item)))
                    {
                        entry.Action = OriginalFillerPolicy.SkipReason;
                        log.Info("scan", entry.Action, itemId);
                        report.Items.Add(entry);
                        continue;
                    }

                    var snapshot = snapshots.Load(itemId);
                    if (snapshot != null && snapshot.Undone)
                    {
                        entry.Action = "Skipped: breaks were undone by the user";
                        log.Debug("scan", entry.Action, itemId);
                        report.Items.Add(entry);
                        continue;
                    }

                    var ledgerKey = LedgerKey(item, entry.DurationSeconds);
                    if (ledger.Contains(itemId, ledgerKey))
                    {
                        entry.Action = "Skipped: earlier overnight scan found no breaks";
                        log.Debug("scan", entry.Action, itemId);
                        report.Items.Add(entry);
                        continue;
                    }

                    if (snapshot != null && !snapshot.Undone && snapshot.AppliedBreakMarks.Count > 0)
                    {
                        if (!config.DryRunPreviewOnly)
                        {
                            var repair = coordinator.Repair(itemId, cancellationToken);
                            entry.Action = repair.Outcome == ChapterWriteOutcome.Repaired
                                ? "Repaired saved break marks"
                                : repair.Outcome == ChapterWriteOutcome.IdentityMismatch
                                    ? "Skipped: item path or duration no longer matches its snapshot"
                                    : "Skipped: already has saved break marks";
                        }
                        else
                        {
                            entry.Action = "Skipped: already has saved break marks";
                        }
                        if (entry.Action.StartsWith("Repaired", StringComparison.Ordinal))
                        {
                            log.Info("repair", entry.Action, itemId);
                        }
                        else
                        {
                            log.Debug("scan", entry.Action, itemId);
                        }
                        report.Items.Add(entry);
                        continue;
                    }

                    analyzed++;
                    var timeout = TimeSpan.FromMinutes(Math.Max(1, config.PerItemTimeoutMinutes));
                    var analysis = await prober.AnalyzeAsync(item.Path, detection, entry.DurationSeconds > 0 ? entry.DurationSeconds : (double?)null, timeout, cancellationToken).ConfigureAwait(false);
                    if (analysis.TimedOut || analysis.ExitCode != 0)
                    {
                        entry.Action = analysis.TimedOut
                            ? "Failed: ffmpeg timed out"
                            : "Failed: ffmpeg exited with code " + analysis.ExitCode.ToString(CultureInfo.InvariantCulture);
                        log.Warn("ffmpeg", entry.Action + "; nothing written", itemId);
                        report.Items.Add(entry);
                        continue;
                    }

                    string breakMode;
                    var breaks = Detection.BreakSelection.Choose(item, scorer, analysis.Detections, entry.DurationSeconds, config, out breakMode);
                    foreach (var b in breaks)
                    {
                        entry.ProposedBreaks.Add(new PreviewBreak
                        {
                            Seconds = Math.Round(b.StartSeconds, 3),
                            Timestamp = PreviewReport.FormatTimestamp(b.StartSeconds),
                            Confidence = b.Confidence,
                            Source = b.Source.ToString()
                        });
                    }

                    log.Info("scan", "Detected " + breaks.Count + " break(s) in " + item.Name + " (" + breakMode + ")", itemId);

                    if (breaks.Count == 0)
                    {
                        entry.Action = "No breaks found";
                        ledger.Add(itemId, ledgerKey);
                    }
                    else if (config.DryRunPreviewOnly)
                    {
                        entry.Action = "Preview: " + breaks.Count + " break(s) proposed, nothing written";
                    }
                    else
                    {
                        var result = coordinator.Apply(itemId, breaks, cancellationToken);
                        entry.Action = "Wrote " + breaks.Count + " break mark(s)" + (planner.HasRealChapters(chapters) ? ", kept the existing chapters" : string.Empty) + (result.SnapshotCreated ? " (original chapters snapshotted)" : string.Empty);
                        if (result.SnapshotCreated)
                        {
                            log.Info("snapshot", "Saved original chapters before first write", itemId);
                        }
                        log.Info("write", entry.Action, itemId);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    entry.Action = "Failed";
                    entry.Error = ex.Message;
                    _logger.LogError(ex, "We'll Be Right Back: scan failed for {Name}", item.Name);
                    log.Error("scan", ex, itemId);
                }

                report.Items.Add(entry);
            }

            ledger.Save(ledgerPath);

            report.FinishedUtc = DateTime.UtcNow;
            var reportsFolder = Path.Combine(dataFolder, "reports");
            var path = report.Write(reportsFolder);
            int pruned = RightBack.Core.Diagnostics.ScanReportPruner.Prune(reportsFolder, RightBack.Core.Diagnostics.ScanReportPruner.DefaultKeep);
            if (pruned > 0)
            {
                log.Info("scan", "Pruned " + pruned + " old report file(s); keeping the last " + RightBack.Core.Diagnostics.ScanReportPruner.DefaultKeep + " reports");
            }
            _logger.LogInformation("We'll Be Right Back: scan finished. Report: " + path);
            plugin.LastScanUtc = report.FinishedUtc;
            plugin.LastScanSummary = "Overnight scan: " + report.Items.Count + " item(s) listed, " + analyzed + " analyzed, mode "
                + (config.DryRunPreviewOnly ? "preview only" : "write") + ", report " + path;
            log.Info("scan", plugin.LastScanSummary);
            progress?.Report(100);
        }

        private static BaseItemKind[] ScanTypes(List<string> types)
        {
            var kinds = new List<BaseItemKind>();
            foreach (var type in types)
            {
                if (string.Equals(type, "Episode", StringComparison.OrdinalIgnoreCase)) kinds.Add(BaseItemKind.Episode);
                else if (string.Equals(type, "Movie", StringComparison.OrdinalIgnoreCase)) kinds.Add(BaseItemKind.Movie);
            }
            return kinds.ToArray();
        }

        private static string LedgerKey(BaseItem item, double durationSeconds)
        {
            long mtime = 0;
            try
            {
                mtime = File.GetLastWriteTimeUtc(item.Path).Ticks;
            }
            catch (Exception)
            {
            }
            return Math.Round(durationSeconds, 1).ToString(CultureInfo.InvariantCulture) + "|" + mtime.ToString(CultureInfo.InvariantCulture);
        }

        private static List<string> FillerLibraryRoots(ILibraryManager libraryManager, string fillerLibraryName)
        {
            var roots = new List<string>();
            var name = string.IsNullOrWhiteSpace(fillerLibraryName) ? "Filler" : fillerLibraryName.Trim();
            try
            {
                foreach (var vf in libraryManager.GetVirtualFolders() ?? new List<MediaBrowser.Model.Entities.VirtualFolderInfo>())
                {
                    if (vf?.Locations == null || !string.Equals(vf.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    foreach (var loc in vf.Locations)
                    {
                        if (!string.IsNullOrWhiteSpace(loc))
                        {
                            roots.Add(loc.TrimEnd('/', '\\'));
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return roots;
        }

        private static bool IsUnderAny(string path, List<string> roots)
        {
            var p = path.Replace('\\', '/');
            foreach (var root in roots)
            {
                var r = root.Replace('\\', '/');
                if (p.StartsWith(r + "/", StringComparison.OrdinalIgnoreCase) || string.Equals(p, r, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string Summarize(IReadOnlyList<ChapterEntry> chapters)
        {
            if (chapters == null || chapters.Count == 0)
            {
                return "none";
            }
            var parts = new List<string>();
            foreach (var c in chapters)
            {
                parts.Add(PreviewReport.FormatTimestamp(c.StartSeconds) + " " + c.MarkerKind + (string.IsNullOrEmpty(c.Name) ? string.Empty : " " + c.Name));
            }
            return chapters.Count + ": " + string.Join("; ", parts);
        }
    }

    /// <summary>Remembers items whose overnight scan found no breaks, keyed by item id plus duration/mtime.</summary>
    [System.Runtime.Serialization.DataContract]
    public sealed class ScanLedger
    {
        [System.Runtime.Serialization.DataMember]
        public Dictionary<string, string> Items { get; set; } = new Dictionary<string, string>();

        public static ScanLedger Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    using (var stream = File.OpenRead(path))
                    {
                        var l = (ScanLedger)new DataContractJsonSerializer(typeof(ScanLedger)).ReadObject(stream);
                        if (l != null)
                        {
                            if (l.Items == null)
                            {
                                l.Items = new Dictionary<string, string>();
                            }
                            return l;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return new ScanLedger();
        }

        public bool Contains(string itemId, string key)
        {
            string v;
            return Items.TryGetValue(itemId, out v) && v == key;
        }

        public void Add(string itemId, string key)
        {
            Items[itemId] = key;
        }

        public void Save(string path)
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                var temp = path + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(ScanLedger)).WriteObject(stream, this);
                }
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(temp, path);
            }
            catch (Exception)
            {
            }
        }
    }
}
