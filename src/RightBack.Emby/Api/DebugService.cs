using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Services;
using RightBack.Core.Chapters;
using RightBack.Core.Detection;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;
using RightBack.Emby.LiveTv;
using RightBack.Emby.Detection;

namespace RightBack.Emby.Api
{
    // Every request DTO carries [Authenticated(Roles = "Admin")] (MediaBrowser.Controller.Net.AuthenticatedAttribute,
    // verified in MediaBrowser.Server.Core 4.8.11). The service also checks EnableDebugEndpoints.

    [Route("/RightBack/Debug/Status", "GET", Summary = "RightBack debug status")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackDebugStatus : IReturn<DebugStatusResponse>
    {
    }

    [Route("/RightBack/Debug/Logs", "GET", Summary = "Recent RightBack debug log entries")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackDebugLogs : IReturn<DebugLogsResponse>
    {
        public int? Lines { get; set; }

        public string Category { get; set; }

        public string Level { get; set; }
    }

    [Route("/RightBack/Debug/Chapters", "GET", Summary = "Chapters and snapshot info for one item")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackDebugChapters : IReturn<DebugChaptersResponse>
    {
        public string ItemId { get; set; }
    }

    [Route("/RightBack/Debug/ScanItem", "POST", Summary = "Run break detection on one item")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackDebugScanItem : IReturn<DebugScanItemResponse>
    {
        public string ItemId { get; set; }

        /// <summary>Default true. Set false to write break marks (snapshot-first).</summary>
        public bool? DryRun { get; set; }

        /// <summary>
        /// Must be true to write while the DryRunPreviewOnly setting is on.
        /// While DryRunPreviewOnly is true, DryRun=false alone stays a dry run.
        /// </summary>
        public bool? ForceWrite { get; set; }
    }

    [Route("/RightBack/Debug/Undo", "POST", Summary = "Restore an item's original chapters")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackDebugUndo : IReturn<DebugChapterActionResponse>
    {
        public string ItemId { get; set; }

        /// <summary>Proceed even if the item's path or duration no longer matches the snapshot.</summary>
        public bool? Force { get; set; }
    }

    [Route("/RightBack/Debug/Repair", "POST", Summary = "Re-apply saved break marks")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackDebugRepair : IReturn<DebugChapterActionResponse>
    {
        public string ItemId { get; set; }

        /// <summary>Proceed even if the item's path or duration no longer matches the snapshot.</summary>
        public bool? Force { get; set; }
    }

    [Route("/RightBack/Debug/Config", "POST", Summary = "Update allowed test settings")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackDebugConfig : IReturn<DebugConfigResponse>
    {
        public bool? DryRunPreviewOnly { get; set; }

        public bool? EnableDebugEndpoints { get; set; }

        public double? BlackMinDurationSeconds { get; set; }

        public double? SilenceNoiseDb { get; set; }

        public double? MinSpacingSeconds { get; set; }

        public int? MaxItemsPerRun { get; set; }

        public string BreakLabelPrefix { get; set; }
    }

    public class DebugErrorResponse
    {
        public string Error { get; set; }
    }

    public class DebugChapterDto
    {
        public double Seconds { get; set; }

        public string Timestamp { get; set; }

        public string Name { get; set; }

        public string MarkerType { get; set; }

        public int ChapterIndex { get; set; }

        public string ImageTag { get; set; }
    }

    public class DebugBreakDto
    {
        public double Seconds { get; set; }

        public string Timestamp { get; set; }

        public double Confidence { get; set; }

        public string Source { get; set; }

        public string Label { get; set; }
    }

    public class DebugConfigSummary
    {
        public bool EnableDebugEndpoints { get; set; }

        public bool DryRunPreviewOnly { get; set; }

        public string BreakLabelPrefix { get; set; }

        public int AutoChapterIntervalSeconds { get; set; }

        public int OvernightScanHour { get; set; }

        public int MaxItemsPerRun { get; set; }

        public bool ScanEpisodes { get; set; }

        public bool ScanMovies { get; set; }

        public double BlackMinDurationSeconds { get; set; }

        public double SilenceNoiseDb { get; set; }

        public double MinSpacingSeconds { get; set; }

        public double MinConfidenceScore { get; set; }
    }

    public class DebugStatusResponse
    {
        public string PluginName { get; set; }

        public string PluginVersion { get; set; }

        public bool EnableDebugEndpoints { get; set; }

        public bool DryRunPreviewOnly { get; set; }

        public DebugConfigSummary Config { get; set; }

        public string SnapshotDirectory { get; set; }

        public int SnapshotFileCount { get; set; }

        public string FfmpegPath { get; set; }

        public bool FfmpegExists { get; set; }

        public int LogEntryCount { get; set; }

        public string LogFilePath { get; set; }

        public string LastScanSummary { get; set; }

        public int FillerClipCount { get; set; }

        public string FillerLibraryName { get; set; }

        public string FillerIndexStatus { get; set; }

        public DateTime? LastScanUtc { get; set; }
    }

    public class DebugLogEntryDto
    {
        public DateTime TimestampUtc { get; set; }

        public string Level { get; set; }

        public string Category { get; set; }

        public string Message { get; set; }

        public string ItemId { get; set; }
    }

    public class DebugLogsResponse
    {
        public int Count { get; set; }

        public List<DebugLogEntryDto> Entries { get; set; } = new List<DebugLogEntryDto>();
    }

    public class DebugChaptersResponse
    {
        public string ItemId { get; set; }

        public string Name { get; set; }

        public string Type { get; set; }

        public string Path { get; set; }

        public double DurationSeconds { get; set; }

        public List<DebugChapterDto> CurrentChapters { get; set; } = new List<DebugChapterDto>();

        public bool SnapshotExists { get; set; }

        public int SnapshotOriginalChapterCount { get; set; }

        public bool SnapshotUndone { get; set; }

        public List<DebugBreakDto> SavedBreakMarks { get; set; } = new List<DebugBreakDto>();
    }

    public class DebugScanItemResponse
    {
        public string ItemId { get; set; }

        public string Name { get; set; }

        public bool DryRun { get; set; }

        public bool Written { get; set; }

        public bool SnapshotCreated { get; set; }

        public double DurationSeconds { get; set; }

        public double ElapsedSeconds { get; set; }

        public int FfmpegExitCode { get; set; }

        public bool FfmpegTimedOut { get; set; }

        public int BlackIntervals { get; set; }

        public int SilenceIntervals { get; set; }

        public int SceneChanges { get; set; }

        public List<DebugBreakDto> DetectedBreaks { get; set; } = new List<DebugBreakDto>();

        public List<DebugChapterDto> ExistingChapters { get; set; } = new List<DebugChapterDto>();

        public List<DebugChapterDto> ResultingChapters { get; set; } = new List<DebugChapterDto>();

        public string Message { get; set; }
    }

    public class DebugChapterActionResponse
    {
        public string ItemId { get; set; }

        public string Status { get; set; }

        public int ChapterCount { get; set; }

        public List<DebugChapterDto> Chapters { get; set; } = new List<DebugChapterDto>();
    }

    public class DebugConfigResponse
    {
        public List<string> Changed { get; set; } = new List<string>();

        public DebugConfigSummary Config { get; set; }
    }

    /// <summary>Admin-only debug and remote-control endpoints.</summary>
    public class DebugService : IService, IRequiresRequest
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ILogger _logger;

        public IRequest Request { get; set; }

        public DebugService(ILibraryManager libraryManager, IItemRepository itemRepository, IMediaEncoder mediaEncoder, ILogManager logManager)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _mediaEncoder = mediaEncoder;
            _logger = logManager.GetLogger("We'll Be Right Back");
        }

        private static Plugin P => Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");

        private static RollingDebugLog Log => P.DebugLog;

        public object Get(GetRightBackDebugStatus request)
        {
            var disabled = CheckEnabled();
            if (disabled != null)
            {
                return disabled;
            }
            var plugin = P;
            var config = plugin.Configuration;
            var snapshotDir = plugin.SnapshotDirectoryResolved;
            int snapshotCount = 0;
            try
            {
                snapshotCount = Directory.Exists(snapshotDir) ? Directory.GetFiles(snapshotDir, "*.json").Length : 0;
            }
            catch (Exception ex)
            {
                Log.Warn("debug", "Could not count snapshots: " + ex.Message);
            }

            var prober = new EmbyFfmpegProber(_mediaEncoder, _logger, config.FfmpegPath, Log);
            var ffmpeg = prober.ResolveFfmpegPath();
            bool exists;
            try
            {
                exists = File.Exists(ffmpeg);
            }
            catch (Exception)
            {
                exists = false;
            }

            Log.Debug("debug", "Status requested");
            return new DebugStatusResponse
            {
                PluginName = plugin.Name,
                PluginVersion = plugin.Version?.ToString(),
                EnableDebugEndpoints = config.EnableDebugEndpoints,
                DryRunPreviewOnly = config.DryRunPreviewOnly,
                Config = Summarize(config),
                SnapshotDirectory = snapshotDir,
                SnapshotFileCount = snapshotCount,
                FfmpegPath = ffmpeg,
                FfmpegExists = exists,
                LogEntryCount = Log.Count,
                LogFilePath = Log.FilePath,
                LastScanSummary = plugin.LastScanSummary,
                FillerClipCount = Filler.EmbyFillerIndexService.Instance.GetIndex(_libraryManager).Count,
                FillerLibraryName = config.FillerLibraryName,
                FillerIndexStatus = Filler.EmbyFillerIndexService.Instance.LastStatus,
                LastScanUtc = plugin.LastScanUtc
            };
        }

        public object Get(GetRightBackDebugLogs request)
        {
            var disabled = CheckEnabled();
            if (disabled != null)
            {
                return disabled;
            }
            int lines = request.Lines ?? 200;
            lines = Math.Max(1, Math.Min(1000, lines));
            var entries = Log.GetRecent(lines, request.Category, request.Level);
            var response = new DebugLogsResponse();
            foreach (var e in entries)
            {
                response.Entries.Add(new DebugLogEntryDto
                {
                    TimestampUtc = e.TimestampUtc,
                    Level = e.Level.ToString(),
                    Category = e.Category,
                    Message = e.Message,
                    ItemId = e.ItemId
                });
            }
            response.Count = response.Entries.Count;
            return response;
        }

        public object Get(GetRightBackDebugChapters request)
        {
            var disabled = CheckEnabled();
            if (disabled != null)
            {
                return disabled;
            }
            var item = FindItem(request.ItemId);
            if (item == null)
            {
                return NotFound("Item not found: " + request.ItemId);
            }
            var itemId = IdOf(item);
            var store = new EmbyChapterStore(_itemRepository, _libraryManager, Log);
            var snapshots = P.GetSnapshotStore();
            var snapshot = snapshots.Load(itemId);

            var response = new DebugChaptersResponse
            {
                ItemId = itemId,
                Name = item.Name,
                Type = item.GetType().Name,
                Path = item.Path,
                DurationSeconds = DurationOf(item),
                CurrentChapters = ToDtos(store.GetChapters(itemId)),
                SnapshotExists = snapshot != null
            };
            if (snapshot != null)
            {
                response.SnapshotOriginalChapterCount = snapshot.OriginalChapters.Count;
                response.SnapshotUndone = snapshot.Undone;
                foreach (var m in snapshot.AppliedBreakMarks)
                {
                    response.SavedBreakMarks.Add(ToDto(m));
                }
            }
            Log.Info("debug", "Chapters inspected: " + response.CurrentChapters.Count + " chapter(s), snapshot " + (snapshot != null ? "yes" : "no"), itemId);
            return response;
        }

        public object Post(PostRightBackDebugScanItem request)
        {
            var disabled = CheckEnabled();
            if (disabled != null)
            {
                return disabled;
            }
            var item = FindItem(request.ItemId);
            if (item == null)
            {
                return NotFound("Item not found: " + request.ItemId);
            }
            if (string.IsNullOrEmpty(item.Path) || !File.Exists(item.Path))
            {
                return BadRequest("Item has no local media file: " + item.Path);
            }

            var plugin = P;
            var config = plugin.Configuration;
            if (!Plugin.ScanLock.Wait(0))
            {
                Log.Warn("scan", "Single-item scan refused: another scan is running", IdOf(item));
                return Error(409, "Another scan is running. Try again when it finishes.");
            }
            try
            {
                return ScanItemCore(request, item);
            }
            finally
            {
                Plugin.ScanLock.Release();
            }
        }

        private object ScanItemCore(PostRightBackDebugScanItem request, BaseItem item)
        {
            var plugin = P;
            var config = plugin.Configuration;
            if (OriginalFillerScanRunner.ShouldSkipScan(OriginalFillerHost.ToScanItem(_libraryManager, item)))
            {
                var skipped = new DebugScanItemResponse
                {
                    ItemId = IdOf(item),
                    Name = item.Name,
                    DryRun = true,
                    DurationSeconds = DurationOf(item),
                    Message = OriginalFillerPolicy.SkipReason
                };
                Log.Info("scan", skipped.Message, skipped.ItemId);
                return skipped;
            }
            // DryRun defaults to true. While DryRunPreviewOnly is on, DryRun=false alone stays a dry run
            // unless the caller explicitly passes ForceWrite=true.
            bool dryRun = DebugScanWritePolicy.IsDryRun(request.DryRun, request.ForceWrite, config.DryRunPreviewOnly);
            bool forcedPreview = DebugScanWritePolicy.ForcedByPreviewSetting(request.DryRun, request.ForceWrite, config.DryRunPreviewOnly);
            var itemId = IdOf(item);
            var sw = Stopwatch.StartNew();
            Log.Info("scan", "Single-item scan started for " + item.Name + " (dryRun=" + dryRun + ")", itemId);

            try
            {
                var store = new EmbyChapterStore(_itemRepository, _libraryManager, Log);
                var snapshots = plugin.GetSnapshotStore();
                var planner = new ChapterMergePlanner(BuildWriteOptions(config));
                var coordinator = new ChapterWriteCoordinator(store, snapshots, planner)
                {
                    IdentityProvider = id => IdentityOf(_libraryManager, id)
                };
                var detection = BuildDetectionOptions(config);
                var scorer = new BreakPointScorer(detection);
                var prober = new EmbyFfmpegProber(_mediaEncoder, _logger, config.FfmpegPath, Log);

                var existing = store.GetChapters(itemId);
                Log.Info("scan", "Existing chapters: " + existing.Count, itemId);

                double duration = DurationOf(item);
                var timeout = TimeSpan.FromMinutes(Math.Max(1, config.PerItemTimeoutMinutes));
                var analysis = prober.AnalyzeAsync(item.Path, detection, duration > 0 ? duration : (double?)null, timeout, CancellationToken.None)
                    .GetAwaiter().GetResult();

                string breakMode;
                var breaks = Detection.BreakSelection.Choose(item, scorer, analysis.Detections, duration, config, out breakMode);
                Log.Info("scan", "Detected " + breaks.Count + " break(s) (" + breakMode + ")", itemId);

                var response = new DebugScanItemResponse
                {
                    ItemId = itemId,
                    Name = item.Name,
                    DryRun = dryRun,
                    DurationSeconds = duration,
                    FfmpegExitCode = analysis.ExitCode,
                    FfmpegTimedOut = analysis.TimedOut,
                    BlackIntervals = analysis.Detections.BlackIntervals.Count,
                    SilenceIntervals = analysis.Detections.SilenceIntervals.Count,
                    SceneChanges = analysis.Detections.SceneChanges.Count,
                    ExistingChapters = ToDtos(existing)
                };
                for (int i = 0; i < breaks.Count; i++)
                {
                    response.DetectedBreaks.Add(new DebugBreakDto
                    {
                        Seconds = Math.Round(breaks[i].StartSeconds, 3),
                        Timestamp = Scanning.PreviewReport.FormatTimestamp(breaks[i].StartSeconds),
                        Confidence = breaks[i].Confidence,
                        Source = breaks[i].Source.ToString(),
                        Label = planner.BreakLabelPrefix + " " + (i + 1)
                    });
                }

                if (analysis.TimedOut || analysis.ExitCode != 0)
                {
                    response.Message = analysis.TimedOut
                        ? "ffmpeg timed out; nothing written"
                        : "ffmpeg exited with code " + analysis.ExitCode.ToString(CultureInfo.InvariantCulture) + "; nothing written";
                    response.ResultingChapters = ToDtos(existing);
                    Log.Warn("scan", response.Message, itemId);
                }
                else if (dryRun)
                {
                    response.ResultingChapters = ToDtos(planner.Merge(existing, ToApplied(breaks)));
                    response.Message = forcedPreview
                        ? "Dry run: nothing written because DryRunPreviewOnly is on. Pass ForceWrite=true together with DryRun=false to write. ResultingChapters shows what would be saved."
                        : "Dry run: nothing written. ResultingChapters shows what would be saved.";
                    Log.Info("scan", response.Message, itemId);
                }
                else if (breaks.Count == 0)
                {
                    response.ResultingChapters = ToDtos(existing);
                    response.Message = "No breaks found; nothing written";
                    Log.Info("scan", response.Message, itemId);
                }
                else
                {
                    var result = coordinator.Apply(itemId, breaks);
                    response.Written = true;
                    response.SnapshotCreated = result.SnapshotCreated;
                    response.ResultingChapters = ToDtos(store.GetChapters(itemId));
                    response.Message = "Wrote " + breaks.Count + " break mark(s)" + (result.SnapshotCreated ? " (original chapters snapshotted)" : string.Empty);
                    if (result.SnapshotCreated)
                    {
                        Log.Info("snapshot", "Saved original chapters before first write", itemId);
                    }
                    Log.Info("write", response.Message, itemId);
                }

                sw.Stop();
                response.ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 3);
                plugin.LastScanUtc = DateTime.UtcNow;
                plugin.LastScanSummary = "Single-item scan of " + item.Name + ": " + response.Message;
                Log.Info("scan", "Single-item scan finished in " + response.ElapsedSeconds.ToString(CultureInfo.InvariantCulture) + " s", itemId);
                return response;
            }
            catch (Exception ex)
            {
                Log.Error("scan", ex, itemId);
                _logger.ErrorException("We'll Be Right Back: debug scan failed", ex);
                return Error(500, "Scan failed: " + ex.Message);
            }
        }

        public object Post(PostRightBackDebugUndo request)
        {
            return RunChapterAction(request.ItemId, "undo", request.Force == true);
        }

        public object Post(PostRightBackDebugRepair request)
        {
            return RunChapterAction(request.ItemId, "repair", request.Force == true);
        }

        public object Post(PostRightBackDebugConfig request)
        {
            var disabled = CheckEnabled();
            if (disabled != null)
            {
                return disabled;
            }
            var plugin = P;
            var config = plugin.Configuration;
            var changed = new List<string>();

            if (request.BlackMinDurationSeconds.HasValue && (request.BlackMinDurationSeconds.Value <= 0 || request.BlackMinDurationSeconds.Value > 60))
            {
                return BadRequest("BlackMinDurationSeconds must be between 0 and 60.");
            }
            if (request.SilenceNoiseDb.HasValue && (request.SilenceNoiseDb.Value > 0 || request.SilenceNoiseDb.Value < -120))
            {
                return BadRequest("SilenceNoiseDb must be between -120 and 0.");
            }
            if (request.MinSpacingSeconds.HasValue && (request.MinSpacingSeconds.Value < 0 || request.MinSpacingSeconds.Value > 7200))
            {
                return BadRequest("MinSpacingSeconds must be between 0 and 7200.");
            }
            if (request.MaxItemsPerRun.HasValue && request.MaxItemsPerRun.Value < 0)
            {
                return BadRequest("MaxItemsPerRun cannot be negative.");
            }
            if (request.BreakLabelPrefix != null && (string.IsNullOrWhiteSpace(request.BreakLabelPrefix) || request.BreakLabelPrefix.Length > 60))
            {
                return BadRequest("BreakLabelPrefix must be 1-60 characters.");
            }

            if (request.DryRunPreviewOnly.HasValue) { config.DryRunPreviewOnly = request.DryRunPreviewOnly.Value; changed.Add("DryRunPreviewOnly"); }
            if (request.EnableDebugEndpoints.HasValue) { config.EnableDebugEndpoints = request.EnableDebugEndpoints.Value; changed.Add("EnableDebugEndpoints"); }
            if (request.BlackMinDurationSeconds.HasValue) { config.BlackMinDurationSeconds = request.BlackMinDurationSeconds.Value; changed.Add("BlackMinDurationSeconds"); }
            if (request.SilenceNoiseDb.HasValue) { config.SilenceNoiseDb = request.SilenceNoiseDb.Value; changed.Add("SilenceNoiseDb"); }
            if (request.MinSpacingSeconds.HasValue) { config.MinSpacingSeconds = request.MinSpacingSeconds.Value; changed.Add("MinSpacingSeconds"); }
            if (request.MaxItemsPerRun.HasValue) { config.OvernightMaxItems = request.MaxItemsPerRun.Value; changed.Add("MaxItemsPerRun"); }
            if (request.BreakLabelPrefix != null) { config.BreakChapterLabel = request.BreakLabelPrefix.Trim(); changed.Add("BreakLabelPrefix"); }

            plugin.UpdateConfiguration(config);
            Log.Warn("config", "Config updated through debug API: " + (changed.Count == 0 ? "no changes" : string.Join(", ", changed))
                + ". EnableDebugEndpoints=" + config.EnableDebugEndpoints + ", DryRunPreviewOnly=" + config.DryRunPreviewOnly);

            return new DebugConfigResponse { Changed = changed, Config = Summarize(config) };
        }

        internal static ChapterItemIdentity IdentityOf(ILibraryManager libraryManager, string itemId)
        {
            long id;
            if (libraryManager == null || !long.TryParse(itemId, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out id))
            {
                return null;
            }
            var item = libraryManager.GetItemById(id);
            if (item == null)
            {
                return null;
            }
            var seconds = DurationOf(item);
            return new ChapterItemIdentity { MediaPath = item.Path, DurationSeconds = seconds > 0 ? seconds : (double?)null };
        }

        private object RunChapterAction(string requestedId, string action, bool force = false)
        {
            var disabled = CheckEnabled();
            if (disabled != null)
            {
                return disabled;
            }
            var item = FindItem(requestedId);
            if (item == null)
            {
                return NotFound("Item not found: " + requestedId);
            }
            var itemId = IdOf(item);
            if (action == "repair" && OriginalFillerScanRunner.ShouldSkipRepair(OriginalFillerHost.ToScanItem(_libraryManager, item)))
            {
                var skippedStore = new EmbyChapterStore(_itemRepository, _libraryManager, Log);
                var skippedChapters = skippedStore.GetChapters(itemId);
                Log.Info("repair", OriginalFillerPolicy.SkipReason, itemId);
                return new DebugChapterActionResponse
                {
                    ItemId = itemId,
                    Status = OriginalFillerPolicy.SkipReason,
                    ChapterCount = skippedChapters.Count,
                    Chapters = ToDtos(skippedChapters)
                };
            }
            try
            {
                var store = new EmbyChapterStore(_itemRepository, _libraryManager, Log);
                var snapshots = P.GetSnapshotStore();
                var log = Log;
                var coordinator = new ChapterWriteCoordinator(store, snapshots, new ChapterMergePlanner(BuildWriteOptions(P.Configuration)))
                {
                    IdentityProvider = id => IdentityOf(_libraryManager, id),
                    ForceIdentityMismatch = force,
                    Warn = (category, message, id) => log.Warn(category, message, id)
                };
                var result = action == "undo" ? coordinator.Undo(itemId) : coordinator.Repair(itemId);
                var chapters = store.GetChapters(itemId);
                Log.Info(action, char.ToUpperInvariant(action[0]) + action.Substring(1) + " result: " + result.Outcome + ", " + chapters.Count + " chapter(s)", itemId);
                return new DebugChapterActionResponse
                {
                    ItemId = itemId,
                    Status = result.Outcome.ToString(),
                    ChapterCount = chapters.Count,
                    Chapters = ToDtos(chapters)
                };
            }
            catch (Exception ex)
            {
                Log.Error(action, ex, itemId);
                return Error(500, action + " failed: " + ex.Message);
            }
        }

        private object CheckEnabled()
        {
            if (P.Configuration.EnableDebugEndpoints)
            {
                return null;
            }
            Log.Warn("debug", "Debug endpoint called while EnableDebugEndpoints is false");
            return Error(403, "RightBack debug endpoints are disabled (EnableDebugEndpoints = false).");
        }

        private object Error(int status, string message)
        {
            if (Request?.Response != null)
            {
                Request.Response.StatusCode = status;
            }
            return new DebugErrorResponse { Error = message };
        }

        private object NotFound(string message) => Error(404, message);

        private object BadRequest(string message) => Error(400, message);

        private BaseItem FindItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                return null;
            }
            itemId = itemId.Trim();
            if (long.TryParse(itemId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var internalId))
            {
                return _libraryManager.GetItemById(internalId);
            }
            if (Guid.TryParse(itemId, out var guid))
            {
                return _libraryManager.GetItemById(guid);
            }
            return null;
        }

        private static string IdOf(BaseItem item) => item.InternalId.ToString(CultureInfo.InvariantCulture);

        private static double DurationOf(BaseItem item) => (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond;

        internal static ChapterWriteOptions BuildWriteOptions(PluginConfiguration config)
        {
            return new ChapterWriteOptions
            {
                BreakLabelPrefix = string.IsNullOrWhiteSpace(config.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel,
                StripUniformAutoChapters = config.StripUniformAutoChapters,
                UniformFilter = new UniformChapterFilterOptions
                {
                    IntervalSeconds = config.AutoChapterIntervalSeconds > 0 ? config.AutoChapterIntervalSeconds : 300,
                    ToleranceSeconds = Math.Max(0, config.AutoChapterToleranceSeconds)
                }
            };
        }

        internal static BreakDetectionOptions BuildDetectionOptions(PluginConfiguration config)
        {
            return new BreakDetectionOptions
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
        }

        private static List<AppliedBreakMark> ToApplied(IEnumerable<BreakMark> breaks)
        {
            return breaks.Select(b => new AppliedBreakMark
            {
                StartPositionTicks = b.StartPositionTicks,
                Label = b.Label,
                Confidence = b.Confidence,
                Source = b.Source
            }).ToList();
        }

        private static DebugConfigSummary Summarize(PluginConfiguration c)
        {
            return new DebugConfigSummary
            {
                EnableDebugEndpoints = c.EnableDebugEndpoints,
                DryRunPreviewOnly = c.DryRunPreviewOnly,
                BreakLabelPrefix = c.BreakChapterLabel,
                AutoChapterIntervalSeconds = c.AutoChapterIntervalSeconds,
                OvernightScanHour = c.OvernightScanHour,
                MaxItemsPerRun = c.OvernightMaxItems,
                ScanEpisodes = c.ScanEpisodes,
                ScanMovies = c.ScanMovies,
                BlackMinDurationSeconds = c.BlackMinDurationSeconds,
                SilenceNoiseDb = c.SilenceNoiseDb,
                MinSpacingSeconds = c.MinSpacingSeconds,
                MinConfidenceScore = c.MinConfidenceScore
            };
        }

        private static DebugBreakDto ToDto(AppliedBreakMark m)
        {
            return new DebugBreakDto
            {
                Seconds = Math.Round(m.StartSeconds, 3),
                Timestamp = Scanning.PreviewReport.FormatTimestamp(m.StartSeconds),
                Confidence = m.Confidence,
                Source = m.Source.ToString(),
                Label = m.Label
            };
        }

        private static List<DebugChapterDto> ToDtos(IEnumerable<ChapterEntry> chapters)
        {
            var list = new List<DebugChapterDto>();
            foreach (var c in chapters)
            {
                list.Add(new DebugChapterDto
                {
                    Seconds = Math.Round(c.StartSeconds, 3),
                    Timestamp = Scanning.PreviewReport.FormatTimestamp(c.StartSeconds),
                    Name = c.Name,
                    MarkerType = c.MarkerKind.ToString(),
                    ChapterIndex = c.ChapterIndex,
                    ImageTag = c.ImageTag
                });
            }
            return list;
        }
    }
}
