using System;
using System.Collections.Generic;
using RightBack.Core.Abstractions;
using RightBack.Core.Chapters;
using RightBack.Core.Models;

namespace RightBack.Core.LiveTv
{
    /// <summary>One library item the break scanner may look at.</summary>
    public sealed class OriginalFillerScanItem
    {
        public string ItemId { get; set; }

        public List<string> Tags { get; set; } = new List<string>();

        public List<string> SeriesTags { get; set; } = new List<string>();

        public List<string> SeasonTags { get; set; } = new List<string>();

        public bool OriginalFiller
        {
            get { return OriginalFillerPolicy.Applies(Tags, SeriesTags, SeasonTags); }
        }
    }

    /// <summary>What one scan, repair, or undo did to an item.</summary>
    public sealed class OriginalFillerScanResult
    {
        public string ItemId { get; set; }

        public string Action { get; set; }

        public bool DetectionRan { get; set; }

        public bool ChaptersSaved { get; set; }

        public IReadOnlyList<ChapterEntry> Chapters { get; set; }
    }

    /// <summary>
    /// Shared scan, repair, and undo decisions. Hosts call this before ffmpeg or a chapter write.
    /// A tagged item is skipped and its chapters stay as they are. Undo still restores them.
    /// </summary>
    public static class OriginalFillerScanRunner
    {
        public static bool ShouldSkipScan(OriginalFillerScanItem item)
        {
            return item != null && item.OriginalFiller;
        }

        public static bool ShouldSkipRepair(OriginalFillerScanItem item)
        {
            return item != null && item.OriginalFiller;
        }

        public static List<OriginalFillerScanResult> RunOvernight(
            IList<OriginalFillerScanItem> items,
            IChapterStore store,
            Func<OriginalFillerScanItem, bool> detect,
            ChapterWriteCoordinator repair)
        {
            var results = new List<OriginalFillerScanResult>();
            if (items == null)
            {
                return results;
            }
            for (int i = 0; i < items.Count; i++)
            {
                results.Add(ScanOne(items[i], store, detect, repair));
            }
            return results;
        }

        public static OriginalFillerScanResult ScanOne(
            OriginalFillerScanItem item,
            IChapterStore store,
            Func<OriginalFillerScanItem, bool> detect,
            ChapterWriteCoordinator repair)
        {
            var result = new OriginalFillerScanResult { ItemId = item != null ? item.ItemId : null };
            if (item == null || store == null)
            {
                result.Action = "Skipped: missing item";
                return result;
            }
            result.Chapters = store.GetChapters(item.ItemId);
            if (ShouldSkipScan(item))
            {
                result.Action = OriginalFillerPolicy.SkipReason;
                return result;
            }
            if (repair != null)
            {
                var repaired = repair.Repair(item.ItemId);
                if (repaired.Outcome == ChapterWriteOutcome.Repaired || repaired.Outcome == ChapterWriteOutcome.AlreadyUpToDate)
                {
                    result.Action = repaired.Outcome == ChapterWriteOutcome.Repaired
                        ? "Repaired saved break marks"
                        : "Skipped: already has saved break marks";
                    result.ChaptersSaved = repaired.Outcome == ChapterWriteOutcome.Repaired;
                    result.Chapters = store.GetChapters(item.ItemId);
                    return result;
                }
            }
            result.DetectionRan = true;
            bool wrote = detect != null && detect(item);
            result.ChaptersSaved = wrote;
            result.Chapters = store.GetChapters(item.ItemId);
            result.Action = wrote ? "Wrote break marks" : "No breaks found";
            return result;
        }

        public static OriginalFillerScanResult RepairOne(OriginalFillerScanItem item, IChapterStore store, ChapterWriteCoordinator repair)
        {
            var result = new OriginalFillerScanResult { ItemId = item != null ? item.ItemId : null };
            if (item == null || store == null)
            {
                result.Action = "Skipped: missing item";
                return result;
            }
            result.Chapters = store.GetChapters(item.ItemId);
            if (ShouldSkipRepair(item))
            {
                result.Action = OriginalFillerPolicy.SkipReason;
                return result;
            }
            if (repair == null)
            {
                result.Action = "Skipped: nothing to repair";
                return result;
            }
            var repaired = repair.Repair(item.ItemId);
            result.Action = repaired.Outcome.ToString();
            result.ChaptersSaved = repaired.Outcome == ChapterWriteOutcome.Repaired;
            result.Chapters = store.GetChapters(item.ItemId);
            return result;
        }

        public static OriginalFillerScanResult UndoOne(OriginalFillerScanItem item, IChapterStore store, ChapterWriteCoordinator undo)
        {
            var result = new OriginalFillerScanResult { ItemId = item != null ? item.ItemId : null };
            if (item == null || store == null || undo == null)
            {
                result.Action = "Skipped: missing item";
                return result;
            }
            var undone = undo.Undo(item.ItemId);
            result.Action = undone.Outcome.ToString();
            result.ChaptersSaved = undone.Outcome == ChapterWriteOutcome.Undone;
            result.Chapters = store.GetChapters(item.ItemId);
            return result;
        }
    }
}
