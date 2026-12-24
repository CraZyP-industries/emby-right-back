using System;
using System.IO;
using System.Text;

namespace RightBack.Core.Encoding
{
    public sealed class FillerSwapPaths
    {
        public string OriginalPath { get; set; }

        /// <summary>&lt;dir&gt;/&lt;stem&gt;.wbrb-tmp.mp4</summary>
        public string TempPath { get; set; }

        /// <summary>&lt;dir&gt;/&lt;stem&gt;.mp4 (same folder and stem, so decade/channel/type folder tags stay intact).</summary>
        public string FinalPath { get; set; }

        /// <summary>&lt;dir&gt;/&lt;stem&gt;.wbrb-old.mp4, used only when the original is itself an .mp4.</summary>
        public string BackupPath { get; set; }

        public bool OriginalIsMp4 { get; set; }
    }

    public sealed class FillerSwapResult
    {
        public bool Success { get; set; }

        public string Message { get; set; }

        public string FinalPath { get; set; }

        /// <summary>True when the original incompatible file was removed (after the new .mp4 was verified in place).</summary>
        public bool OriginalRemoved { get; set; }
    }

    public sealed class FillerQuarantineResult
    {
        public bool Success { get; set; }

        public string Message { get; set; }

        public string QuarantinePath { get; set; }
    }

    /// <summary>
    /// Plans and performs the safe file swap after a verified conversion, and moves corrupt files
    /// to quarantine. Corrupt files are never deleted.
    /// </summary>
    public static class FillerFileSwapPlanner
    {
        public const string TempSuffix = ".wbrb-tmp.mp4";

        public const string BackupSuffix = ".wbrb-old.mp4";

        public static FillerSwapPaths Plan(string originalPath)
        {
            if (string.IsNullOrWhiteSpace(originalPath))
            {
                throw new ArgumentException("Original path is required.", nameof(originalPath));
            }
            // Path.GetDirectoryName/Combine rewrite '/' to '\' on Windows. Keep the
            // separator style already present in the input so POSIX paths stay POSIX.
            var sep = PreferredSeparator(originalPath);
            var dir = DirectoryNamePreserve(originalPath);
            var fileName = FileNamePreserve(originalPath);
            var stem = FileNameWithoutExtensionPreserve(fileName);
            var ext = ExtensionPreserve(fileName);
            return new FillerSwapPaths
            {
                OriginalPath = originalPath,
                TempPath = CombinePreserve(dir, stem + TempSuffix, sep),
                FinalPath = CombinePreserve(dir, stem + ".mp4", sep),
                BackupPath = CombinePreserve(dir, stem + BackupSuffix, sep),
                OriginalIsMp4 = string.Equals(ext, ".mp4", StringComparison.OrdinalIgnoreCase)
            };
        }

        private static char PreferredSeparator(string path)
        {
            var slash = path.LastIndexOf('/');
            var backslash = path.LastIndexOf('\\');
            if (slash < 0 && backslash < 0)
            {
                return Path.DirectorySeparatorChar;
            }
            return backslash > slash ? '\\' : '/';
        }

        private static string DirectoryNamePreserve(string path)
        {
            var i = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
            if (i < 0)
            {
                return string.Empty;
            }
            if (i == 0)
            {
                return path.Substring(0, 1);
            }
            return path.Substring(0, i);
        }

        private static string FileNamePreserve(string path)
        {
            var i = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
            return i < 0 ? path : path.Substring(i + 1);
        }

        private static string FileNameWithoutExtensionPreserve(string fileName)
        {
            var dot = fileName.LastIndexOf('.');
            return dot <= 0 ? fileName : fileName.Substring(0, dot);
        }

        private static string ExtensionPreserve(string fileName)
        {
            var dot = fileName.LastIndexOf('.');
            if (dot <= 0 || dot == fileName.Length - 1)
            {
                return string.Empty;
            }
            return fileName.Substring(dot);
        }

        private static string CombinePreserve(string dir, string fileName, char sep)
        {
            if (string.IsNullOrEmpty(dir))
            {
                return fileName;
            }
            var last = dir[dir.Length - 1];
            if (last == '/' || last == '\\')
            {
                return dir + fileName;
            }
            return dir + sep + fileName;
        }

        /// <summary>True for plugin temp/backup files that must not be treated as filler clips.</summary>
        public static bool IsWorkingFile(string path)
        {
            var name = Path.GetFileName(path ?? string.Empty);
            return name.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase) || name.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase);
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
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return string.Equals(a, b, StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// Swaps a verified temp file into place. Call only after FillerConvertVerifier passed.
        /// On any failure the original is kept (rolled back when needed).
        /// </summary>
        public static FillerSwapResult Swap(FillerSwapPaths p)
        {
            var result = new FillerSwapResult { FinalPath = p?.FinalPath };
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

            if (p.OriginalIsMp4)
            {
                return SwapSameExtension(p, result);
            }
            return SwapDifferentExtension(p, result);
        }

        private static FillerSwapResult SwapSameExtension(FillerSwapPaths p, FillerSwapResult result)
        {
            if (File.Exists(p.BackupPath))
            {
                result.Message = "Backup file already exists: " + p.BackupPath + "; original left untouched.";
                return result;
            }
            try
            {
                File.Move(p.OriginalPath, p.BackupPath);
            }
            catch (Exception ex)
            {
                result.Message = "Could not move original aside: " + ex.Message;
                return result;
            }
            try
            {
                File.Move(p.TempPath, p.FinalPath);
            }
            catch (Exception ex)
            {
                // Roll back: put the original back.
                try
                {
                    if (!File.Exists(p.OriginalPath))
                    {
                        File.Move(p.BackupPath, p.OriginalPath);
                    }
                }
                catch (Exception rb)
                {
                    result.Message = "Could not move temp into place: " + ex.Message + "; rollback also failed: " + rb.Message + ". Original is at " + p.BackupPath;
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
                    File.Move(p.BackupPath, p.OriginalPath);
                    result.Message = "Final .mp4 missing or empty after swap; original restored.";
                }
                catch (Exception ex)
                {
                    result.Message = "Final .mp4 missing or empty and rollback failed: " + ex.Message + ". Original is at " + p.BackupPath;
                }
                return result;
            }
            try
            {
                // Delete the old copy only after the final .mp4 exists.
                File.Delete(p.BackupPath);
            }
            catch (Exception ex)
            {
                result.Success = true;
                result.OriginalRemoved = false;
                result.Message = "Converted, but old copy could not be deleted: " + p.BackupPath + " (" + ex.Message + ")";
                return result;
            }
            result.Success = true;
            result.OriginalRemoved = true;
            result.Message = "Replaced " + Path.GetFileName(p.FinalPath) + ".";
            return result;
        }

        private static FillerSwapResult SwapDifferentExtension(FillerSwapPaths p, FillerSwapResult result)
        {
            if (File.Exists(p.FinalPath) && !SamePath(p.FinalPath, p.TempPath))
            {
                result.Message = "A different file already exists at " + p.FinalPath + "; not overwriting. Original left untouched.";
                return result;
            }
            try
            {
                File.Move(p.TempPath, p.FinalPath);
            }
            catch (Exception ex)
            {
                result.Message = "Could not move temp into place: " + ex.Message + "; original left untouched.";
                return result;
            }
            if (!NonEmpty(p.FinalPath))
            {
                result.Message = "Final .mp4 missing or empty after move; original left untouched.";
                return result;
            }
            try
            {
                // Only now, with a verified non-empty .mp4 in place, remove the old incompatible file.
                File.Delete(p.OriginalPath);
                result.OriginalRemoved = true;
            }
            catch (Exception ex)
            {
                result.Success = true;
                result.Message = "Converted to " + Path.GetFileName(p.FinalPath) + ", but old file could not be deleted: " + ex.Message;
                return result;
            }
            result.Success = true;
            result.Message = "Converted to " + Path.GetFileName(p.FinalPath) + " and removed " + Path.GetFileName(p.OriginalPath) + ".";
            return result;
        }

        /// <summary>
        /// Quarantine path for a corrupt file: keeps the relative subpath under libraryRoot when possible,
        /// otherwise a sanitized file name. Adds a numeric suffix on collision.
        /// </summary>
        public static string PlanQuarantinePath(string filePath, string libraryRoot, string quarantineRoot)
        {
            if (string.IsNullOrWhiteSpace(quarantineRoot))
            {
                throw new ArgumentException("Quarantine folder is required.", nameof(quarantineRoot));
            }
            string relative = null;
            if (!string.IsNullOrWhiteSpace(libraryRoot))
            {
                try
                {
                    var root = Path.GetFullPath(libraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    var full = Path.GetFullPath(filePath);
                    if (full.StartsWith(root, StringComparison.Ordinal))
                    {
                        relative = full.Substring(root.Length);
                    }
                }
                catch (Exception)
                {
                }
            }
            if (string.IsNullOrEmpty(relative) || relative.StartsWith("..", StringComparison.Ordinal))
            {
                relative = Sanitize(Path.GetFileName(filePath));
            }
            var candidate = Path.Combine(quarantineRoot, relative);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
            var dir = Path.GetDirectoryName(candidate) ?? quarantineRoot;
            var stem = Path.GetFileNameWithoutExtension(candidate);
            var ext = Path.GetExtension(candidate);
            for (int i = 1; i < 10000; i++)
            {
                var c = Path.Combine(dir, stem + "." + i + ext);
                if (!File.Exists(c) && !Directory.Exists(c))
                {
                    return c;
                }
            }
            return Path.Combine(dir, stem + "." + Guid.NewGuid().ToString("N") + ext);
        }

        private static string Sanitize(string name)
        {
            var sb = new StringBuilder();
            foreach (var ch in name ?? "file")
            {
                sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == '.' ? ch : '_');
            }
            return sb.Length == 0 ? "file" : sb.ToString();
        }

        /// <summary>Moves a corrupt file into quarantine. Never deletes it; on failure the file stays where it was.</summary>
        public static FillerQuarantineResult Quarantine(string filePath, string libraryRoot, string quarantineRoot)
        {
            var result = new FillerQuarantineResult();
            try
            {
                if (!File.Exists(filePath))
                {
                    result.Message = "File is missing; nothing to quarantine.";
                    return result;
                }
                var target = PlanQuarantinePath(filePath, libraryRoot, quarantineRoot);
                var dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                if (File.Exists(target))
                {
                    result.Message = "Quarantine target already exists: " + target;
                    return result;
                }
                File.Move(filePath, target);
                result.Success = File.Exists(target) && !File.Exists(filePath);
                result.QuarantinePath = target;
                result.Message = result.Success ? "Moved to quarantine: " + target : "Quarantine move did not complete.";
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "Could not quarantine: " + ex.Message;
                return result;
            }
        }
    }
}
