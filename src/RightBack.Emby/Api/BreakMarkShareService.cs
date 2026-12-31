using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Services;
using RightBack.Core.Chapters;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/BreakShare/Preview", "GET", Summary = "Preview break-mark sharing (admin). Never writes.")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackBreakSharePreview : IReturn<BreakMarkShareReport>
    {
    }

    [Route("/RightBack/BreakShare/Export", "POST", Summary = "Export saved break marks to the share folder (admin, dry run by default)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackBreakShareExport : IReturn<BreakMarkShareReport>
    {
        /// <summary>Default true. Sidecar files are written only when DryRun is false.</summary>
        public bool? DryRun { get; set; }
    }

    [Route("/RightBack/BreakShare/Import", "POST", Summary = "Import shared break marks (admin, dry run by default)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackBreakShareImport : IReturn<BreakMarkShareReport>
    {
        /// <summary>Default true. Chapter writes also require DryRunPreviewOnly off, or ForceWrite=true.</summary>
        public bool? DryRun { get; set; }

        /// <summary>Required together with DryRun=false while DryRunPreviewOnly is on.</summary>
        public bool? ForceWrite { get; set; }
    }

    public sealed class BreakMarkShareReport
    {
        public bool Enabled { get; set; }

        public bool DryRun { get; set; }

        public bool Wrote { get; set; }

        public string Message { get; set; }

        public int ExportCount { get; set; }

        public int ImportCount { get; set; }

        public int RejectCount { get; set; }

        public List<BreakMarkSharePlanRow> Export { get; set; } = new List<BreakMarkSharePlanRow>();

        public List<BreakMarkSharePlanRow> Import { get; set; } = new List<BreakMarkSharePlanRow>();
    }

    /// <summary>Admin export and import of portable break-mark sidecars. Media files are never written.</summary>
    public class BreakMarkShareService : IService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;

        public BreakMarkShareService(ILibraryManager libraryManager, IItemRepository itemRepository)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
        }

        public object Get(GetRightBackBreakSharePreview request)
        {
            return Run("preview", dryRun: true, writeExport: false, writeImport: false);
        }

        public object Post(PostRightBackBreakShareExport request)
        {
            bool dry = request == null || (request.DryRun ?? true);
            return Run("export", dry, writeExport: !dry, writeImport: false);
        }

        public object Post(PostRightBackBreakShareImport request)
        {
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            bool dry = DebugScanWritePolicy.IsDryRun(request?.DryRun, request?.ForceWrite, config.DryRunPreviewOnly);
            return Run("import", dry, writeExport: false, writeImport: !dry);
        }

        private object Run(string mode, bool dryRun, bool writeExport, bool writeImport)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var report = new BreakMarkShareReport { Enabled = config.EnableBreakMarkSharing, DryRun = dryRun };
            if (!config.EnableBreakMarkSharing)
            {
                report.Message = "Break sharing is off. Nothing was read or written.";
                return report;
            }
            if (string.IsNullOrWhiteSpace(config.BreakMarkShareDirectory) || string.IsNullOrWhiteSpace(config.BreakMarkLibraryRoot))
            {
                report.Message = "Set BreakMarkShareDirectory and BreakMarkLibraryRoot before sharing break marks.";
                return report;
            }
            if ((writeExport || writeImport) && !Plugin.ScanLock.Wait(0))
            {
                report.Message = "Another scan is running. Try again when it finishes.";
                return report;
            }
            try
            {
                return Execute(plugin, config, report, mode, writeExport, writeImport);
            }
            finally
            {
                if (writeExport || writeImport)
                {
                    Plugin.ScanLock.Release();
                }
            }
        }

        private BreakMarkShareReport Execute(Plugin plugin, PluginConfiguration config, BreakMarkShareReport report, string mode, bool writeExport, bool writeImport)
        {
            var store = new BreakMarkShareStore(config.BreakMarkShareDirectory);
            var records = store.LoadAll();
            var chapters = new EmbyChapterStore(_itemRepository, _libraryManager, plugin?.DebugLog);
            var snapshots = plugin.GetSnapshotStore();
            var prefix = string.IsNullOrWhiteSpace(config.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            var planner = new ChapterMergePlanner(new ChapterWriteOptions { BreakLabelPrefix = prefix, StripUniformAutoChapters = config.StripUniformAutoChapters });
            var items = Collect(config, chapters, snapshots, planner, records);
            var plan = BreakMarkSharePlanner.Plan(items, records);
            report.Export = plan.Export;
            report.Import = plan.Import;
            Count(report);

            if (mode == "preview" || (!writeExport && !writeImport))
            {
                report.Message = report.DryRun
                    ? "Preview only. Nothing was written."
                    : "Preview only. Nothing was written.";
                if (mode != "preview")
                {
                    report.Message = "Dry run: nothing written. The plan shows what export or import would do.";
                }
                return report;
            }

            int written = 0;
            if (writeExport)
            {
                foreach (var item in items)
                {
                    var row = Find(plan.Export, item.ItemId);
                    if (row == null || row.Action != "Export")
                    {
                        continue;
                    }
                    store.Save(new BreakMarkShareRecord
                    {
                        RelativePath = item.Identity.RelativePath,
                        FileSize = item.Identity.FileSize,
                        ContentHash = item.Identity.ContentHash,
                        DurationSeconds = item.Identity.DurationSeconds,
                        ProviderIds = item.Identity.ProviderIds,
                        BreakMarks = item.BreakMarks,
                        SourceHost = "emby",
                        ExportedUtc = DateTime.UtcNow
                    });
                    written++;
                }
                report.Wrote = written > 0;
                report.Message = "Exported " + written.ToString(CultureInfo.InvariantCulture) + " sidecar file(s). Media files were not changed.";
                plugin?.DebugLog?.Info("break-share", report.Message);
                return report;
            }

            var coordinator = new ChapterWriteCoordinator(chapters, snapshots, planner)
            {
                IdentityProvider = id => DebugService.IdentityOf(_libraryManager, id),
                Warn = (category, message, id) => plugin?.DebugLog?.Warn(category, message, id)
            };
            var byId = new Dictionary<string, BreakMarkShareLibraryItem>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                byId[item.ItemId] = item;
            }
            foreach (var row in plan.Import)
            {
                if (row.Action != "Import" || string.IsNullOrEmpty(row.ItemId))
                {
                    continue;
                }
                BreakMarkShareLibraryItem item;
                if (!byId.TryGetValue(row.ItemId, out item))
                {
                    continue;
                }
                BreakMarkShareRecord record = FindRecord(records, item.Identity.RelativePath);
                if (record == null || BreakMarkShareIdentityRules.DescribeRejection(record, item.Identity) != null)
                {
                    row.Action = "Reject";
                    row.Reason = "File changed before the write";
                    continue;
                }
                coordinator.Apply(item.ItemId, BreakMarkShareMarks.ToBreakMarks(record.BreakMarks));
                written++;
            }
            report.Wrote = written > 0;
            report.Message = "Imported break marks for " + written.ToString(CultureInfo.InvariantCulture) + " item(s). Media files were not changed.";
            plugin?.DebugLog?.Info("break-share", report.Message);
            Count(report);
            return report;
        }

        private List<BreakMarkShareLibraryItem> Collect(PluginConfiguration config, EmbyChapterStore chapters, FileChapterSnapshotStore snapshots, ChapterMergePlanner planner, List<BreakMarkShareRecord> records)
        {
            var list = new List<BreakMarkShareLibraryItem>();
            var types = new List<string>();
            if (config.ScanEpisodes) types.Add("Episode");
            if (config.ScanMovies) types.Add("Movie");
            if (types.Count == 0)
            {
                return list;
            }
            var found = _libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                IncludeItemTypes = types.ToArray(),
                IsVirtualItem = false
            }) ?? Array.Empty<BaseItem>();
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var record in records)
            {
                var relative = BreakMarkShareIdentityRules.NormalizeRelative(record?.RelativePath);
                if (relative.Length > 0)
                {
                    wanted.Add(relative);
                }
            }
            foreach (var item in found)
            {
                if (item == null || string.IsNullOrEmpty(item.Path) || !File.Exists(item.Path))
                {
                    continue;
                }
                var relative = BreakMarkShareIdentityRules.TryRelativePath(config.BreakMarkLibraryRoot, item.Path);
                if (relative == null)
                {
                    continue;
                }
                var itemId = item.InternalId.ToString(CultureInfo.InvariantCulture);
                var marks = BreakMarkShareMarks.FromChapters(chapters.GetChapters(itemId), planner.BreakLabelPrefix);
                bool interested = marks.Count > 0 || wanted.Contains(relative);
                if (!interested)
                {
                    continue;
                }
                var snapshot = snapshots.Load(itemId);
                var info = new FileInfo(item.Path);
                double duration = (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond;
                list.Add(new BreakMarkShareLibraryItem
                {
                    ItemId = itemId,
                    Name = item.Name,
                    HasPluginBreaks = marks.Count > 0,
                    Undone = snapshot != null && snapshot.Undone,
                    SkipOriginalFiller = OriginalFillerScanRunner.ShouldSkipScan(OriginalFillerHost.ToScanItem(_libraryManager, item)),
                    BreakMarks = marks,
                    Identity = new BreakMarkShareIdentity
                    {
                        RelativePath = relative,
                        FileSize = info.Length,
                        ContentHash = BreakMarkShareIdentityRules.HashFile(item.Path),
                        DurationSeconds = duration > 0 ? duration : (double?)null,
                        ProviderIds = BreakMarkShareIdentityRules.CopyProviderIds(item.ProviderIds)
                    }
                });
            }
            return list;
        }

        private static void Count(BreakMarkShareReport report)
        {
            report.ExportCount = 0;
            report.ImportCount = 0;
            report.RejectCount = 0;
            foreach (var row in report.Export)
            {
                if (row.Action == "Export") report.ExportCount++;
            }
            foreach (var row in report.Import)
            {
                if (row.Action == "Import") report.ImportCount++;
                if (row.Action == "Reject") report.RejectCount++;
            }
        }

        private static BreakMarkSharePlanRow Find(List<BreakMarkSharePlanRow> rows, string itemId)
        {
            foreach (var row in rows)
            {
                if (row.ItemId == itemId)
                {
                    return row;
                }
            }
            return null;
        }

        private static BreakMarkShareRecord FindRecord(List<BreakMarkShareRecord> records, string relative)
        {
            var key = BreakMarkShareIdentityRules.NormalizeRelative(relative);
            foreach (var record in records)
            {
                if (record != null && string.Equals(BreakMarkShareIdentityRules.NormalizeRelative(record.RelativePath), key, StringComparison.OrdinalIgnoreCase))
                {
                    return record;
                }
            }
            return null;
        }
    }
}
