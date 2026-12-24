using System;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Builds the public plugin base URL, honoring reverse-proxy <c>X-Forwarded-Proto</c>
    /// and <c>X-Forwarded-Host</c> so XMLTV / M3U logo links keep the https scheme clients used.
    /// </summary>
    public static class PublicRequestUrl
    {
        public static string FromAbsoluteUri(string absoluteUri, string forwardedProto, string forwardedHost)
        {
            if (string.IsNullOrWhiteSpace(absoluteUri))
            {
                return string.Empty;
            }
            try
            {
                var uri = new Uri(absoluteUri);
                var path = uri.AbsolutePath ?? string.Empty;
                int idx = path.IndexOf("/RightBack/", StringComparison.OrdinalIgnoreCase);
                var prefix = idx >= 0 ? path.Substring(0, idx) : string.Empty;
                return Apply(uri.Scheme, uri.Authority, prefix, forwardedProto, forwardedHost);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        public static string Apply(string scheme, string authority, string pathPrefix, string forwardedProto, string forwardedHost)
        {
            var proto = FirstCsv(forwardedProto);
            var nextScheme = string.IsNullOrWhiteSpace(scheme) ? "http" : scheme.Trim();
            if (string.Equals(proto, "https", StringComparison.OrdinalIgnoreCase))
            {
                nextScheme = "https";
            }

            var nextAuthority = authority ?? string.Empty;
            var host = FirstCsv(forwardedHost);
            if (IsValidHost(host))
            {
                nextAuthority = host;
            }

            var prefix = pathPrefix ?? string.Empty;
            return nextScheme + "://" + nextAuthority + prefix;
        }

        public static string FirstCsv(string header)
        {
            if (string.IsNullOrWhiteSpace(header))
            {
                return null;
            }
            var value = header.Trim();
            int comma = value.IndexOf(',');
            if (comma >= 0)
            {
                value = value.Substring(0, comma);
            }
            value = value.Trim();
            return value.Length == 0 ? null : value;
        }

        public static bool IsValidHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                return false;
            }
            var h = host.Trim();
            if (h.IndexOf('\0') >= 0 || h.IndexOf('/') >= 0 || h.IndexOf('\\') >= 0
                || h.IndexOf('?') >= 0 || h.IndexOf('#') >= 0 || h.IndexOf(' ') >= 0
                || h.IndexOf('@') >= 0 || h.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                return false;
            }
            return h.Length <= 253;
        }
    }
}
