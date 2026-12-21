using System;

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
    /// Pure helpers for the Apple TV (tvOS AVPlayer) cold-start fix (v1.2.2): AVPlayer logs
    /// "Type of playlist can not be determined" and stalls silently unless the very first live.m3u8
    /// already lists at least three segments, so a cold channel waits for three before answering.
    /// </summary>
    public static class HlsPlaylistReadiness
    {
        /// <summary>Segments a live playlist should list before it is first served to a player.</summary>
        public const int DefaultMinInitialSegments = 3;

        /// <summary>Longest a cold start may hold the first playlist response before serving what exists (seconds).</summary>
        public const double DefaultColdStartTimeoutSeconds = 12;

        /// <summary>How often the playlist file is re-read while waiting (milliseconds).</summary>
        public const int PollIntervalMilliseconds = 120;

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
            if (minSegments < 1)
            {
                minSegments = 1;
            }
            if (string.IsNullOrEmpty(playlistText) || playlistText.IndexOf("#EXTM3U", StringComparison.Ordinal) < 0)
            {
                return false;
            }
            return CountSegments(playlistText) >= minSegments;
        }

        /// <summary>
        /// Decides what a cold-start request does with the playlist it just read.
        /// Serve at once when it has the minimum segments (a warm session answers on the first read, zero extra wait);
        /// after the timeout, serve whatever valid playlist (at least one segment) exists; otherwise wait or give up.
        /// A dead packager with no playlist gives up after a short grace period.
        /// </summary>
        public static HlsReadinessDecision Decide(string playlistText, TimeSpan elapsed, bool sessionAlive,
            int minSegments = DefaultMinInitialSegments, double timeoutSeconds = DefaultColdStartTimeoutSeconds)
        {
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
    }
}
