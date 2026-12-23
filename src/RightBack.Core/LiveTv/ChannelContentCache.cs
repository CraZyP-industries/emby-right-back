using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Short-lived, thread-safe cache of each virtual channel's library content, so zapping between
    /// channels does not re-query Emby's library database on every tune. The clock is injectable for tests.
    /// Failed loads are never cached. A TTL of zero or less turns caching off.
    /// </summary>
    public sealed class ChannelContentCache
    {
        public const int DefaultTtlSeconds = 60;

        private sealed class Entry
        {
            public readonly object Sync = new object();
            public List<LiveTvContentItem> Items;
            public DateTime LoadedUtc;
            public bool Refreshing;
        }

        private readonly object _mapSync = new object();
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private readonly Func<DateTime> _clock;
        private readonly Action<Action> _runInBackground;

        public ChannelContentCache(TimeSpan? ttl = null, Func<DateTime> clock = null, TimeSpan? staleWindow = null, Action<Action> runInBackground = null)
        {
            StaleWindow = staleWindow ?? TimeSpan.Zero;
            _runInBackground = runInBackground ?? (work => Task.Run(work));
            Ttl = ttl ?? TimeSpan.FromSeconds(DefaultTtlSeconds);
            _clock = clock ?? (() => DateTime.UtcNow);
        }

        /// <summary>How long a loaded list stays fresh.</summary>
        public TimeSpan Ttl { get; set; }

        /// <summary>
        /// How long after the TTL an expired list may still be returned at once while one background load replaces it,
        /// so a tune never waits for the library query. Zero (the default) always reloads before answering.
        /// </summary>
        public TimeSpan StaleWindow { get; set; }

        /// <summary>Number of cached channels (fresh or stale).</summary>
        public int Count
        {
            get
            {
                lock (_mapSync)
                {
                    return _entries.Count;
                }
            }
        }

        /// <summary>
        /// Returns a copy of the cached list when it is fresh, otherwise runs the loader and caches its result.
        /// Callers that tune the same channel at the same moment share one load.
        /// </summary>
        /// <param name="key">Cache key of the channel and its content settings.</param>
        /// <param name="loader">Runs the library query.</param>
        public List<LiveTvContentItem> GetOrLoad(string key, Func<List<LiveTvContentItem>> loader)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }
            if (Ttl <= TimeSpan.Zero || string.IsNullOrEmpty(key))
            {
                return loader() ?? new List<LiveTvContentItem>();
            }

            Entry entry;
            lock (_mapSync)
            {
                if (!_entries.TryGetValue(key, out entry))
                {
                    entry = new Entry();
                    _entries[key] = entry;
                }
            }

            lock (entry.Sync)
            {
                var now = _clock();
                if (entry.Items != null && now >= entry.LoadedUtc)
                {
                    var age = now - entry.LoadedUtc;
                    if (age < Ttl)
                    {
                        return new List<LiveTvContentItem>(entry.Items);
                    }
                    if (age < Ttl + StaleWindow)
                    {
                        if (!entry.Refreshing)
                        {
                            entry.Refreshing = true;
                            _runInBackground(() => Refresh(entry, loader));
                        }
                        return new List<LiveTvContentItem>(entry.Items);
                    }
                }
                var loaded = loader() ?? new List<LiveTvContentItem>();
                entry.Items = new List<LiveTvContentItem>(loaded);
                entry.LoadedUtc = _clock();
                return loaded;
            }
        }

        private void Refresh(Entry entry, Func<List<LiveTvContentItem>> loader)
        {
            List<LiveTvContentItem> loaded = null;
            try
            {
                loaded = loader() ?? new List<LiveTvContentItem>();
            }
            catch (Exception)
            {
                // Keep the old list. The next caller tries again, and once the stale window ends it sees the error itself.
            }
            lock (entry.Sync)
            {
                if (loaded != null)
                {
                    entry.Items = loaded;
                    entry.LoadedUtc = _clock();
                }
                entry.Refreshing = false;
            }
        }

        /// <summary>Keeps a list that was just loaded elsewhere, so the next tune plays from the same items as the guide.</summary>
        public void Store(string key, List<LiveTvContentItem> items)
        {
            if (Ttl <= TimeSpan.Zero || string.IsNullOrEmpty(key) || items == null)
            {
                return;
            }
            lock (_mapSync)
            {
                _entries[key] = new Entry { Items = new List<LiveTvContentItem>(items), LoadedUtc = _clock() };
            }
        }

        /// <summary>Drops one channel so the next tune reloads it.</summary>
        public bool Invalidate(string key)
        {
            lock (_mapSync)
            {
                return key != null && _entries.Remove(key);
            }
        }

        /// <summary>Drops every channel.</summary>
        public void Clear()
        {
            lock (_mapSync)
            {
                _entries.Clear();
            }
        }
    }
}
