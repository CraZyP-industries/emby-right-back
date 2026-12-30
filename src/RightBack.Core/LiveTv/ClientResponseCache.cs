using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace RightBack.Core.LiveTv
{
    /// <summary>v1.9.1: cache disposition returned on /RightBack/Client/* responses (X-Wbrb-Cache header).</summary>
    public enum ClientCacheStatus
    {
        Miss,
        Hit,
        Stale
    }

    /// <summary>v1.9.1: pre-serialized JSON + pre-compressed gzip payload returned by <see cref="ClientResponseCache"/>.</summary>
    public sealed class ClientCacheResult
    {
        public ClientCacheResult(byte[] uncompressedBytes, byte[] gzipBytes, DateTime createdUtc, ClientCacheStatus status)
        {
            UncompressedBytes = uncompressedBytes ?? Array.Empty<byte>();
            GzipBytes = gzipBytes ?? Array.Empty<byte>();
            CreatedUtc = createdUtc;
            Status = status;
        }

        public byte[] UncompressedBytes { get; }
        public byte[] GzipBytes { get; }
        public DateTime CreatedUtc { get; }
        public ClientCacheStatus Status { get; }

        public const string HeaderName = "X-Wbrb-Cache";

        public string CacheHeaderValue => HeaderValueOf(Status);

        public static string HeaderValueOf(ClientCacheStatus status)
        {
            switch (status)
            {
                case ClientCacheStatus.Hit: return "HIT";
                case ClientCacheStatus.Stale: return "STALE";
                default: return "MISS";
            }
        }
    }

    /// <summary>
    /// v1.9.1: host-free, thread-safe in-memory response cache for /RightBack/Client/Lineup and /RightBack/Client/TopShelf.
    /// Stores both pre-serialized UTF-8 JSON bytes and pre-compressed gzip bytes, supports short fresh TTL +
    /// stale-while-revalidate background refresh + per-key single-flight deduplication so concurrent cold hits only build once.
    /// </summary>
    public sealed class ClientResponseCache
    {
        public static readonly TimeSpan DefaultFreshTtl = TimeSpan.FromSeconds(30);
        public static readonly TimeSpan DefaultStaleWindow = TimeSpan.FromMinutes(5);
        public const int DefaultMaxEntries = 64;

        private sealed class CacheEntry
        {
            public long Generation;
            public byte[] UncompressedBytes;
            public byte[] GzipBytes;
            public DateTime CreatedUtc;
        }

        private sealed class InFlightBuild
        {
            public readonly object Sync = new object();
            public bool Completed;
            public CacheEntry Result;
            public Exception Error;
        }

        private readonly TimeSpan _freshTtl;
        private readonly TimeSpan _staleWindow;
        private readonly int _maxEntries;
        private readonly Func<DateTime> _utcNow;

        private readonly ConcurrentDictionary<string, CacheEntry> _entries =
            new ConcurrentDictionary<string, CacheEntry>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, InFlightBuild> _inFlight =
            new ConcurrentDictionary<string, InFlightBuild>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, byte> _backgroundRefreshing =
            new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);

        private long _generation;

        public ClientResponseCache(
            TimeSpan? freshTtl = null,
            TimeSpan? staleWindow = null,
            int maxEntries = DefaultMaxEntries,
            Func<DateTime> utcNow = null)
        {
            _freshTtl = freshTtl.HasValue && freshTtl.Value > TimeSpan.Zero ? freshTtl.Value : DefaultFreshTtl;
            _staleWindow = staleWindow.HasValue && staleWindow.Value >= _freshTtl ? staleWindow.Value : DefaultStaleWindow;
            if (_staleWindow < _freshTtl) _staleWindow = _freshTtl;
            _maxEntries = Math.Max(4, maxEntries);
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public TimeSpan FreshTtl => _freshTtl;
        public TimeSpan StaleWindow => _staleWindow;
        public int EntryCount => _entries.Count;
        public long Generation => Interlocked.Read(ref _generation);

        /// <summary>
        /// Returns cached bytes when fresh (HIT), returns stale bytes immediately while triggering a single
        /// background refresh when within the stale window (STALE), or performs a single-flight build on cold miss (MISS).
        /// </summary>
        public ClientCacheResult GetOrAdd(string key, Func<byte[]> buildUncompressedJson)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Cache key is required.", nameof(key));
            if (buildUncompressedJson == null) throw new ArgumentNullException(nameof(buildUncompressedJson));

            long gen = Interlocked.Read(ref _generation);
            DateTime now = _utcNow();

            CacheEntry existing;
            if (_entries.TryGetValue(key, out existing) && existing.Generation == gen)
            {
                TimeSpan age = now - existing.CreatedUtc;
                if (age < TimeSpan.Zero) age = TimeSpan.Zero;

                if (age <= _freshTtl)
                {
                    return new ClientCacheResult(existing.UncompressedBytes, existing.GzipBytes, existing.CreatedUtc, ClientCacheStatus.Hit);
                }

                if (age <= _staleWindow)
                {
                    TriggerBackgroundRefresh(key, gen, buildUncompressedJson);
                    return new ClientCacheResult(existing.UncompressedBytes, existing.GzipBytes, existing.CreatedUtc, ClientCacheStatus.Stale);
                }
            }

            // Cold miss or expired beyond stale window: single-flight build per (key, generation).
            // A caller can miss the cache, then arrive after the builder has stored the entry and
            // removed the in-flight marker. Re-check the cache and retry instead of starting a second build.
            for (int attempt = 0; attempt < 8; attempt++)
            {
                gen = Interlocked.Read(ref _generation);
                now = _utcNow();
                if (_entries.TryGetValue(key, out existing) && existing.Generation == gen)
                {
                    TimeSpan age = now - existing.CreatedUtc;
                    if (age < TimeSpan.Zero) age = TimeSpan.Zero;
                    if (age <= _freshTtl)
                    {
                        return new ClientCacheResult(existing.UncompressedBytes, existing.GzipBytes, existing.CreatedUtc, ClientCacheStatus.Hit);
                    }
                }

                string flightKey = gen.ToString(CultureInfo.InvariantCulture) + "|" + key;
                var created = new InFlightBuild();
                var flight = _inFlight.GetOrAdd(flightKey, created);

                if (ReferenceEquals(flight, created))
                {
                    try
                    {
                        if (_entries.TryGetValue(key, out existing) && existing.Generation == gen)
                        {
                            TimeSpan age = _utcNow() - existing.CreatedUtc;
                            if (age < TimeSpan.Zero) age = TimeSpan.Zero;
                            if (age <= _freshTtl)
                            {
                                lock (flight.Sync)
                                {
                                    flight.Result = existing;
                                    flight.Completed = true;
                                    Monitor.PulseAll(flight.Sync);
                                }
                                return new ClientCacheResult(existing.UncompressedBytes, existing.GzipBytes, existing.CreatedUtc, ClientCacheStatus.Hit);
                            }
                        }

                        var built = BuildEntry(gen, buildUncompressedJson);
                        StoreEntry(key, built);
                        lock (flight.Sync)
                        {
                            flight.Result = built;
                            flight.Completed = true;
                            Monitor.PulseAll(flight.Sync);
                        }
                        return new ClientCacheResult(built.UncompressedBytes, built.GzipBytes, built.CreatedUtc, ClientCacheStatus.Miss);
                    }
                    catch (Exception ex)
                    {
                        lock (flight.Sync)
                        {
                            flight.Error = ex;
                            flight.Completed = true;
                            Monitor.PulseAll(flight.Sync);
                        }
                        throw;
                    }
                    finally
                    {
                        InFlightBuild current;
                        if (_inFlight.TryGetValue(flightKey, out current) && ReferenceEquals(current, flight))
                        {
                            InFlightBuild removed;
                            _inFlight.TryRemove(flightKey, out removed);
                        }
                    }
                }

                // Coalesce with the in-flight cold builder.
                lock (flight.Sync)
                {
                    while (!flight.Completed)
                    {
                        Monitor.Wait(flight.Sync);
                    }
                    if (flight.Error != null)
                    {
                        throw flight.Error;
                    }
                    var res = flight.Result;
                    if (res != null)
                    {
                        return new ClientCacheResult(res.UncompressedBytes, res.GzipBytes, res.CreatedUtc, ClientCacheStatus.Hit);
                    }
                }
            }

            var fallback = BuildEntry(Interlocked.Read(ref _generation), buildUncompressedJson);
            StoreEntry(key, fallback);
            return new ClientCacheResult(fallback.UncompressedBytes, fallback.GzipBytes, fallback.CreatedUtc, ClientCacheStatus.Miss);
        }

        /// <summary>Immediately invalidates all cached entries (called on config save, stream health update, pack import, or wizard apply).</summary>
        public void InvalidateAll()
        {
            Interlocked.Increment(ref _generation);
            _entries.Clear();
            _backgroundRefreshing.Clear();
        }

        private void TriggerBackgroundRefresh(string key, long expectedGen, Func<byte[]> buildUncompressedJson)
        {
            string refreshKey = expectedGen.ToString(CultureInfo.InvariantCulture) + "|" + key;
            if (!_backgroundRefreshing.TryAdd(refreshKey, 1))
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    if (Interlocked.Read(ref _generation) != expectedGen) return;
                    var rebuilt = BuildEntry(expectedGen, buildUncompressedJson);
                    StoreEntry(key, rebuilt);
                }
                catch (Exception)
                {
                    // Best-effort background refresh; next request will retry if still stale/expired.
                }
                finally
                {
                    byte removed;
                    _backgroundRefreshing.TryRemove(refreshKey, out removed);
                }
            });
        }

        private CacheEntry BuildEntry(long generation, Func<byte[]> buildUncompressedJson)
        {
            byte[] raw = buildUncompressedJson() ?? Array.Empty<byte>();
            byte[] gz = CompressGzip(raw);
            return new CacheEntry
            {
                Generation = generation,
                UncompressedBytes = raw,
                GzipBytes = gz,
                CreatedUtc = _utcNow()
            };
        }

        private void StoreEntry(string key, CacheEntry entry)
        {
            if (Interlocked.Read(ref _generation) != entry.Generation)
            {
                return;
            }
            if (_entries.Count >= _maxEntries && !_entries.ContainsKey(key))
            {
                // Simple bounded eviction: drop oldest entry to keep heap bounded.
                string oldestKey = null;
                DateTime oldestTime = DateTime.MaxValue;
                foreach (var kv in _entries)
                {
                    if (kv.Value.CreatedUtc < oldestTime)
                    {
                        oldestTime = kv.Value.CreatedUtc;
                        oldestKey = kv.Key;
                    }
                }
                if (oldestKey != null)
                {
                    CacheEntry dropped;
                    _entries.TryRemove(oldestKey, out dropped);
                }
            }
            _entries[key] = entry;
        }

        /// <summary>Returns true when the HTTP Accept-Encoding header allows gzip (respecting q=0 opt-outs).</summary>
        public static bool AcceptsGzip(string acceptEncodingHeader)
        {
            if (string.IsNullOrWhiteSpace(acceptEncodingHeader))
            {
                return false;
            }

            var parts = acceptEncodingHeader.Split(',');
            foreach (var rawPart in parts)
            {
                var part = rawPart.Trim();
                if (part.Length == 0) continue;

                var segments = part.Split(';');
                var coding = segments[0].Trim();
                if (!string.Equals(coding, "gzip", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(coding, "x-gzip", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool explicitlyZero = false;
                for (int i = 1; i < segments.Length; i++)
                {
                    var param = segments[i].Trim();
                    if (param.StartsWith("q=", StringComparison.OrdinalIgnoreCase))
                    {
                        double q;
                        if (double.TryParse(param.Substring(2).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out q) && q <= 0.0)
                        {
                            explicitlyZero = true;
                        }
                    }
                }
                if (!explicitlyZero)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Compresses raw bytes with gzip (Optimal level — computed once per cached entry).</summary>
        public static byte[] CompressGzip(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return Array.Empty<byte>();
            }
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    gz.Write(data, 0, data.Length);
                }
                return ms.ToArray();
            }
        }

        /// <summary>Decompresses gzip bytes back to raw bytes.</summary>
        public static byte[] DecompressGzip(byte[] gzipData)
        {
            if (gzipData == null || gzipData.Length == 0)
            {
                return Array.Empty<byte>();
            }
            using (var input = new MemoryStream(gzipData, writable: false))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gz.CopyTo(output);
                return output.ToArray();
            }
        }

        /// <summary>Canonical cache key for GET /RightBack/Client/Lineup.</summary>
        public static string BuildLineupCacheKey(
            string baseUrl,
            string sources,
            bool? dedupe,
            bool? hideOffline,
            int? maxChannels)
        {
            return string.Concat(
                "lineup|",
                (baseUrl ?? string.Empty).Trim().ToLowerInvariant(), "|",
                BuildLineupQueryKey(sources, dedupe, hideOffline, maxChannels));
        }

        /// <summary>
        /// Host-free lineup key. The expensive combined lineup is cached here, then URLs are bound to the
        /// request base. A normal request with no query string uses nulls, matching plugin defaults.
        /// </summary>
        public static string BuildLineupQueryKey(
            string sources,
            bool? dedupe,
            bool? hideOffline,
            int? maxChannels)
        {
            return string.Concat(
                (sources ?? string.Empty).Trim().ToLowerInvariant(), "|",
                dedupe.HasValue ? (dedupe.Value ? "1" : "0") : "n", "|",
                hideOffline.HasValue ? (hideOffline.Value ? "1" : "0") : "n", "|",
                maxChannels.HasValue ? maxChannels.Value.ToString(CultureInfo.InvariantCulture) : "n");
        }

        /// <summary>Canonical cache key for GET /RightBack/Client/TopShelf.</summary>
        public static string BuildTopShelfCacheKey(string baseUrl, int limit)
        {
            return string.Concat(
                "topshelf|",
                (baseUrl ?? string.Empty).Trim().ToLowerInvariant(), "|",
                limit.ToString(CultureInfo.InvariantCulture));
        }
    }
}
