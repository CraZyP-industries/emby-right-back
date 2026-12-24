using System;
using System.IO;

namespace RightBack.Core.Lineup
{
    /// <summary>
    /// Caches the starter table plus an optional ZIP/DMA file, keyed by (path, last write time UTC),
    /// so /RightBack/Lineup does not re-read the file on every request. The file is reloaded when its
    /// path or last-write time changes, or when it appears or disappears.
    /// </summary>
    public sealed class ZipToDmaTableCache
    {
        private readonly object _sync = new object();
        private string _path;
        private DateTime _lastWriteUtc;
        private bool _exists;
        private ZipToDmaTable _table;
        private int _rows;
        private int _loads;

        /// <summary>Number of times the file (or starter table) was loaded. For tests and diagnostics.</summary>
        public int LoadCount
        {
            get { lock (_sync) { return _loads; } }
        }

        /// <summary>Rows loaded from the file on the last load (0 when no file).</summary>
        public int LastFileRows
        {
            get { lock (_sync) { return _rows; } }
        }

        /// <summary>True when the last call loaded the table instead of returning the cached one.</summary>
        public ZipToDmaTable Get(string path, out bool reloaded, out bool fileMissing, out Exception error)
        {
            reloaded = false;
            fileMissing = false;
            error = null;
            var key = string.IsNullOrWhiteSpace(path) ? string.Empty : path.Trim();
            bool exists = false;
            DateTime write = DateTime.MinValue;
            if (key.Length > 0)
            {
                try
                {
                    exists = File.Exists(key);
                    if (exists)
                    {
                        write = File.GetLastWriteTimeUtc(key);
                    }
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                fileMissing = !exists;
            }

            lock (_sync)
            {
                if (_table != null && string.Equals(_path, key, StringComparison.Ordinal) && _exists == exists && _lastWriteUtc == write)
                {
                    return _table;
                }
                var table = ZipToDmaTable.CreateDefault();
                int rows = 0;
                if (exists)
                {
                    try
                    {
                        rows = table.LoadFile(key, true);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                }
                _table = table;
                _path = key;
                _exists = exists;
                _lastWriteUtc = write;
                _rows = rows;
                _loads++;
                reloaded = true;
                return table;
            }
        }
    }
}
