using System;
using System.Collections.Concurrent;
using System.IO;

namespace RightBack.Core.Encoding
{
    /// <summary>
    /// Thread-safe in-memory cache of MP4 faststart checks, keyed by full path and validated
    /// against file length and last write time (UTC ticks). A changed file is re-checked.
    /// </summary>
    public static class Mp4FastStartCache
    {
        private sealed class Entry
        {
            public long Length;
            public long LastWriteTicks;
            public FastStartCheckResult Result;
        }

        private const int MaxEntries = 50000;

        private static readonly ConcurrentDictionary<string, Entry> Entries =
            new ConcurrentDictionary<string, Entry>(StringComparer.Ordinal);

        private static long _hits;
        private static long _misses;

        public static int Count => Entries.Count;

        public static long Hits => System.Threading.Interlocked.Read(ref _hits);

        public static long Misses => System.Threading.Interlocked.Read(ref _misses);

        public static void Clear()
        {
            Entries.Clear();
            System.Threading.Interlocked.Exchange(ref _hits, 0);
            System.Threading.Interlocked.Exchange(ref _misses, 0);
        }

        /// <summary>Returns the cached result when path, length and mtime match; otherwise checks the file and caches it.</summary>
        public static FastStartCheckResult GetOrCheckFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return Mp4FastStartChecker.CheckFile(path);
            }
            string key;
            long length;
            long ticks;
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists)
                {
                    return Mp4FastStartChecker.CheckFile(path);
                }
                key = Path.GetFullPath(path);
                length = fi.Length;
                ticks = fi.LastWriteTimeUtc.Ticks;
            }
            catch (Exception)
            {
                return Mp4FastStartChecker.CheckFile(path);
            }

            Entry cached;
            if (Entries.TryGetValue(key, out cached) && cached.Length == length && cached.LastWriteTicks == ticks)
            {
                System.Threading.Interlocked.Increment(ref _hits);
                return cached.Result;
            }

            System.Threading.Interlocked.Increment(ref _misses);
            var result = Mp4FastStartChecker.CheckFile(path);
            if (Entries.Count >= MaxEntries && !Entries.ContainsKey(key))
            {
                Entries.Clear();
            }
            Entries[key] = new Entry { Length = length, LastWriteTicks = ticks, Result = result };
            return result;
        }
    }
}
