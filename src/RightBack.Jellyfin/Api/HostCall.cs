using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.AspNetCore.Http;

namespace RightBack.Jellyfin.Api
{
    /// <summary>One HTTP call, shaped so the ported services can read the URL, query, headers and body.</summary>
    public sealed class HostCall
    {
        public HostCall(HttpContext http)
        {
            Http = http ?? throw new ArgumentNullException(nameof(http));
            QueryString = new HostQuery(http.Request.Query);
            Headers = new HostHeaders(http.Request.Headers);
            Response = new HostResponse();
            InputStream = http.Request.Body;
            CancellationToken = http.RequestAborted;
            IsAdmin = IsAdminUser(http);
            AbsoluteUri = BuildAbsoluteUri(http.Request);
        }

        public HttpContext Http { get; }

        public string AbsoluteUri { get; }

        public HostQuery QueryString { get; }

        public HostHeaders Headers { get; }

        public Stream InputStream { get; }

        public CancellationToken CancellationToken { get; }

        public HostResponse Response { get; }

        public bool IsAdmin { get; }

        public static HostCall From(HttpContext http)
        {
            http.Request.EnableBuffering();
            return new HostCall(http);
        }

        /// <summary>Caller's token from <c>ApiKey</c> or the legacy <c>api_key</c> query name.</summary>
        public string CallerToken()
        {
            var token = QueryString["ApiKey"];
            if (string.IsNullOrWhiteSpace(token))
            {
                token = QueryString["api_key"];
            }
            return string.IsNullOrWhiteSpace(token) ? null : token;
        }

        private static bool IsAdminUser(HttpContext http)
        {
            var user = http.User;
            if (user?.Identity == null || !user.Identity.IsAuthenticated)
            {
                return false;
            }
            if (user.IsInRole("Administrator"))
            {
                return true;
            }
            var apiKey = user.FindFirst("Jellyfin-IsApiKey")?.Value;
            return string.Equals(apiKey, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static string BuildAbsoluteUri(HttpRequest request)
        {
            return string.Concat(request.Scheme, "://", request.Host.Value, request.PathBase.Value, request.Path.Value, request.QueryString.Value);
        }
    }

    public sealed class HostResponse
    {
        public int StatusCode { get; set; } = 200;

        public Dictionary<string, string> Headers { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public void AddHeader(string name, string value)
        {
            if (!string.IsNullOrEmpty(name))
            {
                Headers[name] = value;
            }
        }
    }

    /// <summary>Case-insensitive query lookup. <c>api_key</c> and <c>ApiKey</c> return the same token.</summary>
    public sealed class HostQuery
    {
        private readonly IQueryCollection _query;

        public HostQuery(IQueryCollection query)
        {
            _query = query;
        }

        public string this[string key]
        {
            get
            {
                if (_query == null || string.IsNullOrEmpty(key))
                {
                    return null;
                }
                if (_query.TryGetValue(key, out var direct) && direct.Count > 0)
                {
                    return direct[0];
                }
                if (string.Equals(key, "api_key", StringComparison.OrdinalIgnoreCase) || string.Equals(key, "ApiKey", StringComparison.OrdinalIgnoreCase))
                {
                    if (_query.TryGetValue("ApiKey", out var api) && api.Count > 0)
                    {
                        return api[0];
                    }
                    if (_query.TryGetValue("api_key", out var legacy) && legacy.Count > 0)
                    {
                        return legacy[0];
                    }
                }
                foreach (var pair in _query)
                {
                    if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) && pair.Value.Count > 0)
                    {
                        return pair.Value[0];
                    }
                }
                return null;
            }
        }
    }

    public sealed class HostHeaders
    {
        private readonly IHeaderDictionary _headers;

        public HostHeaders(IHeaderDictionary headers)
        {
            _headers = headers;
        }

        public string this[string name]
        {
            get
            {
                if (_headers == null || string.IsNullOrEmpty(name))
                {
                    return null;
                }
                return _headers.TryGetValue(name, out var value) ? value.ToString() : null;
            }
        }
    }

    /// <summary>
    /// Jellyfin 12 accepts <c>ApiKey</c> and rejects the legacy <c>api_key</c> query name once legacy authorization is off.
    /// Core still writes <c>api_key</c>, so the Jellyfin host rewrites those URLs on the way out.
    /// </summary>
    public static class JellyfinApiKey
    {
        public static string Rewrite(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            return text.Replace("api_key=", "ApiKey=", StringComparison.OrdinalIgnoreCase)
                .Replace("api_key%3D", "ApiKey%3D", StringComparison.OrdinalIgnoreCase)
                .Replace("api_key%3d", "ApiKey%3d", StringComparison.OrdinalIgnoreCase);
        }
    }
}
