using System;
using System.Collections.Generic;
using System.IO;

namespace RightBack.Core.LiveTv
{
    /// <summary>What to do with the playlist read so far on a cold HLS start.</summary>
    public enum HlsReadinessDecision
    {
        /// <summary>Not ready yet, poll again shortly.</summary>
        Wait,

        /// <summary>Serve the playlist now.</summary>
        Serve,

        /// <summary>Give up (nothing usable and the wait is over), answer "still starting".</summary>
        GiveUp
    }

    /// <summary>
    /// Pure helpers for the Apple TV (tvOS AVPlayer) cold-start fix. AVPlayer will not start a live
    /// playlist that sits inside about three target durations of the live edge. With 2-second segments
    /// that hold-back is 6 seconds, so a cold channel waits until the first playlist lists six segments
    /// (about 12 seconds) before answering. A warm session already has that depth and answers at once.
    /// </summary>
    public static class HlsPlaylistReadiness
    {
        /// <summary>
        /// Segments a live playlist should list before it is first served to a player.
        /// Six 2-second segments give AVPlayer the three-target-duration live hold-back.
        /// </summary>
        public const int DefaultMinInitialSegments = 6;

        /// <summary>Longest a cold start may hold the first playlist response before serving what exists (seconds).</summary>
        public const double DefaultColdStartTimeoutSeconds = 20;

        /// <summary>How often the playlist file is re-read while waiting (milliseconds).</summary>
        public const int PollIntervalMilliseconds = 40;

        /// <summary>Lowest accepted cold-start segment count. Values below this are raised to 1.</summary>
        public const int MinInitialSegmentsFloor = 1;

        /// <summary>Highest accepted cold-start segment count. Matches the live playlist window.</summary>
        public const int MinInitialSegmentsCeiling = LiveTvFfmpegArgs.DefaultHlsListSize;

        /// <summary>Shortest accepted cold-start timeout, in seconds.</summary>
        public const double MinColdStartTimeoutSeconds = 1;

        /// <summary>Longest accepted cold-start timeout, in seconds.</summary>
        public const double MaxColdStartTimeoutSeconds = 60;

        /// <summary>Clamps a cold-start segment count into the live window.</summary>
        public static int ClampMinInitialSegments(int minSegments)
        {
            if (minSegments < MinInitialSegmentsFloor)
            {
                return MinInitialSegmentsFloor;
            }
            if (minSegments > MinInitialSegmentsCeiling)
            {
                return MinInitialSegmentsCeiling;
            }
            return minSegments;
        }

        /// <summary>Clamps a cold-start timeout into 1-60 seconds.</summary>
        public static double ClampColdStartTimeoutSeconds(double timeoutSeconds)
        {
            if (double.IsNaN(timeoutSeconds) || timeoutSeconds < MinColdStartTimeoutSeconds)
            {
                return MinColdStartTimeoutSeconds;
            }
            if (timeoutSeconds > MaxColdStartTimeoutSeconds)
            {
                return MaxColdStartTimeoutSeconds;
            }
            return timeoutSeconds;
        }

        /// <summary>Counts the #EXTINF: entries (segments) in a media playlist. Null, empty or invalid text gives 0.</summary>
        public static int CountSegments(string playlistText)
        {
            if (string.IsNullOrEmpty(playlistText))
            {
                return 0;
            }
            int count = 0;
            int pos = 0;
            while (pos < playlistText.Length)
            {
                int end = playlistText.IndexOf('\n', pos);
                if (end < 0)
                {
                    end = playlistText.Length;
                }
                // Tag must start the line (ignore leading whitespace / CR).
                int i = pos;
                while (i < end && (playlistText[i] == ' ' || playlistText[i] == '\t' || playlistText[i] == '\r'))
                {
                    i++;
                }
                if (end - i >= 8 && string.CompareOrdinal(playlistText, i, "#EXTINF:", 0, 8) == 0)
                {
                    count++;
                }
                pos = end + 1;
            }
            return count;
        }

        /// <summary>True when the playlist is a real HLS playlist (#EXTM3U) with at least minSegments segments.</summary>
        public static bool HasMinimumSegments(string playlistText, int minSegments = DefaultMinInitialSegments)
        {
            minSegments = ClampMinInitialSegments(minSegments);
            if (string.IsNullOrEmpty(playlistText) || playlistText.IndexOf("#EXTM3U", StringComparison.Ordinal) < 0)
            {
                return false;
            }
            return CountSegments(playlistText) >= minSegments;
        }

        /// <summary>
        /// Segment file names listed by a media playlist, in order. Query strings are stripped.
        /// Null, empty or invalid text gives an empty list.
        /// </summary>
        public static List<string> ListSegmentFileNames(string playlistText)
        {
            var names = new List<string>();
            if (string.IsNullOrEmpty(playlistText))
            {
                return names;
            }
            var lines = playlistText.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.Length == 0 || trimmed[0] == '#')
                {
                    continue;
                }
                int query = trimmed.IndexOf('?');
                if (query >= 0)
                {
                    trimmed = trimmed.Substring(0, query);
                }
                int slash = trimmed.LastIndexOf('/');
                if (slash >= 0 && slash < trimmed.Length - 1)
                {
                    trimmed = trimmed.Substring(slash + 1);
                }
                if (trimmed.Length > 0)
                {
                    names.Add(trimmed);
                }
            }
            return names;
        }

        /// <summary>
        /// True when every segment listed by the playlist exists in <paramref name="directory"/>
        /// and has a non-zero length, so a player can fetch it immediately.
        /// </summary>
        public static bool ListedSegmentsAreReadable(string playlistText, string directory)
        {
            if (string.IsNullOrEmpty(directory))
            {
                return false;
            }
            var names = ListSegmentFileNames(playlistText);
            if (names.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < names.Count; i++)
            {
                var name = names[i];
                if (!LiveTvHls.IsValidSegmentFileName(name))
                {
                    return false;
                }
                try
                {
                    var path = Path.Combine(directory, name);
                    var info = new FileInfo(path);
                    if (!info.Exists || info.Length <= 0)
                    {
                        return false;
                    }
                }
                catch (Exception)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Decides what a cold-start request does with the playlist it just read.
        /// Serve at once when it has the minimum segments (a warm session answers on the first read, zero extra wait);
        /// after the timeout, serve whatever valid playlist (at least one segment) exists; otherwise wait or give up.
        /// A dead packager with no playlist gives up after a short grace period.
        /// Callers still confirm that every listed segment is on disk before serving.
        /// </summary>
        public static HlsReadinessDecision Decide(string playlistText, TimeSpan elapsed, bool sessionAlive,
            int minSegments = DefaultMinInitialSegments, double timeoutSeconds = DefaultColdStartTimeoutSeconds)
        {
            minSegments = ClampMinInitialSegments(minSegments);
            timeoutSeconds = ClampColdStartTimeoutSeconds(timeoutSeconds);
            if (HasMinimumSegments(playlistText, minSegments))
            {
                return HlsReadinessDecision.Serve;
            }
            bool anySegments = HasMinimumSegments(playlistText, 1);
            if (elapsed.TotalSeconds >= timeoutSeconds)
            {
                return anySegments ? HlsReadinessDecision.Serve : HlsReadinessDecision.GiveUp;
            }
            if (!sessionAlive && elapsed.TotalSeconds > 1)
            {
                // The packager has ended: nothing more will be written.
                return anySegments ? HlsReadinessDecision.Serve : HlsReadinessDecision.GiveUp;
            }
            return HlsReadinessDecision.Wait;
        }

        /// <summary>
        /// After <see cref="Decide"/> says Serve, keep waiting while a listed segment is missing or empty,
        /// unless the timeout has elapsed or the packager has died. Then serve only a playlist whose
        /// listed segments are readable; otherwise give up so the host can answer "still starting".
        /// </summary>
        public static HlsReadinessDecision DecideServedPlaylist(string playlistText, string directory, TimeSpan elapsed, bool sessionAlive,
            int minSegments = DefaultMinInitialSegments, double timeoutSeconds = DefaultColdStartTimeoutSeconds)
        {
            var decision = Decide(playlistText, elapsed, sessionAlive, minSegments, timeoutSeconds);
            if (decision != HlsReadinessDecision.Serve)
            {
                return decision;
            }
            if (ListedSegmentsAreReadable(playlistText, directory))
            {
                return HlsReadinessDecision.Serve;
            }
            timeoutSeconds = ClampColdStartTimeoutSeconds(timeoutSeconds);
            if (elapsed.TotalSeconds >= timeoutSeconds || (!sessionAlive && elapsed.TotalSeconds > 1))
            {
                return HlsReadinessDecision.GiveUp;
            }
            return HlsReadinessDecision.Wait;
        }
    }
}
