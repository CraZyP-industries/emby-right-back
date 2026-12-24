using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using RightBack.Core.Encoding;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// Staging folder names, index exclusion, sibling inbox default, and path safety.
    /// Never writes to a configured read-only root.
    /// </summary>
    public static class FillerStagingPaths
    {
        public const string InboxFolderName = "_inbox";

        public const string ReviewFolderName = "_review";

        public const string AcceptedFolderName = "_inbox-accepted";

        public const string FieldStation42Root = "/fieldstation42";

        private static readonly HashSet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".mpg", ".mpeg", ".ts", ".m2ts", ".webm", ".wmv", ".flv"
        };

        private static readonly HashSet<string> ExcludedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            InboxFolderName, "inbox", ReviewFolderName, "review", AcceptedFolderName, "inbox-accepted"
        };

        public static bool IsVideoFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || FillerFileSwapPlanner.IsWorkingFile(path))
            {
                return false;
            }
            try
            {
                return VideoExtensions.Contains(Path.GetExtension(path) ?? string.Empty);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>True when any folder in the path is _review, _inbox, or _inbox-accepted.</summary>
        public static bool IsExcludedFromIndex(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }
            var parts = path.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            int folderCount = parts.Length;
            if (parts.Length > 0 && parts[parts.Length - 1].Contains("."))
            {
                folderCount--;
            }
            for (int i = 0; i < folderCount; i++)
            {
                if (ExcludedFolders.Contains(parts[i]))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>True when the clip is longer than MaxClipSeconds and must stay out of rotation.</summary>
        public static bool ExceedsMaxClipSeconds(double durationSeconds, int maxClipSeconds)
        {
            return durationSeconds > FillerStagingSettings.ClampMaxClipSeconds(maxClipSeconds);
        }

        public static bool ShouldIndexClip(string path, double durationSeconds, int maxClipSeconds)
        {
            if (IsExcludedFromIndex(path) || FillerFileSwapPlanner.IsWorkingFile(path))
            {
                return false;
            }
            // Unknown or non-positive runtime is not treated as within MaxClipSeconds.
            if (durationSeconds <= 0 || ExceedsMaxClipSeconds(durationSeconds, maxClipSeconds))
            {
                return false;
            }
            return true;
        }

        public static bool HasUnsafePathChars(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }
            if (path.IndexOf('\0') >= 0)
            {
                return true;
            }
            var parts = path.Replace('\\', '/').Split('/');
            foreach (var p in parts)
            {
                if (p == "..")
                {
                    return true;
                }
            }
            return false;
        }

        public static bool TryGetFullPath(string path, out string full)
        {
            full = null;
            if (HasUnsafePathChars(path))
            {
                return false;
            }
            try
            {
                full = Path.GetFullPath(path.Trim());
                return !HasUnsafePathChars(full);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool IsUnderRoot(string path, string root)
        {
            string fullPath;
            string fullRoot;
            if (!TryGetFullPath(path, out fullPath) || !TryGetFullPath(root, out fullRoot))
            {
                return false;
            }
            fullRoot = TrimDir(fullRoot);
            var prefix = fullRoot + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fullPath, fullRoot, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsUnderAnyRoot(string path, IEnumerable<string> roots)
        {
            if (roots == null)
            {
                return false;
            }
            foreach (var root in roots)
            {
                if (!string.IsNullOrWhiteSpace(root) && IsUnderRoot(path, root))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Sibling _inbox beside the Filler library. When that would land under /fieldstation42,
        /// the inbox is placed beside the mount instead.
        /// </summary>
        public static string DefaultInboxPath(string fillerLibraryRoot)
        {
            string lib;
            if (string.IsNullOrWhiteSpace(fillerLibraryRoot) || !TryGetFullPath(fillerLibraryRoot, out lib))
            {
                return string.Empty;
            }
            lib = TrimDir(lib);
            var parent = Path.GetDirectoryName(lib);
            if (string.IsNullOrEmpty(parent))
            {
                parent = lib;
            }
            var candidate = Path.Combine(parent, InboxFolderName);
            if (IsUnderRoot(candidate, FieldStation42Root) || IsUnderRoot(lib, FieldStation42Root))
            {
                var mountParent = Path.GetDirectoryName(TrimDir(Path.GetFullPath(FieldStation42Root)));
                if (string.IsNullOrEmpty(mountParent))
                {
                    mountParent = Path.DirectorySeparatorChar.ToString();
                }
                return Path.Combine(mountParent, InboxFolderName);
            }
            return candidate;
        }

        public static string ResolveInboxPath(FillerStagingSettings settings)
        {
            settings = settings ?? new FillerStagingSettings();
            if (!string.IsNullOrWhiteSpace(settings.InboxPath))
            {
                string full;
                return TryGetFullPath(settings.InboxPath, out full) ? TrimDir(full) : string.Empty;
            }
            return DefaultInboxPath(settings.FillerLibraryRoot);
        }

        public static string ResolveWritableStagingRoot(FillerStagingSettings settings)
        {
            var inbox = ResolveInboxPath(settings);
            if (string.IsNullOrEmpty(inbox))
            {
                return string.Empty;
            }
            var parent = Path.GetDirectoryName(inbox);
            return string.IsNullOrEmpty(parent) ? inbox : parent;
        }

        public static string ResolveReviewRoot(FillerStagingSettings settings)
        {
            return ResolveReviewRoot(settings, allowWriteProbe: true);
        }

        public static string ResolveReviewRoot(FillerStagingSettings settings, bool allowWriteProbe)
        {
            settings = settings ?? new FillerStagingSettings();
            string lib;
            if (!string.IsNullOrWhiteSpace(settings.FillerLibraryRoot)
                && TryGetFullPath(settings.FillerLibraryRoot, out lib)
                && !IsReadOnlyLocation(lib, settings, allowWriteProbe))
            {
                return Path.Combine(TrimDir(lib), ReviewFolderName);
            }
            var staging = ResolveWritableStagingRoot(settings);
            return string.IsNullOrEmpty(staging) ? string.Empty : Path.Combine(staging, ReviewFolderName);
        }

        public static string ResolveAcceptedRoot(FillerStagingSettings settings)
        {
            return ResolveAcceptedRoot(settings, allowWriteProbe: true);
        }

        public static string ResolveAcceptedRoot(FillerStagingSettings settings, bool allowWriteProbe)
        {
            settings = settings ?? new FillerStagingSettings();
            string lib;
            if (!string.IsNullOrWhiteSpace(settings.FillerLibraryRoot)
                && TryGetFullPath(settings.FillerLibraryRoot, out lib)
                && !IsReadOnlyLocation(lib, settings, allowWriteProbe))
            {
                return Path.Combine(TrimDir(lib), AcceptedFolderName);
            }
            var staging = ResolveWritableStagingRoot(settings);
            return string.IsNullOrEmpty(staging) ? string.Empty : Path.Combine(staging, AcceptedFolderName);
        }

        public static bool IsReadOnlyLocation(string path, FillerStagingSettings settings)
        {
            return IsReadOnlyLocation(path, settings, allowWriteProbe: true);
        }

        /// <summary>
        /// Read-only when the path is under a configured root. Dry runs pass
        /// <paramref name="allowWriteProbe"/> false and use only non-mutating OS checks.
        /// </summary>
        public static bool IsReadOnlyLocation(string path, FillerStagingSettings settings, bool allowWriteProbe)
        {
            settings = settings ?? new FillerStagingSettings();
            if (IsUnderAnyRoot(path, settings.ParsedReadOnlyRoots()))
            {
                return true;
            }
            if (!allowWriteProbe)
            {
                return !CanWriteDirectoryNonMutating(path);
            }
            return !CanWriteDirectory(path);
        }

        public static bool CanWriteDirectory(string path)
        {
            string dir;
            if (!TryGetExistingDirectory(path, out dir))
            {
                return false;
            }
            try
            {
                var probe = Path.Combine(dir, ".wbrb-write-probe-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Write check that never creates, writes, or deletes a probe file.</summary>
        public static bool CanWriteDirectoryNonMutating(string path)
        {
            string dir;
            if (!TryGetExistingDirectory(path, out dir))
            {
                return false;
            }
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                {
                    return access(dir, UnixWriteOk) == 0;
                }
                var attrs = File.GetAttributes(dir);
                return (attrs & FileAttributes.ReadOnly) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryGetExistingDirectory(string path, out string dir)
        {
            dir = null;
            try
            {
                dir = path;
                if (File.Exists(path) || (!Directory.Exists(path) && !string.IsNullOrEmpty(Path.GetExtension(path))))
                {
                    dir = Path.GetDirectoryName(path);
                }
                if (string.IsNullOrEmpty(dir))
                {
                    return false;
                }
                while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    dir = Path.GetDirectoryName(dir);
                }
                return !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
            }
            catch (Exception)
            {
                dir = null;
                return false;
            }
        }

        /// <summary>Rejects traversal, null bytes, and symlink escapes from the allowed root.</summary>
        public static bool TryResolveSafeFile(string root, string candidate, out string resolved)
        {
            resolved = null;
            string fullRoot;
            string full;
            if (!TryGetFullPath(root, out fullRoot) || !TryGetFullPath(candidate, out full))
            {
                return false;
            }
            fullRoot = TrimDir(fullRoot);
            if (!IsUnderRoot(full, fullRoot) && !string.Equals(full, fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            try
            {
                var canonicalRoot = CanonicalPath(fullRoot);
                if (string.IsNullOrEmpty(canonicalRoot))
                {
                    return false;
                }
                canonicalRoot = TrimDir(canonicalRoot);
                if (!ParentsStayInsideRoot(fullRoot, full, canonicalRoot))
                {
                    return false;
                }
                if (File.Exists(full) || Directory.Exists(full))
                {
                    var target = CanonicalPath(full);
                    if (string.IsNullOrEmpty(target))
                    {
                        return false;
                    }
                    if (!IsCanonicalUnderRoot(target, canonicalRoot))
                    {
                        return false;
                    }
                    resolved = full;
                    return true;
                }
                if (!IsCanonicalUnderRoot(full, canonicalRoot))
                {
                    return false;
                }
                resolved = full;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Walks every parent between the configured root and the file. Any symlinked
        /// parent inside the drop zone is rejected, and the canonical parent must stay
        /// inside the canonical root.
        /// </summary>
        private static bool ParentsStayInsideRoot(string fullRoot, string full, string canonicalRoot)
        {
            var current = Path.GetDirectoryName(full);
            int hops = 0;
            while (!string.IsNullOrEmpty(current) && hops++ < 64)
            {
                var trimmed = TrimDir(current);
                if (string.Equals(trimmed, fullRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (!IsUnderRoot(trimmed, fullRoot))
                {
                    return false;
                }
                if (Directory.Exists(trimmed) || File.Exists(trimmed))
                {
                    FileAttributes attrs;
                    try
                    {
                        attrs = File.GetAttributes(trimmed);
                    }
                    catch (Exception)
                    {
                        return false;
                    }
                    if ((attrs & FileAttributes.ReparsePoint) != 0)
                    {
                        return false;
                    }
                    var canonical = CanonicalPath(trimmed);
                    if (string.IsNullOrEmpty(canonical) || !IsCanonicalUnderRoot(canonical, canonicalRoot))
                    {
                        return false;
                    }
                }
                var parent = Path.GetDirectoryName(trimmed);
                if (string.IsNullOrEmpty(parent) || string.Equals(TrimDir(parent), trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                current = parent;
            }
            return false;
        }

        private static bool IsCanonicalUnderRoot(string path, string canonicalRoot)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(canonicalRoot))
            {
                return false;
            }
            string canonicalPath;
            try
            {
                canonicalPath = CanonicalPath(path) ?? Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return false;
            }
            canonicalRoot = TrimDir(canonicalRoot);
            var prefix = canonicalRoot + Path.DirectorySeparatorChar;
            return canonicalPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(TrimDir(canonicalPath), canonicalRoot, StringComparison.OrdinalIgnoreCase);
        }

        private static string CanonicalPath(string path)
        {
            string full;
            try
            {
                full = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return null;
            }
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root))
            {
                return ResolveLink(full);
            }
            var current = root;
            var rest = full.Substring(root.Length).Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in rest)
            {
                current = Path.Combine(current, part);
                if (!File.Exists(current) && !Directory.Exists(current))
                {
                    continue;
                }
                FileAttributes attrs;
                try
                {
                    attrs = File.GetAttributes(current);
                }
                catch (Exception)
                {
                    return null;
                }
                if ((attrs & FileAttributes.ReparsePoint) == 0)
                {
                    continue;
                }
                var target = TryReadLinkTarget(current);
                if (string.IsNullOrEmpty(target))
                {
                    return null;
                }
                if (!Path.IsPathRooted(target))
                {
                    var parent = Path.GetDirectoryName(current) ?? string.Empty;
                    target = Path.Combine(parent, target);
                }
                current = CanonicalPath(target);
                if (string.IsNullOrEmpty(current))
                {
                    return null;
                }
            }
            try
            {
                return Path.GetFullPath(current);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static string PlanUniquePath(string desiredPath)
        {
            if (string.IsNullOrWhiteSpace(desiredPath))
            {
                throw new ArgumentException("Destination path is required.", nameof(desiredPath));
            }
            if (!File.Exists(desiredPath) && !Directory.Exists(desiredPath))
            {
                return desiredPath;
            }
            var dir = Path.GetDirectoryName(desiredPath) ?? string.Empty;
            var stem = Path.GetFileNameWithoutExtension(desiredPath);
            var ext = Path.GetExtension(desiredPath);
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

        public static string ReviewDestination(string reviewRoot, string bucket, string fileName)
        {
            var safeBucket = string.IsNullOrWhiteSpace(bucket) ? "noncompliant" : bucket.Trim().ToLowerInvariant();
            return Path.Combine(reviewRoot, safeBucket, Path.GetFileName(fileName) ?? "clip");
        }

        internal static string TrimDir(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return path;
            }
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static string ResolveLink(string path)
        {
            string current;
            try
            {
                current = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return null;
            }
            for (int hop = 0; hop < 16; hop++)
            {
                FileAttributes attrs;
                try
                {
                    attrs = File.GetAttributes(current);
                }
                catch (Exception)
                {
                    return current;
                }
                if ((attrs & FileAttributes.ReparsePoint) == 0)
                {
                    return current;
                }
                var target = TryReadLinkTarget(current);
                if (string.IsNullOrEmpty(target))
                {
                    return null;
                }
                if (!Path.IsPathRooted(target))
                {
                    var parent = Path.GetDirectoryName(current) ?? string.Empty;
                    target = Path.Combine(parent, target);
                }
                try
                {
                    current = Path.GetFullPath(target);
                }
                catch (Exception)
                {
                    return null;
                }
            }
            return null;
        }

        private static string TryReadLinkTarget(string path)
        {
            try
            {
                var method = typeof(File).GetMethod("ResolveLinkTarget", new[] { typeof(string), typeof(bool) });
                if (method != null)
                {
                    var info = method.Invoke(null, new object[] { path, true }) as FileSystemInfo;
                    if (info != null)
                    {
                        return info.FullName;
                    }
                }
            }
            catch (Exception)
            {
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                try
                {
                    var buf = new byte[4096];
                    int n = readlink(path, buf, buf.Length);
                    if (n > 0)
                    {
                        return System.Text.Encoding.UTF8.GetString(buf, 0, n);
                    }
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        private const int UnixWriteOk = 2;

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int readlink(string pathname, byte[] buf, int bufsiz);

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int access(string pathname, int mode);
    }
}
