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
            public bool Changed;
            public long Generation;
            public Func<List<LiveTvContentItem>> Loader;
            public long SnapshotVersion;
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
            return GetOrLoad(key, loader, 0, false);
        }

        /// <summary>
        /// Same as <see cref="GetOrLoad(string, Func{List{LiveTvContentItem}})"/>.
        /// While <paramref name="holdReload"/> is true and the entry was built from <paramref name="snapshotVersion"/>,
        /// the old list is returned and no reload starts. A newer snapshot version reloads the channel once.
        /// </summary>
        public List<LiveTvContentItem> GetOrLoad(string key, Func<List<LiveTvContentItem>> loader, long snapshotVersion, bool holdReload)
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
                entry.Loader = loader;
                var now = _clock();
                if (entry.Items != null && now >= entry.LoadedUtc)
                {
                    bool versionBehind = snapshotVersion != 0 && entry.SnapshotVersion != snapshotVersion;
                    if (holdReload && !versionBehind && !entry.Changed)
                    {
                        return new List<LiveTvContentItem>(entry.Items);
                    }
                    var age = now - entry.LoadedUtc;
                    bool withinStale = age < Ttl + StaleWindow;
                    if (!entry.Changed && !versionBehind && age < Ttl)
                    {
                        return new List<LiveTvContentItem>(entry.Items);
                    }
                    if (withinStale && StaleWindow > TimeSpan.Zero)
                    {
                        StartRefreshLocked(entry, snapshotVersion);
                        return new List<LiveTvContentItem>(entry.Items);
                    }
                }
                var loaded = loader() ?? new List<LiveTvContentItem>();
                entry.Items = new List<LiveTvContentItem>(loaded);
                entry.LoadedUtc = _clock();
                entry.Changed = false;
                entry.SnapshotVersion = snapshotVersion;
                return loaded;
            }
        }

        /// <summary>
        /// Library items changed. Cached lists stay usable. The next caller gets the old list at once
        /// and one background load replaces it, unless the entry is already past its stale window.
        /// </summary>
        public void MarkChanged()
        {
            MarkSnapshotReplaced();
        }

        /// <summary>A newer library snapshot was stored. Each cached channel reloads once on its next use.</summary>
        public void MarkSnapshotReplaced()
        {
            List<Entry> entries;
            lock (_mapSync)
            {
                entries = new List<Entry>(_entries.Values);
            }
            foreach (var entry in entries)
            {
                lock (entry.Sync)
                {
                    entry.Generation++;
                    entry.Changed = true;
                }
            }
        }

        private void StartRefreshLocked(Entry entry, long snapshotVersion)
        {
            if (entry.Refreshing || entry.Loader == null)
            {
                return;
            }
            entry.Refreshing = true;
            var loader = entry.Loader;
            var generation = entry.Generation;
            _runInBackground(() => Refresh(entry, loader, generation, snapshotVersion));
        }

        private void Refresh(Entry entry, Func<List<LiveTvContentItem>> loader, long generation, long snapshotVersion)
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
                bool changedDuringRefresh = entry.Generation != generation;
                if (loaded != null)
                {
                    entry.Items = loaded;
                    entry.LoadedUtc = _clock();
                    entry.SnapshotVersion = snapshotVersion;
                    entry.Changed = changedDuringRefresh;
                }
                entry.Refreshing = false;
                if (changedDuringRefresh && entry.Items != null)
                {
                    var age = _clock() - entry.LoadedUtc;
                    if (age < TimeSpan.Zero)
                    {
                        age = TimeSpan.Zero;
                    }
                    if (StaleWindow > TimeSpan.Zero && age < Ttl + StaleWindow)
                    {
                        StartRefreshLocked(entry, snapshotVersion);
                    }
                }
            }
        }

        /// <summary>Keeps a list that was just loaded elsewhere, so the next tune plays from the same items as the guide.</summary>
        public void Store(string key, List<LiveTvContentItem> items)
        {
            Store(key, items, 0);
        }

        /// <summary>Keeps a list built from <paramref name="snapshotVersion"/>.</summary>
        public void Store(string key, List<LiveTvContentItem> items, long snapshotVersion)
        {
            if (Ttl <= TimeSpan.Zero || string.IsNullOrEmpty(key) || items == null)
            {
                return;
            }
            lock (_mapSync)
            {
                _entries[key] = new Entry { Items = new List<LiveTvContentItem>(items), LoadedUtc = _clock(), SnapshotVersion = snapshotVersion };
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
