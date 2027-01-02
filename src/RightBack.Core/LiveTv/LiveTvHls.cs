using System;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using System.IO;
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

        /// <summary>
        /// True for channel ids that are safe to look up. Virtual channel ids are slugs, which may contain Unicode letters
        /// and may be longer than 64 characters, so those ids are accepted. Path separators are not.
        /// </summary>
        public static bool IsValidChannelId(string channelId)
        {
            if (string.IsNullOrEmpty(channelId) || channelId.Contains(".."))
            {
                return false;
            }
            foreach (var ch in channelId)
            {
                if (!(char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' || ch == '-'))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Resolves a playlist or segment URL key to the channel's canonical slug.
        /// Accepts the slug, the current channel number (including decimals such as 9.1),
        /// and a leftover lettered number such as 9A. Returns null when nothing matches.
        /// </summary>
        public static string ResolveCanonicalChannelId(IEnumerable<VirtualChannelDefinition> channels, string idOrNumber)
        {
            var match = VirtualChannelNumbering.FindByIdOrNumber(channels, idOrNumber);
            if (match == null || string.IsNullOrWhiteSpace(match.Id))
            {
                return null;
            }
            return match.Id;
        }

        /// <summary>
        /// Folder name for one HLS session. A long channel id is shortened so the name stays within a filesystem limit.
        /// </summary>
        public static string WorkFolderName(string channelId, string uniqueSuffix)
        {
            var id = channelId ?? string.Empty;
            var prefix = id;
            if (prefix.Length > 40)
            {
                prefix = prefix.Substring(0, 24) + "-" + ShortHash(id);
            }
            return prefix + "-" + (uniqueSuffix ?? string.Empty);
        }

        private static string ShortHash(string value)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (var ch in value)
                {
                    hash ^= ch;
                    hash *= 16777619;
                }
                return hash.ToString("x8");
            }
        }

        private static readonly Regex ProgramDateTimeLine = new Regex(
            "^#EXT-X-PROGRAM-DATE-TIME:(?<stamp>\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}(?:\\.\\d+)?)(?<zone>Z|[+-]\\d{2}(?::?\\d{2})?)$",
            RegexOptions.CultureInvariant);

        public const string ProgramDateTimeTag = "#EXT-X-PROGRAM-DATE-TIME:";

        /// <summary>True when the media playlist carries at least one #EXT-X-PROGRAM-DATE-TIME tag.</summary>
        public static bool HasProgramDateTime(string playlist)
        {
            return !string.IsNullOrEmpty(playlist) && playlist.IndexOf(ProgramDateTimeTag, StringComparison.Ordinal) >= 0;
        }

        /// <summary>
        /// Rewrites every #EXT-X-PROGRAM-DATE-TIME value to canonical UTC ISO 8601 with a "Z" suffix
        /// (2026-12-20T21:09:37.951Z). ffmpeg writes the server's local zone without a colon (for example
        /// "-0500" or "+0000"), which strict HLS parsers can reject. Lines that cannot be parsed are left as they are.
        /// </summary>
        public static string NormalizeProgramDateTime(string playlist)
        {
            if (!HasProgramDateTime(playlist))
            {
                return playlist;
            }
            var lines = playlist.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (!trimmed.StartsWith(ProgramDateTimeTag, StringComparison.Ordinal))
                {
                    continue;
                }
                var match = ProgramDateTimeLine.Match(trimmed);
                if (!match.Success)
                {
                    continue;
                }
                var zone = match.Groups["zone"].Value;
                if (zone.Length == 3 && zone != "Z")
                {
                    zone += ":00";
                }
                else if (zone.Length == 5)
                {
                    zone = zone.Substring(0, 3) + ":" + zone.Substring(3);
                }
                DateTimeOffset parsed;
                if (DateTimeOffset.TryParse(match.Groups["stamp"].Value + zone, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out parsed))
                {
                    lines[i] = ProgramDateTimeTag + parsed.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            return string.Join("\n", lines);
        }

        /// <summary>
        /// Final playlist the HLS endpoint serves (v1.3.1): canonical program-date-time values, then the api_key
        /// token on every segment line. Existing clients ignore the extra tag; tvOS AVPlayer uses it as the live timeline anchor.
        /// </summary>
        public static string PreparePlaylist(string playlist, string apiKey)
        {
            return PreparePlaylist(playlist, apiKey, null);
        }

        /// <summary>
        /// v1.7.0: like the overload above, and also adds <c>profile=...</c> to every segment line when
        /// <paramref name="profileQueryValue"/> is set (crt, hd-crt, low-power), so each segment request finds the right session.
        /// </summary>
        public static string PreparePlaylist(string playlist, string apiKey, string profileQueryValue)
        {
            var text = RewritePlaylist(NormalizeProgramDateTime(playlist), apiKey);
            return AppendQueryToSegmentLines(text, "profile", profileQueryValue);
        }

        /// <summary>
        /// Like the overload above, and also carries rbviewer and rbrole to every segment line. Without either,
        /// the playlist is identical to the overload above.
        /// </summary>
        public static string PreparePlaylist(string playlist, string apiKey, string profileQueryValue, HlsViewerMark mark)
        {
            var text = PreparePlaylist(playlist, apiKey, profileQueryValue);
            text = AppendQueryToSegmentLines(text, HlsViewerMark.ViewerQueryName, mark.Viewer);
            return AppendQueryToSegmentLines(text, HlsViewerMark.RoleQueryName, mark.Role);
        }

        /// <summary>Adds ?name=value (or &amp;name=value) to every media line of a playlist. Blank value returns the playlist unchanged.</summary>
        public static string AppendQueryToSegmentLines(string playlist, string name, string value)
        {
            if (string.IsNullOrEmpty(playlist) || string.IsNullOrWhiteSpace(value))
            {
                return playlist;
            }
            var pair = name + "=" + Uri.EscapeDataString(value.Trim());
            var lines = playlist.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.Length > 0 && trimmed[0] != '#' && trimmed.IndexOf(name + "=", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    lines[i] = trimmed + (trimmed.IndexOf('?') >= 0 ? "&" : "?") + pair;
                }
            }
            return string.Join("\n", lines);
        }

        /// <summary>Puts a relative folder ("123/") in front of every segment line, for a playlist that is served from another address than its segments.</summary>
        public static string PrefixSegmentLines(string playlist, string folder)
        {
            if (string.IsNullOrEmpty(playlist) || string.IsNullOrEmpty(folder))
            {
                return playlist;
            }
            var lines = playlist.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.Length > 0 && trimmed[0] != '#')
                {
                    lines[i] = folder + trimmed;
                }
            }
            return string.Join("\n", lines);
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

        /// <summary>
        /// Describes the segment files on disk in a session folder, for example "seg_00010.ts..seg_00033.ts (24 files)".
        /// Returns "none" when the folder is missing or holds no segments. Never throws.
        /// </summary>
        public static string DescribeSegmentWindow(string directory)
        {
            int first = int.MaxValue;
            int last = -1;
            int count = 0;
            try
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                {
                    return "none";
                }
                foreach (var f in Directory.GetFiles(directory, "seg_*.ts"))
                {
                    int n;
                    if (!LiveTvTimeshift.TryParseSegmentNumber(Path.GetFileName(f), out n))
                    {
                        continue;
                    }
                    count++;
                    if (n < first) { first = n; }
                    if (n > last) { last = n; }
                }
            }
            catch (Exception)
            {
                return "unknown";
            }
            if (count == 0)
            {
                return "none";
            }
            return LiveTvTimeshift.SegmentFileName(first) + ".." + LiveTvTimeshift.SegmentFileName(last) + " (" + count.ToString(CultureInfo.InvariantCulture) + " files)";
        }

        /// <summary>Log line for a segment request that returned 404.</summary>
        public static string SegmentMissMessage(string channelId, string requestedFile, string window, string reason)
        {
            return "HLS segment 404 on " + channelId + ": requested " + requestedFile + ", on disk " + (window ?? "none") + (string.IsNullOrEmpty(reason) ? string.Empty : " (" + reason + ")");
        }
    }
}
