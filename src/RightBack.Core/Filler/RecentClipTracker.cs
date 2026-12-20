using System;
using System.Collections.Generic;

namespace RightBack.Core.Filler
{
    /// <summary>Remembers when each commercial clip was last served, for the repeat cooldown.</summary>
    public interface IRecentClipTracker
    {
        /// <summary>Cooldown window. Zero disables the cooldown.</summary>
        TimeSpan Cooldown { get; set; }

        bool IsOnCooldown(string itemId);

        /// <summary>When the clip was last served, or null if not tracked / expired.</summary>
        DateTimeOffset? LastServed(string itemId);

        void MarkServed(IEnumerable<string> itemIds);

        /// <summary>
        /// Atomically checks the cooldown and marks the clip served under one lock.
        /// Returns true when the clip was not on cooldown (and is now marked served),
        /// false when it was already on cooldown (it is still re-marked as served).
        /// </summary>
        bool TryReserve(string itemId);

        /// <summary>Updates the cooldown only when it differs from the current value. Returns true when changed.</summary>
        bool SetCooldownIfChanged(TimeSpan cooldown);

        void Prune();

        void Clear();

        int Count { get; }
    }

    /// <summary>Thread-safe in-memory cooldown tracker with an injectable clock.</summary>
    public sealed class InMemoryRecentClipTracker : IRecentClipTracker
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, DateTimeOffset> _served = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        private readonly Func<DateTimeOffset> _clock;
        private TimeSpan _cooldown;

        public InMemoryRecentClipTracker(TimeSpan cooldown, Func<DateTimeOffset> clock = null)
        {
            _cooldown = cooldown < TimeSpan.Zero ? TimeSpan.Zero : cooldown;
            _clock = clock ?? (() => DateTimeOffset.UtcNow);
        }

        public InMemoryRecentClipTracker(int cooldownMinutes = 60, Func<DateTimeOffset> clock = null)
            : this(TimeSpan.FromMinutes(Math.Max(0, cooldownMinutes)), clock)
        {
        }

        public TimeSpan Cooldown
        {
            get { lock (_sync) { return _cooldown; } }
            set { lock (_sync) { _cooldown = value < TimeSpan.Zero ? TimeSpan.Zero : value; } }
        }

        public int Count
        {
            get { lock (_sync) { PruneLocked(); return _served.Count; } }
        }

        public bool IsOnCooldown(string itemId)
        {
            return LastServed(itemId).HasValue;
        }

        public DateTimeOffset? LastServed(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return null;
            }
            lock (_sync)
            {
                PruneLocked();
                DateTimeOffset t;
                if (_cooldown > TimeSpan.Zero && _served.TryGetValue(itemId, out t))
                {
                    return t;
                }
                return null;
            }
        }

        public void MarkServed(IEnumerable<string> itemIds)
        {
            if (itemIds == null)
            {
                return;
            }
            lock (_sync)
            {
                var now = _clock();
                foreach (var id in itemIds)
                {
                    if (!string.IsNullOrEmpty(id))
                    {
                        _served[id] = now;
                    }
                }
                PruneLocked();
            }
        }

        public bool TryReserve(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return true;
            }
            lock (_sync)
            {
                PruneLocked();
                DateTimeOffset t;
                bool cooling = _cooldown > TimeSpan.Zero && _served.TryGetValue(itemId, out t);
                _served[itemId] = _clock();
                return !cooling;
            }
        }

        public bool SetCooldownIfChanged(TimeSpan cooldown)
        {
            if (cooldown < TimeSpan.Zero)
            {
                cooldown = TimeSpan.Zero;
            }
            lock (_sync)
            {
                if (_cooldown == cooldown)
                {
                    return false;
                }
                _cooldown = cooldown;
                return true;
            }
        }

        public void Prune()
        {
            lock (_sync)
            {
                PruneLocked();
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                _served.Clear();
            }
        }

        private void PruneLocked()
        {
            var cutoff = _clock() - _cooldown;
            var expired = new List<string>();
            foreach (var kv in _served)
            {
                if (_cooldown <= TimeSpan.Zero || kv.Value <= cutoff)
                {
                    expired.Add(kv.Key);
                }
            }
            foreach (var id in expired)
            {
                _served.Remove(id);
            }
        }
    }
}
