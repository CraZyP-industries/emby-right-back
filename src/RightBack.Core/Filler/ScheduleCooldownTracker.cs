using System;
using System.Collections.Generic;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// v1.5: anti-repeat tracker for one schedule build. It runs on schedule time, not the wall clock, so the same inputs always give the
    /// same schedule. A clip is "on cooldown" while fewer than <c>count</c> other clips have played since it, or (when minutes is set)
    /// while less than that much schedule time has passed. The break planner relaxes the cooldown by itself when the pool is too small
    /// (it then reuses the least recently played clip first), so a tiny filler library never runs dry.
    /// </summary>
    public sealed class ScheduleCooldownTracker : IRecentClipTracker
    {
        private static readonly DateTimeOffset Epoch = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private readonly Dictionary<string, long> _seq = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTime> _at = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private long _counter;
        private int _count;
        private TimeSpan _window;
        private string[] _recent;

        public ScheduleCooldownTracker(int count, int minutes)
        {
            _count = Math.Max(0, count);
            _window = TimeSpan.FromMinutes(Math.Max(0, minutes));
        }

        /// <summary>The schedule time of the break being built (UTC). The scheduler sets it before each break.</summary>
        public DateTime NowUtc { get; set; }

        public int CooldownCount => _count;

        public bool IsEnabled => _count > 0 || _window > TimeSpan.Zero;

        public TimeSpan Cooldown
        {
            get { return _window; }
            set { _window = value < TimeSpan.Zero ? TimeSpan.Zero : value; }
        }

        public int Count => _seq.Count;

        public bool IsOnCooldown(string itemId)
        {
            long s;
            if (string.IsNullOrEmpty(itemId) || !_seq.TryGetValue(itemId, out s))
            {
                return false;
            }
            if (_count > 0 && _counter - s < _count)
            {
                return true;
            }
            DateTime at;
            return _window > TimeSpan.Zero && _at.TryGetValue(itemId, out at) && NowUtc - at < _window;
        }

        /// <summary>Order of last play, for least-recently-used picks. Null when the clip was never played.</summary>
        public DateTimeOffset? LastServed(string itemId)
        {
            long s;
            if (string.IsNullOrEmpty(itemId) || !_seq.TryGetValue(itemId, out s))
            {
                return null;
            }
            return Epoch.AddSeconds(s);
        }

        public void MarkServed(IEnumerable<string> itemIds)
        {
            if (itemIds == null)
            {
                return;
            }
            foreach (var id in itemIds)
            {
                Mark(id);
            }
        }

        public bool TryReserve(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return true;
            }
            bool cooling = IsOnCooldown(itemId);
            Mark(itemId);
            return !cooling;
        }

        public bool SetCooldownIfChanged(TimeSpan cooldown)
        {
            if (cooldown < TimeSpan.Zero)
            {
                cooldown = TimeSpan.Zero;
            }
            if (_window == cooldown)
            {
                return false;
            }
            _window = cooldown;
            return true;
        }

        public void Prune()
        {
        }

        /// <summary>
        /// When cooldown is count-only (no time window), copies the active cooling IDs in O(count)
        /// instead of scanning the entire commercial pool. Returns false when a time window is active.
        /// </summary>
        internal bool TryCopyCoolingIds(HashSet<string> target)
        {
            if (target == null || _window > TimeSpan.Zero)
            {
                return false;
            }
            if (_count <= 0 || _recent == null || _counter == 0)
            {
                return true;
            }
            for (int i = 0; i < _recent.Length; i++)
            {
                var id = _recent[i];
                if (!string.IsNullOrEmpty(id) && IsOnCooldown(id))
                {
                    target.Add(id);
                }
            }
            return true;
        }

        public void Clear()
        {
            _seq.Clear();
            _at.Clear();
            _counter = 0;
            if (_recent != null)
            {
                Array.Clear(_recent, 0, _recent.Length);
            }
        }

        /// <summary>Copy of the tracker so a later schedule window can resume from a day-boundary checkpoint.</summary>
        public ScheduleCooldownTracker Clone()
        {
            var copy = new ScheduleCooldownTracker(_count, (int)_window.TotalMinutes);
            copy._window = _window;
            copy._counter = _counter;
            copy.NowUtc = NowUtc;
            foreach (var kv in _seq)
            {
                copy._seq[kv.Key] = kv.Value;
            }
            foreach (var kv in _at)
            {
                copy._at[kv.Key] = kv.Value;
            }
            if (_recent != null)
            {
                copy._recent = (string[])_recent.Clone();
            }
            return copy;
        }

        private void Mark(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }
            _counter++;
            _seq[id] = _counter;
            _at[id] = NowUtc;
            if (_count > 0)
            {
                if (_recent == null || _recent.Length != _count)
                {
                    _recent = new string[_count];
                }
                _recent[_counter % _count] = id;
            }
        }
    }

    /// <summary>
    /// v1.5: the per-schedule extras the scheduler hands to the filler providers (through <see cref="LiveTv.VirtualChannelDefinition.BreakContext"/>):
    /// a deterministic cooldown, an optional bumper cooldown, seasonal keywords and the era weight.
    /// </summary>
    public sealed class FillerBreakContext
    {
        /// <summary>Commercial anti-repeat tracker for this schedule build, or null for the v1.4 behavior.</summary>
        public IRecentClipTracker Cooldown { get; set; }

        /// <summary>Anti-repeat tracker for bumpers and idents, or null.</summary>
        public IRecentClipTracker BumperCooldown { get; set; }

        /// <summary>Holiday / seasonal filler keywords that are on today, or null.</summary>
        public IList<string> SeasonalKeywords { get; set; }

        /// <summary>Weight multiplier for clips from the channel's decade (1 = none).</summary>
        public double EraWeight { get; set; } = 1.0;
    }
}
