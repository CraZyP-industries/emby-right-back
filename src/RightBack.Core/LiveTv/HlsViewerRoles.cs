using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace RightBack.Core.LiveTv
{
    /// <summary>Who sent an HLS request, and whether the request URL marks it as standby.</summary>
    public struct HlsViewerMark
    {
        public const string ViewerQueryName = "viewer";
        public const string StandbyQueryName = "standby";
        public const string StandbyQueryValue = "1";

        private static readonly Regex ViewerPattern = new Regex("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.CultureInvariant);

        /// <summary>Player id chosen by the client, or null for clients that send none.</summary>
        public string Viewer { get; private set; }

        public bool Standby { get; private set; }

        public static bool IsValidViewer(string viewer)
        {
            return !string.IsNullOrEmpty(viewer) && ViewerPattern.IsMatch(viewer) && !viewer.EndsWith("\n", StringComparison.Ordinal);
        }

        /// <summary>Reads the query values. An invalid viewer id is ignored; anything but 1 / true means not standby.</summary>
        public static HlsViewerMark Parse(string viewer, string standby)
        {
            var id = viewer?.Trim();
            var flag = standby?.Trim();
            return new HlsViewerMark
            {
                Viewer = IsValidViewer(id) ? id : null,
                Standby = flag == StandbyQueryValue || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase)
            };
        }
    }

    /// <summary>
    /// Tracks which viewers of each shared HLS session are watching and which only keep it warm. Thread-safe.
    /// A viewer is watching from any unmarked request until the idle threshold passes without another one, so overlapping
    /// requests from an old standby URL cannot expose a stream that is on screen.
    /// An explicit role (SetRole) wins over the URL mark, because AVPlayer keeps requesting its original URL after the
    /// app promotes or demotes it. Roles outlive the session, so an evicted standby player that keeps polling is still
    /// recognized as standby.
    /// </summary>
    public sealed class HlsViewerRoles
    {
        /// <summary>A viewer that sends nothing for this long is forgotten.</summary>
        public static readonly TimeSpan ViewerRetention = TimeSpan.FromMinutes(2);

        private enum ExplicitRole { None, Active, Standby }

        private sealed class ViewerState
        {
            public DateTime LastSeenUtc;
            public DateTime? LastActiveUtc;
            public DateTime? LastWatchedUtc;
            public ExplicitRole Role;
            public bool LastMarkStandby;
            public bool DemotedOnUnmarkedUrl;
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
                v.LastMarkStandby = mark.Standby;
                if (v.Role == ExplicitRole.Standby && !mark.Standby && !v.DemotedOnUnmarkedUrl)
                {
                    // It was demoted on a standby=1 URL, so an unmarked request means the client moved it to an active URL.
                    v.Role = ExplicitRole.None;
                }
                bool standby = v.Role == ExplicitRole.Standby || (v.Role == ExplicitRole.None && mark.Standby);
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
                v.Role = standby ? ExplicitRole.Standby : ExplicitRole.Active;
                v.DemotedOnUnmarkedUrl = standby && !v.LastMarkStandby;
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
