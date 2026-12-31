using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;

namespace RightBack.Emby.LiveTv
{
    internal sealed class OnDemandHostSession
    {
        public string SessionId { get; set; }

        public LiveTvContentItem Item { get; set; }

        public LivePlaybackPlan Plan { get; set; }

        public LiveTvStreamProfile Profile { get; set; }

        public Action Release { get; set; }

        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

        public DateTime LastAccessUtc { get; set; } = DateTime.UtcNow;

        public DateTime? StartedUtc { get; set; }

        public LiveTvHlsSession Hls { get; set; }

        public string WorkDirectory { get; set; }

        public int OpenMpegTs { get; set; }

        public void Touch()
        {
            LastAccessUtc = DateTime.UtcNow;
            Hls?.Touch();
        }

        public double PositionSeconds()
        {
            if (!StartedUtc.HasValue)
            {
                return 0;
            }
            return Math.Max(0, (DateTime.UtcNow - StartedUtc.Value).TotalSeconds);
        }
    }

    /// <summary>
    /// Holds finite on-demand broadcast sessions. Creating a session takes one
    /// LiveTvMaxConcurrentStreams slot. Timeshift is never applied.
    /// </summary>
    internal sealed class OnDemandSessionManager : IDisposable
    {
        private static readonly object InstanceSync = new object();
        private static OnDemandSessionManager _instance;

        private readonly object _sync = new object();
        private readonly Dictionary<string, OnDemandHostSession> _sessions = new Dictionary<string, OnDemandHostSession>(StringComparer.OrdinalIgnoreCase);
        private readonly Timer _timer;
        private bool _disposed;

        public OnDemandSessionManager()
        {
            _timer = new Timer(_ => SweepIdle(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }

        public static OnDemandSessionManager Instance
        {
            get
            {
                lock (InstanceSync)
                {
                    if (_instance == null || _instance._disposed)
                    {
                        _instance = new OnDemandSessionManager();
                    }
                    return _instance;
                }
            }
        }

        public static OnDemandSessionManager TryGetExisting()
        {
            lock (InstanceSync)
            {
                return _instance != null && !_instance._disposed ? _instance : null;
            }
        }

        public static void ShutdownShared()
        {
            OnDemandSessionManager m;
            lock (InstanceSync)
            {
                m = _instance;
                _instance = null;
            }
            m?.Dispose();
        }

        public bool TryCreate(LiveTvContentItem item, LivePlaybackPlan plan, LiveTvStreamProfile profile, int maxStreams, RollingDebugLog log, out OnDemandHostSession session, out int status)
        {
            session = null;
            status = 200;
            Action release;
            if (!LiveTvStreamLimiter.TryAcquire(maxStreams, out release, () => TryFreeSlot(log)))
            {
                status = OnDemandBroadcast.CapExhaustedStatus;
                return false;
            }
            var created = new OnDemandHostSession
            {
                SessionId = OnDemandBroadcast.NewSessionId(),
                Item = item,
                Plan = plan,
                Profile = profile,
                Release = release
            };
            lock (_sync)
            {
                if (_disposed)
                {
                    release();
                    status = 500;
                    return false;
                }
                _sessions[created.SessionId] = created;
            }
            session = created;
            log?.Info("ondemand", "On-demand session " + created.SessionId + " created for " + item.ItemId);
            return true;
        }

        public OnDemandHostSession Find(string sessionId)
        {
            if (!OnDemandBroadcast.IsValidSessionId(sessionId))
            {
                return null;
            }
            lock (_sync)
            {
                OnDemandHostSession session;
                if (_sessions.TryGetValue(sessionId, out session))
                {
                    session.Touch();
                    return session;
                }
            }
            return null;
        }

        public bool Stop(string sessionId)
        {
            OnDemandHostSession session;
            lock (_sync)
            {
                if (!_sessions.TryGetValue(sessionId ?? string.Empty, out session))
                {
                    return false;
                }
                _sessions.Remove(session.SessionId);
            }
            DisposeSession(session);
            return true;
        }

        public LiveTvHlsSession GetOrStartHls(OnDemandHostSession session, string ffmpeg, HardwareAccelResolution hwAccel, HdCrtSettings hdCrt, FillerLoudnessSettings loudness, LiveTvTrackOptions tracks, LiveTvOverlaySettings overlays, GpuOverlayResolution overlayGpu, RightBack.Core.Weather.LocalWeatherSnapshot weather, string weatherZip, int weatherRefreshMinutes, RollingDebugLog log)
        {
            if (session == null)
            {
                return null;
            }
            LiveTvHlsSession deadPrior = null;
            try
            {
                lock (_sync)
                {
                    if (_disposed || !_sessions.ContainsKey(session.SessionId))
                    {
                        return null;
                    }
                    if (session.Hls != null)
                    {
                        if (session.Hls.IsAlive || File.Exists(session.Hls.PlaylistPath))
                        {
                            session.Touch();
                            return session.Hls;
                        }
                        deadPrior = session.Hls;
                        session.Hls = null;
                    }
                    var dir = Path.Combine(Path.GetTempPath(), "wbrb-hls", LiveTvHls.WorkFolderName(session.SessionId, Guid.NewGuid().ToString("N")));
                    session.WorkDirectory = dir;
                    var hls = new LiveTvHlsSession(
                        session.SessionId,
                        dir,
                        ffmpeg,
                        session.Plan,
                        0,
                        false,
                        null,
                        log,
                        hwAccel,
                        null,
                        session.Profile,
                        hdCrt,
                        loudness,
                        tracks,
                        overlays,
                        overlayGpu,
                        weather,
                        weatherZip,
                        weatherRefreshMinutes,
                        OnDemandBroadcast.TimeshiftSettings());
                    try
                    {
                        hls.Start();
                    }
                    catch
                    {
                        try { hls.Dispose(); } catch (Exception) { }
                        throw;
                    }
                    session.Hls = hls;
                    if (!session.StartedUtc.HasValue)
                    {
                        session.StartedUtc = DateTime.UtcNow;
                    }
                    session.Touch();
                    return hls;
                }
            }
            finally
            {
                if (deadPrior != null)
                {
                    try { deadPrior.Dispose(); } catch (Exception) { }
                }
            }
        }

        public void MarkStarted(OnDemandHostSession session)
        {
            if (session == null)
            {
                return;
            }
            if (!session.StartedUtc.HasValue)
            {
                session.StartedUtc = DateTime.UtcNow;
            }
            session.Touch();
        }

        public void BeginMpegTs(OnDemandHostSession session)
        {
            if (session == null)
            {
                return;
            }
            lock (_sync)
            {
                session.OpenMpegTs++;
            }
            MarkStarted(session);
        }

        public void EndMpegTs(OnDemandHostSession session)
        {
            if (session == null)
            {
                return;
            }
            lock (_sync)
            {
                if (session.OpenMpegTs > 0)
                {
                    session.OpenMpegTs--;
                }
            }
            session.Touch();
        }

        /// <summary>HLS idle eviction, then the oldest idle on-demand session.</summary>
        internal static bool TryFreeSlot(RollingDebugLog log)
        {
            if (LiveTvHlsSessionManager.Instance.TryEvict(true, log))
            {
                return true;
            }
            return TryEvictIdle(log);
        }

        /// <summary>Closes the oldest idle on-demand session so a new viewer can take the slot.</summary>
        internal static bool TryEvictIdle(RollingDebugLog log)
        {
            var manager = TryGetExisting();
            return manager != null && manager.EvictIdle(log);
        }

        private bool EvictIdle(RollingDebugLog log)
        {
            OnDemandHostSession victim = null;
            lock (_sync)
            {
                var candidates = new List<OnDemandSessionCandidate>(_sessions.Count);
                foreach (var pair in _sessions)
                {
                    var session = pair.Value;
                    candidates.Add(new OnDemandSessionCandidate
                    {
                        SessionId = session.SessionId,
                        LastAccessUtc = session.LastAccessUtc,
                        OpenMpegTs = session.OpenMpegTs > 0,
                        HlsAlive = session.Hls == null || session.Hls.IsAlive
                    });
                }
                string id = IdleTunerCleanup.SelectIdleOnDemandVictim(candidates, DateTime.UtcNow, IdleHlsEvictionPolicy.DefaultIdleThreshold);
                if (id != null)
                {
                    _sessions.TryGetValue(id, out victim);
                    if (victim != null)
                    {
                        _sessions.Remove(id);
                    }
                }
            }
            if (victim == null)
            {
                return false;
            }
            log?.Info("on-demand", "Evicted idle on-demand session " + victim.SessionId + " to free a stream slot");
            DisposeSession(victim);
            return true;
        }

        private void SweepIdle()
        {
            List<OnDemandHostSession> idle = null;
            var cutoff = DateTime.UtcNow - OnDemandBroadcast.SessionIdleTimeout();
            lock (_sync)
            {
                foreach (var pair in _sessions)
                {
                    if (pair.Value.OpenMpegTs > 0)
                    {
                        continue;
                    }
                    bool deadHls = pair.Value.Hls != null && !pair.Value.Hls.IsAlive;
                    if (deadHls || pair.Value.LastAccessUtc < cutoff)
                    {
                        if (idle == null)
                        {
                            idle = new List<OnDemandHostSession>();
                        }
                        idle.Add(pair.Value);
                    }
                }
                if (idle != null)
                {
                    foreach (var session in idle)
                    {
                        _sessions.Remove(session.SessionId);
                    }
                }
            }
            if (idle == null)
            {
                return;
            }
            foreach (var session in idle)
            {
                DisposeSession(session);
            }
        }

        private static void DisposeSession(OnDemandHostSession session)
        {
            if (session == null)
            {
                return;
            }
            try { session.Hls?.Dispose(); } catch (Exception) { }
            if (!string.IsNullOrEmpty(session.WorkDirectory))
            {
                LiveTvTimeshift.DeleteWorkDirectory(session.WorkDirectory);
            }
            try { session.Release?.Invoke(); } catch (Exception) { }
            session.Release = null;
        }

        public void Dispose()
        {
            List<OnDemandHostSession> all;
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                all = new List<OnDemandHostSession>(_sessions.Values);
                _sessions.Clear();
            }
            try { _timer.Dispose(); } catch (Exception) { }
            foreach (var session in all)
            {
                DisposeSession(session);
            }
        }
    }

    /// <summary>Keeps an on-demand session alive while a client is reading the finite MPEG-TS body.</summary>
    internal sealed class OnDemandMpegTsStream : Stream
    {
        private readonly Stream _inner;
        private readonly OnDemandHostSession _session;
        private readonly OnDemandSessionManager _manager;
        private bool _ended;

        public OnDemandMpegTsStream(Stream inner, OnDemandHostSession session, OnDemandSessionManager manager = null)
        {
            _inner = inner;
            _session = session;
            _manager = manager;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get { throw new NotSupportedException(); }
            set { throw new NotSupportedException(); }
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _session.Touch();
            return _inner.Read(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_ended)
            {
                _ended = true;
                try { _inner.Dispose(); } catch (Exception) { }
                (_manager ?? OnDemandSessionManager.TryGetExisting())?.EndMpegTs(_session);
            }
            base.Dispose(disposing);
        }
    }
}
