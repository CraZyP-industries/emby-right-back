using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;

namespace RightBack.Core.Encoding
{
    /// <summary>
    /// Thread-safe cache of MP4 faststart checks, keyed by full path and validated against
    /// file length and last write time (UTC ticks). A changed file is re-checked.
    /// Can be saved to and loaded from a small tab-separated file (no extra dependencies).
    /// </summary>
    public static class Mp4FastStartCache
    {
        private sealed class Entry
        {
            public long Length;
            public long LastWriteTicks;
            public FastStartCheckResult Result;
        }

        public const int MaxEntries = 50000;

        private const string Header = "#rightback-faststart-cache\t1";

        private static readonly ConcurrentDictionary<string, Entry> Entries =
            new ConcurrentDictionary<string, Entry>(StringComparer.Ordinal);

        private static long _hits;
        private static long _misses;
        private static long _unsavedMisses;

        public static int Count => Entries.Count;

        public static long Hits => System.Threading.Interlocked.Read(ref _hits);

        public static long Misses => System.Threading.Interlocked.Read(ref _misses);

        /// <summary>Misses recorded since the last successful save.</summary>
        public static long UnsavedMisses => System.Threading.Interlocked.Read(ref _unsavedMisses);

        public static void Clear()
        {
            Entries.Clear();
            System.Threading.Interlocked.Exchange(ref _hits, 0);
            System.Threading.Interlocked.Exchange(ref _misses, 0);
            System.Threading.Interlocked.Exchange(ref _unsavedMisses, 0);
        }

        /// <summary>Stats the file, then returns the cached result or checks and caches it.</summary>
        public static FastStartCheckResult GetOrCheckFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return Mp4FastStartChecker.CheckFileSmallBuffer(path);
            }
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists)
                {
                    return Mp4FastStartChecker.CheckFileSmallBuffer(path);
                }
                return GetOrCheckFile(path, fi.Length, fi.LastWriteTimeUtc.Ticks);
            }
            catch (Exception)
            {
                return Mp4FastStartChecker.CheckFileSmallBuffer(path);
            }
        }

        /// <summary>
        /// Cache lookup using file length and last write time the caller already knows (no extra stat).
        /// On a miss the file is opened directly with a small read buffer.
        /// </summary>
        public static FastStartCheckResult GetOrCheckFile(string path, long fileLength, long lastWriteUtcTicks)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return Mp4FastStartChecker.CheckFileSmallBuffer(path);
            }
            string key;
            try
            {
                key = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                key = path;
            }

            Entry cached;
            if (Entries.TryGetValue(key, out cached) && cached.Length == fileLength && cached.LastWriteTicks == lastWriteUtcTicks)
            {
                System.Threading.Interlocked.Increment(ref _hits);
                return cached.Result;
            }

            System.Threading.Interlocked.Increment(ref _misses);
            var result = Mp4FastStartChecker.CheckFileSmallBuffer(path);
            if (result.Status == FastStartStatus.Unreadable)
            {
                // Missing, locked or unreadable: do not cache, so it is checked again next time.
                return result;
            }
            System.Threading.Interlocked.Increment(ref _unsavedMisses);
            if (Entries.Count >= MaxEntries && !Entries.ContainsKey(key))
            {
                Entries.Clear();
            }
            Entries[key] = new Entry { Length = fileLength, LastWriteTicks = lastWriteUtcTicks, Result = result };
            return result;
        }

        /// <summary>Loads entries from disk. Missing or corrupt files are ignored.</summary>
        public static bool LoadFromFile(string jsonPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath))
                {
                    return false;
                }
                var lines = File.ReadAllLines(jsonPath, System.Text.Encoding.UTF8);
                if (lines.Length == 0 || lines[0].Trim() != Header)
                {
                    return false;
                }
                int loaded = 0;
                for (int i = 1; i < lines.Length && Entries.Count < MaxEntries; i++)
                {
                    var parts = lines[i].Split('\t');
                    if (parts.Length != 5)
                    {
                        continue;
                    }
                    long length, ticks;
                    int status;
                    if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out length)
                        || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)
                        || !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out status)
                        || status < 0 || status > 3)
                    {
                        continue;
                    }
                    string key = Unescape(parts[0]);
                    if (string.IsNullOrEmpty(key))
                    {
                        continue;
                    }
                    Entries[key] = new Entry
                    {
                        Length = length,
                        LastWriteTicks = ticks,
                        Result = new FastStartCheckResult { Status = (FastStartStatus)status, Reason = Unescape(parts[4]) }
                    };
                    loaded++;
                }
                return loaded > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Saves entries atomically (temp file, then replace). Returns false on failure.</summary>
        public static bool SaveToFile(string jsonPath)
        {
            string tmp = null;
            try
            {
                if (string.IsNullOrWhiteSpace(jsonPath))
                {
                    return false;
                }
                long unsavedAtStart = UnsavedMisses;
                var dir = Path.GetDirectoryName(jsonPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                var sb = new StringBuilder();
                sb.Append(Header).Append('\n');
                int n = 0;
                foreach (var kv in Entries)
                {
                    if (n++ >= MaxEntries)
                    {
                        break;
                    }
                    sb.Append(Escape(kv.Key)).Append('\t')
                      .Append(kv.Value.Length.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(kv.Value.LastWriteTicks.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(((int)kv.Value.Result.Status).ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(Escape(kv.Value.Result.Reason ?? string.Empty)).Append('\n');
                }
                tmp = jsonPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(jsonPath))
                {
                    File.Delete(jsonPath);
                }
                File.Move(tmp, jsonPath);
                tmp = null;
                System.Threading.Interlocked.Add(ref _unsavedMisses, -unsavedAtStart);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                try
                {
                    if (tmp != null && File.Exists(tmp))
                    {
                        File.Delete(tmp);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        private static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r");
        }

        private static string Unescape(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char c = s[++i];
                    sb.Append(c == 't' ? '\t' : c == 'n' ? '\n' : c == 'r' ? '\r' : c);
                }
                else
                {
                    sb.Append(s[i]);
                }
            }
            return sb.ToString();
        }
    }
}
