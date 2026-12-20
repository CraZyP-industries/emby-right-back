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
        public long DurationMs { get; set; }
    }

    /// <summary>
    /// Thread-safe tracker for per-stream health status with a configurable consecutive-failure
    /// threshold so brief network hiccups don't hide working channels, and immediate recovery
    /// when a stream comes back online.
    /// </summary>
    public sealed class StreamHealthTracker
    {
        public const int DefaultFailureThreshold = 2;
        public const int DefaultMaxConcurrency = 4;

        private readonly object _sync = new object();
        private readonly Dictionary<string, StreamHealthRecord> _records = new Dictionary<string, StreamHealthRecord>(StringComparer.OrdinalIgnoreCase);

        public static string NormalizeUrlKey(string streamUrl)
        {
            return (streamUrl ?? string.Empty).Trim();
        }

        public StreamHealthRecord RecordProbeResult(
            string sourceId,
            string streamUrl,
            string channelName,
            StreamProbeResult probe,
            int failureThreshold = DefaultFailureThreshold,
            DateTime? utcNow = null)
        {
            string key = NormalizeUrlKey(streamUrl);
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }
            int threshold = Math.Max(1, failureThreshold);
            DateTime now = utcNow ?? DateTime.UtcNow;
            probe = probe ?? new StreamProbeResult { IsOnline = false, Error = "No probe result." };

            lock (_sync)
            {
                StreamHealthRecord rec;
                if (!_records.TryGetValue(key, out rec))
                {
                    rec = new StreamHealthRecord
                    {
                        SourceId = sourceId,
                        StreamUrl = key,
                        ChannelName = channelName,
                        Status = StreamHealthStatus.Unknown
                    };
                    _records[key] = rec;
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(sourceId)) rec.SourceId = sourceId;
                    if (!string.IsNullOrWhiteSpace(channelName)) rec.ChannelName = channelName;
                }

                rec.LastCheckedUtc = now;
                rec.LastStatusCode = probe.StatusCode;

                if (probe.IsOnline)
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
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (targets != null)
            {
                foreach (var t in targets)
                {
                    if (t == null || string.IsNullOrWhiteSpace(t.StreamUrl)) continue;
                    string key = NormalizeUrlKey(t.StreamUrl);
                    if (seen.Add(key))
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
            int threshold = Math.Max(1, failureThreshold);
            int completed = 0;
            int newlyOffline = 0;
            int newlyRecovered = 0;
            int online = 0;
            int offline = 0;
            int unknown = 0;

            using (var gate = new SemaphoreSlim(concurrency, concurrency))
            {
                var tasks = new List<Task>(list.Count);
                foreach (var target in list)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    var current = target;
                    tasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            var prevStatus = GetStatus(current.StreamUrl);
                            var probe = await prober.ProbeAsync(current.StreamUrl, cancellationToken).ConfigureAwait(false);
                            var updated = RecordProbeResult(current.SourceId, current.StreamUrl, current.ChannelName, probe, threshold);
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
                            int done = Interlocked.Increment(ref completed);
                            progress?.Report((double)done * 100.0 / list.Count);
                            gate.Release();
                        }
                    }, cancellationToken));
                }
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }

            summary.TotalChecked = list.Count;
            summary.Online = online;
            summary.Offline = offline;
            summary.Unknown = unknown;
            summary.NewlyOffline = newlyOffline;
            summary.NewlyRecovered = newlyRecovered;
            summary.DurationMs = sw.ElapsedMilliseconds;
            return summary;
        }

        public StreamHealthStatus GetStatus(string streamUrl)
        {
            string key = NormalizeUrlKey(streamUrl);
            if (string.IsNullOrEmpty(key)) return StreamHealthStatus.Unknown;
            lock (_sync)
            {
                StreamHealthRecord rec;
                return _records.TryGetValue(key, out rec) ? rec.Status : StreamHealthStatus.Unknown;
            }
        }

        public bool IsOffline(string streamUrl)
        {
            return GetStatus(streamUrl) == StreamHealthStatus.Offline;
        }

        public StreamHealthRecord GetRecord(string streamUrl)
        {
            string key = NormalizeUrlKey(streamUrl);
            if (string.IsNullOrEmpty(key)) return null;
            lock (_sync)
            {
                StreamHealthRecord rec;
                return _records.TryGetValue(key, out rec) ? rec.Clone() : null;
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

        public void LoadRecords(IEnumerable<StreamHealthRecord> records)
        {
            if (records == null) return;
            lock (_sync)
            {
                _records.Clear();
                foreach (var rec in records)
                {
                    if (rec == null || string.IsNullOrWhiteSpace(rec.StreamUrl)) continue;
                    string key = NormalizeUrlKey(rec.StreamUrl);
                    var clone = rec.Clone();
                    clone.StreamUrl = key;
                    _records[key] = clone;
                }
            }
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
