using System;
using System.Threading;
using System.Threading.Tasks;

namespace RightBack.Core.LiveTv
{
    /// <summary>How a <see cref="LibrarySnapshotCache{T}"/> answered one caller.</summary>
    public enum LibrarySnapshotCacheStatus
    {
        /// <summary>No usable snapshot; this caller ran or waited for a blocking load.</summary>
        Miss = 0,

        /// <summary>A fresh snapshot was reused.</summary>
        Hit = 1,

        /// <summary>The TTL had expired, so the previous snapshot was returned while one refresh ran.</summary>
        Stale = 2,

        /// <summary>Another caller was already loading; this caller waited for that same load.</summary>
        Coalesced = 3
    }

    /// <summary>
    /// Thread-safe library snapshot cache shared by every virtual channel. Concurrent callers wait for one
    /// in-flight load. After the TTL a stale snapshot is returned at once while a single background refresh
    /// replaces it. The loaded timestamp is the completion time, so a slow hydrate cannot expire immediately.
    /// </summary>
    public sealed class LibrarySnapshotCache<T> where T : class
    {
        public const int DefaultTtlMinutes = 20;

        public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(DefaultTtlMinutes);

        public static readonly TimeSpan DefaultStaleWindow = TimeSpan.FromMinutes(30);

        public static readonly TimeSpan DefaultChangeDelay = TimeSpan.FromMinutes(2);

        private readonly object _sync = new object();
        private readonly Func<DateTime> _clock;
        private readonly Action<Action> _runInBackground;
        private readonly TimeSpan _changeDelay;

        private T _value;
        private string _key;
        private DateTime _loadedUtc;
        private bool _changed;
        private long _changes;
        private long _generation;
        private long _version;
        private TaskCompletionSource<T> _running;

        public LibrarySnapshotCache(
            TimeSpan? ttl = null,
            TimeSpan? staleWindow = null,
            Func<DateTime> clock = null,
            Action<Action> runInBackground = null,
            TimeSpan? changeDelay = null)
        {
            Ttl = ttl ?? DefaultTtl;
            StaleWindow = staleWindow ?? DefaultStaleWindow;
            _changeDelay = changeDelay ?? DefaultChangeDelay;
            _clock = clock ?? (() => DateTime.UtcNow);
            _runInBackground = runInBackground ?? (work => Task.Run(work));
        }

        /// <summary>How long a completed snapshot stays fresh. Independent of the short per-channel content cache.</summary>
        public TimeSpan Ttl { get; set; }

        /// <summary>How long after the TTL a snapshot may still be returned while one background refresh runs.</summary>
        public TimeSpan StaleWindow { get; set; }

        /// <summary>Increments each time a new snapshot is stored. Cached channel, guide, and now data compare against this.</summary>
        public long Version
        {
            get
            {
                lock (_sync)
                {
                    return _version;
                }
            }
        }

        /// <summary>True after <see cref="MarkChanged"/> until a later load replaces the snapshot.</summary>
        public bool ChangePending
        {
            get
            {
                lock (_sync)
                {
                    return _changed;
                }
            }
        }

        /// <summary>True when a snapshot is stored.</summary>
        public bool HasValue
        {
            get
            {
                lock (_sync)
                {
                    return _value != null;
                }
            }
        }

        /// <summary>
        /// Starts a snapshot load when one is needed and returns without waiting.
        /// Concurrent callers share one in-flight load. A failed load leaves the previous snapshot,
        /// or an empty cache, so a later call can retry. A load that began before <see cref="Invalidate"/>
        /// does not replace the newer state.
        /// </summary>
        public Task<T> BeginRefresh(string key, Func<T> loader)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            key = key ?? string.Empty;
            TaskCompletionSource<T> mine = null;
            Task<T> running = null;
            T ready = null;
            lock (_sync)
            {
                if (Usable(key))
                {
                    var age = Age();
                    bool fresh = age < Ttl && !(_changed && age >= _changeDelay);
                    if (fresh)
                    {
                        return Task.FromResult(_value);
                    }
                    if (age < Ttl + StaleWindow)
                    {
                        ready = _value;
                        if (_running == null)
                        {
                            mine = StartLoad();
                        }
                        else
                        {
                            running = _running.Task;
                        }
                    }
                }

                if (ready == null && mine == null && running == null)
                {
                    if (_running != null)
                    {
                        running = _running.Task;
                    }
                    else
                    {
                        mine = StartLoad();
                    }
                }

                if (mine != null)
                {
                    running = mine.Task;
                }
            }

            if (mine != null)
            {
                var started = mine;
                _runInBackground(() => Run(started, key, loader));
            }

            return running ?? Task.FromResult(ready);
        }

        /// <summary>
        /// Returns the cached snapshot for <paramref name="key"/>, loading at most once when several callers arrive together.
        /// </summary>
        public T Get(string key, Func<T> loader, out LibrarySnapshotCacheStatus status)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            key = key ?? string.Empty;
            status = LibrarySnapshotCacheStatus.Miss;
            while (true)
            {
                Task<T> wait = null;
                TaskCompletionSource<T> mine = null;
                T stale = null;
                lock (_sync)
                {
                    if (Usable(key))
                    {
                        var age = Age();
                        bool fresh = age < Ttl && !(_changed && age >= _changeDelay);
                        if (fresh)
                        {
                            status = LibrarySnapshotCacheStatus.Hit;
                            return _value;
                        }
                        if (age < Ttl + StaleWindow)
                        {
                            stale = _value;
                            status = LibrarySnapshotCacheStatus.Stale;
                            if (_running == null)
                            {
                                mine = StartLoad();
                            }
                        }
                    }

                    if (stale == null)
                    {
                        if (_running != null)
                        {
                            wait = _running.Task;
                            status = LibrarySnapshotCacheStatus.Coalesced;
                        }
                        else
                        {
                            mine = StartLoad();
                            status = LibrarySnapshotCacheStatus.Miss;
                        }
                    }
                }

                if (stale != null)
                {
                    status = LibrarySnapshotCacheStatus.Stale;
                    if (mine != null)
                    {
                        var started = mine;
                        _runInBackground(() => Run(started, key, loader));
                    }
                    return stale;
                }

                if (mine != null)
                {
                    Run(mine, key, loader);
                    wait = mine.Task;
                }

                try
                {
                    var loaded = wait.GetAwaiter().GetResult();
                    lock (_sync)
                    {
                        if (Usable(key))
                        {
                            if (status != LibrarySnapshotCacheStatus.Coalesced)
                            {
                                status = LibrarySnapshotCacheStatus.Miss;
                            }
                            return _value;
                        }
                    }
                    if (loaded != null)
                    {
                        if (status != LibrarySnapshotCacheStatus.Coalesced)
                        {
                            status = LibrarySnapshotCacheStatus.Miss;
                        }
                        return loaded;
                    }
                }
                catch (Exception)
                {
                    lock (_sync)
                    {
                        if (Usable(key))
                        {
                            status = LibrarySnapshotCacheStatus.Stale;
                            return _value;
                        }
                    }
                    throw;
                }
            }
        }

        /// <summary>Drops the snapshot after a settings save or explicit library refresh. An in-flight load stays shared.</summary>
        public void Invalidate()
        {
            lock (_sync)
            {
                _generation++;
                _value = null;
                _key = null;
                _changed = false;
                _changes++;
            }
        }

        /// <summary>Library items changed. The snapshot stays usable and is replaced after <see cref="DefaultChangeDelay"/>.</summary>
        public void MarkChanged()
        {
            lock (_sync)
            {
                _changes++;
                _changed = true;
            }
        }

        private TaskCompletionSource<T> StartLoad()
        {
            _running = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _running;
        }

        private void Run(TaskCompletionSource<T> running, string key, Func<T> loader)
        {
            T built = null;
            Exception error = null;
            long generation;
            long changes;
            lock (_sync)
            {
                generation = _generation;
                changes = _changes;
            }
            try
            {
                built = loader();
            }
            catch (Exception ex)
            {
                error = ex;
            }

            lock (_sync)
            {
                if (error == null && built != null && generation == _generation)
                {
                    _value = built;
                    _key = key;
                    _loadedUtc = _clock();
                    _version++;
                    _changed = _changes != changes;
                }
                if (ReferenceEquals(_running, running))
                {
                    _running = null;
                }
            }

            if (error != null)
            {
                running.TrySetException(error);
                GC.KeepAlive(running.Task.Exception);
            }
            else
            {
                running.TrySetResult(built);
            }
        }

        private bool Usable(string key)
        {
            return _value != null && string.Equals(_key, key, StringComparison.Ordinal);
        }

        private TimeSpan Age()
        {
            var age = _clock() - _loadedUtc;
            return age < TimeSpan.Zero ? TimeSpan.MaxValue : age;
        }
    }
}
