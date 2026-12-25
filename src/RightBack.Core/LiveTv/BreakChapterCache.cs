using System;
using System.Collections.Generic;
using System.Threading;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Process-wide cache of WBRB break-chapter timestamps. Hosts key each entry by item id plus
    /// date-modified and runtime so a later tune or guide build never re-reads chapters for an
    /// unchanged item. Chapter I/O runs outside the cache lock.
    /// </summary>
    public sealed class BreakChapterCache
    {
        /// <summary>Shared cache used by the Emby and Jellyfin schedule sources.</summary>
        public static readonly BreakChapterCache Shared = new BreakChapterCache();

        private readonly object _sync = new object();
        private readonly Dictionary<string, Slot> _slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        private int _reads;

        /// <summary>How many times a host chapter reader actually ran. Tests use this to prove cache hits.</summary>
        public int HostReads => Volatile.Read(ref _reads);

        /// <summary>Stamp that changes when the item's chapters or runtime may have changed.</summary>
        public static long Stamp(DateTime dateModifiedUtc, double durationSeconds)
        {
            long ticks = dateModifiedUtc == DateTime.MinValue ? 0 : dateModifiedUtc.ToUniversalTime().Ticks;
            long durationMs = (long)Math.Round(durationSeconds * 1000.0);
            unchecked
            {
                return ticks * 31 + durationMs;
            }
        }

        /// <summary>
        /// Returns cached break seconds for <paramref name="itemId"/> when <paramref name="stamp"/> matches.
        /// Concurrent callers for the same item share one reader. The reader never runs under the cache lock.
        /// </summary>
        public List<double> GetOrRead(string itemId, long stamp, Func<List<double>> reader)
        {
            if (reader == null)
            {
                throw new ArgumentNullException(nameof(reader));
            }
            if (string.IsNullOrEmpty(itemId))
            {
                return Copy(reader());
            }

            while (true)
            {
                Slot slot;
                bool mine = false;
                ManualResetEventSlim wait = null;
                lock (_sync)
                {
                    if (!_slots.TryGetValue(itemId, out slot) || slot == null)
                    {
                        slot = new Slot();
                        _slots[itemId] = slot;
                    }
                    if (slot.Breaks != null && slot.Stamp == stamp && !slot.Loading)
                    {
                        return Copy(slot.Breaks);
                    }
                    if (!slot.Loading)
                    {
                        slot.Loading = true;
                        slot.Stamp = stamp;
                        slot.Ready.Reset();
                        mine = true;
                    }
                    else
                    {
                        wait = slot.Ready;
                    }
                }

                if (mine)
                {
                    List<double> loaded = null;
                    Exception error = null;
                    try
                    {
                        Interlocked.Increment(ref _reads);
                        loaded = Copy(reader());
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                    lock (_sync)
                    {
                        slot.Loading = false;
                        if (error == null)
                        {
                            slot.Breaks = loaded;
                            slot.Stamp = stamp;
                        }
                        slot.Ready.Set();
                    }
                    if (error != null)
                    {
                        throw error;
                    }
                    return Copy(loaded);
                }

                wait.Wait();
            }
        }

        /// <summary>Drops every cached chapter list. Call when settings or break marks change.</summary>
        public void Clear()
        {
            lock (_sync)
            {
                _slots.Clear();
            }
        }

        private static List<double> Copy(List<double> values)
        {
            return values == null ? new List<double>() : new List<double>(values);
        }

        private sealed class Slot
        {
            public long Stamp;
            public List<double> Breaks;
            public bool Loading;
            public readonly ManualResetEventSlim Ready = new ManualResetEventSlim(true);
        }
    }
}
