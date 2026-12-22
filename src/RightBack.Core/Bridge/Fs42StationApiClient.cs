using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RightBack.Core.Bridge
{
    /// <summary>v1.8.0: Options for pushing station configs to FieldStation42's Station Configuration API (:4242).</summary>
    public sealed class Fs42ApiPushOptions
    {
        public const int DefaultTimeoutSeconds = 10;
        public const string ModeStreaming = "streaming";
        public const string ModeStandard = "standard";

        /// <summary>Base URL of FieldStation42's Station API, e.g. "http://localhost:4242".</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Optional API key sent in the X-API-Key request header. Never logged or included in responses.</summary>
        public string ApiKey { get; set; } = string.Empty;

        /// <summary>Station export mode: "streaming" (default) or "standard".</summary>
        public string StationMode { get; set; } = ModeStreaming;

        /// <summary>When true (default), previews what would be pushed without making any HTTP writes.</summary>
        public bool DryRun { get; set; } = true;

        private int _timeoutSeconds = DefaultTimeoutSeconds;

        public int TimeoutSeconds
        {
            get { return _timeoutSeconds; }
            set { _timeoutSeconds = Math.Max(2, Math.Min(60, value <= 0 ? DefaultTimeoutSeconds : value)); }
        }
    }

    /// <summary>Outcome of pushing one station to FieldStation42's Station API.</summary>
    public sealed class Fs42ApiStationPushItem
    {
        public string ChannelId { get; set; }
        public string NetworkName { get; set; }
        public int ChannelNumber { get; set; }
        public string NetworkType { get; set; }
        public string Method { get; set; }
        public string TargetUrl { get; set; }
        public string Status { get; set; }
        public int HttpStatusCode { get; set; }
        public string Message { get; set; }
    }

    /// <summary>Summary of a FieldStation42 Station API push (or dry-run preview).</summary>
    public sealed class Fs42ApiPushResult
    {
        public bool Success { get; set; }
        public bool DryRun { get; set; }
        public bool Reachable { get; set; }
        public bool ApiKeyConfigured { get; set; }
        public string BaseUrl { get; set; } = string.Empty;
        public string StationMode { get; set; } = Fs42ApiPushOptions.ModeStreaming;
        public int Created { get; set; }
        public int Updated { get; set; }
        public int Planned { get; set; }
        public int Failed { get; set; }
        public string Error { get; set; }
        public List<Fs42ApiStationPushItem> Items { get; set; } = new List<Fs42ApiStationPushItem>();

        public string ToJson()
        {
            var root = new Fs42Json.Obj();
            root.Add("success", Success);
            root.Add("dryRun", DryRun);
            root.Add("reachable", Reachable);
            root.Add("apiKeyConfigured", ApiKeyConfigured);
            root.Add("baseUrl", BaseUrl ?? string.Empty);
            root.Add("stationMode", StationMode ?? string.Empty);
            root.Add("created", Created);
            root.Add("updated", Updated);
            root.Add("planned", Planned);
            root.Add("failed", Failed);
            if (!string.IsNullOrEmpty(Error))
            {
                root.Add("error", Error);
            }
            var list = new List<object>();
            foreach (var it in Items)
            {
                var o = new Fs42Json.Obj();
                o.Add("channelId", it.ChannelId ?? string.Empty);
                o.Add("networkName", it.NetworkName ?? string.Empty);
                o.Add("channelNumber", it.ChannelNumber);
                o.Add("networkType", it.NetworkType ?? string.Empty);
                o.Add("method", it.Method ?? string.Empty);
                o.Add("targetUrl", it.TargetUrl ?? string.Empty);
                o.Add("status", it.Status ?? string.Empty);
                if (it.HttpStatusCode > 0) o.Add("httpStatusCode", it.HttpStatusCode);
                if (!string.IsNullOrEmpty(it.Message)) o.Add("message", it.Message);
                list.Add(o);
            }
            root.Add("items", list);
            return Fs42Json.Write(root);
        }
    }

    /// <summary>
    /// v1.8.0: Pure-Core client for FieldStation42's Station Configuration API (:4242, /stations, X-API-Key header).
    /// Handles offline/unreachable servers and auth errors gracefully without ever exposing the API key.
    /// </summary>
    public sealed class Fs42StationApiClient
    {
        public const string ApiKeyHeaderName = "X-API-Key";
        private static readonly Regex NetworkNameRegex = new Regex("\"network_name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

        private readonly HttpMessageHandler _handler;

        public Fs42StationApiClient(HttpMessageHandler handler = null)
        {
            _handler = handler;
        }

        public static string NormalizeBaseUrl(string baseUrl)
        {
            var trimmed = (baseUrl ?? string.Empty).Trim();
            while (trimmed.EndsWith("/", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(0, trimmed.Length - 1);
            }
            if (trimmed.Length == 0)
            {
                return string.Empty;
            }
            Uri uri;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return string.Empty;
            }
            return trimmed;
        }

        public static string BuildStationsUrl(string baseUrl, string networkName = null)
        {
            var normalized = NormalizeBaseUrl(baseUrl);
            if (normalized.Length == 0)
            {
                return string.Empty;
            }
            if (string.IsNullOrWhiteSpace(networkName))
            {
                return normalized + "/stations";
            }
            return normalized + "/stations/" + Uri.EscapeDataString(networkName.Trim());
        }

        public static HttpRequestMessage BuildRequest(HttpMethod method, string url, string apiKey, string jsonBody = null)
        {
            var req = new HttpRequestMessage(method, url);
            req.Headers.TryAddWithoutValidation("Accept", "application/json");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.TryAddWithoutValidation(ApiKeyHeaderName, apiKey.Trim());
            }
            if (jsonBody != null)
            {
                req.Content = new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json");
            }
            return req;
        }

        /// <summary>Extracts existing network_name values from GET /stations JSON without needing an external JSON parser.</summary>
        public static HashSet<string> ParseExistingNetworkNames(string json)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(json))
            {
                return names;
            }
            foreach (Match m in NetworkNameRegex.Matches(json))
            {
                if (m.Success && m.Groups.Count > 1)
                {
                    var val = Regex.Unescape(m.Groups[1].Value).Trim();
                    if (val.Length > 0) names.Add(val);
                }
            }
            return names;
        }

        public async Task<Fs42ApiPushResult> PushStationsAsync(Fs42ExportBundle bundle, Fs42ApiPushOptions options, CancellationToken ct = default)
        {
            options = options ?? new Fs42ApiPushOptions();
            var baseUrl = NormalizeBaseUrl(options.BaseUrl);
            var result = new Fs42ApiPushResult
            {
                DryRun = options.DryRun,
                ApiKeyConfigured = !string.IsNullOrWhiteSpace(options.ApiKey),
                BaseUrl = baseUrl,
                StationMode = string.Equals(options.StationMode, Fs42ApiPushOptions.ModeStandard, StringComparison.OrdinalIgnoreCase)
                    ? Fs42ApiPushOptions.ModeStandard
                    : Fs42ApiPushOptions.ModeStreaming
            };

            if (baseUrl.Length == 0)
            {
                result.Success = false;
                result.Error = "Fs42ApiBaseUrl is blank or invalid. Set a valid http:// or https:// URL (for example http://localhost:4242).";
                return result;
            }
            if (bundle == null || bundle.Stations == null || bundle.Stations.Count == 0)
            {
                result.Success = true;
                result.Reachable = options.DryRun;
                return result;
            }

            if (options.DryRun)
            {
                foreach (var s in bundle.Stations)
                {
                    result.Items.Add(new Fs42ApiStationPushItem
                    {
                        ChannelId = s.ChannelId,
                        NetworkName = s.ChannelName,
                        ChannelNumber = s.ChannelNumber,
                        NetworkType = result.StationMode,
                        Method = "POST/PUT",
                        TargetUrl = BuildStationsUrl(baseUrl, s.ChannelName),
                        Status = "planned",
                        Message = "Dry run: would push " + result.StationMode + " station to FieldStation42 Station API."
                    });
                    result.Planned++;
                }
                result.Success = true;
                return result;
            }

            using (var client = _handler != null ? new HttpClient(_handler, disposeHandler: false) : new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);

                // 1. Discover existing stations via GET /stations
                HashSet<string> existing;
                try
                {
                    using (var listReq = BuildRequest(HttpMethod.Get, BuildStationsUrl(baseUrl), options.ApiKey))
                    using (var listResp = await client.SendAsync(listReq, ct).ConfigureAwait(false))
                    {
                        if (listResp.StatusCode == HttpStatusCode.Unauthorized || listResp.StatusCode == HttpStatusCode.Forbidden)
                        {
                            result.Reachable = true;
                            result.Success = false;
                            result.Error = "FieldStation42 Station API rejected authentication (HTTP " + (int)listResp.StatusCode + "). Check Fs42ApiKey.";
                            return result;
                        }
                        if (!listResp.IsSuccessStatusCode)
                        {
                            result.Reachable = true;
                            result.Success = false;
                            result.Error = "FieldStation42 Station API GET /stations returned HTTP " + (int)listResp.StatusCode + ".";
                            return result;
                        }
                        var body = await listResp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        existing = ParseExistingNetworkNames(body);
                        result.Reachable = true;
                    }
                }
                catch (OperationCanceledException)
                {
                    result.Reachable = false;
                    result.Success = false;
                    result.Error = "Timed out connecting to FieldStation42 Station API at " + baseUrl + ".";
                    return result;
                }
                catch (Exception ex)
                {
                    result.Reachable = false;
                    result.Success = false;
                    result.Error = "FieldStation42 Station API unreachable at " + baseUrl + ": " + ex.Message;
                    return result;
                }

                // 2. Push each station (PUT if exists, POST if new)
                foreach (var s in bundle.Stations)
                {
                    bool exists = existing.Contains(s.ChannelName ?? string.Empty);
                    var method = exists ? HttpMethod.Put : HttpMethod.Post;
                    var url = exists ? BuildStationsUrl(baseUrl, s.ChannelName) : BuildStationsUrl(baseUrl);
                    var item = new Fs42ApiStationPushItem
                    {
                        ChannelId = s.ChannelId,
                        NetworkName = s.ChannelName,
                        ChannelNumber = s.ChannelNumber,
                        NetworkType = result.StationMode,
                        Method = method.Method,
                        TargetUrl = url
                    };

                    try
                    {
                        using (var req = BuildRequest(method, url, options.ApiKey, s.Json))
                        using (var resp = await client.SendAsync(req, ct).ConfigureAwait(false))
                        {
                            item.HttpStatusCode = (int)resp.StatusCode;
                            if (resp.IsSuccessStatusCode)
                            {
                                item.Status = exists ? "updated" : "created";
                                item.Message = exists ? "Updated existing station." : "Created new station.";
                                if (exists) result.Updated++; else result.Created++;
                            }
                            else
                            {
                                var errBody = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                                item.Status = "failed";
                                item.Message = "HTTP " + item.HttpStatusCode + (string.IsNullOrWhiteSpace(errBody) ? "" : ": " + Truncate(errBody, 200));
                                result.Failed++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        item.Status = "failed";
                        item.Message = ex.Message;
                        result.Failed++;
                    }
                    result.Items.Add(item);
                }

                result.Success = result.Failed == 0;
                return result;
            }
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var clean = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return clean.Length <= max ? clean : clean.Substring(0, max) + "...";
        }
    }
}
