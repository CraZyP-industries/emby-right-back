using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RightBack.Core.Encoding
{
    public sealed class LibrarySwapPaths
    {
        public string OriginalPath { get; set; }

        /// <summary>&lt;dir&gt;/&lt;stem&gt;.wbrb-opt-tmp.mkv</summary>
        public string TempPath { get; set; }

        /// <summary>&lt;dir&gt;/&lt;stem&gt;.mkv</summary>
        public string FinalPath { get; set; }

        /// <summary>&lt;dir&gt;/&lt;stem&gt;.wbrb-opt-bak.&lt;yyyyMMddHHmmss&gt;&lt;origExt&gt;.bak</summary>
        public string BackupPath { get; set; }
    }

    public sealed class LibrarySwapResult
    {
        public bool Success { get; set; }

        public string Message { get; set; }

        public string FinalPath { get; set; }

        public string BackupPath { get; set; }
    }

    public sealed class BackupCleanupResult
    {
        public int DeletedCount { get; set; }

        public long ReclaimedBytes { get; set; }

        public List<string> DeletedPaths { get; set; } = new List<string>();

        /// <summary>Expired backups that were kept because the converted file is not next to them.</summary>
        public List<string> KeptWithoutReplacement { get; set; } = new List<string>();

        /// <summary>Backups from earlier builds that got the hidden suffix.</summary>
        public int HiddenCount { get; set; }
    }

    /// <summary>
    /// Plans and executes safe temp-to-final swaps for the Library Optimizer while keeping the
    /// original file as a timestamped backup for a configurable retention period, and cleans up
    /// expired backups.
    /// </summary>
    public static class LibraryOptimizerFileSwapper
    {
        public const string TempSuffix = ".wbrb-opt-tmp.mkv";

        public const string BackupMarker = ".wbrb-opt-bak.";

        /// <summary>
        /// Emby lists files by extension, so a backup that ends in .avi or .mkv shows up as an extra library item.
        /// The original extension stays in front of this suffix, so removing the text from BackupMarker to the timestamp
        /// and this suffix restores the original name.
        /// </summary>
        public const string HiddenSuffix = ".bak";

        private const string TimestampFormat = "yyyyMMddHHmmss";

        public static LibrarySwapPaths Plan(string originalPath, DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(originalPath))
            {
                throw new ArgumentException("Original path is required.", nameof(originalPath));
            }
            var dir = Path.GetDirectoryName(originalPath) ?? string.Empty;
            var stem = Path.GetFileNameWithoutExtension(originalPath);
            var ext = Path.GetExtension(originalPath) ?? string.Empty;
            var stamp = nowUtc.ToUniversalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture);

            return new LibrarySwapPaths
            {
                OriginalPath = originalPath,
                TempPath = Path.Combine(dir, stem + TempSuffix),
                FinalPath = Path.Combine(dir, stem + ".mkv"),
                BackupPath = Path.Combine(dir, stem + BackupMarker + stamp + ext + HiddenSuffix)
            };
        }

        /// <summary>True for Library Optimizer temp or backup files that must not be audited or re-converted.</summary>
        public static bool IsWorkingOrBackupFile(string path)
        {
            var name = Path.GetFileName(path ?? string.Empty);
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            return name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase)
                || name.IndexOf(BackupMarker, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsBackupFile(string path)
        {
            var name = Path.GetFileName(path ?? string.Empty);
            return !string.IsNullOrEmpty(name) && name.IndexOf(BackupMarker, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Parses the UTC timestamp embedded in a backup filename, or returns null if absent/invalid.</summary>
        public static DateTime? ParseBackupTimestampUtc(string path)
        {
            var name = Path.GetFileName(path ?? string.Empty);
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
            int idx = name.IndexOf(BackupMarker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return null;
            }
            int start = idx + BackupMarker.Length;
            if (name.Length < start + TimestampFormat.Length)
            {
                return null;
            }
            var stamp = name.Substring(start, TimestampFormat.Length);
            DateTime dt;
            if (DateTime.TryParseExact(stamp, TimestampFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out dt))
            {
                return dt;
            }
            return null;
        }

        /// <summary>
        /// Swaps a verified temp file into place while keeping the original at BackupPath.
        /// On any failure, rolls back so the original remains untouched.
        /// </summary>
        public static LibrarySwapResult SwapWithBackup(LibrarySwapPaths p)
        {
            var result = new LibrarySwapResult { FinalPath = p?.FinalPath, BackupPath = p?.BackupPath };
            if (p == null)
            {
                result.Message = "No swap plan.";
                return result;
            }
            if (!NonEmpty(p.TempPath))
            {
                result.Message = "Temp file is missing or empty; original left untouched.";
                return result;
            }
            if (!File.Exists(p.OriginalPath))
            {
                result.Message = "Original file is missing; nothing swapped.";
                return result;
            }
            if (File.Exists(p.BackupPath))
            {
                result.Message = "Backup file already exists: " + p.BackupPath + "; original left untouched.";
                return result;
            }
            if (!SamePath(p.OriginalPath, p.FinalPath) && File.Exists(p.FinalPath))
            {
                result.Message = "Target file already exists at " + p.FinalPath + "; not overwriting. Original left untouched.";
                return result;
            }

            try
            {
                File.Move(p.OriginalPath, p.BackupPath);
            }
            catch (Exception ex)
            {
                result.Message = "Could not move original to backup: " + ex.Message;
                return result;
            }

            try
            {
                File.Move(p.TempPath, p.FinalPath);
            }
            catch (Exception ex)
            {
                try
                {
                    if (!File.Exists(p.OriginalPath) && File.Exists(p.BackupPath))
                    {
                        File.Move(p.BackupPath, p.OriginalPath);
                    }
                }
                catch (Exception rb)
                {
                    result.Message = "Could not move temp into place: " + ex.Message + "; rollback failed: " + rb.Message + ". Original is at " + p.BackupPath;
                    return result;
                }
                result.Message = "Could not move temp into place: " + ex.Message + "; original restored.";
                return result;
            }

            if (!NonEmpty(p.FinalPath))
            {
                try
                {
                    if (File.Exists(p.FinalPath))
                    {
                        File.Delete(p.FinalPath);
                    }
                    if (File.Exists(p.BackupPath))
                    {
                        File.Move(p.BackupPath, p.OriginalPath);
                    }
                    result.Message = "Final file missing or empty after swap; original restored.";
                }
                catch (Exception ex)
                {
                    result.Message = "Final file missing or empty and rollback failed: " + ex.Message + ". Original is at " + p.BackupPath;
                }
                return result;
            }

            result.Success = true;
            result.Message = "Replaced with " + Path.GetFileName(p.FinalPath) + " (backup kept at " + Path.GetFileName(p.BackupPath) + ").";
            return result;
        }

        /// <summary>
        /// Deletes expired backup files (<c>*.wbrb-opt-bak.*</c>) older than <paramref name="retentionDays"/>
        /// under the given root directories. A backup whose converted file is missing may be the only copy, so it is kept.
        /// Backups without HiddenSuffix (from earlier builds) are renamed when their converted file exists.
        /// </summary>
        public static BackupCleanupResult CleanupExpiredBackups(IEnumerable<string> rootDirectories, int retentionDays, DateTime nowUtc)
        {
            var result = new BackupCleanupResult();
            if (rootDirectories == null || retentionDays < 0)
            {
                return result;
            }
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in rootDirectories)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                {
                    continue;
                }
                string fullRoot;
                try { fullRoot = Path.GetFullPath(root); } catch (Exception) { fullRoot = root; }
                if (!seenDirs.Add(fullRoot))
                {
                    continue;
                }
                foreach (var file in EnumerateBackups(fullRoot))
                {
                    try
                    {
                        var fi = new FileInfo(file);
                        if (!fi.Exists)
                        {
                            continue;
                        }
                        var backupTime = ParseBackupTimestampUtc(file) ?? fi.LastWriteTimeUtc;
                        if ((nowUtc.ToUniversalTime() - backupTime).TotalDays >= retentionDays)
                        {
                            if (!NonEmpty(ReplacementPath(file)))
                            {
                                result.KeptWithoutReplacement.Add(file);
                                continue;
                            }
                            long size = fi.Length;
                            fi.Delete();
                            result.DeletedCount++;
                            result.ReclaimedBytes += size;
                            result.DeletedPaths.Add(file);
                        }
                        else if (!file.EndsWith(HiddenSuffix, StringComparison.OrdinalIgnoreCase) && NonEmpty(ReplacementPath(file)))
                        {
                            File.Move(file, file + HiddenSuffix);
                            result.HiddenCount++;
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            return result;
        }

        private static string ReplacementPath(string backupPath)
        {
            var name = Path.GetFileName(backupPath);
            var stem = name.Substring(0, name.IndexOf(BackupMarker, StringComparison.OrdinalIgnoreCase));
            return Path.Combine(Path.GetDirectoryName(backupPath) ?? string.Empty, stem + ".mkv");
        }

        /// <summary>Walks folder by folder, so one unreadable folder does not stop the rest from being cleaned.</summary>
        private static IEnumerable<string> EnumerateBackups(string root)
        {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                string[] files, subDirs;
                try { files = Directory.GetFiles(dir, "*" + BackupMarker + "*"); } catch (Exception) { files = new string[0]; }
                try { subDirs = Directory.GetDirectories(dir); } catch (Exception) { subDirs = new string[0]; }
                foreach (var f in files)
                {
                    if (IsBackupFile(f)) yield return f;
                }
                foreach (var d in subDirs)
                {
                    pending.Push(d);
                }
            }
        }

        private static bool NonEmpty(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                return fi.Exists && fi.Length > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
