using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RightBack.Core.LiveTv
{
    public enum StreamHealthStatus
    {
        Unknown = 0,
        Online = 1,
        Offline = 2
    }

    public sealed class StreamProbeResult
    {
        public bool IsOnline { get; set; }
        public int StatusCode { get; set; }
        public string Error { get; set; }
        public bool IsHlsPlaylist { get; set; }
        public int LatencyMs { get; set; }

        /// <summary>True when the host answered HTTP 429 (Too Many Requests): inconclusive, not a failure.</summary>
        public bool IsRateLimited { get; set; }

        /// <summary>Parsed Retry-After header from a 429 response, when present.</summary>
        public TimeSpan? RetryAfter { get; set; }
    }

    public interface IStreamHealthProber
    {
        Task<StreamProbeResult> ProbeAsync(string streamUrl, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Lightweight HTTP stream prober: issues HTTP HEAD first, falling back to a short
    /// prefix GET (up to 2 KB) when HEAD is rejected (400/403/405/501) or when checking
    /// an HLS playlist (.m3u8/.m3u) for #EXTM3U validity.
    /// </summary>
    public sealed class HttpStreamHealthProber : IStreamHealthProber
    {
        private static readonly HttpClient SharedClient = CreateClient();
        private readonly HttpClient _client;
        private readonly TimeSpan _timeout;

        public HttpStreamHealthProber(TimeSpan? timeout = null, HttpClient httpClient = null)
        {
            _timeout = timeout.HasValue && timeout.Value > TimeSpan.Zero ? timeout.Value : TimeSpan.FromSeconds(8);
            _client = httpClient ?? SharedClient;
        }

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "RightBack/1.1");
            return client;
        }

        public async Task<StreamProbeResult> ProbeAsync(string streamUrl, CancellationToken cancellationToken)
        {
            var sw = Stopwatch.StartNew();
            if (!M3uProxySource.IsSafeHttpUrl(streamUrl))
            {
                return new StreamProbeResult
                {
                    IsOnline = false,
                    StatusCode = 0,
                    Error = "Invalid stream URL.",
                    LatencyMs = (int)sw.ElapsedMilliseconds
                };
            }

            string trimmedUrl = streamUrl.Trim();
            bool looksLikeHls = LooksLikeHlsUrl(trimmedUrl);

            using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                linkedCts.CancelAfter(_timeout);
                try
                {
                    // Try HEAD first when not explicitly checking an HLS playlist body.
                    if (!looksLikeHls)
                    {
                        using (var headReq = new HttpRequestMessage(HttpMethod.Head, trimmedUrl))
                        using (var headResp = await _client.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token).ConfigureAwait(false))
                        {
                            int code = (int)headResp.StatusCode;
                            if (code == 429)
                            {
                                return RateLimited(code, headResp, sw);
                            }
                            if (code >= 200 && code < 300)
                            {
                                return new StreamProbeResult
                                {
                                    IsOnline = true,
                                    StatusCode = code,
                                    IsHlsPlaylist = IsHlsContentType(headResp.Content?.Headers?.ContentType?.MediaType),
                                    LatencyMs = (int)sw.ElapsedMilliseconds
                                };
                            }
                            if (code != 400 && code != 403 && code != 405 && code != 501)
                            {
                                return new StreamProbeResult
                                {
                                    IsOnline = false,
                                    StatusCode = code,
                                    Error = "HTTP " + code,
                                    LatencyMs = (int)sw.ElapsedMilliseconds
                                };
                            }
                        }
                    }

                    // Short prefix GET (reads at most 2 KB, never downloads full media stream).
                    using (var getReq = new HttpRequestMessage(HttpMethod.Get, trimmedUrl))
                    {
                        if (!looksLikeHls)
                        {
                            getReq.Headers.TryAddWithoutValidation("Range", "bytes=0-2047");
                        }
                        using (var getResp = await _client.SendAsync(getReq, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token).ConfigureAwait(false))
                        {
                            int code = (int)getResp.StatusCode;
                            if (code == 429)
                            {
                                return RateLimited(code, getResp, sw);
                            }
                            if (code < 200 || code >= 300)
                            {
                                return new StreamProbeResult
                                {
                                    IsOnline = false,
                                    StatusCode = code,
                                    Error = "HTTP " + code,
                                    LatencyMs = (int)sw.ElapsedMilliseconds
                                };
                            }

                            string mediaType = getResp.Content?.Headers?.ContentType?.MediaType ?? string.Empty;
                            bool hlsHeader = looksLikeHls || IsHlsContentType(mediaType);
                            string prefix = await ReadPrefixAsync(getResp.Content, 2048, linkedCts.Token).ConfigureAwait(false);
                            if (hlsHeader)
                            {
                                bool validHls = prefix.IndexOf("#EXTM3U", StringComparison.OrdinalIgnoreCase) >= 0
                                    || prefix.IndexOf("#EXT-X-", StringComparison.OrdinalIgnoreCase) >= 0;
                                if (!validHls)
                                {
                                    return new StreamProbeResult
                                    {
                                        IsOnline = false,
                                        StatusCode = code,
                                        IsHlsPlaylist = false,
                                        Error = "HLS response missing #EXTM3U header.",
                                        LatencyMs = (int)sw.ElapsedMilliseconds
                                    };
                                }
                                return new StreamProbeResult
                                {
                                    IsOnline = true,
                                    StatusCode = code,
                                    IsHlsPlaylist = true,
                                    LatencyMs = (int)sw.ElapsedMilliseconds
                                };
                            }

                            return new StreamProbeResult
                            {
                                IsOnline = true,
                                StatusCode = code,
                                IsHlsPlaylist = false,
                                LatencyMs = (int)sw.ElapsedMilliseconds
                            };
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    return new StreamProbeResult
                    {
                        IsOnline = false,
                        StatusCode = 0,
                        Error = "Timed out after " + (int)_timeout.TotalSeconds + "s.",
                        LatencyMs = (int)sw.ElapsedMilliseconds
                    };
                }
                catch (Exception ex)
                {
                    return new StreamProbeResult
                    {
                        IsOnline = false,
                        StatusCode = 0,
                        Error = ex.Message,
                        LatencyMs = (int)sw.ElapsedMilliseconds
                    };
                }
            }
        }

        private static TimeSpan? ParseRetryAfter(HttpResponseMessage resp)
        {
            try
            {
                var ra = resp?.Headers?.RetryAfter;
                if (ra == null) return null;
                if (ra.Delta.HasValue) return ra.Delta.Value;
                if (ra.Date.HasValue)
                {
                    var d = ra.Date.Value.UtcDateTime - DateTime.UtcNow;
                    return d > TimeSpan.Zero ? d : TimeSpan.Zero;
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        private static StreamProbeResult RateLimited(int code, HttpResponseMessage resp, Stopwatch sw)
        {
            return new StreamProbeResult
            {
                IsOnline = false,
                IsRateLimited = true,
                StatusCode = code,
                Error = StreamHealthTracker.RateLimitedReason,
                RetryAfter = ParseRetryAfter(resp),
                LatencyMs = (int)sw.ElapsedMilliseconds
            };
        }

        private static bool LooksLikeHlsUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return false;
            }
            string path = uri.AbsolutePath ?? string.Empty;
            return path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHlsContentType(string mediaType)
        {
            if (string.IsNullOrEmpty(mediaType)) return false;
            return mediaType.IndexOf("mpegurl", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static async Task<string> ReadPrefixAsync(HttpContent content, int maxBytes, CancellationToken ct)
        {
            if (content == null) return string.Empty;
            using (var stream = await content.ReadAsStreamAsync().ConfigureAwait(false))
            {
                var buffer = new byte[maxBytes];
                int total = 0;
                while (total < maxBytes)
                {
                    int read = await stream.ReadAsync(buffer, total, maxBytes - total, ct).ConfigureAwait(false);
                    if (read <= 0) break;
                    total += read;
                    if (total >= 256) break;
                }
                return System.Text.Encoding.UTF8.GetString(buffer, 0, total);
            }
        }
    }

    [DataContract]
    public sealed class StreamHealthRecord
    {
        [DataMember(Name = "sourceId", Order = 0)]
        public string SourceId { get; set; }

        [DataMember(Name = "streamUrl", Order = 1)]
        public string StreamUrl { get; set; }

        [DataMember(Name = "channelName", Order = 2, EmitDefaultValue = false)]
        public string ChannelName { get; set; }

        /// <summary>tvg-id from the M3U entry; part of the stable health key when present (v1.1.2+).</summary>
        [DataMember(Name = "tvgId", Order = 9, EmitDefaultValue = false)]
        public string TvgId { get; set; }

        [DataMember(Name = "status", Order = 3)]
        public string StatusName { get; set; } = StreamHealthStatus.Unknown.ToString();

        [DataMember(Name = "consecutiveFailures", Order = 4)]
        public int ConsecutiveFailures { get; set; }

        [DataMember(Name = "lastCheckedUtc", Order = 5, EmitDefaultValue = false)]
        public string LastCheckedUtcIso { get; set; }

        [DataMember(Name = "lastOnlineUtc", Order = 6, EmitDefaultValue = false)]
        public string LastOnlineUtcIso { get; set; }

        [DataMember(Name = "lastStatusCode", Order = 7, EmitDefaultValue = false)]
        public int LastStatusCode { get; set; }

        [DataMember(Name = "lastError", Order = 8, EmitDefaultValue = false)]
        public string LastError { get; set; }

        [IgnoreDataMember]
        public StreamHealthStatus Status
        {
            get
            {
                StreamHealthStatus parsed;
                if (!string.IsNullOrEmpty(StatusName) && Enum.TryParse(StatusName, true, out parsed))
                {
                    return parsed;
                }
                return StreamHealthStatus.Unknown;
            }
            set { StatusName = value.ToString(); }
        }

        [IgnoreDataMember]
        public DateTime? LastCheckedUtc
        {
            get { return ParseIso(LastCheckedUtcIso); }
            set { LastCheckedUtcIso = FormatIso(value); }
        }

        [IgnoreDataMember]
        public DateTime? LastOnlineUtc
        {
            get { return ParseIso(LastOnlineUtcIso); }
            set { LastOnlineUtcIso = FormatIso(value); }
        }

        public StreamHealthRecord Clone()
        {
            return new StreamHealthRecord
            {
                SourceId = SourceId,
                StreamUrl = StreamUrl,
                ChannelName = ChannelName,
                TvgId = TvgId,
                StatusName = StatusName,
                ConsecutiveFailures = ConsecutiveFailures,
                LastCheckedUtcIso = LastCheckedUtcIso,
                LastOnlineUtcIso = LastOnlineUtcIso,
                LastStatusCode = LastStatusCode,
                LastError = LastError
            };
        }

        private static string FormatIso(DateTime? dt)
        {
            if (!dt.HasValue) return null;
            var u = dt.Value.Kind == DateTimeKind.Local ? dt.Value.ToUniversalTime() : DateTime.SpecifyKind(dt.Value, DateTimeKind.Utc);
            return u.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        }

        private static DateTime? ParseIso(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            DateTime dt;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt))
            {
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            }
            return null;
        }
    }

    public sealed class StreamCheckTarget
    {
        public string SourceId { get; set; }
        public string ChannelName { get; set; }
        public string StreamUrl { get; set; }
        public string TvgId { get; set; }
    }

    public sealed class StreamHealthSourceSummary
    {
        public string SourceId { get; set; }
        public int Total { get; set; }
        public int Online { get; set; }
        public int Offline { get; set; }
        public int Unknown { get; set; }
        public DateTime? LastCheckedUtc { get; set; }
    }

    public sealed class StreamHealthRunSummary
    {
        public int TotalChecked { get; set; }
        public int Online { get; set; }
        public int Offline { get; set; }
        public int Unknown { get; set; }
        public int NewlyOffline { get; set; }
        public int NewlyRecovered { get; set; }
        /// <summary>Streams whose probe was answered with HTTP 429 (counted in their preserved status).</summary>
        public int RateLimited { get; set; }
        public long DurationMs { get; set; }
    }

    /// <summary>
    /// Thread-safe tracker for per-stream health status with a configurable consecutive-failure
    /// threshold so brief network hiccups don't hide working channels, and immediate recovery
    /// when a stream comes back online.
    /// </summary>
    /// <summary>
    /// Thread-safe tracker for per-stream health status with a configurable consecutive-failure
    /// threshold so brief network hiccups don't hide working channels, and immediate recovery
    /// when a stream comes back online.
    ///
    /// v1.1.2: records are keyed by a stable channel key (sourceId + tvg-id, else sourceId + channel
    /// name, else sourceId + URL without query string) so sources that rotate query-string tokens
    /// (Local Now, TCL TV+) no longer create duplicate records. HTTP 429 responses are treated as
    /// rate-limited (inconclusive) and never count as failures, and probes are throttled per host.
    /// </summary>
    public sealed class StreamHealthTracker
    {
        public const int DefaultFailureThreshold = 2;
        public const int DefaultMaxConcurrency = 4;
        public const int DefaultPerHostConcurrency = 2;
        public const string RateLimitedReason = "HTTP 429 (rate-limited)";

        private static readonly TimeSpan DefaultRateLimitCooldown = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan MaxRateLimitCooldown = TimeSpan.FromSeconds(10);
        private const int MaxRateLimitRetries = 1;

        private readonly object _sync = new object();
        private readonly Dictionary<string, StreamHealthRecord> _records = new Dictionary<string, StreamHealthRecord>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Maximum simultaneous probes against a single hostname (default 2).</summary>
        public int PerHostMaxConcurrency { get; set; } = DefaultPerHostConcurrency;

        /// <summary>Cooldown applied to a host after it returns HTTP 429 without a usable Retry-After (default 3s).</summary>
        public TimeSpan RateLimitCooldown { get; set; } = DefaultRateLimitCooldown;

        public static string NormalizeUrlKey(string streamUrl)
        {
            return (streamUrl ?? string.Empty).Trim();
        }

        /// <summary>Returns the URL without its query string or fragment.</summary>
        public static string StripQuery(string streamUrl)
        {
            string u = (streamUrl ?? string.Empty).Trim();
            int cut = u.IndexOfAny(new[] { '?', '#' });
            return cut >= 0 ? u.Substring(0, cut) : u;
        }

        private static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var sb = new StringBuilder(name.Length);
            bool space = false;
            foreach (char c in name.Trim())
            {
                if (char.IsWhiteSpace(c))
                {
                    space = true;
                    continue;
                }
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Stable health key: "sourceId|tvgId" when tvg-id is present, otherwise "sourceId|normalized channel name",
        /// otherwise "sourceId|url-without-query". Case-insensitive.
        /// </summary>
        public static string BuildStableKey(string sourceId, string tvgId, string channelName, string streamUrl)
        {
            string sid = (sourceId ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(tvgId))
            {
                return sid + "|" + tvgId.Trim();
            }
            string name = NormalizeName(channelName);
            if (name.Length > 0)
            {
                return sid + "|" + name;
            }
            return sid + "|" + StripQuery(streamUrl);
        }

        public static string BuildStableKey(StreamCheckTarget t)
        {
            return t == null ? string.Empty : BuildStableKey(t.SourceId, t.TvgId, t.ChannelName, t.StreamUrl);
        }

        private static string KeyOf(StreamHealthRecord r)
        {
            return BuildStableKey(r.SourceId, r.TvgId, r.ChannelName, r.StreamUrl);
        }

        /// <summary>Finds a record for a probe target, adopting a legacy name-keyed record when tvg-id is now known. Caller holds _sync.</summary>
        private StreamHealthRecord FindForTargetLocked(string sourceId, string tvgId, string channelName, string streamUrl, bool adopt)
        {
            string key = BuildStableKey(sourceId, tvgId, channelName, streamUrl);
            StreamHealthRecord rec;
            if (_records.TryGetValue(key, out rec))
            {
                return rec;
            }
            if (!string.IsNullOrWhiteSpace(tvgId) && NormalizeName(channelName).Length > 0)
            {
                // Legacy (v1.1.0/v1.1.1) records loaded without tvg-id were migrated under the name key.
                string nameKey = BuildStableKey(sourceId, null, channelName, streamUrl);
                if (_records.TryGetValue(nameKey, out rec) && string.IsNullOrWhiteSpace(rec.TvgId))
                {
                    if (adopt)
                    {
                        _records.Remove(nameKey);
                        rec.TvgId = tvgId.Trim();
                        _records[key] = rec;
                    }
                    return rec;
                }
            }
            return null;
        }

        /// <summary>URL-only lookup kept for backward compatibility: matches the stored latest StreamUrl, then the URL without query.</summary>
        private StreamHealthRecord FindByUrlLocked(string streamUrl)
        {
            string url = NormalizeUrlKey(streamUrl);
            if (url.Length == 0) return null;
            StreamHealthRecord direct;
            if (_records.TryGetValue(url, out direct)) return direct;
            StreamHealthRecord best = null;
            foreach (var r in _records.Values)
            {
                if (string.Equals(NormalizeUrlKey(r.StreamUrl), url, StringComparison.OrdinalIgnoreCase))
                {
                    if (best == null || IsNewer(r, best)) best = r;
                }
            }
            if (best != null) return best;
            string bare = StripQuery(url);
            foreach (var r in _records.Values)
            {
                if (string.Equals(StripQuery(r.StreamUrl), bare, StringComparison.OrdinalIgnoreCase))
                {
                    if (best == null || IsNewer(r, best)) best = r;
                }
            }
            return best;
        }

        private static bool IsNewer(StreamHealthRecord a, StreamHealthRecord b)
        {
            DateTime ta = a.LastCheckedUtc ?? DateTime.MinValue;
            DateTime tb = b.LastCheckedUtc ?? DateTime.MinValue;
            return ta > tb;
        }

        public StreamHealthRecord RecordProbeResult(
            string sourceId,
            string streamUrl,
            string channelName,
            StreamProbeResult probe,
            int failureThreshold = DefaultFailureThreshold,
            DateTime? utcNow = null)
        {
            return RecordProbeResult(sourceId, streamUrl, channelName, null, probe, failureThreshold, utcNow);
        }

        public StreamHealthRecord RecordProbeResult(
            string sourceId,
            string streamUrl,
            string channelName,
            string tvgId,
            StreamProbeResult probe,
            int failureThreshold = DefaultFailureThreshold,
            DateTime? utcNow = null)
        {
            string url = NormalizeUrlKey(streamUrl);
            if (string.IsNullOrEmpty(url))
            {
                return null;
            }
            string key = BuildStableKey(sourceId, tvgId, channelName, url);
            int threshold = Math.Max(1, failureThreshold);
            DateTime now = utcNow ?? DateTime.UtcNow;
            probe = probe ?? new StreamProbeResult { IsOnline = false, Error = "No probe result." };
            bool rateLimited = probe.IsRateLimited || probe.StatusCode == 429;

            lock (_sync)
            {
                var rec = FindForTargetLocked(sourceId, tvgId, channelName, url, adopt: true);
                if (rec == null)
                {
                    rec = new StreamHealthRecord
                    {
                        SourceId = sourceId,
                        StreamUrl = url,
                        ChannelName = channelName,
                        TvgId = string.IsNullOrWhiteSpace(tvgId) ? null : tvgId.Trim(),
                        Status = StreamHealthStatus.Unknown
                    };
                    _records[key] = rec;
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(sourceId)) rec.SourceId = sourceId;
                    if (!string.IsNullOrWhiteSpace(channelName)) rec.ChannelName = channelName;
                    if (!string.IsNullOrWhiteSpace(tvgId)) rec.TvgId = tvgId.Trim();
                    // Latest URL is stored for display/debugging and updated in place when tokens rotate.
                    rec.StreamUrl = url;
                    // Make sure the record lives under its stable key (e.g. adopted or re-keyed records).
                    string currentKey = FindKeyLocked(rec);
                    if (currentKey != null && !string.Equals(currentKey, key, StringComparison.OrdinalIgnoreCase))
                    {
                        _records.Remove(currentKey);
                    }
                    _records[key] = rec;
                }

                rec.LastCheckedUtc = now;
                rec.LastStatusCode = probe.StatusCode;

                if (rateLimited)
                {
                    // Inconclusive: never increment failures, never mark Offline. Preserve prior status.
                    rec.LastError = RateLimitedReason;
                }
                else if (probe.IsOnline)
                {
                    rec.Status = StreamHealthStatus.Online;
                    rec.ConsecutiveFailures = 0;
                    rec.LastOnlineUtc = now;
                    rec.LastError = null;
                }
                else
                {
                    rec.ConsecutiveFailures++;
                    rec.LastError = string.IsNullOrWhiteSpace(probe.Error)
                        ? (probe.StatusCode > 0 ? "HTTP " + probe.StatusCode : "Probe failed.")
                        : probe.Error;
                    if (rec.ConsecutiveFailures >= threshold)
                    {
                        rec.Status = StreamHealthStatus.Offline;
                    }
                }

                return rec.Clone();
            }
        }

        private string FindKeyLocked(StreamHealthRecord rec)
        {
            foreach (var kvp in _records)
            {
                if (ReferenceEquals(kvp.Value, rec)) return kvp.Key;
            }
            return null;
        }

        private static string HostOf(string url)
        {
            Uri uri;
            if (Uri.TryCreate((url ?? string.Empty).Trim(), UriKind.Absolute, out uri) && !string.IsNullOrEmpty(uri.Host))
            {
                return uri.Host.ToLowerInvariant() + (uri.IsDefaultPort ? string.Empty : ":" + uri.Port.ToString(CultureInfo.InvariantCulture));
            }
            return string.Empty;
        }

        private sealed class HostState
        {
            public SemaphoreSlim Gate;
            public DateTime CooldownUntilUtc = DateTime.MinValue;
        }

        public async Task<StreamHealthRunSummary> CheckStreamsAsync(
            IEnumerable<StreamCheckTarget> targets,
            IStreamHealthProber prober,
            int failureThreshold = DefaultFailureThreshold,
            int maxConcurrency = DefaultMaxConcurrency,
            IProgress<double> progress = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (prober == null) throw new ArgumentNullException(nameof(prober));
            var sw = Stopwatch.StartNew();
            var list = new List<StreamCheckTarget>();
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (targets != null)
            {
                foreach (var t in targets)
                {
                    if (t == null || string.IsNullOrWhiteSpace(t.StreamUrl)) continue;
                    string url = NormalizeUrlKey(t.StreamUrl);
                    string key = BuildStableKey(t);
                    bool newUrl = seenUrls.Add(url);
                    bool newKey = seenKeys.Add(key);
                    if (newUrl && newKey)
                    {
                        list.Add(t);
                    }
                }
            }

            var summary = new StreamHealthRunSummary();
            if (list.Count == 0)
            {
                progress?.Report(100);
                summary.DurationMs = sw.ElapsedMilliseconds;
                return summary;
            }

            int concurrency = Math.Max(1, Math.Min(16, maxConcurrency));
            int perHost = Math.Max(1, Math.Min(concurrency, PerHostMaxConcurrency));
            int threshold = Math.Max(1, failureThreshold);
            int completed = 0;
            int newlyOffline = 0;
            int newlyRecovered = 0;
            int online = 0;
            int offline = 0;
            int unknown = 0;
            int rateLimited = 0;

            var hosts = new Dictionary<string, HostState>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in list)
            {
                string h = HostOf(t.StreamUrl);
                if (!hosts.ContainsKey(h))
                {
                    hosts[h] = new HostState { Gate = new SemaphoreSlim(perHost, perHost) };
                }
            }

            // Interleave hosts round-robin so one large host (e.g. 700+ Plex streams) doesn't
            // monopolize the global slots while other hosts wait.
            var queues = new Dictionary<string, Queue<StreamCheckTarget>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var t in list)
            {
                string h = HostOf(t.StreamUrl);
                Queue<StreamCheckTarget> q;
                if (!queues.TryGetValue(h, out q))
                {
                    q = new Queue<StreamCheckTarget>();
                    queues[h] = q;
                    order.Add(h);
                }
                q.Enqueue(t);
            }
            var scheduled = new List<StreamCheckTarget>(list.Count);
            bool any = true;
            while (any)
            {
                any = false;
                foreach (var h in order)
                {
                    var q = queues[h];
                    if (q.Count > 0)
                    {
                        scheduled.Add(q.Dequeue());
                        any = true;
                    }
                }
            }

            using (var gate = new SemaphoreSlim(concurrency, concurrency))
            {
                var tasks = new List<Task>(scheduled.Count);
                foreach (var target in scheduled)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var current = target;
                    var hostState = hosts[HostOf(current.StreamUrl)];
                    tasks.Add(Task.Run(async () =>
                    {
                        bool hostHeld = false;
                        bool globalHeld = false;
                        try
                        {
                            // Per-host slot first, so a busy host never ties up global slots.
                            await hostState.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                            hostHeld = true;

                            var prevStatus = GetStatus(current.SourceId, current.TvgId, current.ChannelName, current.StreamUrl);
                            StreamProbeResult probe = null;
                            for (int attempt = 0; attempt <= MaxRateLimitRetries; attempt++)
                            {
                                await WaitForHostCooldownAsync(hostState, cancellationToken).ConfigureAwait(false);
                                if (!globalHeld)
                                {
                                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                                    globalHeld = true;
                                }
                                probe = await prober.ProbeAsync(current.StreamUrl, cancellationToken).ConfigureAwait(false);
                                bool limited = probe != null && (probe.IsRateLimited || probe.StatusCode == 429);
                                if (!limited)
                                {
                                    break;
                                }
                                ApplyHostCooldown(hostState, probe.RetryAfter);
                                if (globalHeld)
                                {
                                    globalHeld = false;
                                    gate.Release();
                                }
                            }

                            if (probe != null && (probe.IsRateLimited || probe.StatusCode == 429))
                            {
                                Interlocked.Increment(ref rateLimited);
                            }

                            var updated = RecordProbeResult(current.SourceId, current.StreamUrl, current.ChannelName, current.TvgId, probe, threshold);
                            if (updated != null)
                            {
                                if (updated.Status == StreamHealthStatus.Online)
                                {
                                    Interlocked.Increment(ref online);
                                    if (prevStatus == StreamHealthStatus.Offline)
                                    {
                                        Interlocked.Increment(ref newlyRecovered);
                                    }
                                }
                                else if (updated.Status == StreamHealthStatus.Offline)
                                {
                                    Interlocked.Increment(ref offline);
                                    if (prevStatus != StreamHealthStatus.Offline)
                                    {
                                        Interlocked.Increment(ref newlyOffline);
                                    }
                                }
                                else
                                {
                                    Interlocked.Increment(ref unknown);
                                }
                            }
                        }
                        finally
                        {
                            if (hostHeld) hostState.Gate.Release();
                            int done = Interlocked.Increment(ref completed);
                            progress?.Report((double)done * 100.0 / scheduled.Count);
                            if (globalHeld) gate.Release();
                        }
                    }, cancellationToken));
                }
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }

            foreach (var hs in hosts.Values)
            {
                hs.Gate.Dispose();
            }

            summary.TotalChecked = scheduled.Count;
            summary.Online = online;
            summary.Offline = offline;
            summary.Unknown = unknown;
            summary.NewlyOffline = newlyOffline;
            summary.NewlyRecovered = newlyRecovered;
            summary.RateLimited = rateLimited;
            summary.DurationMs = sw.ElapsedMilliseconds;
            return summary;
        }

        private async Task WaitForHostCooldownAsync(HostState host, CancellationToken ct)
        {
            while (true)
            {
                TimeSpan wait;
                lock (host)
                {
                    wait = host.CooldownUntilUtc - DateTime.UtcNow;
                }
                if (wait <= TimeSpan.Zero) return;
                await Task.Delay(wait, ct).ConfigureAwait(false);
            }
        }

        private void ApplyHostCooldown(HostState host, TimeSpan? retryAfter)
        {
            TimeSpan cooldown = RateLimitCooldown > TimeSpan.Zero ? RateLimitCooldown : DefaultRateLimitCooldown;
            if (retryAfter.HasValue && retryAfter.Value > TimeSpan.Zero && retryAfter.Value <= MaxRateLimitCooldown)
            {
                cooldown = retryAfter.Value;
            }
            if (cooldown > MaxRateLimitCooldown) cooldown = MaxRateLimitCooldown;
            lock (host)
            {
                var until = DateTime.UtcNow + cooldown;
                if (until > host.CooldownUntilUtc) host.CooldownUntilUtc = until;
            }
        }

        /// <summary>Looks up health by stable channel key (sourceId + tvg-id/name), adopting legacy name-keyed records.</summary>
        public StreamHealthStatus GetStatus(string sourceId, string tvgId, string channelName, string streamUrl)
        {
            lock (_sync)
            {
                var rec = FindForTargetLocked(sourceId, tvgId, channelName, streamUrl, adopt: false);
                if (rec == null && string.IsNullOrWhiteSpace(tvgId) && string.IsNullOrWhiteSpace(channelName))
                {
                    rec = FindByUrlLocked(streamUrl);
                }
                return rec != null ? rec.Status : StreamHealthStatus.Unknown;
            }
        }

        public bool IsOffline(string sourceId, string tvgId, string channelName, string streamUrl)
        {
            return GetStatus(sourceId, tvgId, channelName, streamUrl) == StreamHealthStatus.Offline;
        }

        public StreamHealthRecord GetRecord(string sourceId, string tvgId, string channelName, string streamUrl)
        {
            lock (_sync)
            {
                var rec = FindForTargetLocked(sourceId, tvgId, channelName, streamUrl, adopt: false);
                return rec != null ? rec.Clone() : null;
            }
        }

        /// <summary>Backward-compatible URL lookup: finds the record whose latest StreamUrl matches (or matches without query).</summary>
        public StreamHealthStatus GetStatus(string streamUrl)
        {
            if (string.IsNullOrEmpty(NormalizeUrlKey(streamUrl))) return StreamHealthStatus.Unknown;
            lock (_sync)
            {
                var rec = FindByUrlLocked(streamUrl);
                return rec != null ? rec.Status : StreamHealthStatus.Unknown;
            }
        }

        public bool IsOffline(string streamUrl)
        {
            return GetStatus(streamUrl) == StreamHealthStatus.Offline;
        }

        public StreamHealthRecord GetRecord(string streamUrl)
        {
            if (string.IsNullOrEmpty(NormalizeUrlKey(streamUrl))) return null;
            lock (_sync)
            {
                var rec = FindByUrlLocked(streamUrl);
                return rec != null ? rec.Clone() : null;
            }
        }

        public List<StreamHealthSourceSummary> GetAllSummaries()
        {
            var bySource = new Dictionary<string, StreamHealthSourceSummary>(StringComparer.OrdinalIgnoreCase);
            lock (_sync)
            {
                foreach (var rec in _records.Values)
                {
                    string sid = string.IsNullOrWhiteSpace(rec.SourceId) ? "unknown" : rec.SourceId;
                    StreamHealthSourceSummary s;
                    if (!bySource.TryGetValue(sid, out s))
                    {
                        s = new StreamHealthSourceSummary { SourceId = sid };
                        bySource[sid] = s;
                    }
                    s.Total++;
                    switch (rec.Status)
                    {
                        case StreamHealthStatus.Online: s.Online++; break;
                        case StreamHealthStatus.Offline: s.Offline++; break;
                        default: s.Unknown++; break;
                    }
                    if (rec.LastCheckedUtc.HasValue && (!s.LastCheckedUtc.HasValue || rec.LastCheckedUtc.Value > s.LastCheckedUtc.Value))
                    {
                        s.LastCheckedUtc = rec.LastCheckedUtc;
                    }
                }
            }
            var list = new List<StreamHealthSourceSummary>(bySource.Values);
            list.Sort((a, b) => string.Compare(a.SourceId, b.SourceId, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        public List<StreamHealthRecord> GetRecords(string sourceId = null, bool onlyOffline = false)
        {
            var list = new List<StreamHealthRecord>();
            lock (_sync)
            {
                foreach (var rec in _records.Values)
                {
                    if (!string.IsNullOrWhiteSpace(sourceId)
                        && !string.Equals(rec.SourceId, sourceId.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (onlyOffline && rec.Status != StreamHealthStatus.Offline)
                    {
                        continue;
                    }
                    list.Add(rec.Clone());
                }
            }
            list.Sort((a, b) => string.Compare(a.ChannelName ?? a.StreamUrl, b.ChannelName ?? b.StreamUrl, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        public List<StreamHealthRecord> SnapshotRecords()
        {
            var list = new List<StreamHealthRecord>();
            lock (_sync)
            {
                foreach (var rec in _records.Values)
                {
                    list.Add(rec.Clone());
                }
            }
            return list;
        }
        /// <summary>
        /// Loads persisted records and migrates them to stable channel keys. Legacy v1.1.0/v1.1.1 files were
        /// keyed by raw stream URL, so rotated-token duplicates (Local Now, TCL TV+) collapse into one record
        /// per channel, keeping the entry with the newest LastCheckedUtc.
        /// </summary>
        public void LoadRecords(IEnumerable<StreamHealthRecord> records)
        {
            if (records == null) return;
            lock (_sync)
            {
                _records.Clear();
                foreach (var rec in records)
                {
                    if (rec == null || string.IsNullOrWhiteSpace(rec.StreamUrl)) continue;
                    var clone = rec.Clone();
                    clone.StreamUrl = NormalizeUrlKey(clone.StreamUrl);
                    string key = KeyOf(clone);
                    StreamHealthRecord existing;
                    if (_records.TryGetValue(key, out existing) && !IsNewer(clone, existing))
                    {
                        continue;
                    }
                    _records[key] = clone;
                }
                MergeNameKeyedIntoTvgKeyedLocked();
            }
        }

        /// <summary>Merges records that only know a channel name into a same-source record with the same name that has a tvg-id.</summary>
        private void MergeNameKeyedIntoTvgKeyedLocked()
        {
            var tvgByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in _records)
            {
                var r = kvp.Value;
                if (!string.IsNullOrWhiteSpace(r.TvgId) && NormalizeName(r.ChannelName).Length > 0)
                {
                    tvgByName[BuildStableKey(r.SourceId, null, r.ChannelName, r.StreamUrl)] = kvp.Key;
                }
            }
            var toRemove = new List<string>();
            foreach (var kvp in _records)
            {
                var r = kvp.Value;
                if (!string.IsNullOrWhiteSpace(r.TvgId)) continue;
                string targetKey;
                if (tvgByName.TryGetValue(kvp.Key, out targetKey) && !string.Equals(targetKey, kvp.Key, StringComparison.OrdinalIgnoreCase))
                {
                    var target = _records[targetKey];
                    if (IsNewer(r, target))
                    {
                        // Keep newest data but retain the tvg-id identity.
                        string tvg = target.TvgId;
                        var replacement = r.Clone();
                        replacement.TvgId = tvg;
                        _records[targetKey] = replacement;
                    }
                    toRemove.Add(kvp.Key);
                }
            }
            foreach (var k in toRemove) _records.Remove(k);
        }

        public int PruneStaleRecords(TimeSpan maxAge, DateTime? utcNow = null)
        {
            DateTime cutoff = (utcNow ?? DateTime.UtcNow) - maxAge;
            int removed = 0;
            lock (_sync)
            {
                var toRemove = new List<string>();
                foreach (var kvp in _records)
                {
                    if (kvp.Value.LastCheckedUtc.HasValue && kvp.Value.LastCheckedUtc.Value < cutoff)
                    {
                        toRemove.Add(kvp.Key);
                    }
                }
                foreach (var key in toRemove)
                {
                    _records.Remove(key);
                    removed++;
                }
            }
            return removed;
        }
    }
}
