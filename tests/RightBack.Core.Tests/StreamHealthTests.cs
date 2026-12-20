using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests;

public class StreamHealthTests
{
    private sealed class FakeProber : IStreamHealthProber
    {
        private readonly Dictionary<string, StreamProbeResult> _map;

        public FakeProber(Dictionary<string, StreamProbeResult> map)
        {
            _map = new Dictionary<string, StreamProbeResult>(map, StringComparer.OrdinalIgnoreCase);
        }

        public Task<StreamProbeResult> ProbeAsync(string streamUrl, CancellationToken cancellationToken)
        {
            if (_map.TryGetValue(streamUrl, out var res))
            {
                return Task.FromResult(res);
            }
            return Task.FromResult(new StreamProbeResult { IsOnline = false, StatusCode = 404, Error = "HTTP 404" });
        }
    }

    [Fact]
    public void ConsecutiveFailureThreshold_PreventsSingleBlipFromHiding_AndRecoversImmediately()
    {
        var tracker = new StreamHealthTracker();
        var t0 = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        const string url = "https://example.com/live/ch1.m3u8";

        // Starts online
        var r1 = tracker.RecordProbeResult("xumo", url, "News 1", new StreamProbeResult { IsOnline = true, StatusCode = 200 }, failureThreshold: 2, utcNow: t0);
        Assert.Equal(StreamHealthStatus.Online, r1.Status);
        Assert.Equal(0, r1.ConsecutiveFailures);
        Assert.False(tracker.IsOffline(url));

        // 1st failure: stays Online (below threshold 2)
        var r2 = tracker.RecordProbeResult("xumo", url, "News 1", new StreamProbeResult { IsOnline = false, StatusCode = 503, Error = "HTTP 503" }, failureThreshold: 2, utcNow: t0.AddMinutes(5));
        Assert.Equal(StreamHealthStatus.Online, r2.Status);
        Assert.Equal(1, r2.ConsecutiveFailures);
        Assert.False(tracker.IsOffline(url));

        // 2nd consecutive failure: marked Offline
        var r3 = tracker.RecordProbeResult("xumo", url, "News 1", new StreamProbeResult { IsOnline = false, StatusCode = 503, Error = "HTTP 503" }, failureThreshold: 2, utcNow: t0.AddMinutes(10));
        Assert.Equal(StreamHealthStatus.Offline, r3.Status);
        Assert.Equal(2, r3.ConsecutiveFailures);
        Assert.True(tracker.IsOffline(url));

        // Comes back online: immediately recovers to Online with 0 failures
        var r4 = tracker.RecordProbeResult("xumo", url, "News 1", new StreamProbeResult { IsOnline = true, StatusCode = 200 }, failureThreshold: 2, utcNow: t0.AddMinutes(15));
        Assert.Equal(StreamHealthStatus.Online, r4.Status);
        Assert.Equal(0, r4.ConsecutiveFailures);
        Assert.Equal(t0.AddMinutes(15), r4.LastOnlineUtc);
        Assert.Null(r4.LastError);
        Assert.False(tracker.IsOffline(url));
    }

    [Fact]
    public async Task CheckStreamsAsync_TracksNewlyOfflineAndRecovered_AndDeduplicatesUrls()
    {
        var tracker = new StreamHealthTracker();
        const string okUrl = "https://example.com/ok.m3u8";
        const string deadUrl = "https://example.com/dead.m3u8";
        const string recoveredUrl = "https://example.com/rec.m3u8";

        // Pre-seed recoveredUrl as Offline
        tracker.RecordProbeResult("tubi", recoveredUrl, "Recovered", new StreamProbeResult { IsOnline = false, StatusCode = 404 }, failureThreshold: 1);
        Assert.True(tracker.IsOffline(recoveredUrl));

        var prober = new FakeProber(new Dictionary<string, StreamProbeResult>
        {
            [okUrl] = new StreamProbeResult { IsOnline = true, StatusCode = 200 },
            [deadUrl] = new StreamProbeResult { IsOnline = false, StatusCode = 500, Error = "HTTP 500" },
            [recoveredUrl] = new StreamProbeResult { IsOnline = true, StatusCode = 200 }
        });

        var targets = new[]
        {
            new StreamCheckTarget { SourceId = "xumo", ChannelName = "OK", StreamUrl = okUrl },
            new StreamCheckTarget { SourceId = "xumo", ChannelName = "OK Dup", StreamUrl = okUrl },
            new StreamCheckTarget { SourceId = "xumo", ChannelName = "Dead", StreamUrl = deadUrl },
            new StreamCheckTarget { SourceId = "tubi", ChannelName = "Recovered", StreamUrl = recoveredUrl }
        };

        var summary = await tracker.CheckStreamsAsync(targets, prober, failureThreshold: 1, maxConcurrency: 2);
        Assert.Equal(3, summary.TotalChecked);
        Assert.Equal(2, summary.Online);
        Assert.Equal(1, summary.Offline);
        Assert.Equal(1, summary.NewlyOffline);
        Assert.Equal(1, summary.NewlyRecovered);

        var summaries = tracker.GetAllSummaries();
        Assert.Equal(2, summaries.Count);
        var onlyOffline = tracker.GetRecords(onlyOffline: true);
        Assert.Single(onlyOffline);
        Assert.Equal(deadUrl, onlyOffline[0].StreamUrl);
    }

    [Fact]
    public void StreamHealthStore_RoundTripsJson_AndHandlesMissingOrCorruptFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wbrb-health-test-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "stream-health.json");
        try
        {
            // Missing file returns empty tracker cleanly
            var empty = StreamHealthStore.Load(file);
            Assert.Empty(empty.SnapshotRecords());

            var tracker = new StreamHealthTracker();
            var now = new DateTime(2026, 12, 20, 14, 30, 0, DateTimeKind.Utc);
            tracker.RecordProbeResult("xumo", "https://example.com/a.m3u8", "Alpha", new StreamProbeResult { IsOnline = true, StatusCode = 200 }, 2, now);
            tracker.RecordProbeResult("tubi", "https://example.com/b.m3u8", "Beta", new StreamProbeResult { IsOnline = false, StatusCode = 403, Error = "HTTP 403" }, 1, now);

            StreamHealthStore.Save(file, tracker);
            Assert.True(File.Exists(file));

            var reloaded = StreamHealthStore.Load(file);
            Assert.Equal(StreamHealthStatus.Online, reloaded.GetStatus("https://example.com/a.m3u8"));
            Assert.Equal(StreamHealthStatus.Offline, reloaded.GetStatus("https://example.com/b.m3u8"));
            var bRec = reloaded.GetRecord("https://example.com/b.m3u8");
            Assert.NotNull(bRec);
            Assert.Equal("Beta", bRec!.ChannelName);
            Assert.Equal(403, bRec.LastStatusCode);
            Assert.Equal(now, bRec.LastCheckedUtc);

            // Corrupt file returns empty tracker without throwing
            File.WriteAllText(file, "{not valid json");
            var corrupt = StreamHealthStore.Load(file);
            Assert.Empty(corrupt.SnapshotRecords());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void M3uProxyRewriter_ExcludesOfflineStreams_IncludingExtVlcOptLines()
    {
        const string m3u = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-chno=\"10\" tvg-id=\"a\",Alive Channel\n"
            + "https://example.com/alive.m3u8\n"
            + "#EXTINF:-1 tvg-chno=\"11\" tvg-id=\"b\",Dead Channel\n"
            + "#EXTVLCOPT:http-user-agent=Test\n"
            + "https://example.com/dead.m3u8\n";

        var source = new M3uProxySource { Id = "xumo", SourceUrl = "https://example.com/x.m3u", Offset = 11000 };
        var res = M3uProxyRewriter.Rewrite(m3u, source, new[] { "2", "4" }, url => url.Contains("dead.m3u8"));

        Assert.Equal(2, res.TotalChannels);
        Assert.Equal(1, res.OfflineExcludedCount);
        Assert.Contains("Alive Channel", res.RewrittenM3u);
        Assert.DoesNotContain("Dead Channel", res.RewrittenM3u);
        Assert.DoesNotContain("EXTVLCOPT", res.RewrittenM3u);
    }

    [Fact]
    public void PruneStaleRecords_RemovesOldOnly()
    {
        var tracker = new StreamHealthTracker();
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        tracker.RecordProbeResult("xumo", "https://example.com/old.m3u8", "Old", new StreamProbeResult { IsOnline = true }, 2, now.AddDays(-20));
        tracker.RecordProbeResult("xumo", "https://example.com/new.m3u8", "New", new StreamProbeResult { IsOnline = true }, 2, now.AddDays(-1));

        int pruned = tracker.PruneStaleRecords(TimeSpan.FromDays(14), now);
        Assert.Equal(1, pruned);
        Assert.Null(tracker.GetRecord("https://example.com/old.m3u8"));
        Assert.NotNull(tracker.GetRecord("https://example.com/new.m3u8"));
    }
}
