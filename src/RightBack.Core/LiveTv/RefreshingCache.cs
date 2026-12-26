using System;
using System.Threading;
using System.Threading.Tasks;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Keeps one value that is slow to build. A fresh value is returned as is. An old one is still returned at once while a single background
    /// build replaces it. With no usable value, callers wait for one shared build. Failed builds are never kept. Thread-safe.
    /// </summary>
    public sealed class RefreshingCache<T> where T : class
    {
        private readonly object _sync = new object();
        private readonly TimeSpan _freshFor;
        private readonly TimeSpan _staleFor;
        private readonly TimeSpan _changeDelay;
        private readonly Func<DateTime> _utcNow;
        private readonly Action<Action> _runInBackground;

        private T _value;
        private DateTime _builtUtc;
        private long _valueOrder;
        private bool _changed;

        private long _order;
        private long _changes;
        private long _generation;
        private TaskCompletionSource<T> _running;

        /// <param name="freshFor">How long a value is used without a rebuild.</param>
        /// <param name="staleFor">How long after that it may still be returned while a background build replaces it.</param>
        /// <param name="changeDelay">After <see cref="MarkChanged"/>, the age at which the value is rebuilt. Keeps a long library scan from causing endless rebuilds.</param>
        /// <param name="utcNow">Clock, for tests.</param>
        /// <param name="runInBackground">Starts a background build, for tests. Default: a thread below normal priority.</param>
        public RefreshingCache(TimeSpan freshFor, TimeSpan staleFor, TimeSpan changeDelay, Func<DateTime> utcNow = null, Action<Action> runInBackground = null)
        {
            _freshFor = freshFor;
            _staleFor = staleFor;
            _changeDelay = changeDelay;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            _runInBackground = runInBackground ?? (work => new Thread(() => work()) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "wbrb-cache-refresh" }.Start());
        }

        /// <summary>True when <see cref="Get"/> can answer without waiting for a build.</summary>
        public bool HasValue
        {
            get
            {
                lock (_sync)
                {
                    return Usable();
                }
            }
        }

        /// <summary>True when a build is currently in flight.</summary>
        public bool IsBuilding
        {
            get
            {
                lock (_sync)
                {
                    return _running != null;
                }
            }
        }

        public T Get(Func<T> build)
        {
            ClientCacheStatus status;
            return Get(build, out status);
        }

        public T Get(Func<T> build, out ClientCacheStatus status)
        {
            if (build == null) throw new ArgumentNullException(nameof(build));
            T value = null;
            TaskCompletionSource<T> mine = null;
            Task<T> shared = null;
            lock (_sync)
            {
                if (Usable())
                {
                    value = _value;
                    var age = Age();
                    bool fresh = age < _freshFor && !(_changed && age >= _changeDelay);
                    status = fresh ? ClientCacheStatus.Hit : ClientCacheStatus.Stale;
                    if (fresh || _running != null)
                    {
                        return value;
                    }
                    mine = _running = NewBuild();
                }
                else
                {
                    status = ClientCacheStatus.Miss;
                    if (_running != null)
                    {
                        shared = _running.Task;
                    }
                    else
                    {
                        mine = _running = NewBuild();
                    }
                }
            }
            if (value != null)
            {
                try
                {
                    _runInBackground(() => Run(mine, build));
                }
                catch (Exception ex)
                {
                    Finish(mine, null, ex);
                }
                return value;
            }
            if (mine != null)
            {
                Run(mine, build);
                shared = mine.Task;
            }
            return shared.GetAwaiter().GetResult();
        }

        /// <summary>Builds a new value now, whatever is cached, and keeps it for later callers.</summary>
        public T Rebuild(Func<T> build)
        {
            if (build == null) throw new ArgumentNullException(nameof(build));
            Task<T> shared = null;
            TaskCompletionSource<T> mine = null;
            lock (_sync)
            {
                if (_running != null)
                {
                    shared = _running.Task;
                }
                else
                {
                    mine = _running = NewBuild();
                }
            }
            if (shared != null)
            {
                return shared.GetAwaiter().GetResult();
            }
            Run(mine, build);
            return mine.Task.GetAwaiter().GetResult();
        }

        /// <summary>The cached value is wrong now (settings saved): the next caller waits for a new one.</summary>
        public void Invalidate()
        {
            lock (_sync)
            {
                _generation++;
                _value = null;
                _running = null; // its callers still get their answer, but later callers start a new build
            }
        }

        /// <summary>Something the value was built from changed (library, break marks). It stays usable, but is replaced soon.</summary>
        public void MarkChanged()
        {
            lock (_sync)
            {
                _changes++;
                _changed = true;
            }
        }

        private struct Ticket
        {
            public long Order;
            public long Changes;
            public long Generation;
            public DateTime StartedUtc;
        }

        private bool Usable() => _value != null && Age() < _freshFor + _staleFor;

        private TimeSpan Age()
        {
            var age = _utcNow() - _builtUtc;
            return age < TimeSpan.Zero ? TimeSpan.MaxValue : age; // the clock was set back
        }

        private static TaskCompletionSource<T> NewBuild() => new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        private Ticket Begin()
        {
            lock (_sync)
            {
                return new Ticket { Order = ++_order, Changes = _changes, Generation = _generation, StartedUtc = _utcNow() };
            }
        }

        private void Run(TaskCompletionSource<T> running, Func<T> build)
        {
            var ticket = Begin();
            T value = null;
            Exception error = null;
            try
            {
                value = build();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            lock (_sync)
            {
                if (error == null)
                {
                    Store(ticket, value);
                }
            }
            Finish(running, value, error);
        }

        private void Finish(TaskCompletionSource<T> running, T value, Exception error)
        {
            lock (_sync)
            {
                if (ReferenceEquals(_running, running))
                {
                    _running = null;
                }
            }
            if (error != null)
            {
                running.TrySetException(error);
                GC.KeepAlive(running.Task.Exception); // marks it as observed: a failed background build has no one waiting
            }
            else
            {
                running.TrySetResult(value);
            }
        }

        private void Store(Ticket ticket, T value)
        {
            // Settings changed while it was built, or a build that started later has already finished.
            if (value == null || ticket.Generation != _generation || (_value != null && ticket.Order < _valueOrder))
            {
                return;
            }
            _value = value;
            _valueOrder = ticket.Order;
            _builtUtc = ticket.StartedUtc;
            _changed = ticket.Changes != _changes;
        }
    }

    /// <summary>
    /// Coordinates a preferred (wider) cache with a faster fallback cache so callers with a usable fallback
    /// window never block behind an in-flight primary build, while cold callers still coalesce onto it.
    /// </summary>
    public static class RefreshingCacheCoordinator
    {
        public static T GetPreferred<T>(
            RefreshingCache<T> primary,
            Func<T> buildPrimary,
            RefreshingCache<T> fallback,
            Func<T> buildFallback,
            out ClientCacheStatus status) where T : class
        {
            if (primary != null && primary.HasValue)
            {
                return primary.Get(buildPrimary, out status);
            }
            if (fallback != null && fallback.HasValue)
            {
                return fallback.Get(buildFallback, out status);
            }
            if (primary != null && primary.IsBuilding)
            {
                return primary.Get(buildPrimary, out status);
            }
            return fallback.Get(buildFallback, out status);
        }

        public static T TryGetPreferred<T>(
            RefreshingCache<T> primary,
            Func<T> buildPrimary,
            RefreshingCache<T> fallback,
            Func<T> buildFallback,
            TimeSpan wait) where T : class
        {
            ClientCacheStatus status;
            if (primary != null && primary.HasValue)
            {
                return primary.Get(buildPrimary, out status);
            }
            if (fallback != null && fallback.HasValue)
            {
                return fallback.Get(buildFallback, out status);
            }
            var build = Task.Run(() => GetPreferred(primary, buildPrimary, fallback, buildFallback, out _));
            try
            {
                return build.Wait(wait) ? build.Result : null;
            }
            catch (AggregateException)
            {
                return null;
            }
        }
    }
}
