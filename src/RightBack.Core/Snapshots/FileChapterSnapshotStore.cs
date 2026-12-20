using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using RightBack.Core.Models;

namespace RightBack.Core.Snapshots
{
    /// <summary>
    /// Stores one JSON file per item under a configurable directory.
    /// Uses DataContractJsonSerializer (built into .NET / netstandard2.0), so no extra JSON
    /// package is shipped next to Emby's own libraries.
    /// Writes go to a temp file first and are then moved into place.
    /// </summary>
    public sealed class FileChapterSnapshotStore : IChapterSnapshotStore
    {
        private readonly object _sync = new object();
        private readonly Func<DateTime> _utcNow;

        public FileChapterSnapshotStore(string directory)
            : this(directory, () => DateTime.UtcNow)
        {
        }

        public FileChapterSnapshotStore(string directory, Func<DateTime> utcNow)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Snapshot directory is required.", nameof(directory));
            }
            DirectoryPath = Path.GetFullPath(directory);
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public string DirectoryPath { get; }

        /// <summary>Default location: &lt;plugin data folder&gt;/snapshots.</summary>
        public static string DefaultDirectory(string pluginDataFolder)
        {
            return Path.Combine(pluginDataFolder, "snapshots");
        }

        public bool Exists(string itemId)
        {
            return File.Exists(GetFilePath(itemId));
        }

        public ChapterSnapshot Load(string itemId)
        {
            lock (_sync)
            {
                var path = GetFilePath(itemId);
                if (!File.Exists(path))
                {
                    return null;
                }
                using (var stream = File.OpenRead(path))
                {
                    var serializer = new DataContractJsonSerializer(typeof(ChapterSnapshot));
                    var snapshot = (ChapterSnapshot)serializer.ReadObject(stream);
                    if (snapshot.OriginalChapters == null)
                    {
                        snapshot.OriginalChapters = new List<ChapterEntry>();
                    }
                    if (snapshot.AppliedBreakMarks == null)
                    {
                        snapshot.AppliedBreakMarks = new List<AppliedBreakMark>();
                    }
                    return snapshot;
                }
            }
        }

        public bool SaveOriginalIfMissing(string itemId, IReadOnlyList<ChapterEntry> originalChapters)
        {
            lock (_sync)
            {
                var path = GetFilePath(itemId);
                if (File.Exists(path))
                {
                    return false;
                }
                var snapshot = new ChapterSnapshot
                {
                    ItemId = itemId,
                    CreatedUtc = _utcNow(),
                    OriginalChapters = CloneAll(originalChapters)
                };
                WriteAtomic(path, snapshot);
                return true;
            }
        }

        /// <summary>
        /// Replaces the saved original chapters. Used when an item is explicitly re-applied after an Undo,
        /// so the new "original" is the chapter list as it is now (after the Undo).
        /// </summary>
        public void ReplaceOriginal(string itemId, IReadOnlyList<ChapterEntry> originalChapters)
        {
            lock (_sync)
            {
                var snapshot = Load(itemId);
                if (snapshot == null)
                {
                    SaveOriginalIfMissing(itemId, originalChapters);
                    return;
                }
                snapshot.OriginalChapters = CloneAll(originalChapters);
                snapshot.CreatedUtc = _utcNow();
                WriteAtomic(GetFilePath(itemId), snapshot);
            }
        }

        public void SaveAppliedMarks(string itemId, IReadOnlyList<AppliedBreakMark> marks, bool undone)
        {
            lock (_sync)
            {
                var snapshot = Load(itemId);
                if (snapshot == null)
                {
                    throw new InvalidOperationException("No original snapshot exists for item " + itemId + ". Save the original first.");
                }
                snapshot.AppliedBreakMarks = new List<AppliedBreakMark>();
                if (marks != null)
                {
                    foreach (var m in marks)
                    {
                        snapshot.AppliedBreakMarks.Add(new AppliedBreakMark
                        {
                            StartPositionTicks = m.StartPositionTicks,
                            Label = m.Label,
                            Confidence = m.Confidence,
                            Source = m.Source
                        });
                    }
                }
                snapshot.AppliedUtc = _utcNow();
                snapshot.Undone = undone;
                WriteAtomic(GetFilePath(itemId), snapshot);
            }
        }

        public void SaveItemIdentity(string itemId, string mediaPath, double? durationSeconds)
        {
            lock (_sync)
            {
                var snapshot = Load(itemId);
                if (snapshot == null)
                {
                    return;
                }
                if (!string.IsNullOrEmpty(mediaPath))
                {
                    snapshot.MediaPath = mediaPath;
                }
                if (durationSeconds.HasValue && durationSeconds.Value > 0)
                {
                    snapshot.DurationSeconds = durationSeconds;
                }
                WriteAtomic(GetFilePath(itemId), snapshot);
            }
        }

        public IReadOnlyList<string> ListItemIds()
        {
            var ids = new List<string>();
            if (!Directory.Exists(DirectoryPath))
            {
                return ids;
            }
            lock (_sync)
            {
                foreach (var file in Directory.GetFiles(DirectoryPath, "*.json"))
                {
                    try
                    {
                        using (var stream = File.OpenRead(file))
                        {
                            var serializer = new DataContractJsonSerializer(typeof(ChapterSnapshot));
                            var s = (ChapterSnapshot)serializer.ReadObject(stream);
                            if (s != null && s.ItemId != null)
                            {
                                ids.Add(s.ItemId);
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Skip unreadable files.
                    }
                }
            }
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        /// <summary>
        /// Reads every snapshot file in the directory directly (not by file name), so a snapshot is
        /// found even if its file name does not match its item id. Unreadable files are reported.
        /// </summary>
        public SnapshotScanResult ScanAll()
        {
            var result = new SnapshotScanResult();
            if (!Directory.Exists(DirectoryPath))
            {
                return result;
            }
            lock (_sync)
            {
                var files = Directory.GetFiles(DirectoryPath, "*.json");
                Array.Sort(files, StringComparer.Ordinal);
                result.FileCount = files.Length;
                foreach (var file in files)
                {
                    try
                    {
                        using (var stream = File.OpenRead(file))
                        {
                            var serializer = new DataContractJsonSerializer(typeof(ChapterSnapshot));
                            var s = (ChapterSnapshot)serializer.ReadObject(stream);
                            if (s == null)
                            {
                                result.Unreadable.Add(Path.GetFileName(file) + ": empty snapshot");
                                continue;
                            }
                            if (s.OriginalChapters == null)
                            {
                                s.OriginalChapters = new List<ChapterEntry>();
                            }
                            if (s.AppliedBreakMarks == null)
                            {
                                s.AppliedBreakMarks = new List<AppliedBreakMark>();
                            }
                            if (string.IsNullOrWhiteSpace(s.ItemId))
                            {
                                s.ItemId = Path.GetFileNameWithoutExtension(file);
                            }
                            result.Snapshots.Add(s);
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Unreadable.Add(Path.GetFileName(file) + ": unreadable (" + ex.GetType().Name + ")");
                    }
                }
            }
            return result;
        }

        public string GetFilePath(string itemId)
        {
            return Path.Combine(DirectoryPath, SafeFileName(itemId) + ".json");
        }

        private static string SafeFileName(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                throw new ArgumentException("Item ID is required.", nameof(itemId));
            }
            var sb = new StringBuilder();
            bool changed = false;
            foreach (var ch in itemId)
            {
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')
                {
                    sb.Append(ch);
                }
                else
                {
                    sb.Append('_');
                    changed = true;
                }
            }
            if (changed || sb.Length > 100)
            {
                using (var sha = SHA256.Create())
                {
                    var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(itemId));
                    sb.Append('-').Append(BitConverter.ToString(hash, 0, 6).Replace("-", string.Empty).ToLowerInvariant());
                }
            }
            return sb.ToString();
        }

        private static List<ChapterEntry> CloneAll(IReadOnlyList<ChapterEntry> chapters)
        {
            var list = new List<ChapterEntry>();
            if (chapters != null)
            {
                foreach (var c in chapters)
                {
                    if (c != null)
                    {
                        list.Add(c.Clone());
                    }
                }
            }
            return list;
        }

        private static void WriteAtomic(string path, ChapterSnapshot snapshot)
        {
            var dir = Path.GetDirectoryName(path);
            Directory.CreateDirectory(dir);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var serializer = new DataContractJsonSerializer(typeof(ChapterSnapshot));
                    serializer.WriteObject(stream, snapshot);
                    stream.Flush();
                }
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null);
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }
    }

    /// <summary>Result of reading every snapshot file in a snapshot directory.</summary>
    public sealed class SnapshotScanResult
    {
        public int FileCount { get; set; }

        public List<ChapterSnapshot> Snapshots { get; } = new List<ChapterSnapshot>();

        public List<string> Unreadable { get; } = new List<string>();
    }
}
