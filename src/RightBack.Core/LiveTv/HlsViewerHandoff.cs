using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Decides which HLS sessions a named viewer may release. Clients that send no viewer id keep the
    /// previous idle and standby eviction rules.
    /// </summary>
    public static class HlsViewerHandoff
    {
        /// <summary>
        /// When a named viewer starts or promotes a foreground stream, forget that viewer on every other
        /// session they were watching. Returns the session keys that have no remaining viewers and can stop.
        /// Standby sessions of the same viewer stay until that viewer releases them or a slot is needed.
        /// </summary>
        public static List<string> ReplacePreviousActive(HlsViewerRoles roles, string viewer, string keepSessionKey)
        {
            var stop = new List<string>();
            if (roles == null || !HlsViewerMark.IsValidViewer(viewer))
            {
                return stop;
            }
            foreach (var key in roles.ActiveSessionKeys(viewer))
            {
                if (string.Equals(key, keepSessionKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                roles.ForgetViewer(key, viewer);
                if (!roles.HasAnyViewer(key))
                {
                    stop.Add(key);
                }
            }
            return stop;
        }

        /// <summary>
        /// Forgets this viewer on one session, or on every session when <paramref name="sessionKey"/> is null.
        /// Returns the session keys that have no remaining viewers and can stop.
        /// </summary>
        public static List<string> ReleaseViewer(HlsViewerRoles roles, string viewer, string sessionKey)
        {
            var stop = new List<string>();
            if (roles == null || !HlsViewerMark.IsValidViewer(viewer))
            {
                return stop;
            }
            List<string> keys;
            if (string.IsNullOrEmpty(sessionKey))
            {
                keys = roles.SessionKeysForViewer(viewer);
            }
            else if (roles.HasViewer(sessionKey, viewer))
            {
                keys = new List<string> { sessionKey };
            }
            else
            {
                return stop;
            }
            foreach (var key in keys)
            {
                roles.ForgetViewer(key, viewer);
                if (!roles.HasAnyViewer(key))
                {
                    stop.Add(key);
                }
            }
            return stop;
        }
    }
}
