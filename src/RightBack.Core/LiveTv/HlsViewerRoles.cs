using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>The rbviewer and rbrole values of one HLS request.</summary>
    public struct HlsViewerMark
    {
        public const string ViewerQueryName = "rbviewer";
        public const string RoleQueryName = "rbrole";
        public const string StandbyRole = "standby";
        public const string ActiveRole = "active";
        public const int MaxViewerLength = 128;

        /// <summary>Opaque id of one player instance, or null when the client sent none.</summary>
        public string Viewer { get; private set; }

        /// <summary>"standby", "active", or null when the request has no (or an unknown) role. No role means foreground.</summary>
        public string Role { get; private set; }

        public bool Standby => Role == StandbyRole;

        /// <summary>The id is opaque: only blank, very long, or whitespace / control-character values are refused.</summary>
        public static bool IsValidViewer(string viewer)
        {
            if (string.IsNullOrEmpty(viewer) || viewer.Length > MaxViewerLength)
            {
                return false;
            }
            foreach (var ch in viewer)
            {
                if (char.IsWhiteSpace(ch) || char.IsControl(ch) || char.IsSurrogate(ch))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Returns "standby" or "active", or null for anything else.</summary>
        public static string NormalizeRole(string role)
        {
            var r = role?.Trim();
            return string.Equals(r, StandbyRole, StringComparison.OrdinalIgnoreCase) ? StandbyRole
                : string.Equals(r, ActiveRole, StringComparison.OrdinalIgnoreCase) ? ActiveRole
                : null;
        }

        public static HlsViewerMark Parse(string viewer, string role)
        {
            var id = viewer?.Trim();
            return new HlsViewerMark { Viewer = IsValidViewer(id) ? id : null, Role = NormalizeRole(role) };
        }
    }

    /// <summary>
    /// Tracks which viewers of each shared HLS session are watching and which only keep it warm. Thread-safe.
    /// A foreground request protects the session until the idle threshold passes without another one.
    /// A stored role (SetRole) always wins over the role in that viewer's URLs, because AVPlayer keeps requesting its original URL after the
    /// app promotes or demotes it. Roles outlive the session, so an evicted standby player that keeps polling is still
    /// recognized as standby.
    /// </summary>
    public sealed class HlsViewerRoles
    {
        /// <summary>A viewer that sends nothing for this long is forgotten.</summary>
        public static readonly TimeSpan ViewerRetention = TimeSpan.FromMinutes(2);

        private sealed class ViewerState
        {
            public DateTime LastSeenUtc;
            public DateTime? LastActiveUtc;
            public DateTime? LastWatchedUtc;
            public bool? StoredStandby;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, Dictionary<string, ViewerState>> _sessions =
            new Dictionary<string, Dictionary<string, ViewerState>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Records a playlist or segment request. Returns true when it counts as standby.</summary>
        public bool Touch(string sessionKey, HlsViewerMark mark, DateTime nowUtc)
        {
            lock (_sync)
            {
                var v = GetOrAdd(sessionKey, mark.Viewer);
                v.LastSeenUtc = nowUtc;
                bool standby = v.StoredStandby ?? mark.Standby;
                if (!standby)
                {
                    v.LastActiveUtc = nowUtc;
                    v.LastWatchedUtc = nowUtc;
                }
                return standby;
            }
        }

        /// <summary>Promotes or demotes one player in place. Takes effect at once and only for that viewer.</summary>
        public void SetRole(string sessionKey, string viewer, bool standby, DateTime nowUtc)
        {
            if (!HlsViewerMark.IsValidViewer(viewer))
            {
                throw new ArgumentException("A valid viewer id is required.", nameof(viewer));
            }
            lock (_sync)
            {
                var v = GetOrAdd(sessionKey, viewer);
                v.LastSeenUtc = nowUtc;
                v.LastWatchedUtc = nowUtc;
                v.StoredStandby = standby;
                v.LastActiveUtc = standby ? (DateTime?)null : nowUtc;
            }
        }

        /// <summary>Latest time any viewer was watching the session, or null when it has only been standby.</summary>
        public DateTime? LastActiveUtc(string sessionKey)
        {
            return Latest(sessionKey, v => v.LastActiveUtc);
        }

        /// <summary>Like LastActiveUtc but keeps the time of a demotion. Used only to order standby sessions.</summary>
        public DateTime? LastWatchedUtc(string sessionKey)
        {
            return Latest(sessionKey, v => v.LastWatchedUtc);
        }

        public void Prune(DateTime nowUtc)
        {
            lock (_sync)
            {
                foreach (var key in new List<string>(_sessions.Keys))
                {
                    var viewers = _sessions[key];
                    foreach (var id in new List<string>(viewers.Keys))
                    {
                        if (nowUtc - viewers[id].LastSeenUtc > ViewerRetention)
                        {
                            viewers.Remove(id);
                        }
                    }
                    if (viewers.Count == 0)
                    {
                        _sessions.Remove(key);
                    }
                }
            }
        }

        /// <summary>True when this request counts as standby, using a stored role when one exists.</summary>
        public bool CountsAsStandby(string sessionKey, HlsViewerMark mark)
        {
            if (!HlsViewerMark.IsValidViewer(mark.Viewer) || string.IsNullOrEmpty(sessionKey))
            {
                return mark.Standby;
            }
            lock (_sync)
            {
                Dictionary<string, ViewerState> viewers;
                ViewerState v;
                if (_sessions.TryGetValue(sessionKey, out viewers) && viewers.TryGetValue(mark.Viewer, out v) && v.StoredStandby.HasValue)
                {
                    return v.StoredStandby.Value;
                }
            }
            return mark.Standby;
        }

        /// <summary>Session keys this named viewer is watching as a foreground viewer.</summary>
        public List<string> ActiveSessionKeys(string viewer)
        {
            var keys = new List<string>();
            if (!HlsViewerMark.IsValidViewer(viewer))
            {
                return keys;
            }
            lock (_sync)
            {
                foreach (var kv in _sessions)
                {
                    ViewerState v;
                    if (kv.Value.TryGetValue(viewer, out v) && IsActiveViewer(v))
                    {
                        keys.Add(kv.Key);
                    }
                }
            }
            return keys;
        }

        /// <summary>Session keys this named viewer is attached to, active or standby.</summary>
        public List<string> SessionKeysForViewer(string viewer)
        {
            var keys = new List<string>();
            if (!HlsViewerMark.IsValidViewer(viewer))
            {
                return keys;
            }
            lock (_sync)
            {
                foreach (var kv in _sessions)
                {
                    if (kv.Value.ContainsKey(viewer))
                    {
                        keys.Add(kv.Key);
                    }
                }
            }
            return keys;
        }

        /// <summary>Drops one named viewer from a session. Other viewers stay.</summary>
        public void ForgetViewer(string sessionKey, string viewer)
        {
            if (string.IsNullOrEmpty(sessionKey) || !HlsViewerMark.IsValidViewer(viewer))
            {
                return;
            }
            lock (_sync)
            {
                Dictionary<string, ViewerState> viewers;
                if (!_sessions.TryGetValue(sessionKey, out viewers))
                {
                    return;
                }
                viewers.Remove(viewer);
                if (viewers.Count == 0)
                {
                    _sessions.Remove(sessionKey);
                }
            }
        }

        /// <summary>True when this named viewer is attached to the session, active or standby.</summary>
        public bool HasViewer(string sessionKey, string viewer)
        {
            if (string.IsNullOrEmpty(sessionKey) || !HlsViewerMark.IsValidViewer(viewer))
            {
                return false;
            }
            lock (_sync)
            {
                Dictionary<string, ViewerState> viewers;
                return _sessions.TryGetValue(sessionKey, out viewers) && viewers.ContainsKey(viewer);
            }
        }

        /// <summary>True when any viewer, including an unmarked client, is still attached to the session.</summary>
        public bool HasAnyViewer(string sessionKey)
        {
            if (string.IsNullOrEmpty(sessionKey))
            {
                return false;
            }
            lock (_sync)
            {
                Dictionary<string, ViewerState> viewers;
                return _sessions.TryGetValue(sessionKey, out viewers) && viewers.Count > 0;
            }
        }

        private static bool IsActiveViewer(ViewerState v)
        {
            if (v.StoredStandby == true)
            {
                return false;
            }
            return v.LastActiveUtc.HasValue;
        }

        private DateTime? Latest(string sessionKey, Func<ViewerState, DateTime?> pick)
        {
            lock (_sync)
            {
                DateTime? best = null;
                Dictionary<string, ViewerState> viewers;
                if (_sessions.TryGetValue(sessionKey, out viewers))
                {
                    foreach (var v in viewers.Values)
                    {
                        var t = pick(v);
                        if (t.HasValue && (!best.HasValue || t.Value > best.Value))
                        {
                            best = t;
                        }
                    }
                }
                return best;
            }
        }

        private ViewerState GetOrAdd(string sessionKey, string viewer)
        {
            Dictionary<string, ViewerState> viewers;
            if (!_sessions.TryGetValue(sessionKey, out viewers))
            {
                viewers = new Dictionary<string, ViewerState>(StringComparer.Ordinal);
                _sessions[sessionKey] = viewers;
            }
            ViewerState v;
            if (!viewers.TryGetValue(viewer ?? string.Empty, out v))
            {
                v = new ViewerState();
                viewers[viewer ?? string.Empty] = v;
            }
            return v;
        }
    }
}
