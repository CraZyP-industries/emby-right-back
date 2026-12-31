using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Chapters
{
    /// <summary>One provider id stored with a shared break-mark sidecar.</summary>
    [DataContract]
    public sealed class BreakMarkShareProviderId
    {
        [DataMember(Order = 0)]
        public string Name { get; set; }

        [DataMember(Order = 1)]
        public string Value { get; set; }
    }

    /// <summary>
    /// Portable break marks for one media file. The sidecar lives in a shared folder.
    /// It is trusted only while the file size, content hash, and duration still match.
    /// </summary>
    [DataContract]
    public sealed class BreakMarkShareRecord
    {
        [DataMember(Order = 0)]
        public int FormatVersion { get; set; } = 1;

        /// <summary>Path of the media file relative to the configured library root. Forward slashes.</summary>
        [DataMember(Order = 1)]
        public string RelativePath { get; set; }

        [DataMember(Order = 2)]
        public long FileSize { get; set; }

        /// <summary>Content fingerprint. A changed file produces a different value.</summary>
        [DataMember(Order = 3)]
        public string ContentHash { get; set; }

        [DataMember(Order = 4)]
        public double? DurationSeconds { get; set; }

        [DataMember(Order = 5)]
        public List<BreakMarkShareProviderId> ProviderIds { get; set; } = new List<BreakMarkShareProviderId>();

        [DataMember(Order = 6)]
        public List<AppliedBreakMark> BreakMarks { get; set; } = new List<AppliedBreakMark>();

        /// <summary>"emby" or "jellyfin". Informational only.</summary>
        [DataMember(Order = 7)]
        public string SourceHost { get; set; }

        [DataMember(Order = 8)]
        public DateTime ExportedUtc { get; set; }
    }

    /// <summary>Live library file identity used to accept or reject a sidecar.</summary>
    public sealed class BreakMarkShareIdentity
    {
        public string RelativePath { get; set; }

        public long FileSize { get; set; }

        public string ContentHash { get; set; }

        public double? DurationSeconds { get; set; }

        public List<BreakMarkShareProviderId> ProviderIds { get; set; } = new List<BreakMarkShareProviderId>();
    }

    /// <summary>One library item considered for export or import.</summary>
    public sealed class BreakMarkShareLibraryItem
    {
        public string ItemId { get; set; }

        public string Name { get; set; }

        public BreakMarkShareIdentity Identity { get; set; }

        public bool HasPluginBreaks { get; set; }

        public bool Undone { get; set; }

        public bool SkipOriginalFiller { get; set; }

        public List<AppliedBreakMark> BreakMarks { get; set; } = new List<AppliedBreakMark>();
    }

    /// <summary>One preview or apply row. Paths are relative to the library root.</summary>
    public sealed class BreakMarkSharePlanRow
    {
        public string ItemId { get; set; }

        public string Name { get; set; }

        public string RelativePath { get; set; }

        public string Action { get; set; }

        public string Reason { get; set; }

        public int BreakCount { get; set; }
    }

    /// <summary>Export and import plan. Planning never writes.</summary>
    public sealed class BreakMarkSharePlan
    {
        public List<BreakMarkSharePlanRow> Export { get; set; } = new List<BreakMarkSharePlanRow>();

        public List<BreakMarkSharePlanRow> Import { get; set; } = new List<BreakMarkSharePlanRow>();
    }

    /// <summary>Relative paths, content fingerprints, and sidecar trust checks.</summary>
    public static class BreakMarkShareIdentityRules
    {
        public const int EdgeBytes = 1024 * 1024;

        /// <summary>
        /// Returns the media path relative to the library root, or null when the file is outside the root.
        /// </summary>
        public static string TryRelativePath(string libraryRoot, string mediaPath)
        {
            if (string.IsNullOrWhiteSpace(libraryRoot) || string.IsNullOrWhiteSpace(mediaPath))
            {
                return null;
            }
            string root;
            string full;
            try
            {
                root = Path.GetFullPath(libraryRoot.Trim());
                full = Path.GetFullPath(mediaPath.Trim());
            }
            catch (Exception)
            {
                return null;
            }
            root = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var prefix = root + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && !full.StartsWith(root + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            var relative = full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            relative = NormalizeRelative(relative);
            if (relative.Length == 0 || relative.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return null;
            }
            return relative;
        }

        public static string NormalizeRelative(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                return string.Empty;
            }
            return relativePath.Replace('\\', '/').Trim().TrimStart('/');
        }

        /// <summary>
        /// Fingerprint of the file bytes. Files up to 2 MiB are hashed in full.
        /// Larger files hash the first and last 1 MiB plus the length.
        /// </summary>
        public static string HashFile(string path)
        {
            var info = new FileInfo(path);
            long size = info.Length;
            using (var sha = SHA256.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (size <= EdgeBytes * 2L)
                {
                    return "sha256:" + ToHex(sha.ComputeHash(stream));
                }
                var buffer = new byte[EdgeBytes];
                ReadExact(stream, buffer, EdgeBytes);
                sha.TransformBlock(buffer, 0, EdgeBytes, null, 0);
                stream.Seek(-EdgeBytes, SeekOrigin.End);
                ReadExact(stream, buffer, EdgeBytes);
                sha.TransformFinalBlock(buffer, 0, EdgeBytes);
                return "sha256-edges:" + size.ToString(CultureInfo.InvariantCulture) + ":" + ToHex(sha.Hash);
            }
        }

        /// <summary>Null when the sidecar still describes this file. Otherwise a short rejection reason.</summary>
        public static string DescribeRejection(BreakMarkShareRecord record, BreakMarkShareIdentity live)
        {
            if (record == null || live == null)
            {
                return "missing identity";
            }
            if (record.FormatVersion != 1)
            {
                return "unsupported sidecar format";
            }
            var recorded = NormalizeRelative(record.RelativePath);
            var current = NormalizeRelative(live.RelativePath);
            if (recorded.Length == 0 || current.Length == 0
                || !string.Equals(recorded, current, StringComparison.OrdinalIgnoreCase))
            {
                return "relative path differs";
            }
            if (record.FileSize <= 0 || live.FileSize <= 0 || record.FileSize != live.FileSize)
            {
                return "file size changed";
            }
            if (string.IsNullOrWhiteSpace(record.ContentHash) || string.IsNullOrWhiteSpace(live.ContentHash)
                || !string.Equals(record.ContentHash, live.ContentHash, StringComparison.Ordinal))
            {
                return "file content changed";
            }
            if (record.DurationSeconds.HasValue && record.DurationSeconds.Value > 0
                && live.DurationSeconds.HasValue && live.DurationSeconds.Value > 0
                && Math.Abs(record.DurationSeconds.Value - live.DurationSeconds.Value) > ChapterItemIdentity.DurationToleranceSeconds)
            {
                return "duration changed";
            }
            var providerMismatch = ProviderMismatch(record.ProviderIds, live.ProviderIds);
            if (providerMismatch != null)
            {
                return providerMismatch;
            }
            if (record.BreakMarks == null || record.BreakMarks.Count == 0)
            {
                return "sidecar has no break marks";
            }
            return null;
        }

        public static List<BreakMarkShareProviderId> CopyProviderIds(IDictionary<string, string> values)
        {
            var list = new List<BreakMarkShareProviderId>();
            if (values == null)
            {
                return list;
            }
            foreach (var pair in values)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
                {
                    continue;
                }
                list.Add(new BreakMarkShareProviderId { Name = pair.Key.Trim(), Value = pair.Value.Trim() });
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        private static string ProviderMismatch(List<BreakMarkShareProviderId> recorded, List<BreakMarkShareProviderId> live)
        {
            if (recorded == null || live == null || recorded.Count == 0 || live.Count == 0)
            {
                return null;
            }
            foreach (var left in recorded)
            {
                if (left == null || string.IsNullOrWhiteSpace(left.Name))
                {
                    continue;
                }
                foreach (var right in live)
                {
                    if (right == null || !string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (!string.Equals(left.Value ?? string.Empty, right.Value ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                    {
                        return "provider id " + left.Name + " differs";
                    }
                }
            }
            return null;
        }

        private static void ReadExact(Stream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0)
                {
                    throw new EndOfStreamException("Media file ended before the fingerprint could be read.");
                }
                offset += read;
            }
        }

        private static string ToHex(byte[] hash)
        {
            var sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    /// <summary>Reads and writes one JSON sidecar per relative media path.</summary>
    public sealed class BreakMarkShareStore
    {
        private readonly object _sync = new object();

        public BreakMarkShareStore(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Share directory is required.", nameof(directory));
            }
            DirectoryPath = Path.GetFullPath(directory);
        }

        public string DirectoryPath { get; }

        public List<BreakMarkShareRecord> LoadAll()
        {
            var list = new List<BreakMarkShareRecord>();
            if (!Directory.Exists(DirectoryPath))
            {
                return list;
            }
            lock (_sync)
            {
                var files = Directory.GetFiles(DirectoryPath, "*.json");
                Array.Sort(files, StringComparer.Ordinal);
                foreach (var file in files)
                {
                    var record = Read(file);
                    if (record != null)
                    {
                        list.Add(record);
                    }
                }
            }
            return list;
        }

        public void Save(BreakMarkShareRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }
            var relative = BreakMarkShareIdentityRules.NormalizeRelative(record.RelativePath);
            if (relative.Length == 0)
            {
                throw new ArgumentException("Relative path is required.", nameof(record));
            }
            record.RelativePath = relative;
            if (record.ProviderIds == null)
            {
                record.ProviderIds = new List<BreakMarkShareProviderId>();
            }
            if (record.BreakMarks == null)
            {
                record.BreakMarks = new List<AppliedBreakMark>();
            }
            lock (_sync)
            {
                Directory.CreateDirectory(DirectoryPath);
                WriteAtomic(FilePath(relative), record);
            }
        }

        public string FilePath(string relativePath)
        {
            var relative = BreakMarkShareIdentityRules.NormalizeRelative(relativePath);
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(relative.ToLowerInvariant()));
                var name = BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
                return Path.Combine(DirectoryPath, name + ".json");
            }
        }

        private static BreakMarkShareRecord Read(string file)
        {
            try
            {
                using (var stream = File.OpenRead(file))
                {
                    var serializer = new DataContractJsonSerializer(typeof(BreakMarkShareRecord));
                    var record = (BreakMarkShareRecord)serializer.ReadObject(stream);
                    if (record == null)
                    {
                        return null;
                    }
                    if (record.ProviderIds == null)
                    {
                        record.ProviderIds = new List<BreakMarkShareProviderId>();
                    }
                    if (record.BreakMarks == null)
                    {
                        record.BreakMarks = new List<AppliedBreakMark>();
                    }
                    return record;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void WriteAtomic(string path, BreakMarkShareRecord record)
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var serializer = new DataContractJsonSerializer(typeof(BreakMarkShareRecord));
                    serializer.WriteObject(stream, record);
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

    /// <summary>Builds an export and import plan from library items and sidecars. Does not write.</summary>
    public static class BreakMarkSharePlanner
    {
        public static BreakMarkSharePlan Plan(IList<BreakMarkShareLibraryItem> items, IList<BreakMarkShareRecord> records)
        {
            var plan = new BreakMarkSharePlan();
            var byPath = new Dictionary<string, BreakMarkShareRecord>(StringComparer.OrdinalIgnoreCase);
            if (records != null)
            {
                foreach (var record in records)
                {
                    if (record == null)
                    {
                        continue;
                    }
                    var key = BreakMarkShareIdentityRules.NormalizeRelative(record.RelativePath);
                    if (key.Length == 0 || byPath.ContainsKey(key))
                    {
                        continue;
                    }
                    byPath[key] = record;
                }
            }

            var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (items != null)
            {
                foreach (var item in items)
                {
                    if (item == null || item.Identity == null)
                    {
                        continue;
                    }
                    var relative = BreakMarkShareIdentityRules.NormalizeRelative(item.Identity.RelativePath);
                    plan.Export.Add(ExportRow(item, relative));
                    BreakMarkShareRecord record;
                    if (relative.Length > 0 && byPath.TryGetValue(relative, out record))
                    {
                        matched.Add(relative);
                        plan.Import.Add(ImportRow(item, relative, record));
                    }
                }
            }

            foreach (var pair in byPath)
            {
                if (matched.Contains(pair.Key))
                {
                    continue;
                }
                plan.Import.Add(new BreakMarkSharePlanRow
                {
                    RelativePath = pair.Key,
                    Action = "Skip",
                    Reason = "No library item matches this relative path",
                    BreakCount = pair.Value.BreakMarks == null ? 0 : pair.Value.BreakMarks.Count
                });
            }
            return plan;
        }

        private static BreakMarkSharePlanRow ExportRow(BreakMarkShareLibraryItem item, string relative)
        {
            var row = BaseRow(item, relative);
            if (item.SkipOriginalFiller)
            {
                row.Action = "Skip";
                row.Reason = "Original filler item";
                return row;
            }
            if (item.Undone)
            {
                row.Action = "Skip";
                row.Reason = "Breaks were undone";
                return row;
            }
            if (!item.HasPluginBreaks || item.BreakMarks == null || item.BreakMarks.Count == 0)
            {
                row.Action = "Skip";
                row.Reason = "No saved break marks";
                return row;
            }
            if (relative.Length == 0 || string.IsNullOrWhiteSpace(item.Identity.ContentHash) || item.Identity.FileSize <= 0)
            {
                row.Action = "Skip";
                row.Reason = "File identity is incomplete";
                return row;
            }
            row.Action = "Export";
            row.Reason = "Saved break marks can be written to the share folder";
            row.BreakCount = item.BreakMarks.Count;
            return row;
        }

        private static BreakMarkSharePlanRow ImportRow(BreakMarkShareLibraryItem item, string relative, BreakMarkShareRecord record)
        {
            var row = BaseRow(item, relative);
            row.BreakCount = record.BreakMarks == null ? 0 : record.BreakMarks.Count;
            if (item.SkipOriginalFiller)
            {
                row.Action = "Skip";
                row.Reason = "Original filler item";
                return row;
            }
            if (item.Undone)
            {
                row.Action = "Skip";
                row.Reason = "Breaks were undone";
                return row;
            }
            if (item.HasPluginBreaks)
            {
                row.Action = "Skip";
                row.Reason = "Item already has saved break marks";
                return row;
            }
            var rejection = BreakMarkShareIdentityRules.DescribeRejection(record, item.Identity);
            if (rejection != null)
            {
                row.Action = "Reject";
                row.Reason = rejection;
                return row;
            }
            row.Action = "Import";
            row.Reason = "Sidecar matches this file";
            return row;
        }

        private static BreakMarkSharePlanRow BaseRow(BreakMarkShareLibraryItem item, string relative)
        {
            return new BreakMarkSharePlanRow
            {
                ItemId = item.ItemId,
                Name = item.Name,
                RelativePath = relative,
                BreakCount = item.BreakMarks == null ? 0 : item.BreakMarks.Count
            };
        }
    }

    /// <summary>Converts shared marks back into the chapter writer input.</summary>
    public static class BreakMarkShareMarks
    {
        public static List<BreakMark> ToBreakMarks(IList<AppliedBreakMark> marks)
        {
            var list = new List<BreakMark>();
            if (marks == null)
            {
                return list;
            }
            foreach (var mark in marks)
            {
                if (mark == null)
                {
                    continue;
                }
                list.Add(new BreakMark
                {
                    StartPositionTicks = mark.StartPositionTicks,
                    Label = string.IsNullOrWhiteSpace(mark.Label) ? BreakMark.DefaultLabel : mark.Label,
                    Confidence = mark.Confidence,
                    Source = mark.Source
                });
            }
            return list;
        }

        public static List<AppliedBreakMark> FromChapters(IEnumerable<ChapterEntry> chapters, string labelPrefix)
        {
            var list = new List<AppliedBreakMark>();
            var prefix = string.IsNullOrWhiteSpace(labelPrefix) ? BreakMark.DefaultLabel : labelPrefix;
            if (chapters == null)
            {
                return list;
            }
            foreach (var chapter in chapters)
            {
                if (chapter == null || chapter.MarkerKind != ChapterMarkerKind.Chapter || chapter.Name == null)
                {
                    continue;
                }
                if (!chapter.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                list.Add(new AppliedBreakMark
                {
                    StartPositionTicks = chapter.StartPositionTicks,
                    Label = chapter.Name,
                    Confidence = 1,
                    Source = BreakMarkSource.Unknown
                });
            }
            list.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            return list;
        }
    }
}
