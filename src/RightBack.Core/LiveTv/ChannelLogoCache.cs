using System;
using System.Collections.Concurrent;
using System.IO;

namespace RightBack.Core.LiveTv
{
    /// <summary>In-memory (and optional disk) cache of generated channel logo PNGs.</summary>
    public static class ChannelLogoCache
    {
        private static readonly ConcurrentDictionary<string, byte[]> Memory = new ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private static string _diskDirectory;

        public static void ConfigureDiskDirectory(string directory)
        {
            _diskDirectory = string.IsNullOrWhiteSpace(directory) ? null : directory.Trim();
        }

        public static byte[] GetPng(string key)
        {
            var normalized = ChannelLogoCatalog.NormalizeKey(key);
            if (normalized == null)
            {
                return null;
            }
            ChannelLogoStyle style;
            string localCall;
            string localNumber;
            if (ChannelLogoCatalog.TryParseLocalKey(normalized, out localCall, out localNumber))
            {
                normalized = ChannelLogoCatalog.LocalKey(localCall, localNumber);
            }
            else if (ChannelLogoCatalog.TryGetStyle(normalized, out style) && !string.IsNullOrEmpty(style.Key) && !style.IsLocal)
            {
                normalized = ChannelLogoCatalog.NormalizeKey(style.Key) ?? normalized;
            }
            else if (ChannelLogoCatalog.TryGetStyle(normalized, out style) && style.IsLocal)
            {
                normalized = ChannelLogoCatalog.LocalKey(style.CallSign, style.ChannelNumber);
            }

            byte[] cached;
            if (Memory.TryGetValue(normalized, out cached))
            {
                return cached;
            }

            var fromDisk = TryReadDisk(normalized);
            if (fromDisk != null)
            {
                return Memory.GetOrAdd(normalized, fromDisk);
            }

            var png = ChannelLogoRenderer.RenderPng(normalized);
            var stored = Memory.GetOrAdd(normalized, png);
            if (ReferenceEquals(stored, png))
            {
                TryWriteDisk(normalized, png);
            }
            return stored;
        }

        public static void Clear()
        {
            Memory.Clear();
        }

        public static void Forget(string key)
        {
            var normalized = ChannelLogoCatalog.NormalizeKey(key);
            if (normalized == null)
            {
                return;
            }
            byte[] unused;
            Memory.TryRemove(normalized, out unused);
        }

        private static string DiskPath(string key)
        {
            if (string.IsNullOrEmpty(_diskDirectory))
            {
                return null;
            }
            return Path.Combine(_diskDirectory, key + ".png");
        }

        private static byte[] TryReadDisk(string key)
        {
            try
            {
                var path = DiskPath(key);
                if (path == null || !File.Exists(path))
                {
                    return null;
                }
                var bytes = File.ReadAllBytes(path);
                int w, h;
                return PngCodec.TryReadIhdr(bytes, out w, out h) ? bytes : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void TryWriteDisk(string key, byte[] png)
        {
            try
            {
                var dir = _diskDirectory;
                if (string.IsNullOrEmpty(dir) || png == null)
                {
                    return;
                }
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, key + ".png");
                var tmp = path + ".tmp";
                File.WriteAllBytes(tmp, png);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(tmp, path);
            }
            catch (Exception)
            {
                // Disk cache is best-effort; memory cache still serves the logo.
            }
        }
    }
}
