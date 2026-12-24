using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using RightBack.Core.Lineup;

namespace RightBack.Core.LiveTv
{
    /// <summary>Bytes and HTTP content type for a user-supplied station logo.</summary>
    public sealed class CustomChannelLogo
    {
        public byte[] Bytes { get; set; }
        public string ContentType { get; set; }
        public string FileName { get; set; }
    }

    /// <summary>
    /// Optional on-disk override for <c>/RightBack/Logos/{slug}</c>. Looks in
    /// <c>CustomLogoDirectory</c> for <c>{slug}</c>, callsign, then channel number,
    /// preferring <c>.png</c> over <c>.webp</c> / <c>.jpg</c>. Path traversal and
    /// symlink escapes are rejected.
    /// </summary>
    public static class CustomChannelLogoStore
    {
        public const int MaxBytes = 2 * 1024 * 1024;
        public const string CacheControl = "public, max-age=3600";

        private static readonly string[] Extensions = { ".png", ".webp", ".jpg", ".jpeg" };

        public static bool IsSafeRequestKey(string rawKey)
        {
            if (string.IsNullOrWhiteSpace(rawKey))
            {
                return false;
            }
            var s = rawKey.Trim();
            if (s.IndexOf('\0') >= 0 || s.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return false;
            }
            if (s.IndexOf('/') >= 0 || s.IndexOf('\\') >= 0)
            {
                return false;
            }
            return true;
        }

        public static bool TryResolveDirectory(string directory, out string resolvedRoot)
        {
            resolvedRoot = null;
            if (string.IsNullOrWhiteSpace(directory))
            {
                return false;
            }
            try
            {
                var full = Path.GetFullPath(directory.Trim());
                if (!Directory.Exists(full))
                {
                    return false;
                }
                resolvedRoot = TrimDir(full);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool TryRead(string directory, string rawKey, out CustomChannelLogo logo)
        {
            logo = null;
            string root;
            if (!TryResolveDirectory(directory, out root) || !IsSafeRequestKey(rawKey))
            {
                return false;
            }

            foreach (var candidate in CandidateNames(rawKey))
            {
                foreach (var ext in Extensions)
                {
                    CustomChannelLogo found;
                    if (TryReadFile(root, candidate + ext, out found))
                    {
                        logo = found;
                        return true;
                    }
                }
            }
            return false;
        }

        public static string ContentTypeForExtension(string extension)
        {
            var ext = (extension ?? string.Empty).Trim().ToLowerInvariant();
            if (ext == ".png") return "image/png";
            if (ext == ".webp") return "image/webp";
            if (ext == ".jpg" || ext == ".jpeg") return "image/jpeg";
            return "application/octet-stream";
        }

        internal static List<string> CandidateNames(string rawKey)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AddCandidate(names, seen, StripKnownExtension(rawKey));
            var normalized = ChannelLogoCatalog.NormalizeKey(rawKey);
            AddCandidate(names, seen, normalized);

            ChannelLogoStyle style = null;
            if (normalized != null)
            {
                style = ChannelLogoCatalog.ResolveStyle(normalized);
            }

            string call;
            string number;
            if (ChannelLogoCatalog.TryParseLocalKey(normalized ?? rawKey, out call, out number))
            {
                AddCandidate(names, seen, call);
                AddCandidate(names, seen, number);
                AddMajorNumber(names, seen, number);
            }

            if (style != null)
            {
                AddCandidate(names, seen, style.CallSign);
                AddCandidate(names, seen, style.ChannelNumber);
                AddMajorNumber(names, seen, style.ChannelNumber);
                AddCandidate(names, seen, ChannelLogoCatalog.NormalizeKey(style.Key));
            }

            if (normalized != null)
            {
                LocalStation station;
                if (ChannelLogoCatalog.TryFindStation(normalized, out station))
                {
                    AddCandidate(names, seen, station.CallSign);
                    AddCandidate(names, seen, station.ChannelNumber);
                    AddMajorNumber(names, seen, station.ChannelNumber);
                }
            }

            return names;
        }

        private static void AddMajorNumber(List<string> names, HashSet<string> seen, string number)
        {
            if (string.IsNullOrWhiteSpace(number))
            {
                return;
            }
            var n = number.Trim();
            int dot = n.IndexOf('.');
            if (dot > 0)
            {
                AddCandidate(names, seen, n.Substring(0, dot));
            }
        }

        private static void AddCandidate(List<string> names, HashSet<string> seen, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }
            var trimmed = value.Trim();
            if (!IsSafeFileStem(trimmed))
            {
                return;
            }
            var lower = trimmed.ToLowerInvariant();
            if (seen.Add(lower))
            {
                names.Add(lower);
            }
            if (seen.Add(trimmed))
            {
                names.Add(trimmed);
            }
        }

        private static bool TryReadFile(string root, string fileName, out CustomChannelLogo logo)
        {
            logo = null;
            if (!IsSafeFileName(fileName))
            {
                return false;
            }
            try
            {
                var combined = Path.Combine(root, fileName);
                string resolved;
                if (!TryResolveSafePath(root, combined, out resolved) || !File.Exists(resolved))
                {
                    return false;
                }
                var info = new FileInfo(resolved);
                if (!info.Exists || info.Length <= 0 || info.Length > MaxBytes)
                {
                    return false;
                }
                var bytes = File.ReadAllBytes(resolved);
                if (bytes == null || bytes.Length == 0)
                {
                    return false;
                }
                logo = new CustomChannelLogo
                {
                    Bytes = bytes,
                    ContentType = ContentTypeForExtension(Path.GetExtension(resolved)),
                    FileName = Path.GetFileName(resolved)
                };
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryResolveSafePath(string root, string candidate, out string resolved)
        {
            resolved = null;
            string full;
            try
            {
                full = Path.GetFullPath(candidate);
            }
            catch (Exception)
            {
                return false;
            }
            if (!IsStrictlyInside(root, full))
            {
                return false;
            }
            if (!File.Exists(full) && !Directory.Exists(full))
            {
                return false;
            }
            var finalPath = ResolveFinalPath(full);
            if (string.IsNullOrEmpty(finalPath) || !IsStrictlyInside(root, finalPath))
            {
                return false;
            }
            resolved = finalPath;
            return true;
        }

        private static bool IsStrictlyInside(string root, string path)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path))
            {
                return false;
            }
            var prefix = TrimDir(root) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            var comparison = Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return full.StartsWith(prefix, comparison);
        }

        private static string ResolveFinalPath(string path)
        {
            string current = Path.GetFullPath(path);
            for (int hop = 0; hop < 16; hop++)
            {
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
                current = Path.GetFullPath(target);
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

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern int readlink(string pathname, byte[] buf, int bufsiz);

        private static bool IsSafeFileStem(string stem)
        {
            if (string.IsNullOrWhiteSpace(stem) || stem.Length > 80)
            {
                return false;
            }
            if (stem.IndexOf('\0') >= 0 || stem.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return false;
            }
            if (stem.IndexOf('/') >= 0 || stem.IndexOf('\\') >= 0)
            {
                return false;
            }
            return true;
        }

        private static bool IsSafeFileName(string fileName)
        {
            if (!IsSafeFileStem(Path.GetFileNameWithoutExtension(fileName) ?? string.Empty))
            {
                return false;
            }
            if (fileName.IndexOf('/') >= 0 || fileName.IndexOf('\\') >= 0 || fileName.IndexOf('\0') >= 0)
            {
                return false;
            }
            var ext = Path.GetExtension(fileName);
            foreach (var allowed in Extensions)
            {
                if (string.Equals(ext, allowed, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string StripKnownExtension(string rawKey)
        {
            if (string.IsNullOrWhiteSpace(rawKey))
            {
                return null;
            }
            var s = rawKey.Trim();
            foreach (var ext in Extensions)
            {
                if (s.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    return s.Substring(0, s.Length - ext.Length);
                }
            }
            return s;
        }

        private static string TrimDir(string path)
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
