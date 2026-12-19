using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Tasks;
using RightBack.Core.Chapters;
using RightBack.Core.Detection;
using RightBack.Core.Diagnostics;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;
using RightBack.Emby.Detection;
using RightBack.Emby.Scanning;

namespace RightBack.Emby.Tasks
{
    /// <summary>
    /// Overnight, low-priority scan. One item at a time.
    /// Preview mode (default) writes a report only. Write mode snapshots first, then saves labeled break chapters.
    /// </summary>
    public sealed class OvernightBreakScanTask : IScheduledTask
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ILogger _logger;

        public OvernightBreakScanTask(ILibraryManager libraryManager, IItemRepository itemRepository, IMediaEncoder mediaEncoder, ILogManager logManager)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _mediaEncoder = mediaEncoder;
            _logger = logManager.GetLogger("We'll Be Right Back");
        }

        public string Name => "We'll Be Right Back: overnight break scan";

        public string Key => "RightBackOvernightBreakScan";

        public string Description => "Finds commercial-break points one item at a time. In preview mode it only writes a report.";

        public string Category => "We'll Be Right Back";

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            var hour = Plugin.Instance?.Configuration?.OvernightScanHour ?? 3;
            hour = Math.Max(0, Math.Min(23, hour));
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfo.TriggerDaily,
                    TimeOfDayTicks = TimeSpan.FromHours(hour).Ticks
                }
            };
        }

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;
            var dataFolder = plugin.DataFolderPath;
            var snapshotDir = string.IsNullOrWhiteSpace(config.SnapshotDirectory)
                ? FileChapterSnapshotStore.DefaultDirectory(dataFolder)
                : config.SnapshotDirectory;

            var log = plugin.DebugLog;
            log.Info("scan", "Overnight scan started. Mode: " + (config.DryRunPreviewOnly ? "preview only" : "write") + ". Snapshots: " + snapshotDir);
            var chapterStore = new EmbyChapterStore(_itemRepository, _libraryManager, log);
            var snapshots = new FileChapterSnapshotStore(snapshotDir);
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
            var coordinator = new ChapterWriteCoordinator(chapterStore, snapshots, planner);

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
            var prober = new EmbyFfmpegProber(_mediaEncoder, _logger, config.FfmpegPath, log);

            var report = new PreviewReport { StartedUtc = DateTime.UtcNow, DryRunPreviewOnly = config.DryRunPreviewOnly };

            var types = new List<string>();
            if (config.ScanEpisodes) types.Add("Episode");
            if (config.ScanMovies) types.Add("Movie");
            if (types.Count == 0)
            {
                _logger.Info("We'll Be Right Back: nothing to scan (episodes and movies are both disabled).");
                log.Warn("scan", "Nothing to scan: episodes and movies are both disabled.");
                return;
            }

            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                IncludeItemTypes = types.ToArray(),
                IsVirtualItem = false
            });

            int analyzed = 0;
            for (int i = 0; i < items.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(100.0 * i / Math.Max(1, items.Length));

                if (config.OvernightMaxItems > 0 && analyzed >= config.OvernightMaxItems)
                {
                    break;
                }

                var item = items[i];
                if (item == null || string.IsNullOrEmpty(item.Path) || !File.Exists(item.Path))
                {
                    continue;
                }

                var itemId = item.InternalId.ToString(CultureInfo.InvariantCulture);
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

                    var snapshot = snapshots.Load(itemId);
                    if (snapshot != null && !snapshot.Undone && snapshot.AppliedBreakMarks.Count > 0)
                    {
                        if (!config.DryRunPreviewOnly)
                        {
                            var repair = coordinator.Repair(itemId, cancellationToken);
                            entry.Action = repair.Outcome == ChapterWriteOutcome.Repaired
                                ? "Repaired saved break marks"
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

                    if (config.SkipItemsWithRealChapters && planner.HasRealChapters(chapters))
                    {
                        entry.Action = "Skipped: has real chapters";
                        log.Debug("scan", entry.Action, itemId);
                        report.Items.Add(entry);
                        continue;
                    }

                    analyzed++;
                    var timeout = TimeSpan.FromMinutes(Math.Max(1, config.PerItemTimeoutMinutes));
                    var analysis = await prober.AnalyzeAsync(item.Path, detection, entry.DurationSeconds > 0 ? entry.DurationSeconds : (double?)null, timeout, cancellationToken).ConfigureAwait(false);
                    if (analysis.TimedOut)
                    {
                        entry.Action = "Failed: ffmpeg timed out";
                        log.Warn("ffmpeg", entry.Action, itemId);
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
                    }
                    else if (config.DryRunPreviewOnly)
                    {
                        entry.Action = "Preview: " + breaks.Count + " break(s) proposed, nothing written";
                    }
                    else
                    {
                        var result = coordinator.Apply(itemId, breaks, cancellationToken);
                        entry.Action = "Wrote " + breaks.Count + " break mark(s)" + (result.SnapshotCreated ? " (original chapters snapshotted)" : string.Empty);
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
                    _logger.ErrorException("We'll Be Right Back: scan failed for " + item.Name, ex);
                    log.Error("scan", ex, itemId);
                }

                report.Items.Add(entry);
            }

            report.FinishedUtc = DateTime.UtcNow;
            var path = report.Write(Path.Combine(dataFolder, "reports"));
            _logger.Info("We'll Be Right Back: scan finished. Report: " + path);
            plugin.LastScanUtc = report.FinishedUtc;
            plugin.LastScanSummary = "Overnight scan: " + report.Items.Count + " item(s) listed, " + analyzed + " analyzed, mode "
                + (config.DryRunPreviewOnly ? "preview only" : "write") + ", report " + path;
            log.Info("scan", plugin.LastScanSummary);
            progress?.Report(100);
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
}
