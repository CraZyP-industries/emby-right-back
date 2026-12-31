using System;

namespace RightBack.Core.LiveTv
{
    /// <summary>Binds a cached relative plugin URL to the public base of the current request.</summary>
    public static class ClientPublicUrl
    {
        /// <summary>
        /// Absolute http(s) URLs stay unchanged. A relative path is prefixed with <paramref name="baseUrl"/>
        /// when a base is known. Blank input stays blank.
        /// </summary>
        public static string Bind(string baseUrl, string pathOrUrl)
        {
            if (string.IsNullOrWhiteSpace(pathOrUrl))
            {
                return pathOrUrl;
            }
            var value = pathOrUrl.Trim();
            if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
            if (value.StartsWith("/") && !value.StartsWith("//") && !string.IsNullOrWhiteSpace(baseUrl))
            {
                return baseUrl.TrimEnd('/') + value;
            }
            return value;
        }

        /// <summary>
        /// Like <see cref="XmltvGuideOptions.ResolveUrl"/>, but keeps a relative plugin path when the base URL
        /// is not known yet so a later request can bind it.
        /// </summary>
        public static string ResolveOrKeepRelative(string baseUrl, string pathOrUrl)
        {
            var resolved = new XmltvGuideOptions { BaseUrl = baseUrl }.ResolveUrl(pathOrUrl);
            if (resolved != null)
            {
                return resolved;
            }
            if (string.IsNullOrWhiteSpace(pathOrUrl))
            {
                return null;
            }
            var value = pathOrUrl.Trim();
            if (string.IsNullOrWhiteSpace(baseUrl) && value.StartsWith("/") && !value.StartsWith("//"))
            {
                return value;
            }
            return resolved;
        }
    }
}
