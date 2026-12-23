using System;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Adds the caller's api_key to plugin-hosted <c>/RightBack/Logos/</c> URLs in XMLTV or M3U text.
    /// Cached guides stay token-free; the key is applied only on the response for that request.
    /// Third-party logo URLs and Emby <c>/Items/.../Images</c> paths are left unchanged.
    /// </summary>
    public static class ChannelLogoUrlAuth
    {
        /// <summary>
        /// True when <paramref name="url"/> is a plugin logo path such as
        /// <c>/RightBack/Logos/mtv.png</c> or <c>http://host:8096/emby/RightBack/Logos/mtv.png</c>.
        /// </summary>
        public static bool IsPluginHostedLogoUrl(string url)
        {
            var path = PathOf(url);
            if (path == null)
            {
                return false;
            }
            return StartsWithPath(path, ChannelLogoCatalog.PathPrefix)
                || StartsWithPath(path, "/emby" + ChannelLogoCatalog.PathPrefix);
        }

        /// <summary>
        /// True when the URL is a plugin logo on this server: a relative plugin path, or an absolute
        /// URL that starts with <paramref name="pluginBaseUrl"/>. External hosts never match.
        /// </summary>
        public static bool IsPluginLocalLogoUrl(string url, string pluginBaseUrl)
        {
            if (!IsPluginHostedLogoUrl(url))
            {
                return false;
            }
            var t = url.Trim();
            if (t.StartsWith("/", StringComparison.Ordinal) && !t.StartsWith("//", StringComparison.Ordinal))
            {
                return true;
            }
            if (string.IsNullOrWhiteSpace(pluginBaseUrl))
            {
                return false;
            }
            var root = pluginBaseUrl.Trim().TrimEnd('/');
            return t.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)
                || string.Equals(t, root, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Returns <paramref name="url"/> with <c>?api_key=</c> (or <c>&amp;api_key=</c>) when it is a
        /// plugin-hosted logo on this server and <paramref name="apiKey"/> is present. Other URLs are unchanged.
        /// </summary>
        public static string AppendApiKey(string url, string apiKey, string pluginBaseUrl = null)
        {
            if (string.IsNullOrEmpty(url) || string.IsNullOrWhiteSpace(apiKey) || !IsPluginLocalLogoUrl(url, pluginBaseUrl))
            {
                return url;
            }
            if (HasApiKey(url))
            {
                return url;
            }
            var encoded = Uri.EscapeDataString(apiKey.Trim());
            return url + (url.IndexOf('?') >= 0 ? "&" : "?") + "api_key=" + encoded;
        }

        /// <summary>
        /// Rewrites every plugin-hosted logo URL in XMLTV or M3U text. Returns the original string
        /// when <paramref name="apiKey"/> is blank or nothing needs changing.
        /// Absolute URLs are rewritten only when they start with <paramref name="pluginBaseUrl"/>.
        /// </summary>
        public static string AppendApiKeyToPluginLogoUrls(string text, string apiKey, string pluginBaseUrl = null)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(apiKey))
            {
                return text;
            }

            var prefix = ChannelLogoCatalog.PathPrefix;
            int searchFrom = 0;
            StringBuilder sb = null;
            while (searchFrom < text.Length)
            {
                int idx = text.IndexOf(prefix, searchFrom, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    break;
                }

                int start = idx;
                while (start > 0 && !IsUrlBoundary(text[start - 1]))
                {
                    start--;
                }
                int end = idx + prefix.Length;
                while (end < text.Length && !IsUrlBoundary(text[end]))
                {
                    end++;
                }

                var url = text.Substring(start, end - start);
                var rewritten = AppendApiKey(url, apiKey, pluginBaseUrl);
                if (!string.Equals(url, rewritten, StringComparison.Ordinal))
                {
                    if (sb == null)
                    {
                        sb = new StringBuilder(text.Length + 64);
                        sb.Append(text, 0, start);
                    }
                    else
                    {
                        sb.Append(text, searchFrom, start - searchFrom);
                    }
                    sb.Append(rewritten);
                    searchFrom = end;
                }
                else
                {
                    if (sb != null)
                    {
                        sb.Append(text, searchFrom, end - searchFrom);
                    }
                    searchFrom = end;
                }
            }

            if (sb == null)
            {
                return text;
            }
            if (searchFrom < text.Length)
            {
                sb.Append(text, searchFrom, text.Length - searchFrom);
            }
            return sb.ToString();
        }

        private static string PathOf(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }
            var t = url.Trim();
            string path;
            if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                Uri uri;
                if (!Uri.TryCreate(t, UriKind.Absolute, out uri))
                {
                    return null;
                }
                path = uri.AbsolutePath ?? string.Empty;
            }
            else if (t.StartsWith("/", StringComparison.Ordinal) && !t.StartsWith("//", StringComparison.Ordinal))
            {
                int q = t.IndexOf('?');
                path = q >= 0 ? t.Substring(0, q) : t;
            }
            else
            {
                return null;
            }
            return path;
        }

        private static bool StartsWithPath(string path, string prefix)
        {
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasApiKey(string url)
        {
            return url.IndexOf("api_key=", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsUrlBoundary(char ch)
        {
            return ch == '"' || ch == '\'' || ch == '<' || ch == '>' || ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n';
        }
    }
}
