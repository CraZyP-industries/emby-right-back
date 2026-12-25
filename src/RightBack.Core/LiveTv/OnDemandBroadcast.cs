using System;
using System.Text;
using RightBack.Core.Detection;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Host-free policy for opt-in on-demand live-style broadcast playback.
    /// Disabled by default. Timeshift is ignored. HLS never uses EVENT playlists.
    /// </summary>
    public static class OnDemandBroadcast
    {
        public const bool DefaultEnabled = false;

        public const bool DefaultClosingBumper = false;

        public const bool PauseAllowed = true;

        public const bool IsInfiniteStream = true;

        /// <summary>When Live TV unscanned fallback is 0, on-demand still places mid-rolls at this interval.</summary>
        public const int DefaultUnscannedFallbackMinutes = 10;

        public const int DisabledStatus = 404;

        public const int CapExhaustedStatus = 503;

        public const string DisabledError = "On-demand broadcast is disabled.";

        public const string CapError = "Too many live streams.";

        public const string SessionsPath = "/RightBack/OnDemand/Sessions";

        public const string SessionPathPrefix = "/RightBack/OnDemand/";

        public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

        public static int ClampBreakSeconds(int seconds)
        {
            if (seconds < 15)
            {
                return 15;
            }
            if (seconds > 300)
            {
                return 300;
            }
            return seconds;
        }

        public static int ResolveBreakSeconds(int? requested, int liveTvDefault)
        {
            int value = requested.HasValue && requested.Value > 0 ? requested.Value : liveTvDefault;
            if (value <= 0)
            {
                value = 90;
            }
            return ClampBreakSeconds(value);
        }

        public static int ResolveUnscannedFallbackMinutes(int configured)
        {
            int normalized = UnscannedBreakFallback.NormalizeInterval(configured);
            return normalized > 0 ? normalized : DefaultUnscannedFallbackMinutes;
        }

        /// <summary>On-demand sessions never use the timeshift window or the 90-second timeshift idle timeout.</summary>
        public static LiveTvTimeshiftSettings TimeshiftSettings()
        {
            return LiveTvTimeshiftSettings.Disabled();
        }

        public static TimeSpan SessionIdleTimeout()
        {
            return IdleTimeout;
        }

        public static bool IgnoreTimeshiftRequest(string timeshiftQuery)
        {
            return true;
        }

        public static int CreateStatus(bool enabled, bool slotAcquired)
        {
            if (!enabled)
            {
                return DisabledStatus;
            }
            if (!slotAcquired)
            {
                return CapExhaustedStatus;
            }
            return 200;
        }

        public static bool IsValidSessionId(string sessionId)
        {
            return LiveTvHls.IsValidChannelId(sessionId);
        }

        public static string NewSessionId()
        {
            return Guid.NewGuid().ToString("N");
        }

        public static string StreamPath(string sessionId)
        {
            return SessionPathPrefix + Uri.EscapeDataString(sessionId ?? string.Empty) + "/stream";
        }

        public static string PlaylistPath(string sessionId)
        {
            return SessionPathPrefix + Uri.EscapeDataString(sessionId ?? string.Empty) + "/live.m3u8";
        }

        public static string SegmentPath(string sessionId, string fileName)
        {
            return SessionPathPrefix + Uri.EscapeDataString(sessionId ?? string.Empty) + "/" + (fileName ?? string.Empty);
        }

        public static string M3uPath(string sessionId)
        {
            return SessionPathPrefix + Uri.EscapeDataString(sessionId ?? string.Empty) + "/channels.m3u";
        }

        public static string StatusPath(string sessionId)
        {
            return SessionPathPrefix + Uri.EscapeDataString(sessionId ?? string.Empty);
        }

        public static string StopPath(string sessionId)
        {
            return SessionPathPrefix + Uri.EscapeDataString(sessionId ?? string.Empty) + "/Stop";
        }

        /// <summary>
        /// One-item tuner playlist. The host Live TV stack treats this as an infinite live stream.
        /// Timeshift query values are ignored.
        /// </summary>
        public static string BuildOneItemM3u(string title, string streamUrl, string timeshiftQuery = null)
        {
            IgnoreTimeshiftRequest(timeshiftQuery);
            var name = string.IsNullOrWhiteSpace(title) ? "We'll Be Right Back" : title.Trim();
            var url = streamUrl ?? string.Empty;
            var sb = new StringBuilder();
            sb.Append("#EXTM3U\n");
            sb.Append("#EXTINF:-1 tvg-id=\"wbrb-ondemand\" tvg-name=\"").Append(EscapeM3u(name)).Append("\",");
            sb.Append(EscapeM3u(name)).Append('\n');
            sb.Append(url).Append('\n');
            return sb.ToString();
        }

        /// <summary>
        /// Serves a live sliding playlist while the finite queue is running, then writes
        /// #EXT-X-ENDLIST so the client returns to the library page. Never emits EVENT or VOD type.
        /// </summary>
        public static string PrepareHlsPlaylist(string ffmpegPlaylist, bool queueEnded)
        {
            if (string.IsNullOrEmpty(ffmpegPlaylist))
            {
                return ffmpegPlaylist;
            }
            var lines = ffmpegPlaylist.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder(ffmpegPlaylist.Length + 24);
            bool sawEndList = false;
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.StartsWith("#EXT-X-PLAYLIST-TYPE:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (string.Equals(trimmed, "#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase))
                {
                    sawEndList = true;
                    if (!queueEnded)
                    {
                        continue;
                    }
                }
                sb.Append(lines[i]);
                if (i < lines.Length - 1)
                {
                    sb.Append('\n');
                }
            }
            var text = sb.ToString();
            if (queueEnded && !sawEndList)
            {
                if (text.Length > 0 && text[text.Length - 1] != '\n')
                {
                    text += "\n";
                }
                text += "#EXT-X-ENDLIST\n";
            }
            return text;
        }

        public static bool PlaylistHasEventType(string playlist)
        {
            return !string.IsNullOrEmpty(playlist)
                && playlist.IndexOf("#EXT-X-PLAYLIST-TYPE:EVENT", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool PlaylistHasEndList(string playlist)
        {
            return !string.IsNullOrEmpty(playlist)
                && playlist.IndexOf("#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static OnDemandBroadcastStatus StatusAt(LivePlaybackPlan plan, double positionSeconds)
        {
            var status = new OnDemandBroadcastStatus();
            if (plan == null || plan.Queue == null || plan.Queue.Count == 0)
            {
                return status;
            }
            double total = 0;
            for (int i = 0; i < plan.Queue.Count; i++)
            {
                total += Math.Max(0, plan.Queue[i].DurationSeconds);
            }
            double pos = Math.Max(0, positionSeconds);
            if (pos > total)
            {
                pos = total;
            }
            status.PlannedDurationSeconds = total;
            status.PositionSeconds = pos;
            status.RemainingSeconds = Math.Max(0, total - pos);
            status.Ended = pos >= total - 1e-6;
            double cursor = 0;
            BroadcastSegment current = plan.Queue[0];
            for (int i = 0; i < plan.Queue.Count; i++)
            {
                var seg = plan.Queue[i];
                double next = cursor + Math.Max(0, seg.DurationSeconds);
                if (pos < next - 1e-9 || i == plan.Queue.Count - 1)
                {
                    current = seg;
                    break;
                }
                cursor = next;
            }
            status.CurrentSlice = current.Kind == SegmentKind.Filler ? "Filler" : "Content";
            status.CurrentTitle = current.Title;
            return status;
        }

        private static string EscapeM3u(string value)
        {
            return (value ?? string.Empty).Replace("\"", "'").Replace("\n", " ").Replace("\r", " ");
        }
    }

    public sealed class OnDemandBroadcastOptions
    {
        public string Channel { get; set; }

        public int? Decade { get; set; }

        public string Market { get; set; }

        public int BreakSeconds { get; set; } = 90;

        public bool IncludeBumpers { get; set; } = true;

        public bool IncludeClosingBumper { get; set; } = OnDemandBroadcast.DefaultClosingBumper;

        public int UnscannedFallbackIntervalMinutes { get; set; }

        public int UnscannedFallbackMinDurationMinutes { get; set; } = UnscannedBreakFallback.DefaultMinDurationMinutes;

        public double MovieFirstActSeconds { get; set; } = MovieBreakOptions.DefaultFirstActSeconds;

        public double MovieBreakIntervalSeconds { get; set; } = MovieBreakOptions.DefaultIntervalSeconds;

        public double MovieSnapWindowSeconds { get; set; } = 120;

        public double MovieLateActIntervalSeconds { get; set; } = MovieBreakOptions.DefaultLateActIntervalSeconds;

        public double MovieLateActWindowSeconds { get; set; } = MovieBreakOptions.DefaultLateActWindowSeconds;

        public double EraWeight { get; set; } = 2.0;

        public string BreakChapterLabel { get; set; } = "WBRB Break";
    }

    public sealed class OnDemandBroadcastStatus
    {
        public string CurrentSlice { get; set; }

        public string CurrentTitle { get; set; }

        public double PositionSeconds { get; set; }

        public double RemainingSeconds { get; set; }

        public double PlannedDurationSeconds { get; set; }

        public bool Ended { get; set; }
    }

    public sealed class OnDemandSessionCreateResponse
    {
        public string SessionId { get; set; }

        public string ItemId { get; set; }

        public string Title { get; set; }

        public double PlannedDurationSeconds { get; set; }

        public int BreakCount { get; set; }

        public bool IsInfiniteStream { get; set; } = OnDemandBroadcast.IsInfiniteStream;

        public bool PauseAllowed { get; set; } = OnDemandBroadcast.PauseAllowed;

        public string StreamPath { get; set; }

        public string HlsPath { get; set; }

        public string M3uPath { get; set; }

        public string StatusPath { get; set; }

        public string StopPath { get; set; }
    }

    public sealed class OnDemandSessionStatusResponse
    {
        public string SessionId { get; set; }

        public string ItemId { get; set; }

        public string Title { get; set; }

        public string CurrentSlice { get; set; }

        public double PositionSeconds { get; set; }

        public double RemainingSeconds { get; set; }

        public double PlannedDurationSeconds { get; set; }

        public bool Ended { get; set; }

        public bool PauseAllowed { get; set; } = OnDemandBroadcast.PauseAllowed;

        public bool IsInfiniteStream { get; set; } = OnDemandBroadcast.IsInfiniteStream;
    }
}
