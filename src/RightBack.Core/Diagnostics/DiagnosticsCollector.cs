using System;
using System.Collections.Generic;

namespace RightBack.Core.Diagnostics
{
    /// <summary>
    /// Thread-safe bounded ring buffer of recent plugin exceptions. Recording never throws
    /// and never sends network traffic. When <see cref="Enabled"/> is false, Record is a no-op.
    /// </summary>
    public sealed class DiagnosticsCollector
    {
        public static readonly DiagnosticsCollector Shared = new DiagnosticsCollector();

        private readonly object _sync = new object();
        private readonly Func<DateTime> _utcNow;
        private DiagnosticsCrashEntry[] _buffer;
        private int _start;
        private int _count;
        private bool _enabled;
        private bool _includeZipRegion;
        private string _zipToScrub;

        public DiagnosticsCollector(int capacity = DiagnosticsGate.DefaultMaxCrashEntries, Func<DateTime> utcNow = null)
        {
            _buffer = new DiagnosticsCrashEntry[DiagnosticsGate.ClampMaxCrashEntries(capacity)];
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public int Capacity
        {
            get
            {
                lock (_sync)
                {
                    return _buffer.Length;
                }
            }
        }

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

        public bool Enabled
        {
            get { lock (_sync) { return _enabled; } }
            set { lock (_sync) { _enabled = value; } }
        }

        public bool IncludeZipRegion
        {
            get { lock (_sync) { return _includeZipRegion; } }
            set { lock (_sync) { _includeZipRegion = value; } }
        }

        public void Configure(bool enabled, int maxCrashEntries, bool includeZipRegion, string zipToScrub = null)
        {
            lock (_sync)
            {
                _enabled = enabled;
                _includeZipRegion = includeZipRegion;
                _zipToScrub = zipToScrub;
                int cap = DiagnosticsGate.ClampMaxCrashEntries(maxCrashEntries);
                if (cap != _buffer.Length)
                {
                    ResizeLocked(cap);
                }
                if (!enabled)
                {
                    ClearLocked();
                }
            }
        }

        public void Record(string component, Exception exception, string routePattern = null)
        {
            if (exception == null)
            {
                return;
            }
            Record(component, exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.StackTrace, routePattern);
        }

        public void Record(string component, string exceptionType, string message, string stackTrace, string routePattern = null)
        {
            try
            {
                bool enabled;
                bool includeZip;
                string zip;
                lock (_sync)
                {
                    enabled = _enabled;
                    includeZip = _includeZipRegion;
                    zip = _zipToScrub;
                }
                if (!enabled)
                {
                    return;
                }

                var entry = new DiagnosticsCrashEntry
                {
                    TimestampUtc = _utcNow(),
                    Component = DiagnosticsRedactor.SanitizeToken(component, 64),
                    ExceptionType = DiagnosticsRedactor.SanitizeToken(exceptionType ?? "Exception", 120),
                    Message = DiagnosticsRedactor.RedactAndTrim(message ?? string.Empty, 500, includeZip, zip),
                    StackTrace = DiagnosticsRedactor.RedactAndTrim(stackTrace ?? string.Empty, 4000, includeZip, zip),
                    RoutePattern = DiagnosticsRedactor.SanitizeToken(routePattern, 120)
                };

                lock (_sync)
                {
                    if (!_enabled)
                    {
                        return;
                    }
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
            }
            catch (Exception)
            {
                // Diagnostics must never break plugin work.
            }
        }

        /// <summary>Oldest-first snapshot of the current buffer.</summary>
        public IReadOnlyList<DiagnosticsCrashEntry> Snapshot()
        {
            lock (_sync)
            {
                var list = new List<DiagnosticsCrashEntry>(_count);
                for (int i = 0; i < _count; i++)
                {
                    var e = _buffer[(_start + i) % _buffer.Length];
                    if (e != null)
                    {
                        list.Add(Clone(e));
                    }
                }
                return list;
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                ClearLocked();
            }
        }

        /// <summary>Records on <see cref="Shared"/> without throwing.</summary>
        public static void TryRecord(string component, Exception exception, string routePattern = null)
        {
            try
            {
                Shared.Record(component, exception, routePattern);
            }
            catch (Exception)
            {
            }
        }

        private void ResizeLocked(int capacity)
        {
            var next = new DiagnosticsCrashEntry[capacity];
            int keep = Math.Min(_count, capacity);
            int skip = _count - keep;
            for (int i = 0; i < keep; i++)
            {
                next[i] = _buffer[(_start + skip + i) % _buffer.Length];
            }
            _buffer = next;
            _start = 0;
            _count = keep;
        }

        private void ClearLocked()
        {
            Array.Clear(_buffer, 0, _buffer.Length);
            _start = 0;
            _count = 0;
        }

        private static DiagnosticsCrashEntry Clone(DiagnosticsCrashEntry e)
        {
            return new DiagnosticsCrashEntry
            {
                TimestampUtc = e.TimestampUtc,
                Component = e.Component,
                ExceptionType = e.ExceptionType,
                Message = e.Message,
                StackTrace = e.StackTrace,
                RoutePattern = e.RoutePattern
            };
        }
    }
}
