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
    /// stopped, temp folder deleted) after 30 seconds without a playlist or segment request, and all of
    /// them are cleaned up when the plugin or server shuts down.
    /// </summary>
    public sealed class LiveTvHlsSessionManager : IDisposable
    {
        public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

        public static readonly TimeSpan IdleEvictionThreshold = IdleHlsEvictionPolicy.DefaultIdleThreshold;

        private static readonly object InstanceSync = new object();
        private static LiveTvHlsSessionManager _instance;

        private readonly object _sync = new object();
        private readonly Dictionary<string, LiveTvHlsSession> _sessions = new Dictionary<string, LiveTvHlsSession>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _nextStartNumber = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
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
                    return _sessions.Count;
                }
            }
        }

        /// <summary>Returns the live session for a channel, starting one (and taking a stream slot) if needed.</summary>
        public HlsStartStatus GetOrStart(string channelId, Func<LivePlaybackPlan> planFactory, string ffmpegPath, int maxStreams, RollingDebugLog log, out LiveTvHlsSession session, HardwareAccelResolution hwAccel = null, ChannelBugConfig bug = null, LiveTvStreamProfile profile = LiveTvStreamProfile.Default, HdCrtSettings hdCrt = null, FillerLoudnessSettings fillerLoudness = null, LiveTvTrackOptions trackOptions = null)
        {
            session = null;
            var key = SessionKey(channelId, profile);
            lock (_sync)
            {
                if (_disposed)
                {
                    return HlsStartStatus.Failed;
                }
                LiveTvHlsSession existing;
                bool restart = false;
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
                    existing.Dispose();
                    restart = true;
                }

                Action release;
                if (!LiveTvStreamLimiter.TryAcquire(maxStreams, out release, () => TryEvictIdleLocked(DateTime.UtcNow, log)))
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
                    int start;
                    _nextStartNumber.TryGetValue(key, out start);
                    var dir = Path.Combine(_baseDirectory, channelId + "-" + Guid.NewGuid().ToString("N"));
                    created = new LiveTvHlsSession(channelId, dir, ffmpegPath, plan, start, restart || start > 0, release, log, hwAccel, bug, profile, hdCrt, fillerLoudness);
                    created.Start();
                    _sessions[key] = created;
                    log?.Info("livetv-hls", "HLS session started on " + channelId + " (segment " + start + ")");
                    session = created;
                    return HlsStartStatus.Ok;
                }
                catch (Exception ex)
                {
                    log?.Warn("livetv-hls", "Could not start HLS session on " + channelId + ": " + ex.Message);
                    if (created != null)
                    {
                        created.Dispose(); // also releases the slot
                    }
                    else
                    {
                        release();
                    }
                    return HlsStartStatus.Failed;
                }
            }
        }

        /// <summary>
        /// One session per channel and output profile (v1.7.0): the default profile keeps the plain channel id, other profiles
        /// (crt, hd-crt) add "|profile", so a CRT viewer and an Apple TV viewer never share one encode.
        /// </summary>
        public static string SessionKey(string channelId, LiveTvStreamProfile profile)
        {
            var q = LiveTvFfmpegArgs.ProfileQueryValue(profile);
            return q == null ? channelId : channelId + "|" + q;
        }

        /// <summary>Finds a running session without starting one, and marks it as used.</summary>
        public LiveTvHlsSession Find(string channelId, LiveTvStreamProfile profile = LiveTvStreamProfile.Default)
        {
            lock (_sync)
            {
                LiveTvHlsSession s;
                if (channelId != null && _sessions.TryGetValue(SessionKey(channelId, profile), out s))
                {
                    s.Touch();
                    return s;
                }
                return null;
            }
        }

        /// <summary>
        /// Closes the least recently used idle HLS session (no playlist/segment request for at least
        /// IdleEvictionThreshold) to free a stream slot. Never closes an active session.
        /// </summary>
        public bool TryEvictIdle(RollingDebugLog log = null)
        {
            return TryEvictIdle(DateTime.UtcNow, log);
        }

        public bool TryEvictIdle(DateTime nowUtc, RollingDebugLog log = null)
        {
            LiveTvHlsSession victim = null;
            lock (_sync)
            {
                victim = PopIdleVictimLocked(nowUtc);
            }
            if (victim == null)
            {
                return false;
            }
            log?.Info("livetv-hls", "Evicted idle HLS session on " + victim.ChannelId + " (idle " + (int)Math.Max(0, (nowUtc - victim.LastAccessUtc).TotalSeconds) + "s) to free a stream slot");
            try { victim.Dispose(); } catch (Exception) { }
            return true;
        }

        private bool TryEvictIdleLocked(DateTime nowUtc, RollingDebugLog log)
        {
            var victim = PopIdleVictimLocked(nowUtc);
            if (victim == null)
            {
                return false;
            }
            log?.Info("livetv-hls", "Evicted idle HLS session on " + victim.ChannelId + " (idle " + (int)Math.Max(0, (nowUtc - victim.LastAccessUtc).TotalSeconds) + "s) to free a stream slot");
            try { victim.Dispose(); } catch (Exception) { }
            return true;
        }

        private LiveTvHlsSession PopIdleVictimLocked(DateTime nowUtc)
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
                    IsAlive = kv.Value.IsAlive
                });
            }
            var victimKey = IdleHlsEvictionPolicy.SelectVictimKey(candidates, nowUtc, IdleEvictionThreshold);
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
            _nextStartNumber.Remove(victimKey);
            return victim;
        }

        /// <summary>Stops sessions that have not been asked for in the last 30 seconds.</summary>
        public int SweepIdle()
        {
            return SweepIdle(DateTime.UtcNow);
        }

        public int SweepIdle(DateTime nowUtc)
        {
            var stale = new List<LiveTvHlsSession>();
            lock (_sync)
            {
                foreach (var kv in _sessions)
                {
                    if (nowUtc - kv.Value.LastAccessUtc > IdleTimeout)
                    {
                        stale.Add(kv.Value);
                    }
                }
                foreach (var s in stale)
                {
                    _sessions.Remove(s.SessionKey);
                    _nextStartNumber.Remove(s.SessionKey);
                }
            }
            foreach (var s in stale)
            {
                try { s.Dispose(); } catch (Exception) { }
            }
            return stale.Count;
        }

        public void Dispose()
        {
            List<LiveTvHlsSession> all;
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                all = new List<LiveTvHlsSession>(_sessions.Values);
                _sessions.Clear();
            }
            try { _timer.Dispose(); } catch (Exception) { }
            foreach (var s in all)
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
