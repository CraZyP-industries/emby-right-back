using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;

namespace RightBack.Emby.LiveTv
{
    public enum HlsStartStatus
    {
        Ok,
        TooManyStreams,
        NothingScheduled,
        Failed
    }

    /// <summary>
    /// Keeps at most one rolling HLS session per virtual channel. Sessions stop themselves (ffmpeg
    /// stopped, temp folder deleted) after 30 seconds without a playlist or segment request, or 90 seconds
    /// when timeshift is on, and all of them are cleaned up when the plugin or server shuts down.
    /// </summary>
    public sealed class LiveTvHlsSessionManager : IDisposable
    {
        public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

        public static readonly TimeSpan IdleEvictionThreshold = IdleHlsEvictionPolicy.DefaultIdleThreshold;

        private static readonly object InstanceSync = new object();
        private static LiveTvHlsSessionManager _instance;

        private readonly object _sync = new object();
        private readonly Dictionary<string, LiveTvHlsSession> _sessions = new Dictionary<string, LiveTvHlsSession>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, LiveTvHlsRemuxSession> _remuxSessions = new Dictionary<string, LiveTvHlsRemuxSession>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _nextStartNumber = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly HlsViewerRoles _viewers = new HlsViewerRoles();
        private readonly string _baseDirectory;
        private readonly Timer _timer;
        private bool _disposed;

        public LiveTvHlsSessionManager(string baseDirectory = null)
        {
            _baseDirectory = baseDirectory ?? Path.Combine(Path.GetTempPath(), "wbrb-hls");
            DeleteStaleFolders();
            _timer = new Timer(_ => SweepIdle(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Dispose();
        }

        public static LiveTvHlsSessionManager Instance
        {
            get
            {
                lock (InstanceSync)
                {
                    if (_instance == null || _instance._disposed)
                    {
                        _instance = new LiveTvHlsSessionManager();
                    }
                    return _instance;
                }
            }
        }

        /// <summary>Disposes the shared manager if one was created (plugin or server shutdown).</summary>
        public static void ShutdownShared()
        {
            LiveTvHlsSessionManager m;
            lock (InstanceSync)
            {
                m = _instance;
                _instance = null;
            }
            m?.Dispose();
        }

        public int ActiveSessions
        {
            get
            {
                lock (_sync)
                {
                    return _sessions.Count + _remuxSessions.Count;
                }
            }
        }

        /// <summary>Returns the live session for a channel, starting one (and taking a stream slot) if needed.</summary>
        public HlsStartStatus GetOrStart(string channelId, Func<LivePlaybackPlan> planFactory, string ffmpegPath, int maxStreams, RollingDebugLog log, out LiveTvHlsSession session, HardwareAccelResolution hwAccel = null, ChannelBugConfig bug = null, LiveTvStreamProfile profile = LiveTvStreamProfile.Default, HdCrtSettings hdCrt = null, FillerLoudnessSettings fillerLoudness = null, LiveTvTrackOptions trackOptions = null, HlsViewerMark mark = default(HlsViewerMark), LiveTvOverlaySettings overlaySettings = null, GpuOverlayResolution overlayGpu = null, RightBack.Core.Weather.LocalWeatherSnapshot weather = null, string weatherZip = null, int weatherRefreshMinutes = 30, LiveTvTimeshiftSettings timeshift = null, Func<DateTime, LivePlaybackPlan> refillPlan = null)
        {
            session = null;
            var key = SessionKey(channelId, profile);
            bool standbyRequest;
            bool restart = false;
            LiveTvHlsSession deadExisting = null;
            if (!_viewers.CountsAsStandby(key, mark))
            {
                StopSessions(HlsViewerHandoff.ReplacePreviousActive(_viewers, mark.Viewer, key), log, "replaced");
            }
            lock (_sync)
            {
                if (_disposed)
                {
                    return HlsStartStatus.Failed;
                }
                standbyRequest = _viewers.Touch(key, mark, DateTime.UtcNow);
                LiveTvHlsSession existing;
                if (_sessions.TryGetValue(key, out existing))
                {
                    if (existing.IsAlive)
                    {
                        existing.Touch();
                        session = existing;
                        return HlsStartStatus.Ok;
                    }
                    // The packager or the schedule queue ended. Keep segment numbers rising for the player.
                    _nextStartNumber[key] = existing.HighestSegmentNumber() + 1;
                    _sessions.Remove(key);
                    deadExisting = existing;
                    restart = true;
                }
            }

            if (deadExisting != null)
            {
                try { deadExisting.Dispose(); } catch (Exception) { }
            }

            Action release;
            if (!LiveTvStreamLimiter.TryAcquire(maxStreams, out release, () => TryEvict(!standbyRequest, log) || OnDemandSessionManager.TryEvictIdle(log)))
            {
                log?.Warn("livetv-hls", "HLS session refused for " + channelId + ": " + LiveTvStreamLimiter.Active + " of " + maxStreams + " streams active");
                return HlsStartStatus.TooManyStreams;
            }

            LiveTvHlsSession created = null;
            try
            {
                var plan = planFactory();
                if (plan == null || plan.CurrentSegment == null || plan.Queue == null || plan.Queue.Count == 0)
                {
                    release();
                    return HlsStartStatus.NothingScheduled;
                }
                lock (_sync)
                {
                    if (_disposed)
                    {
                        release();
                        return HlsStartStatus.Failed;
                    }
                    LiveTvHlsSession raced;
                    if (_sessions.TryGetValue(key, out raced) && raced.IsAlive)
                    {
                        release();
                        raced.Touch();
                        session = raced;
                        return HlsStartStatus.Ok;
                    }
                    int start;
                    _nextStartNumber.TryGetValue(key, out start);
                    var dir = Path.Combine(_baseDirectory, LiveTvHls.WorkFolderName(channelId, Guid.NewGuid().ToString("N")));
                    created = new LiveTvHlsSession(channelId, dir, ffmpegPath, plan, start, restart || start > 0, release, log, hwAccel, bug, profile, hdCrt, fillerLoudness, trackOptions, overlaySettings, overlayGpu, weather, weatherZip, weatherRefreshMinutes, timeshift, refillPlan);
                    created.Start();
                    _sessions[key] = created;
                    log?.Info("livetv-hls", "HLS session started on " + channelId + " (segment " + start + ")");
                    session = created;
                    return HlsStartStatus.Ok;
                }
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("livetv-hls", ex, "/RightBack/LiveTv/hls/{channelId}/live.m3u8");
                log?.Warn("livetv-hls", "Could not start HLS session on " + channelId + ": " + ex.Message);
                if (created != null)
                {
                    try { created.Dispose(); } catch (Exception) { } // also releases the slot
                }
                else
                {
                    release();
                }
                return HlsStartStatus.Failed;
            }
        }

        /// <summary>Starts or reuses one MPEG-TS to HLS remux session. Counts toward the same stream cap.</summary>
        public HlsStartStatus GetOrStartRemux(string channelId, string inputUrl, string ffmpegPath, int maxStreams, RollingDebugLog log, out LiveTvHlsRemuxSession session)
        {
            session = null;
            var key = channelId;
            LiveTvHlsRemuxSession deadExisting = null;
            lock (_sync)
            {
                if (_disposed)
                {
                    return HlsStartStatus.Failed;
                }
                LiveTvHlsRemuxSession existing;
                if (_remuxSessions.TryGetValue(key, out existing))
                {
                    if (existing.IsAlive)
                    {
                        existing.Touch();
                        session = existing;
                        return HlsStartStatus.Ok;
                    }
                    _nextStartNumber[key] = existing.HighestSegmentNumber() + 1;
                    _remuxSessions.Remove(key);
                    deadExisting = existing;
                }
            }
            if (deadExisting != null)
            {
                try { deadExisting.Dispose(); } catch (Exception) { }
            }

            Action release;
            if (!LiveTvStreamLimiter.TryAcquire(maxStreams, out release, () => TryEvict(true, log)))
            {
                log?.Warn("livetv-hls-remux", "HLS remux refused for " + channelId + ": " + LiveTvStreamLimiter.Active + " of " + maxStreams + " streams active");
                return HlsStartStatus.TooManyStreams;
            }

            LiveTvHlsRemuxSession created = null;
            try
            {
                lock (_sync)
                {
                    if (_disposed)
                    {
                        release();
                        return HlsStartStatus.Failed;
                    }
                    LiveTvHlsRemuxSession raced;
                    if (_remuxSessions.TryGetValue(key, out raced) && raced.IsAlive)
                    {
                        release();
                        raced.Touch();
                        session = raced;
                        return HlsStartStatus.Ok;
                    }
                    int start;
                    _nextStartNumber.TryGetValue(key, out start);
                    var dir = Path.Combine(_baseDirectory, LiveTvHls.WorkFolderName(channelId, Guid.NewGuid().ToString("N")));
                    created = new LiveTvHlsRemuxSession(channelId, dir, ffmpegPath, inputUrl, start, release, log);
                    created.Start();
                    _remuxSessions[key] = created;
                    log?.Info("livetv-hls-remux", "HLS remux started on " + channelId + " (segment " + start + ")");
                    session = created;
                    return HlsStartStatus.Ok;
                }
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("livetv-hls-remux", ex, "/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/live.m3u8");
                log?.Warn("livetv-hls-remux", "Could not start HLS remux on " + channelId + ": " + ex.Message);
                if (created != null)
                {
                    try { created.Dispose(); } catch (Exception) { }
                }
                else
                {
                    release();
                }
                return HlsStartStatus.Failed;
            }
        }

        public LiveTvHlsRemuxSession FindRemux(string channelId)
        {
            lock (_sync)
            {
                LiveTvHlsRemuxSession s;
                if (channelId != null && _remuxSessions.TryGetValue(channelId, out s))
                {
                    s.Touch();
                    return s;
                }
                return null;
            }
        }

        public bool IsRemuxRunning(string channelId)
        {
            lock (_sync)
            {
                LiveTvHlsRemuxSession s;
                return channelId != null && _remuxSessions.TryGetValue(channelId, out s) && s.IsAlive;
            }
        }

        /// <summary>True when the channel already has a live session, so a request will not start one.</summary>
        public bool IsRunning(string channelId, LiveTvStreamProfile profile)
        {
            lock (_sync)
            {
                LiveTvHlsSession s;
                return _sessions.TryGetValue(SessionKey(channelId, profile), out s) && s.IsAlive;
            }
        }

        /// <summary>
        /// One session per channel and output profile (v1.7.0): the default profile keeps the plain channel id, other profiles
        /// (crt, hd-crt, low-power) add "|profile", so a CRT viewer and an Apple TV viewer never share one encode.
        /// </summary>
        public static string SessionKey(string channelId, LiveTvStreamProfile profile)
        {
            var q = LiveTvFfmpegArgs.ProfileQueryValue(profile);
            return q == null ? channelId : channelId + "|" + q;
        }

        /// <summary>Finds a running session without starting one, and marks it as used.</summary>
        public LiveTvHlsSession Find(string channelId, LiveTvStreamProfile profile = LiveTvStreamProfile.Default, HlsViewerMark mark = default(HlsViewerMark))
        {
            lock (_sync)
            {
                LiveTvHlsSession s;
                if (channelId != null && _sessions.TryGetValue(SessionKey(channelId, profile), out s))
                {
                    Touch(s, mark);
                    return s;
                }
                return null;
            }
        }

        /// <summary>
        /// Frees a stream slot by closing one HLS session nobody is watching: the least recently used idle session first, then
        /// (when <paramref name="allowStandby"/> is set) one that only standby players keep warm.
        /// </summary>
        public bool TryEvict(bool allowStandby, RollingDebugLog log = null)
        {
            LiveTvHlsSession victim;
            lock (_sync)
            {
                victim = PopVictimLocked(DateTime.UtcNow, allowStandby, log);
            }
            if (DisposeVictim(victim))
            {
                return true;
            }
            return TryEvictRemux(log);
        }

        private bool TryEvictRemux(RollingDebugLog log)
        {
            LiveTvHlsRemuxSession victim = null;
            lock (_sync)
            {
                DateTime oldest = DateTime.MaxValue;
                string victimKey = null;
                var now = DateTime.UtcNow;
                foreach (var kv in _remuxSessions)
                {
                    var idle = now - kv.Value.LastAccessUtc;
                    if (!kv.Value.IsAlive || idle >= IdleEvictionThreshold)
                    {
                        if (kv.Value.LastAccessUtc < oldest)
                        {
                            oldest = kv.Value.LastAccessUtc;
                            victimKey = kv.Key;
                            victim = kv.Value;
                        }
                    }
                }
                if (victimKey != null)
                {
                    _remuxSessions.Remove(victimKey);
                    _nextStartNumber.Remove(victimKey);
                    log?.Info("livetv-hls-remux", "Evicted idle HLS remux on " + victim.ChannelId + " to free a stream slot");
                }
            }
            if (victim == null)
            {
                return false;
            }
            try { victim.Dispose(); } catch (Exception) { }
            return true;
        }

        private static bool DisposeVictim(LiveTvHlsSession victim)
        {
            if (victim == null)
            {
                return false;
            }
            try { victim.Dispose(); } catch (Exception) { }
            return true;
        }

        private int StopSessions(List<string> keys, RollingDebugLog log, string reason)
        {
            if (keys == null || keys.Count == 0)
            {
                return 0;
            }
            var stopped = new List<LiveTvHlsSession>();
            lock (_sync)
            {
                foreach (var key in keys)
                {
                    // Another viewer may have joined after this viewer was forgotten.
                    if (_viewers.HasAnyViewer(key))
                    {
                        continue;
                    }
                    LiveTvHlsSession session;
                    if (_sessions.TryGetValue(key, out session))
                    {
                        _sessions.Remove(key);
                        stopped.Add(session);
                    }
                }
            }
            foreach (var session in stopped)
            {
                log?.Info("livetv-hls", "Stopped HLS session on " + session.ChannelId + " (" + reason + ")");
                try { session.Dispose(); } catch (Exception) { }
            }
            return stopped.Count;
        }

        /// <summary>
        /// Records an explicit promote / demote for one player. Returns true when the channel's session is still running.
        /// </summary>
        public bool SetViewerRole(string channelId, LiveTvStreamProfile profile, string viewer, bool standby, RollingDebugLog log = null)
        {
            var key = SessionKey(channelId, profile);
            if (!standby)
            {
                StopSessions(HlsViewerHandoff.ReplacePreviousActive(_viewers, viewer, key), log ?? Plugin.Instance?.DebugLog, "replaced");
            }
            lock (_sync)
            {
                _viewers.SetRole(key, viewer, standby, DateTime.UtcNow);
                LiveTvHlsSession s;
                if (!_sessions.TryGetValue(key, out s) || !s.IsAlive)
                {
                    return false;
                }
                s.Touch();
                return true;
            }
        }

        /// <summary>
        /// Drops this viewer from one channel, or from every channel when <paramref name="channelId"/> is null.
        /// Stops a session only when no other viewer is still attached. Returns how many sessions stopped.
        /// </summary>
        public int ReleaseViewer(string channelId, LiveTvStreamProfile profile, string viewer, RollingDebugLog log = null)
        {
            string key = string.IsNullOrEmpty(channelId) ? null : SessionKey(channelId, profile);
            var stop = HlsViewerHandoff.ReleaseViewer(_viewers, viewer, key);
            return StopSessions(stop, log, "released");
        }

        /// <summary>Marks a session as used by this viewer.</summary>
        public void Touch(LiveTvHlsSession session, HlsViewerMark mark)
        {
            session.Touch();
            _viewers.Touch(session.SessionKey, mark, DateTime.UtcNow);
        }

        private LiveTvHlsSession PopVictimLocked(DateTime nowUtc, bool allowStandby, RollingDebugLog log)
        {
            if (_sessions.Count == 0)
            {
                return null;
            }
            var candidates = new List<HlsSessionCandidate>(_sessions.Count);
            foreach (var kv in _sessions)
            {
                candidates.Add(new HlsSessionCandidate
                {
                    Key = kv.Key,
                    LastAccessUtc = kv.Value.LastAccessUtc,
                    IsAlive = kv.Value.IsAlive,
                    HasViewerRoles = true,
                    LastActiveUtc = _viewers.LastActiveUtc(kv.Key),
                    StandbyOrderUtc = _viewers.LastWatchedUtc(kv.Key) ?? kv.Value.CreatedUtc
                });
            }
            var victimKey = IdleHlsEvictionPolicy.SelectVictimKey(candidates, nowUtc, IdleEvictionThreshold, allowStandby);
            if (victimKey == null)
            {
                return null;
            }
            LiveTvHlsSession victim;
            if (!_sessions.TryGetValue(victimKey, out victim))
            {
                return null;
            }
            _sessions.Remove(victimKey);
            var idle = nowUtc - victim.LastAccessUtc;
            if (idle >= IdleEvictionThreshold)
            {
                _nextStartNumber.Remove(victimKey);
            }
            else
            {
                // A standby player is still polling. If its channel starts again, segment numbers must keep rising.
                _nextStartNumber[victimKey] = victim.HighestSegmentNumber() + 1;
            }
            log?.Info("livetv-hls", "Evicted " + (idle >= IdleEvictionThreshold ? "idle" : victim.IsAlive ? "standby" : "ended") + " HLS session on " + victim.ChannelId + " (last request " + (int)Math.Max(0, idle.TotalSeconds) + "s ago) to free a stream slot");
            return victim;
        }

        /// <summary>Stops sessions that have not been asked for in the last 30 seconds.</summary>
        public int SweepIdle()
        {
            return SweepIdle(DateTime.UtcNow);
        }

        public int SweepIdle(DateTime nowUtc)
        {
            return SweepIdle(nowUtc, Plugin.Instance?.DebugLog);
        }

        public int SweepIdle(DateTime nowUtc, RollingDebugLog log)
        {
            _viewers.Prune(nowUtc);
            var stale = new List<LiveTvHlsSession>();
            var live = new List<LiveTvHlsSession>();
            var staleRemux = new List<LiveTvHlsRemuxSession>();
            lock (_sync)
            {
                foreach (var kv in _sessions)
                {
                    live.Add(kv.Value);
                    if (IdleTunerCleanup.ShouldStopHlsSession(kv.Value.LastAccessUtc, kv.Value.IdleTimeout, kv.Value.IsAlive, nowUtc))
                    {
                        stale.Add(kv.Value);
                    }
                }
                foreach (var s in stale)
                {
                    _sessions.Remove(s.SessionKey);
                    _nextStartNumber.Remove(s.SessionKey);
                }
                foreach (var kv in _remuxSessions)
                {
                    if (nowUtc - kv.Value.LastAccessUtc > kv.Value.IdleTimeout)
                    {
                        staleRemux.Add(kv.Value);
                    }
                }
                foreach (var s in staleRemux)
                {
                    _remuxSessions.Remove(s.SessionKey);
                    _nextStartNumber.Remove(s.SessionKey);
                }
            }
            foreach (var s in live)
            {
                if (!stale.Contains(s))
                {
                    s.PruneTimeshift();
                }
            }
            foreach (var s in stale)
            {
                var idle = nowUtc - s.LastAccessUtc;
                log?.Info("livetv-hls", "Stopped HLS session on " + s.ChannelId + " (idle sweep, " + (s.IsAlive ? "idle" : "ended") + ", last request " + (int)Math.Max(0, idle.TotalSeconds) + "s ago)");
                try { s.Dispose(); } catch (Exception) { }
            }
            foreach (var s in staleRemux)
            {
                try { s.Dispose(); } catch (Exception) { }
            }
            return stale.Count + staleRemux.Count;
        }

        public void Dispose()
        {
            List<LiveTvHlsSession> all;
            List<LiveTvHlsRemuxSession> remux;
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                all = new List<LiveTvHlsSession>(_sessions.Values);
                remux = new List<LiveTvHlsRemuxSession>(_remuxSessions.Values);
                _sessions.Clear();
                _remuxSessions.Clear();
            }
            try { _timer.Dispose(); } catch (Exception) { }
            foreach (var s in all)
            {
                try { s.Dispose(); } catch (Exception) { }
            }
            foreach (var s in remux)
            {
                try { s.Dispose(); } catch (Exception) { }
            }
        }

        private void DeleteStaleFolders()
        {
            try
            {
                if (!Directory.Exists(_baseDirectory))
                {
                    return;
                }
                foreach (var d in Directory.GetDirectories(_baseDirectory))
                {
                    try { Directory.Delete(d, true); } catch (Exception) { }
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
