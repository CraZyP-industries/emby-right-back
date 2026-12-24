using System;
using System.Collections.Generic;
using System.IO;
using RightBack.Core.Encoding;

namespace RightBack.Core.Filler
{
    public sealed class FillerStagingClipInput
    {
        public string Path { get; set; }

        public MediaProbeInfo Probe { get; set; }

        public double? MeanVolumeDb { get; set; }
    }

    /// <summary>
    /// Plans and optionally applies staging moves. Dry-run writes a report and touches no media files.
    /// Accepted clips land in _inbox-accepted for a human to file.
    /// </summary>
    public static class FillerStagingScanner
    {
        public static List<string> ListVideoFiles(string root)
        {
            var list = new List<string>();
            string full;
            if (string.IsNullOrWhiteSpace(root) || !FillerStagingPaths.TryGetFullPath(root, out full) || !Directory.Exists(full))
            {
                return list;
            }
            try
            {
                foreach (var file in Directory.GetFiles(full, "*", SearchOption.AllDirectories))
                {
                    if (!FillerStagingPaths.IsVideoFile(file))
                    {
                        continue;
                    }
                    string safe;
                    if (!FillerStagingPaths.TryResolveSafeFile(full, file, out safe))
                    {
                        continue;
                    }
                    list.Add(safe);
                }
            }
            catch (Exception)
            {
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        private static void AddAllVideos(string root, HashSet<string> seen, List<string> list)
        {
            foreach (var file in ListVideoFiles(root))
            {
                if (seen.Add(file))
                {
                    list.Add(file);
                }
            }
        }

        private static void AddTopLevelVideos(string root, HashSet<string> seen, List<string> list)
        {
            string full;
            if (string.IsNullOrWhiteSpace(root) || !FillerStagingPaths.TryGetFullPath(root, out full) || !Directory.Exists(full))
            {
                return;
            }
            try
            {
                foreach (var file in Directory.GetFiles(full, "*", SearchOption.TopDirectoryOnly))
                {
                    if (!FillerStagingPaths.IsVideoFile(file))
                    {
                        continue;
                    }
                    string safe;
                    if (!FillerStagingPaths.TryResolveSafeFile(full, file, out safe))
                    {
                        continue;
                    }
                    if (seen.Add(safe))
                    {
                        list.Add(safe);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// Drop-zone videos on a read-only mount: top-level files in the library root and
        /// anything under a _inbox folder. Catalog subfolders stay untouched.
        /// </summary>
        public static List<string> ListReadOnlyDropFiles(string libraryRoot, FillerStagingSettings settings)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<string>();
            settings = settings ?? new FillerStagingSettings();
            AddTopLevelVideos(libraryRoot, seen, list);
            string lib;
            if (FillerStagingPaths.TryGetFullPath(libraryRoot ?? string.Empty, out lib))
            {
                AddAllVideos(Path.Combine(lib, FillerStagingPaths.InboxFolderName), seen, list);
            }
            foreach (var root in settings.ParsedReadOnlyRoots())
            {
                string full;
                if (FillerStagingPaths.TryGetFullPath(root, out full))
                {
                    AddAllVideos(Path.Combine(full, FillerStagingPaths.InboxFolderName), seen, list);
                }
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public static FillerStagingReport MergeReports(FillerStagingReport first, FillerStagingReport second)
        {
            if (first == null)
            {
                return second;
            }
            if (second == null)
            {
                return first;
            }
            second.Considered += first.Considered;
            second.Accepted += first.Accepted;
            second.Flagged += first.Flagged;
            second.Moved += first.Moved;
            second.Copied += first.Copied;
            second.Refused += first.Refused;
            second.SkippedGrowing += first.SkippedGrowing;
            var items = new List<FillerStagingItemReport>();
            if (first.Items != null)
            {
                items.AddRange(first.Items);
            }
            if (second.Items != null)
            {
                items.AddRange(second.Items);
            }
            second.Items = items;
            second.StartedUtc = first.StartedUtc < second.StartedUtc ? first.StartedUtc : second.StartedUtc;
            second.Summary = (second.DryRun ? "Preview only. " : "Apply. ")
                + second.Considered + " clip(s), "
                + second.Accepted + " accepted, "
                + second.Flagged + " flagged, "
                + second.Moved + " moved, "
                + second.Copied + " copied, "
                + second.Refused + " refused, "
                + second.SkippedGrowing + " still growing.";
            return second;
        }

        public static bool IsSettled(string path, int settleSeconds)
        {
            if (settleSeconds <= 0)
            {
                return true;
            }
            try
            {
                var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
                return age.TotalSeconds >= settleSeconds;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static FillerStagingReport Run(IList<FillerStagingClipInput> clips, FillerStagingSettings settings, bool apply)
        {
            settings = settings ?? new FillerStagingSettings();
            bool dryRun = !apply || settings.DryRun;
            var report = new FillerStagingReport
            {
                StartedUtc = DateTime.UtcNow,
                DryRun = dryRun,
                AllowCopyFromReadOnly = settings.AllowCopyFromReadOnly,
                MaxClipSeconds = settings.ClampedMaxClipSeconds,
                InboxPath = FillerStagingPaths.ResolveInboxPath(settings),
                ReviewRoot = FillerStagingPaths.ResolveReviewRoot(settings, allowWriteProbe: !dryRun),
                AcceptedRoot = FillerStagingPaths.ResolveAcceptedRoot(settings, allowWriteProbe: !dryRun)
            };

            if (clips != null)
            {
                foreach (var clip in clips)
                {
                    Consider(clip, settings, dryRun, report);
                }
            }

            report.FinishedUtc = DateTime.UtcNow;
            report.Summary = (dryRun ? "Preview only. " : "Apply. ")
                + report.Considered + " clip(s), "
                + report.Accepted + " accepted, "
                + report.Flagged + " flagged, "
                + report.Moved + " moved, "
                + report.Copied + " copied, "
                + report.Refused + " refused, "
                + report.SkippedGrowing + " still growing.";
            if (!string.IsNullOrWhiteSpace(settings.ReportDirectory))
            {
                try
                {
                    FillerStagingReport.WritePreview(settings.ReportDirectory, report);
                }
                catch (Exception)
                {
                }
            }
            return report;
        }

        /// <summary>
        /// Copy-only import from a read-only mount into the writable sibling inbox.
        /// Default AllowCopyFromReadOnly=false leaves every source file in place and reports only.
        /// </summary>
        public static FillerStagingReport ImportFromReadOnly(IList<string> sourceFiles, FillerStagingSettings settings, bool apply)
        {
            settings = settings ?? new FillerStagingSettings();
            bool dryRun = !apply || settings.DryRun;
            var inbox = FillerStagingPaths.ResolveInboxPath(settings);
            var report = new FillerStagingReport
            {
                StartedUtc = DateTime.UtcNow,
                DryRun = dryRun,
                AllowCopyFromReadOnly = settings.AllowCopyFromReadOnly,
                MaxClipSeconds = settings.ClampedMaxClipSeconds,
                InboxPath = inbox,
                ReviewRoot = FillerStagingPaths.ResolveReviewRoot(settings, allowWriteProbe: !dryRun),
                AcceptedRoot = FillerStagingPaths.ResolveAcceptedRoot(settings, allowWriteProbe: !dryRun)
            };

            if (sourceFiles != null)
            {
                foreach (var source in sourceFiles)
                {
                    report.Considered++;
                    var item = new FillerStagingItemReport { Path = source };
                    if (!FillerStagingPaths.IsReadOnlyLocation(source, settings, allowWriteProbe: !dryRun))
                    {
                        item.Action = "skip";
                        item.Message = "Source is not on a read-only mount.";
                        report.Items.Add(item);
                        continue;
                    }
                    if (!settings.AllowCopyFromReadOnly)
                    {
                        item.Action = "report-only";
                        item.Refused = true;
                        item.Message = "Read-only mount is report-only. File left in place.";
                        report.Refused++;
                        report.Items.Add(item);
                        continue;
                    }
                    if (string.IsNullOrEmpty(inbox) || FillerStagingPaths.IsReadOnlyLocation(inbox, settings, allowWriteProbe: !dryRun))
                    {
                        item.Action = "refused";
                        item.Refused = true;
                        item.Message = "Writable sibling inbox is missing or read-only.";
                        report.Refused++;
                        report.Items.Add(item);
                        continue;
                    }
                    var dest = Path.Combine(inbox, Path.GetFileName(source) ?? "clip");
                    item.DestinationPath = dest;
                    if (FillerStagingImportLedger.AlreadyImported(source, settings))
                    {
                        item.Action = "skip";
                        item.Message = "Read-only source was already imported. Source stays on the mount.";
                        report.Items.Add(item);
                        continue;
                    }
                    item.Action = dryRun ? "would-copy" : "copy";
                    item.Message = "Copy-only staging into the sibling inbox. Source stays on the read-only mount.";
                    if (!dryRun)
                    {
                        var moved = FillerStagingMover.Transfer(source, dest, settings, copyOnly: true);
                        item.DestinationPath = moved.DestinationPath;
                        item.Message = moved.Message;
                        item.Refused = moved.Refused;
                        if (moved.Copied)
                        {
                            report.Copied++;
                            FillerStagingImportLedger.Record(source, moved.DestinationPath ?? dest, settings);
                        }
                        if (moved.Refused)
                        {
                            report.Refused++;
                        }
                    }
                    report.Items.Add(item);
                }
            }

            report.FinishedUtc = DateTime.UtcNow;
            report.Summary = (dryRun ? "Preview only. " : "Apply. ")
                + "Read-only import: " + report.Considered + " clip(s), "
                + report.Copied + " copied, " + report.Refused + " refused.";
            if (!string.IsNullOrWhiteSpace(settings.ReportDirectory))
            {
                try
                {
                    FillerStagingReport.WritePreview(settings.ReportDirectory, report);
                }
                catch (Exception)
                {
                }
            }
            return report;
        }

        private static void Consider(FillerStagingClipInput clip, FillerStagingSettings settings, bool dryRun, FillerStagingReport report)
        {
            if (clip == null || string.IsNullOrWhiteSpace(clip.Path))
            {
                return;
            }
            report.Considered++;
            var item = new FillerStagingItemReport { Path = clip.Path };
            if (!FillerStagingScanner.IsSettled(clip.Path, settings.ClampedSettleSeconds))
            {
                item.Action = "skip-growing";
                item.Message = "File is still growing.";
                report.SkippedGrowing++;
                report.Items.Add(item);
                return;
            }

            var classified = FillerStagingClassifier.Classify(clip.Path, clip.Probe, clip.MeanVolumeDb, settings);
            item.Accepted = classified.Accepted;
            item.Bucket = classified.Bucket;
            item.DurationSeconds = classified.DurationSeconds;
            item.Reasons = classified.Reasons;

            string destRoot = classified.Accepted ? report.AcceptedRoot : report.ReviewRoot;
            string dest = classified.Accepted
                ? Path.Combine(destRoot ?? string.Empty, Path.GetFileName(clip.Path) ?? "clip")
                : FillerStagingPaths.ReviewDestination(destRoot ?? string.Empty, classified.Bucket, clip.Path);
            item.DestinationPath = dest;

            bool sourceReadOnly = FillerStagingPaths.IsReadOnlyLocation(clip.Path, settings, allowWriteProbe: !dryRun);
            if (sourceReadOnly && !settings.AllowCopyFromReadOnly)
            {
                item.Action = "report-only";
                item.Refused = true;
                item.Message = "Read-only mount is report-only. File left in place.";
                report.Refused++;
                if (classified.Accepted) report.Accepted++; else report.Flagged++;
                report.Items.Add(item);
                return;
            }

            if (classified.Accepted)
            {
                report.Accepted++;
                item.Action = dryRun ? "would-accept" : "accept";
            }
            else
            {
                report.Flagged++;
                item.Action = dryRun ? "would-review" : "review";
            }

            if (dryRun)
            {
                item.Message = "Dry run: nothing moved.";
                report.Items.Add(item);
                return;
            }

            bool copyOnly = sourceReadOnly;
            var transfer = FillerStagingMover.Transfer(clip.Path, dest, settings, copyOnly);
            item.DestinationPath = transfer.DestinationPath ?? dest;
            item.Message = transfer.Message;
            item.Refused = transfer.Refused;
            if (transfer.Moved) report.Moved++;
            if (transfer.Copied) report.Copied++;
            if (transfer.Refused) report.Refused++;
            report.Items.Add(item);
        }
    }
}
