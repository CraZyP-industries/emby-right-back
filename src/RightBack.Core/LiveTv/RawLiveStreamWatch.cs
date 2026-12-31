using System;
using System.Collections.Generic;
using System.Threading;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// When a raw MPEG-TS reader has stopped taking data, the connection is closed and its slot released.
    /// Waiting on ffmpeg or the source is not a reader stall. A draining reader is left alone: write progress
    /// looks the same for a viewer and for an orphaned probe.
    /// </summary>
    public static class RawLiveStreamPolicy
    {
        /// <summary>
        /// A write or flush that stays pending this long means the reader has stopped taking data.
        /// The same window releases a response whose body never starts being written.
        /// 90 seconds matches the HLS timeshift idle window. A 32 KiB flush at 16 kbit/s takes about 16 seconds,
        /// so a slow link still completes writes. A paused or rebuffering player that resumes inside this window
        /// is kept. The previous 8-second HLS eviction gap is too short for a live MPEG-TS pause, which fills the
        /// TCP window and then stops accepting bytes. A slow ffmpeg cold start can exceed 90 seconds; that wait
        /// is not treated as a reader stall.
        /// </summary>
        public static readonly TimeSpan DefaultStallTimeout = TimeSpan.FromSeconds(90);

        public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(1);
    }

    /// <summary>
    /// Tracks open raw MPEG-TS HTTP streams and closes one whose reader has stopped taking data.
    /// Close callbacks run outside the registry lock. Each handle closes at most once.
    /// </summary>
    public sealed class RawLiveStreamRegistry : IDisposable
    {
        private readonly object _sync = new object();
        private readonly List<RawLiveStreamHandle> _handles = new List<RawLiveStreamHandle>();
        private readonly Func<DateTime> _clock;
        private readonly TimeSpan _stallTimeout;
        private readonly Timer _timer;
        private bool _disposed;

        public RawLiveStreamRegistry(TimeSpan? stallTimeout = null, Func<DateTime> clock = null, bool startTimer = true)
        {
            _stallTimeout = stallTimeout ?? RawLiveStreamPolicy.DefaultStallTimeout;
            if (_stallTimeout < TimeSpan.Zero)
            {
                _stallTimeout = TimeSpan.Zero;
            }
            _clock = clock ?? (() => DateTime.UtcNow);
            if (startTimer)
            {
                _timer = new Timer(_ => SweepStalled(), null, RawLiveStreamPolicy.SweepInterval, RawLiveStreamPolicy.SweepInterval);
            }
        }

        public TimeSpan StallTimeout => _stallTimeout;

        public int ActiveCount
        {
            get
            {
                lock (_sync)
                {
                    return _handles.Count;
                }
            }
        }

        public RawLiveStreamHandle Register(Action close)
        {
            if (close == null)
            {
                throw new ArgumentNullException(nameof(close));
            }
            var handle = new RawLiveStreamHandle(this, close, _clock());
            lock (_sync)
            {
                if (_disposed)
                {
                    handle.Complete();
                    return handle;
                }
                _handles.Add(handle);
            }
            return handle;
        }

        /// <summary>Closes the raw stream that has gone longest without the reader taking data. Returns true when one was closed.</summary>
        public bool TryReclaimStalled()
        {
            return TryReclaimStalled(_clock(), _stallTimeout);
        }

        public bool TryReclaimStalled(DateTime nowUtc, TimeSpan stallTimeout)
        {
            var snapshot = Snapshot();
            RawLiveStreamHandle victim = null;
            DateTime oldest = DateTime.MaxValue;
            for (int i = 0; i < snapshot.Count; i++)
            {
                var handle = snapshot[i];
                DateTime since;
                if (!handle.TryGetStallAge(nowUtc, stallTimeout, out since))
                {
                    continue;
                }
                if (victim == null || since < oldest)
                {
                    victim = handle;
                    oldest = since;
                }
            }
            if (victim == null || !victim.TryMarkClosing(nowUtc, stallTimeout))
            {
                return false;
            }
            victim.InvokeClose();
            return true;
        }

        public int SweepStalled()
        {
            return SweepStalled(_clock(), _stallTimeout);
        }

        public int SweepStalled(DateTime nowUtc, TimeSpan stallTimeout)
        {
            var snapshot = Snapshot();
            int closed = 0;
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (snapshot[i].TryMarkClosing(nowUtc, stallTimeout))
                {
                    snapshot[i].InvokeClose();
                    closed++;
                }
            }
            return closed;
        }

        private List<RawLiveStreamHandle> Snapshot()
        {
            lock (_sync)
            {
                return new List<RawLiveStreamHandle>(_handles);
            }
        }

        internal void Unregister(RawLiveStreamHandle handle)
        {
            lock (_sync)
            {
                _handles.Remove(handle);
            }
        }

        internal DateTime UtcNow()
        {
            return _clock();
        }

        public void Dispose()
        {
            List<RawLiveStreamHandle> all;
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                all = new List<RawLiveStreamHandle>(_handles);
                _handles.Clear();
            }
            try { _timer?.Dispose(); } catch (Exception) { }
            for (int i = 0; i < all.Count; i++)
            {
                all[i].Complete();
            }
        }
    }

    /// <summary>One tracked raw MPEG-TS response. Progress is a completed write to the reader.</summary>
    public sealed class RawLiveStreamHandle
    {
        private readonly object _sync = new object();
        private readonly RawLiveStreamRegistry _registry;
        private readonly Action _close;
        private Action _cancel;
        private DateTime _registeredUtc;
        private DateTime _lastProgressUtc;
        private DateTime? _writeStartedUtc;
        private bool _bodyStarted;
        private bool _closing;
        private bool _closed;
        private int _closeCount;

        internal RawLiveStreamHandle(RawLiveStreamRegistry registry, Action close, DateTime nowUtc)
        {
            _registry = registry;
            _close = close;
            _registeredUtc = nowUtc;
            _lastProgressUtc = nowUtc;
        }

        public int CloseCount => _closeCount;

        public bool IsClosed
        {
            get
            {
                lock (_sync)
                {
                    return _closed || _closing;
                }
            }
        }

        public void AttachCancel(Action cancel)
        {
            bool alreadyClosing;
            lock (_sync)
            {
                alreadyClosing = _closed || _closing;
                if (!alreadyClosing)
                {
                    _cancel = cancel;
                }
            }
            if (alreadyClosing)
            {
                try { cancel?.Invoke(); } catch (Exception) { }
            }
        }

        /// <summary>The response writer has started. Later waits are on the source, not a missing body.</summary>
        public void NoteBodyStarted()
        {
            lock (_sync)
            {
                if (_closed || _closing)
                {
                    return;
                }
                _bodyStarted = true;
            }
        }

        public void BeginWrite()
        {
            lock (_sync)
            {
                if (_closed || _closing)
                {
                    return;
                }
                _bodyStarted = true;
                _writeStartedUtc = _registry.UtcNow();
            }
        }

        public void NoteProgress()
        {
            lock (_sync)
            {
                if (_closed || _closing)
                {
                    return;
                }
                _bodyStarted = true;
                _lastProgressUtc = _registry.UtcNow();
                _writeStartedUtc = null;
            }
        }

        /// <summary>Stops tracking. Does not run the close callback; the HTTP writer disposes the body.</summary>
        public void Complete()
        {
            lock (_sync)
            {
                if (_closed)
                {
                    return;
                }
                _closed = true;
            }
            _registry.Unregister(this);
        }

        internal bool TryGetStallAge(DateTime nowUtc, TimeSpan stallTimeout, out DateTime sinceUtc)
        {
            lock (_sync)
            {
                if (_writeStartedUtc.HasValue)
                {
                    sinceUtc = _writeStartedUtc.Value;
                }
                else if (!_bodyStarted)
                {
                    sinceUtc = _registeredUtc;
                }
                else
                {
                    sinceUtc = _lastProgressUtc;
                }
                return IsStalledUnlocked(nowUtc, stallTimeout);
            }
        }

        internal bool TryMarkClosing(DateTime nowUtc, TimeSpan stallTimeout)
        {
            lock (_sync)
            {
                if (_closed || _closing || !IsStalledUnlocked(nowUtc, stallTimeout))
                {
                    return false;
                }
                _closing = true;
                return true;
            }
        }

        internal void InvokeClose()
        {
            Action cancel;
            lock (_sync)
            {
                if (_closed)
                {
                    return;
                }
                _closed = true;
                _closeCount++;
                cancel = _cancel;
            }
            _registry.Unregister(this);
            try { _close(); } catch (Exception) { }
            try { cancel?.Invoke(); } catch (Exception) { }
        }

        private bool IsStalledUnlocked(DateTime nowUtc, TimeSpan stallTimeout)
        {
            if (_closed || _closing)
            {
                return false;
            }
            if (stallTimeout < TimeSpan.Zero)
            {
                stallTimeout = TimeSpan.Zero;
            }
            if (_writeStartedUtc.HasValue)
            {
                return nowUtc - _writeStartedUtc.Value >= stallTimeout;
            }
            if (!_bodyStarted)
            {
                return nowUtc - _registeredUtc >= stallTimeout;
            }
            return false;
        }
    }
}
