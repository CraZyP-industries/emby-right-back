using System;
using System.Text;
using System.Text.RegularExpressions;

namespace RightBack.Core.LiveTv
{
    /// <summary>Pure helpers for the native WBRB HLS endpoint: paths, filename validation and playlist token rewriting.</summary>
    public static class LiveTvHls
    {
        public const string PlaylistFileName = "live.m3u8";
        public const string SegmentContentType = "video/mp2t";
        public const string PlaylistContentType = "application/vnd.apple.mpegurl";
        public const int MaxFileNameLength = 128;

        private static readonly Regex SegmentName = new Regex(
            "^[a-zA-Z0-9._-]+\\.ts$",
            RegexOptions.CultureInvariant);

        private static readonly Regex ChannelIdPattern = new Regex(
            "^[a-zA-Z0-9._-]{1,64}$",
            RegexOptions.CultureInvariant);

        /// <summary>Relative path of a channel's HLS playlist, for example /RightBack/LiveTv/hls/wcbs/live.m3u8.</summary>
        public static string BuildPlaylistPath(string channelId)
        {
            return "/RightBack/LiveTv/hls/" + Uri.EscapeDataString((channelId ?? string.Empty).Trim()) + "/" + PlaylistFileName;
        }

        /// <summary>True for plain segment names such as seg_00012.ts. Rejects separators, "..", and anything that is not .ts.</summary>
        public static bool IsValidSegmentFileName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > MaxFileNameLength)
            {
                return false;
            }
            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.Contains(".."))
            {
                return false;
            }
            return SegmentName.IsMatch(name);
        }

        public static bool IsPlaylistFileName(string name)
        {
            return string.Equals(name, PlaylistFileName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for channel ids that are safe to use in a folder name.</summary>
        public static bool IsValidChannelId(string channelId)
        {
            return !string.IsNullOrEmpty(channelId) && !channelId.Contains("..") && ChannelIdPattern.IsMatch(channelId);
        }

        /// <summary>
        /// Adds ?api_key=... to every segment line of a media playlist so players that cannot send headers
        /// (tvOS AVPlayer) can still fetch the segments. Returns the playlist unchanged when apiKey is blank.
        /// </summary>
        public static string RewritePlaylist(string playlist, string apiKey)
        {
            if (string.IsNullOrEmpty(playlist) || string.IsNullOrWhiteSpace(apiKey))
            {
                return playlist;
            }
            var encoded = Uri.EscapeDataString(apiKey.Trim());
            var lines = playlist.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder(playlist.Length + lines.Length * 40);
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trimmed = line.Trim();
                if (trimmed.Length > 0 && trimmed[0] != '#')
                {
                    if (trimmed.IndexOf("api_key=", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        trimmed += (trimmed.IndexOf('?') >= 0 ? "&" : "?") + "api_key=" + encoded;
                    }
                    line = trimmed;
                }
                sb.Append(line);
                if (i < lines.Length - 1)
                {
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }
    }
}
