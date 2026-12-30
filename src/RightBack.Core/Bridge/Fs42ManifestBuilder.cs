using System;
using System.Collections.Generic;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Bridge
{
    /// <summary>
    /// Builds the FieldStation42 break manifest from saved per-item snapshots.
    /// Skips snapshots that were undone, have no applied break marks, or have no known media path.
    /// Never touches media files.
    /// </summary>
    public sealed class Fs42ManifestBuilder
    {
        private readonly IChapterSnapshotStore _snapshots;
        private readonly Func<DateTime> _utcNow;

        public Fs42ManifestBuilder(IChapterSnapshotStore snapshots, Func<DateTime> utcNow = null)
        {
            _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public Fs42BreakManifest Build(Func<string, Fs42ItemInfo> itemLookup, IEnumerable<PathPrefixMapping> mappings = null)
        {
            return Build(itemLookup, mappings, null, null);
        }

        /// <summary>
        /// chapterBreakLookup (optional) returns the item's current chapter positions (seconds) whose
        /// names are plugin break marks. It is used when a snapshot has no saved break marks but the
        /// item still carries the plugin's break chapters. chapterLabel is the break chapter label.
        /// </summary>
        public Fs42BreakManifest Build(
            Func<string, Fs42ItemInfo> itemLookup,
            IEnumerable<PathPrefixMapping> mappings,
            Func<string, IList<double>> chapterBreakLookup,
            string chapterLabel)
        {
            if (itemLookup == null)
            {
                throw new ArgumentNullException(nameof(itemLookup));
            }

            var manifest = new Fs42BreakManifest { GeneratedUtc = _utcNow() };

            var snapshots = new List<ChapterSnapshot>();
            var fileStore = _snapshots as FileChapterSnapshotStore;
            if (fileStore != null)
            {
                // Read snapshot files directly so none are missed because of file naming.
                var scan = fileStore.ScanAll();
                manifest.SnapshotFileCount = scan.FileCount;
                snapshots.AddRange(scan.Snapshots);
                foreach (var u in scan.Unreadable)
                {
                    manifest.Skipped.Add(u);
                }
            }
            else
            {
                foreach (var itemId in _snapshots.ListItemIds())
                {
                    var loaded = _snapshots.Load(itemId);
                    if (loaded == null)
                    {
                        manifest.Skipped.Add(itemId + ": snapshot could not be loaded");
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(loaded.ItemId))
                    {
                        loaded.ItemId = itemId;
                    }
                    snapshots.Add(loaded);
                }
                manifest.SnapshotFileCount = snapshots.Count;
            }

            foreach (var snapshot in snapshots)
            {
                var itemId = snapshot.ItemId;
                if (snapshot.Undone)
                {
                    manifest.Skipped.Add(itemId + ": undone");
                    continue;
                }

                var points = new List<double>();
                if (snapshot.AppliedBreakMarks != null)
                {
                    foreach (var m in snapshot.AppliedBreakMarks)
                    {
                        points.Add(Math.Round(m.StartSeconds, 3));
                    }
                }
                if (points.Count == 0 && chapterBreakLookup != null)
                {
                    try
                    {
                        var fromChapters = chapterBreakLookup(itemId);
                        if (fromChapters != null)
                        {
                            foreach (var p in fromChapters)
                            {
                                points.Add(Math.Round(p, 3));
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Fall through to the skip below.
                    }
                }
                if (points.Count == 0)
                {
                    manifest.Skipped.Add(itemId + ": no saved break marks and no '" + (chapterLabel ?? "WBRB Break") + "' chapters on the item");
                    continue;
                }

                Fs42ItemInfo info = null;
                string lookupError = null;
                try
                {
                    info = itemLookup(itemId);
                }
                catch (Exception ex)
                {
                    lookupError = ex.GetType().Name + ": " + ex.Message;
                }
                if (info == null || string.IsNullOrEmpty(info.MediaPath))
                {
                    manifest.Skipped.Add(itemId + ": media path unknown" + (lookupError != null ? " (" + lookupError + ")" : info == null ? " (item not found in library)" : " (item has no path)"));
                    continue;
                }
                if (info.OriginalFiller)
                {
                    manifest.Skipped.Add(itemId + ": tagged wbrb-original-filler");
                    continue;
                }

                var entry = new Fs42BreakExportEntry
                {
                    ItemId = itemId,
                    MediaPath = RemapPath(info.MediaPath, mappings),
                    Title = info.Title,
                    DurationSeconds = info.DurationSeconds
                };
                entry.BreakPointsSeconds.AddRange(points);
                entry.BreakPointsSeconds.Sort();
                manifest.Entries.Add(entry);
            }

            manifest.Entries.Sort((a, b) => string.CompareOrdinal(a.MediaPath, b.MediaPath));
            return manifest;
        }

        /// <summary>
        /// True when the path equals the prefix or continues it after a path separator, so "/media"
        /// matches "/media" and "/media/show.mkv" but never "/media2/show.mkv".
        /// </summary>
        public static bool PrefixMatches(string normalizedPath, string from)
        {
            if (string.IsNullOrEmpty(normalizedPath) || string.IsNullOrEmpty(from))
            {
                return false;
            }
            var prefix = from.TrimEnd('/');
            if (prefix.Length == 0)
            {
                // Prefix "/" matches any absolute path.
                return from[0] == '/' && normalizedPath[0] == '/';
            }
            if (!normalizedPath.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }
            return normalizedPath.Length == prefix.Length || normalizedPath[prefix.Length] == '/';
        }

        /// <summary>Applies the first mapping whose From prefix matches on a path-separator boundary. Handles / and \ in the stored path.</summary>
        public static string RemapPath(string path, IEnumerable<PathPrefixMapping> mappings)
        {
            if (string.IsNullOrEmpty(path) || mappings == null)
            {
                return path;
            }
            foreach (var m in mappings)
            {
                if (m == null || string.IsNullOrEmpty(m.From))
                {
                    continue;
                }
                var from = m.From.Replace('\\', '/');
                var normalized = path.Replace('\\', '/');
                if (PrefixMatches(normalized, from))
                {
                    var trimmedFrom = from.TrimEnd('/');
                    var rest = normalized.Substring(Math.Min(trimmedFrom.Length, normalized.Length));
                    var to = m.To ?? string.Empty;
                    if (rest.Length > 0 && rest[0] == '/' && to.EndsWith("/", StringComparison.Ordinal))
                    {
                        rest = rest.Substring(1);
                    }
                    return to + rest;
                }
            }
            return path;
        }
    }
}
