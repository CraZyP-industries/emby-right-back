using System;
using System.Collections.Generic;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Opt-in remux of proxied MPEG-TS streams into HLS. Off by default. Upstream URLs are taken
    /// only from a configured proxy source playlist; the remux endpoint never accepts a caller URL.
    /// </summary>
    public static class MpegTsHlsRemux
    {
        public const string PathPrefix = "/RightBack/LiveTv/Proxy/hls/";

        /// <summary>True when the URL is already an HLS playlist and should be left alone.</summary>
        public static bool LooksLikeHls(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }
            string path = url.Trim();
            int q = path.IndexOf('?');
            if (q >= 0)
            {
                path = path.Substring(0, q);
            }
            return path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
                || path.IndexOf(".m3u8/", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// True for an absolute http(s) URL that is not already HLS. MPEG-TS proxy streams often
        /// have a .ts suffix or no suffix at all.
        /// </summary>
        public static bool NeedsRemux(string url)
        {
            return M3uProxySource.IsSafeHttpUrl(url) && !LooksLikeHls(url);
        }

        public static bool IsValidSourceId(string sourceId)
        {
            return LiveTvHls.IsValidChannelId((sourceId ?? string.Empty).Trim());
        }

        public static bool IsValidChannelNumber(string channelNumber)
        {
            return LiveTvHls.IsValidChannelId((channelNumber ?? string.Empty).Trim());
        }

        /// <summary>Session key kept distinct from WBRB virtual channel slugs.</summary>
        public static string SessionChannelId(string sourceId, string channelNumber)
        {
            return "p." + (sourceId ?? string.Empty).Trim() + "." + (channelNumber ?? string.Empty).Trim();
        }

        public static string BuildPlaylistPath(string sourceId, string channelNumber)
        {
            return PathPrefix
                + Uri.EscapeDataString((sourceId ?? string.Empty).Trim())
                + "/"
                + Uri.EscapeDataString((channelNumber ?? string.Empty).Trim())
                + "/"
                + LiveTvHls.PlaylistFileName;
        }

        public static string BuildPlaylistUrl(string baseUrl, string sourceId, string channelNumber, string token = null, bool includeToken = false)
        {
            var root = (baseUrl ?? string.Empty).TrimEnd('/');
            var sb = new StringBuilder(root.Length + 80);
            sb.Append(root).Append(BuildPlaylistPath(sourceId, channelNumber));
            if (includeToken && !string.IsNullOrEmpty(token))
            {
                sb.Append("?api_key=").Append(Uri.EscapeDataString(token));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Rewrites MPEG-TS stream URLs in a proxy playlist to the plugin HLS remux path.
        /// HLS upstream URLs stay unchanged. When <paramref name="enabled"/> is false the playlist is returned as-is.
        /// </summary>
        public static string RewritePlaylist(string m3u, string sourceId, string baseUrl, bool enabled, string token = null, bool includeToken = false)
        {
            if (!enabled || string.IsNullOrEmpty(m3u) || !IsValidSourceId(sourceId))
            {
                return m3u;
            }
            var entries = M3uProxyRewriter.ParseEntries(m3u);
            if (entries.Count == 0)
            {
                return m3u;
            }
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.StreamUrl) || string.IsNullOrWhiteSpace(entry.Number))
                {
                    continue;
                }
                if (!NeedsRemux(entry.StreamUrl) || !IsValidChannelNumber(entry.Number))
                {
                    continue;
                }
                map[entry.StreamUrl.Trim()] = BuildPlaylistUrl(baseUrl, sourceId, entry.Number, token, includeToken);
            }
            if (map.Count == 0)
            {
                return m3u;
            }
            var lines = m3u.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                string rewritten;
                if (trimmed.Length > 0 && trimmed[0] != '#' && map.TryGetValue(trimmed, out rewritten))
                {
                    lines[i] = rewritten;
                }
            }
            return string.Join("\n", lines);
        }

        /// <summary>Rewrites proxy channels on a combined lineup. WBRB virtual channels stay on their own URLs.</summary>
        public static void ApplyToCombinedChannels(IEnumerable<CombinedChannel> channels, string baseUrl, bool enabled, string token = null, bool includeToken = false)
        {
            if (!enabled || channels == null)
            {
                return;
            }
            foreach (var ch in channels)
            {
                if (ch == null || ch.IsWbrbVirtual || string.IsNullOrWhiteSpace(ch.SourceId) || string.IsNullOrWhiteSpace(ch.Number))
                {
                    continue;
                }
                if (!NeedsRemux(ch.StreamUrl) || !IsValidSourceId(ch.SourceId) || !IsValidChannelNumber(ch.Number))
                {
                    continue;
                }
                ch.StreamUrl = BuildPlaylistUrl(baseUrl, ch.SourceId, ch.Number, token, includeToken);
            }
        }

        /// <summary>Finds the upstream stream URL for one rewritten channel number. Returns null when missing or unsafe.</summary>
        public static string FindUpstreamUrl(string rewrittenM3u, string channelNumber)
        {
            if (string.IsNullOrWhiteSpace(rewrittenM3u) || string.IsNullOrWhiteSpace(channelNumber))
            {
                return null;
            }
            string want = channelNumber.Trim();
            foreach (var entry in M3uProxyRewriter.ParseEntries(rewrittenM3u))
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.Number))
                {
                    continue;
                }
                if (!string.Equals(entry.Number.Trim(), want, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(VirtualChannelNumbering.M3uChannelNumber(entry.Number), want, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string url = (entry.StreamUrl ?? string.Empty).Trim();
                return M3uProxySource.IsSafeHttpUrl(url) ? url : null;
            }
            return null;
        }
    }
}
