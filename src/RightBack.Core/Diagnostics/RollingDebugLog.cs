using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RightBack.Core.Diagnostics
{
    /// <summary>
    /// Thread-safe in-memory ring buffer of recent log entries, with an optional append-only
    /// log file that rotates when it grows past a size limit (default 2 MB), keeping one old file.
    /// Logging never throws: file errors are swallowed so diagnostics can't break a scan.
    /// </summary>
    public sealed class RollingDebugLog
    {
        public const int DefaultCapacity = 1000;
        public const long DefaultMaxFileBytes = 2L * 1024 * 1024;

        private readonly object _sync = new object();
        private readonly object _fileSync = new object();
        private readonly DebugLogEntry[] _buffer;
        private readonly Func<DateTime> _utcNow;
        private readonly Func<string> _filePathProvider;
        private int _start;
        private int _count;

        public RollingDebugLog(int capacity = DefaultCapacity, string filePath = null, long maxFileBytes = DefaultMaxFileBytes)
            : this(capacity, filePath, maxFileBytes, () => DateTime.UtcNow)
        {
        }

        public RollingDebugLog(int capacity, string filePath, long maxFileBytes, Func<DateTime> utcNow)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
            }
            _buffer = new DebugLogEntry[capacity];
            _filePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
            MaxFileBytes = maxFileBytes > 0 ? maxFileBytes : DefaultMaxFileBytes;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        /// <summary>File logging where the path is resolved on each write (useful when the plugin data folder is set after construction).</summary>
        public RollingDebugLog(int capacity, Func<string> filePathProvider, long maxFileBytes = DefaultMaxFileBytes)
            : this(capacity, (string)null, maxFileBytes)
        {
            _filePathProvider = filePathProvider;
        }

        public int Capacity => _buffer.Length;

        /// <summary>Log file path, or null when file logging is off.</summary>
        public string FilePath
        {
            get
            {
                if (_filePathProvider != null)
                {
                    var p = _filePathProvider();
                    return string.IsNullOrWhiteSpace(p) ? null : p;
                }
                return _filePath;
            }
        }

        private readonly string _filePath;

        public long MaxFileBytes { get; }

        /// <summary>Rotated file path (previous log).</summary>
        public string RotatedFilePath => FilePath == null ? null : FilePath + ".1";

        public int Count
        {
            get
            {
                lock (_sync)
                {
                    return _count;
                }
            }
        }

        public void Log(DebugLogLevel level, string category, string message, string itemId = null)
        {
            var entry = new DebugLogEntry
            {
                TimestampUtc = _utcNow(),
                Level = level,
                Category = category ?? string.Empty,
                Message = message ?? string.Empty,
                ItemId = itemId
            };

            // Resolve the path before taking the buffer lock (the provider may touch the file system).
            string filePath = null;
            try
            {
                filePath = FilePath;
            }
            catch (Exception)
            {
            }

            lock (_sync)
            {
                int index = (_start + _count) % _buffer.Length;
                if (_count == _buffer.Length)
                {
                    _buffer[_start] = entry;
                    _start = (_start + 1) % _buffer.Length;
                }
                else
                {
                    _buffer[index] = entry;
                    _count++;
                }
            }

            // Format and write outside the buffer lock so readers (GetRecent) never wait on disk I/O.
            // File writes are serialized by their own lock; transient I/O errors are swallowed.
            if (filePath != null)
            {
                string line;
                try
                {
                    line = Format(entry) + Environment.NewLine;
                }
                catch (Exception)
                {
                    return;
                }
                AppendToFile(filePath, line);
            }
        }

        public void Debug(string category, string message, string itemId = null) => Log(DebugLogLevel.Debug, category, message, itemId);

        public void Info(string category, string message, string itemId = null) => Log(DebugLogLevel.Info, category, message, itemId);

        public void Warn(string category, string message, string itemId = null) => Log(DebugLogLevel.Warn, category, message, itemId);

        public void Error(string category, string message, string itemId = null) => Log(DebugLogLevel.Error, category, message, itemId);

        public void Error(string category, Exception ex, string itemId = null) =>
            Log(DebugLogLevel.Error, category, ex == null ? "Unknown error" : ex.GetType().Name + ": " + ex.Message, itemId);

        /// <summary>Most recent entries, oldest first. minLevel keeps entries at that level or higher.</summary>
        public IReadOnlyList<DebugLogEntry> GetRecent(int count = 200, string category = null, string minLevel = null)
        {
            DebugLogLevel? min = ParseLevel(minLevel);
            lock (_sync)
            {
                var all = new List<DebugLogEntry>(_count);
                for (int i = 0; i < _count; i++)
                {
                    var e = _buffer[(_start + i) % _buffer.Length];
                    if (!string.IsNullOrEmpty(category) && !string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (min.HasValue && e.Level < min.Value)
                    {
                        continue;
                    }
                    all.Add(e);
                }
                if (count > 0 && all.Count > count)
                {
                    all.RemoveRange(0, all.Count - count);
                }
                return all;
            }
        }

        /// <summary>Clears the in-memory buffer. The log file is kept.</summary>
        public void Clear()
        {
            lock (_sync)
            {
                Array.Clear(_buffer, 0, _buffer.Length);
                _start = 0;
                _count = 0;
            }
        }

        public static DebugLogLevel? ParseLevel(string level)
        {
            if (string.IsNullOrWhiteSpace(level))
            {
                return null;
            }
            switch (level.Trim().ToLowerInvariant())
            {
                case "debug": return DebugLogLevel.Debug;
                case "info": return DebugLogLevel.Info;
                case "warn":
                case "warning": return DebugLogLevel.Warn;
                case "error": return DebugLogLevel.Error;
                default: return null;
            }
        }

        public static string Format(DebugLogEntry e)
        {
            var sb = new StringBuilder();
            sb.Append(e.TimestampUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            sb.Append(" [").Append(e.Level.ToString().ToUpperInvariant()).Append("] ");
            sb.Append(e.Category);
            if (!string.IsNullOrEmpty(e.ItemId))
            {
                sb.Append(" (item ").Append(e.ItemId).Append(')');
            }
            sb.Append(": ").Append((e.Message ?? string.Empty).Replace((char)13, ' ').Replace((char)10, ' '));
            return sb.ToString();
        }

        private void AppendToFile(string filePath, string line)
        {
            lock (_fileSync)
            {
                try
                {
                    var dir = Path.GetDirectoryName(filePath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    RotateIfNeeded(filePath);
                    File.AppendAllText(filePath, line, new UTF8Encoding(false));
                }
                catch (Exception)
                {
                    // Never let logging break plugin work.
                }
            }
        }

        private void RotateIfNeeded(string filePath)
        {
            try
            {
                var info = new FileInfo(filePath);
                if (!info.Exists || info.Length < MaxFileBytes)
                {
                    return;
                }
                var rotated = filePath + ".1";
                if (File.Exists(rotated))
                {
                    File.Delete(rotated);
                }
                File.Move(filePath, rotated);
            }
            catch (Exception)
            {
                // Rotation failed (file locked, etc.); keep appending to the current file.
            }
        }
    }
}
