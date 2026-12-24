using System;
using System.Collections.Generic;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>Stream container a WBRB M3U playlist points at.</summary>
    public enum M3uStreamFormat
    {
        /// <summary>Continuous MPEG-TS at /RightBack/LiveTv/stream/{channelId}. Default, for backward compatibility.</summary>
        MpegTs = 0,

        /// <summary>Native HLS playlist at /RightBack/LiveTv/hls/{channelId}/live.m3u8.</summary>
        Hls = 1
    }

    /// <summary>
    /// Parses and applies the optional M3U stream-format choice (query <c>format</c> or the plugin default).
    /// Host-free so both the WBRB playlist and the combined playlist can share it.
    /// </summary>
    public static class M3uStreamFormats
    {
        public const string QueryName = "format";
        public const string MpegTsConfigValue = "ts";
        public const string HlsConfigValue = "hls";
        public const string DefaultConfigValue = MpegTsConfigValue;

        /// <summary>
        /// Maps a query or settings value to a format. Accepts hls, ts, mpegts and mpeg-ts (any case).
        /// Blank or unknown values return false.
        /// </summary>
        public static bool TryParse(string value, out M3uStreamFormat format)
        {
            format = M3uStreamFormat.MpegTs;
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            if (v.Length == 0)
            {
                return false;
            }
            if (v == HlsConfigValue)
            {
                format = M3uStreamFormat.Hls;
                return true;
            }
            if (v == MpegTsConfigValue || v == "mpegts" || v == "mpeg-ts" || v == "mpeg_ts")
            {
                format = M3uStreamFormat.MpegTs;
                return true;
            }
            return false;
        }

        /// <summary>Canonical settings value: "hls" or "ts". Unknown values become "ts".</summary>
        public static string ToConfigValue(string value)
        {
            M3uStreamFormat format;
            return TryParse(value, out format) ? ToConfigValue(format) : DefaultConfigValue;
        }

        public static string ToConfigValue(M3uStreamFormat format)
        {
            return format == M3uStreamFormat.Hls ? HlsConfigValue : MpegTsConfigValue;
        }

        /// <summary>
        /// Query <paramref name="queryFormat"/> wins when it is a known value. Otherwise the plugin default
        /// is used. A blank or unknown default stays MPEG-TS.
        /// </summary>
        public static M3uStreamFormat Resolve(string queryFormat, string configuredDefault)
        {
            M3uStreamFormat format;
            if (TryParse(queryFormat, out format))
            {
                return format;
            }
            if (TryParse(configuredDefault, out format))
            {
                return format;
            }
            return M3uStreamFormat.MpegTs;
        }

        /// <summary>
        /// Absolute (or root-relative) stream URL for one WBRB channel. Optional <paramref name="profile"/>
        /// and, when <paramref name="includeToken"/> is true, <paramref name="token"/> are added as query
        /// parameters. Blank profile / token are omitted.
        /// </summary>
        public static string BuildStreamUrl(string baseUrl, string channelId, M3uStreamFormat format, string profile = null, string token = null, bool includeToken = false)
        {
            var root = (baseUrl ?? string.Empty).TrimEnd('/');
            var id = channelId ?? string.Empty;
            // HLS folders only accept [A-Za-z0-9._-]{1,64}. Slugs can keep other letters or run longer,
            // and those channels still play over MPEG-TS, so fall back instead of emitting a 404 URL.
            bool useHls = format == M3uStreamFormat.Hls && LiveTvHls.IsValidChannelId(id.Trim());
            var path = useHls
                ? LiveTvHls.BuildPlaylistPath(id)
                : "/RightBack/LiveTv/stream/" + Uri.EscapeDataString(id);
            var sb = new StringBuilder(root.Length + path.Length + 48);
            sb.Append(root).Append(path);
            AppendQuery(sb, profile, token, includeToken);
            return sb.ToString();
        }

        /// <summary>
        /// Points every WBRB virtual channel at the chosen format. Proxy / upstream channels are left as they are.
        /// </summary>
        public static void ApplyToCombinedChannels(IEnumerable<CombinedChannel> channels, string baseUrl, M3uStreamFormat format, string profile = null, string token = null, bool includeToken = false)
        {
            if (channels == null)
            {
                return;
            }
            foreach (var c in channels)
            {
                if (c == null || !c.IsWbrbVirtual || string.IsNullOrWhiteSpace(c.ChannelId))
                {
                    continue;
                }
                c.StreamUrl = BuildStreamUrl(baseUrl, c.ChannelId, format, profile, token, includeToken);
            }
        }

        private static void AppendQuery(StringBuilder sb, string profile, string token, bool includeToken)
        {
            var profileValue = LiveTvFfmpegArgs.ProfileQueryValue(LiveTvFfmpegArgs.ParseProfile(profile));
            bool wrote = false;
            if (!string.IsNullOrEmpty(profileValue))
            {
                sb.Append('?').Append("profile=").Append(Uri.EscapeDataString(profileValue));
                wrote = true;
            }
            if (includeToken && !string.IsNullOrEmpty(token))
            {
                sb.Append(wrote ? '&' : '?').Append("api_key=").Append(Uri.EscapeDataString(token));
            }
        }
    }
}
