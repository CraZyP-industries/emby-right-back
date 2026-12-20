using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests;

public class StreamHealthV112Tests
{
    private static readonly DateTime T0 = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private sealed class MapProber : IStreamHealthProber
    {
        private readonly Func<string, StreamProbeResult> _fn;
        public readonly ConcurrentDictionary<string, int> Calls = new ConcurrentDictionary<string, int>();
        public MapProber(Func<string, StreamProbeResult> fn) { _fn = fn; }
        public Task<StreamProbeResult> ProbeAsync(string streamUrl, CancellationToken cancellationToken)
        {
            Calls.AddOrUpdate(streamUrl, 1, (_, c) => c + 1);
            return Task.FromResult(_fn(streamUrl));
        }
    }

    private static StreamProbeResult Ok() => new StreamProbeResult { IsOnline = true, StatusCode = 200 };
    private static StreamProbeResult Limited() => new StreamProbeResult { IsOnline = false, IsRateLimited = true, StatusCode = 429, Error = "HTTP 429 (rate-limited)" };
    private static StreamProbeResult Dead() => new StreamProbeResult { IsOnline = false, StatusCode = 500, Error = "HTTP 500" };

    [Fact]
    public void Http429_NeverIncrementsFailures_AndKeepsPreviouslyOnlineStreamOnline()
    {
        var tracker = new StreamHealthTracker();
        const string url = "https://epg.provider.plex.tv/library/parts/1.m3u8";
        tracker.RecordProbeResult("plex-us", url, "Plex One", "plex.one", Ok(), 2, T0);

        for (int i = 1; i <= 5; i++)
        {
            var r = tracker.RecordProbeResult("plex-us", url, "Plex One", "plex.one", Limited(), 2, T0.AddMinutes(i));
            Assert.Equal(StreamHealthStatus.Online, r.Status);
            Assert.Equal(0, r.ConsecutiveFailures);
            Assert.Equal(StreamHealthTracker.RateLimitedReason, r.LastError);
            Assert.Equal(429, r.LastStatusCode);
            Assert.Equal(T0, r.LastOnlineUtc);
        }
        Assert.False(tracker.IsOffline("plex-us", "plex.one", "Plex One", url));
    }

    [Fact]
    public void Http429_OnNeverConfirmedStream_StaysUnknown_NotOffline()
    {
        var tracker = new StreamHealthTracker();
        const string url = "https://epg.provider.plex.tv/library/parts/2.m3u8";
        var r1 = tracker.RecordProbeResult("plex-us", url, "Plex Two", "plex.two", new StreamProbeResult { IsOnline = false, StatusCode = 429 }, 1, T0);
        var r2 = tracker.RecordProbeResult("plex-us", url, "Plex Two", "plex.two", Limited(), 1, T0.AddMinutes(1));
        Assert.Equal(StreamHealthStatus.Unknown, r1.Status);
        Assert.Equal(StreamHealthStatus.Unknown, r2.Status);
        Assert.Equal(0, r2.ConsecutiveFailures);
        Assert.Equal(StreamHealthTracker.RateLimitedReason, r2.LastError);
    }

    [Fact]
    public void Http429_PreservesOfflineStatus_AndFailureCount_ThenRealFailureStillCounts()
    {
        var tracker = new StreamHealthTracker();
        const string url = "https://example.com/x.m3u8";
        tracker.RecordProbeResult("s", url, "X", null, Dead(), 1, T0);
        var r = tracker.RecordProbeResult("s", url, "X", null, Limited(), 1, T0.AddMinutes(1));
        Assert.Equal(StreamHealthStatus.Offline, r.Status);
        Assert.Equal(1, r.ConsecutiveFailures);

        var online = new StreamHealthTracker();
        online.RecordProbeResult("s", url, "X", null, Ok(), 2, T0);
        online.RecordProbeResult("s", url, "X", null, Dead(), 2, T0.AddMinutes(1));
        var mid = online.RecordProbeResult("s", url, "X", null, Limited(), 2, T0.AddMinutes(2));
        Assert.Equal(1, mid.ConsecutiveFailures);
        var off = online.RecordProbeResult("s", url, "X", null, Dead(), 2, T0.AddMinutes(3));
        Assert.Equal(StreamHealthStatus.Offline, off.Status);
    }

    [Fact]
    public async Task CheckStreamsAsync_RateLimitedStreams_AreCountedAsRateLimited_NotOffline()
    {
        var tracker = new StreamHealthTracker { RateLimitCooldown = TimeSpan.FromMilliseconds(10) };
        var targets = new List<StreamCheckTarget>();
        for (int i = 0; i < 6; i++)
        {
            string url = "https://plex.example/ch" + i + ".m3u8";
            tracker.RecordProbeResult("plex-us", url, "Ch" + i, "plex." + i, Ok(), 2, T0);
            targets.Add(new StreamCheckTarget { SourceId = "plex-us", ChannelName = "Ch" + i, TvgId = "plex." + i, StreamUrl = url });
        }
        var prober = new MapProber(_ => Limited());
        var summary = await tracker.CheckStreamsAsync(targets, prober, failureThreshold: 1, maxConcurrency: 4);

        Assert.Equal(6, summary.TotalChecked);
        Assert.Equal(6, summary.RateLimited);
        Assert.Equal(6, summary.Online);
        Assert.Equal(0, summary.Offline);
        Assert.Equal(0, summary.NewlyOffline);
        // One retry after the 429 per stream.
        Assert.All(prober.Calls.Values, c => Assert.Equal(2, c));
    }

    [Fact]
    public async Task CheckStreamsAsync_RetriesOnceAfter429_AndRecoversRealStatus()
    {
        var tracker = new StreamHealthTracker { RateLimitCooldown = TimeSpan.FromMilliseconds(10) };
        int n = 0;
        var prober = new MapProber(_ => Interlocked.Increment(ref n) == 1 ? Limited() : Ok());
        var targets = new[] { new StreamCheckTarget { SourceId = "plex-us", ChannelName = "A", TvgId = "a", StreamUrl = "https://plex.example/a.m3u8" } };
        var summary = await tracker.CheckStreamsAsync(targets, prober, 1, 2);
        Assert.Equal(1, summary.Online);
        Assert.Equal(0, summary.RateLimited);
    }

    private sealed class ConcurrencyProber : IStreamHealthProber
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, int> _active = new Dictionary<string, int>();
        public readonly Dictionary<string, int> MaxPerHost = new Dictionary<string, int>();
        public int MaxGlobal;
        private int _global;
        public int DelayMs = 40;

        public async Task<StreamProbeResult> ProbeAsync(string streamUrl, CancellationToken cancellationToken)
        {
            string host = new Uri(streamUrl).Host;
            lock (_sync)
            {
                _active[host] = _active.TryGetValue(host, out var a) ? a + 1 : 1;
                _global++;
                MaxPerHost[host] = Math.Max(MaxPerHost.TryGetValue(host, out var m) ? m : 0, _active[host]);
                MaxGlobal = Math.Max(MaxGlobal, _global);
            }
            await Task.Delay(DelayMs, cancellationToken);
            lock (_sync)
            {
                _active[host]--;
                _global--;
            }
            return Ok();
        }
    }

    [Fact]
    public async Task CheckStreamsAsync_LimitsConcurrencyPerHost_WhileOtherHostsRunInParallel()
    {
        var tracker = new StreamHealthTracker();
        var targets = new List<StreamCheckTarget>();
        for (int i = 0; i < 12; i++) targets.Add(new StreamCheckTarget { SourceId = "plex-us", ChannelName = "P" + i, TvgId = "p" + i, StreamUrl = "https://plex.example/p" + i });
        for (int i = 0; i < 6; i++) targets.Add(new StreamCheckTarget { SourceId = "tubi", ChannelName = "T" + i, TvgId = "t" + i, StreamUrl = "https://tubi.example/t" + i });
        for (int i = 0; i < 6; i++) targets.Add(new StreamCheckTarget { SourceId = "xumo", ChannelName = "X" + i, TvgId = "x" + i, StreamUrl = "https://xumo.example/x" + i });

        var prober = new ConcurrencyProber();
        var summary = await tracker.CheckStreamsAsync(targets, prober, 2, maxConcurrency: 6);

        Assert.Equal(24, summary.TotalChecked);
        Assert.Equal(24, summary.Online);
        Assert.All(prober.MaxPerHost.Values, m => Assert.True(m <= 2, "per-host concurrency exceeded 2: " + m));
        Assert.True(prober.MaxGlobal > 2, "different hosts should probe in parallel, max global was " + prober.MaxGlobal);
        Assert.True(prober.MaxGlobal <= 6);
    }

    [Fact]
    public async Task CheckStreamsAsync_AppliesPerHostCooldown_After429()
    {
        var tracker = new StreamHealthTracker { RateLimitCooldown = TimeSpan.FromMilliseconds(300) };
        var targets = new[]
        {
            new StreamCheckTarget { SourceId = "plex-us", ChannelName = "A", TvgId = "a", StreamUrl = "https://plex.example/a" },
            new StreamCheckTarget { SourceId = "plex-us", ChannelName = "B", TvgId = "b", StreamUrl = "https://plex.example/b" }
        };
        var prober = new MapProber(_ => Limited());
        var sw = Stopwatch.StartNew();
        await tracker.CheckStreamsAsync(targets, prober, 2, maxConcurrency: 1);
        sw.Stop();
        // Each of 2 streams: probe, cooldown, retry -> at least ~600ms total.
        Assert.True(sw.ElapsedMilliseconds >= 550, "expected per-host 429 cooldown pacing, took " + sw.ElapsedMilliseconds + "ms");
    }

    [Fact]
    public void StableKey_PrefersTvgId_ThenName_ThenUrlWithoutQuery()
    {
        Assert.Equal("localnow|ln.123", StreamHealthTracker.BuildStableKey("localnow", "ln.123", "News", "https://a/b?t=1"));
        Assert.Equal("localnow|News HD", StreamHealthTracker.BuildStableKey("localnow", "", "  News   HD ", "https://a/b?t=1"));
        Assert.Equal("localnow|https://a/b", StreamHealthTracker.BuildStableKey("localnow", null, null, "https://a/b?t=1"));
    }

    [Fact]
    public void RotatingUrlTokens_UpdateSingleRecordInPlace_WithNoDuplicates()
    {
        var tracker = new StreamHealthTracker();
        tracker.RecordProbeResult("localnow", "https://cdn.localnow.example/live/5.m3u8?token=aaa", "Local News", "ln.5", Ok(), 2, T0);
        tracker.RecordProbeResult("localnow", "https://cdn.localnow.example/live/5.m3u8?token=bbb", "Local News", "ln.5", Ok(), 2, T0.AddHours(6));
        tracker.RecordProbeResult("localnow", "https://cdn.localnow.example/live/5.m3u8?token=ccc", "Local News", "ln.5", Ok(), 2, T0.AddHours(12));

        var all = tracker.SnapshotRecords();
        Assert.Single(all);
        Assert.Equal("https://cdn.localnow.example/live/5.m3u8?token=ccc", all[0].StreamUrl);
        Assert.Equal("ln.5", all[0].TvgId);

        // Lookup with a newer rotated URL still finds the channel by stable key.
        Assert.Equal(StreamHealthStatus.Online, tracker.GetStatus("localnow", "ln.5", "Local News", "https://cdn.localnow.example/live/5.m3u8?token=zzz"));
    }

    [Fact]
    public void RotatingUrlTokens_WithoutTvgId_KeyByChannelName()
    {
        var tracker = new StreamHealthTracker();
        tracker.RecordProbeResult("tcl", "https://tcl.example/c/9.ts?sig=1", "TCL Movies", null, Ok(), 2, T0);
        tracker.RecordProbeResult("tcl", "https://tcl.example/c/9.ts?sig=2", "TCL Movies", null, Dead(), 1, T0.AddHours(1));
        Assert.Single(tracker.SnapshotRecords());
        Assert.True(tracker.IsOffline("tcl", null, "TCL Movies", "https://tcl.example/c/9.ts?sig=3"));
    }

    [Fact]
    public async Task CheckStreamsAsync_DeduplicatesRotatedUrlsOfSameChannel()
    {
        var tracker = new StreamHealthTracker();
        var targets = new[]
        {
            new StreamCheckTarget { SourceId = "tcl", ChannelName = "M", TvgId = "tcl.m", StreamUrl = "https://tcl.example/m?sig=1" },
            new StreamCheckTarget { SourceId = "tcl", ChannelName = "M", TvgId = "tcl.m", StreamUrl = "https://tcl.example/m?sig=2" }
        };
        var summary = await tracker.CheckStreamsAsync(targets, new MapProber(_ => Ok()), 2, 2);
        Assert.Equal(1, summary.TotalChecked);
        Assert.Single(tracker.SnapshotRecords());
    }

    [Fact]
    public void LegacyUrlKeyedStore_MigratesAndDedupes_KeepingNewestRecord()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wbrb-health-mig-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "stream-health.json");
        Directory.CreateDirectory(dir);
        try
        {
            // Simulated v1.1.1 file: one record per raw URL, no tvgId.
            string json = "{\"version\":1,\"records\":["
                + "{\"sourceId\":\"localnow\",\"streamUrl\":\"https://cdn.ln.example/5.m3u8?token=old1\",\"channelName\":\"Local News\",\"status\":\"Offline\",\"consecutiveFailures\":2,\"lastCheckedUtc\":\"2026-12-19T08:00:00Z\"},"
                + "{\"sourceId\":\"localnow\",\"streamUrl\":\"https://cdn.ln.example/5.m3u8?token=old2\",\"channelName\":\"Local News\",\"status\":\"Online\",\"consecutiveFailures\":0,\"lastCheckedUtc\":\"2026-12-20T08:00:00Z\"},"
                + "{\"sourceId\":\"localnow\",\"streamUrl\":\"https://cdn.ln.example/5.m3u8?token=old3\",\"channelName\":\"Local News\",\"status\":\"Unknown\",\"consecutiveFailures\":0,\"lastCheckedUtc\":\"2026-12-18T08:00:00Z\"},"
                + "{\"sourceId\":\"tcl\",\"streamUrl\":\"https://tcl.example/9.ts?sig=a\",\"channelName\":\"TCL Movies\",\"status\":\"Online\",\"consecutiveFailures\":0,\"lastCheckedUtc\":\"2026-12-20T09:00:00Z\"},"
                + "{\"sourceId\":\"tcl\",\"streamUrl\":\"https://tcl.example/9.ts?sig=b\",\"channelName\":\"TCL Movies\",\"status\":\"Offline\",\"consecutiveFailures\":3,\"lastCheckedUtc\":\"2026-12-17T09:00:00Z\"},"
                + "{\"sourceId\":\"xumo\",\"streamUrl\":\"https://xumo.example/other.m3u8\",\"channelName\":\"Other\",\"status\":\"Online\",\"consecutiveFailures\":0,\"lastCheckedUtc\":\"2026-12-20T09:00:00Z\"}"
                + "]}";
            File.WriteAllText(file, json);

            var tracker = StreamHealthStore.Load(file);
            var recs = tracker.SnapshotRecords();
            Assert.Equal(3, recs.Count);

            var ln = tracker.GetRecord("localnow", null, "Local News", "https://cdn.ln.example/5.m3u8?token=new");
            Assert.NotNull(ln);
            Assert.Equal(StreamHealthStatus.Online, ln!.Status);
            Assert.EndsWith("token=old2", ln.StreamUrl);

            var tcl = tracker.GetRecord("tcl", null, "TCL Movies", null);
            Assert.NotNull(tcl);
            Assert.Equal(StreamHealthStatus.Online, tcl!.Status);

            // Next run learns tvg-id: legacy name-keyed record is adopted, not duplicated.
            tracker.RecordProbeResult("localnow", "https://cdn.ln.example/5.m3u8?token=new", "Local News", "ln.5", Ok(), 2, T0);
            Assert.Equal(3, tracker.SnapshotRecords().Count);
            var adopted = tracker.GetRecord("localnow", "ln.5", "Local News", null);
            Assert.NotNull(adopted);
            Assert.Equal("ln.5", adopted!.TvgId);

            StreamHealthStore.Save(file, tracker);
            var again = StreamHealthStore.Load(file);
            Assert.Equal(3, again.SnapshotRecords().Count);
            Assert.Equal(StreamHealthStatus.Online, again.GetStatus("localnow", "ln.5", "Local News", "https://cdn.ln.example/5.m3u8?token=newer"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AutoHide_UsesStableKey_AfterTokenRotation()
    {
        var tracker = new StreamHealthTracker();
        tracker.RecordProbeResult("xumo", "https://example.com/dead.m3u8?t=old", "Dead Channel", "b", Dead(), 1, T0);

        const string m3u = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-chno=\"10\" tvg-id=\"a\",Alive Channel\n"
            + "https://example.com/alive.m3u8?t=new\n"
            + "#EXTINF:-1 tvg-chno=\"11\" tvg-id=\"b\",Dead Channel\n"
            + "https://example.com/dead.m3u8?t=new\n";
        var source = new M3uProxySource { Id = "xumo", SourceUrl = "https://example.com/x.m3u", Offset = 11000 };
        Func<M3uParsedEntry, bool> filter = e => tracker.IsOffline(source.Id, e.TvgId, string.IsNullOrWhiteSpace(e.Name) ? e.TvgName : e.Name, e.StreamUrl);
        var res = M3uProxyRewriter.Rewrite(m3u, source, new[] { "2", "4" }, filter);

        Assert.Equal(1, res.OfflineExcludedCount);
        Assert.Contains("Alive Channel", res.RewrittenM3u);
        Assert.DoesNotContain("Dead Channel", res.RewrittenM3u);
    }

    [Fact]
    public async Task HttpProber_Treats429_AsRateLimited_AndParsesRetryAfter()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                var buf = new byte[4096];
                await stream.ReadAsync(buf, 0, buf.Length);
                var resp = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 429 Too Many Requests\r\nRetry-After: 4\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(resp, 0, resp.Length);
            }
        });
        try
        {
            var prober = new HttpStreamHealthProber(TimeSpan.FromSeconds(5));
            var a = await prober.ProbeAsync($"http://127.0.0.1:{port}/plain.ts", CancellationToken.None);
            Assert.True(a.IsRateLimited);
            Assert.False(a.IsOnline);
            Assert.Equal(429, a.StatusCode);
            Assert.Equal(StreamHealthTracker.RateLimitedReason, a.Error);
            Assert.Equal(TimeSpan.FromSeconds(4), a.RetryAfter);

            var b = await prober.ProbeAsync($"http://127.0.0.1:{port}/live.m3u8", CancellationToken.None);
            Assert.True(b.IsRateLimited);
            await server;
        }
        finally
        {
            listener.Stop();
        }
    }
}
