using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests;

public class CombinedLineupAndXmltvTests
{
    [Fact]
    public void NormalizeChannelName_CollapsesFormattingAndQuality_PreservesDistinctLocals()
    {
        Assert.Equal(
            CombinedLineupBuilder.NormalizeChannelName("NBC News NOW"),
            CombinedLineupBuilder.NormalizeChannelName("NBC News Now (HD)"));
        Assert.Equal(
            CombinedLineupBuilder.NormalizeChannelName("A&E Classics™"),
            CombinedLineupBuilder.NormalizeChannelName("A and E Classics HD"));
        Assert.NotEqual(
            CombinedLineupBuilder.NormalizeChannelName("CBS News NY"),
            CombinedLineupBuilder.NormalizeChannelName("CBS News"));
    }

    [Fact]
    public void CombinedLineup_DeduplicatesByHealthThenEpgThenPriority_NeverDropsVirtualChannels()
    {
        var virtuals = new[]
        {
            new CombinedChannel { Number = "2", Name = "WCBS", SourceId = "wbrb", TvgId = "rightback.wcbs", StreamUrl = "http://emby/stream/wcbs" },
            new CombinedChannel { Number = "101", Name = "NBC News NOW", SourceId = "wbrb", TvgId = "rightback.101", StreamUrl = "http://emby/stream/101" }
        };

        var srcA = new M3uProxySource { Id = "xumo", Name = "Xumo", SourceUrl = "https://example.com/x.m3u", Offset = 11000, Enabled = true };
        var srcB = new M3uProxySource { Id = "tubi", Name = "Tubi", SourceUrl = "https://example.com/t.m3u", Offset = 13000, Enabled = true };

        const string m3uA = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-chno=\"11001\" tvg-id=\"xumo.nbc\",NBC News NOW\nhttps://xumo/nbc.m3u8\n"
            + "#EXTINF:-1 tvg-chno=\"11002\",Classic Movies\nhttps://xumo/movies.m3u8\n";

        const string m3uB = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-chno=\"13001\" tvg-id=\"tubi.nbc\",NBC News Now (HD)\nhttps://tubi/nbc.m3u8\n"
            + "#EXTINF:-1 tvg-chno=\"13002\" tvg-id=\"tubi.movies\",Classic Movies\nhttps://tubi/movies.m3u8\n";

        var tracker = new StreamHealthTracker();
        // Xumo NBC is Offline, Tubi NBC is Online -> Tubi should win NBC News NOW
        tracker.RecordProbeResult("xumo", "https://xumo/nbc.m3u8", "NBC News NOW", new StreamProbeResult { IsOnline = false, StatusCode = 500 }, failureThreshold: 1);
        tracker.RecordProbeResult("tubi", "https://tubi/nbc.m3u8", "NBC News Now (HD)", new StreamProbeResult { IsOnline = true, StatusCode = 200 }, failureThreshold: 1);
        // Both Classic Movies are Online, but only Tubi has tvg-id (EPG) -> Tubi should win Classic Movies
        tracker.RecordProbeResult("xumo", "https://xumo/movies.m3u8", "Classic Movies", new StreamProbeResult { IsOnline = true, StatusCode = 200 }, failureThreshold: 1);
        tracker.RecordProbeResult("tubi", "https://tubi/movies.m3u8", "Classic Movies", new StreamProbeResult { IsOnline = true, StatusCode = 200 }, failureThreshold: 1);

        var result = CombinedLineupBuilder.Build(
            virtuals,
            new[]
            {
                new CombinedSourceInput { Source = srcA, RewrittenM3u = m3uA },
                new CombinedSourceInput { Source = srcB, RewrittenM3u = m3uB }
            },
            tracker,
            new CombinedLineupOptions { Deduplicate = true, HideOffline = false });

        Assert.Equal(2, result.TotalVirtualChannels);
        Assert.Equal(2, result.TotalProxyChannels);
        Assert.Equal(2, result.DuplicatesRemoved);
        Assert.Equal(4, result.Channels.Count);

        // WBRB virtual channels preserved untouched at the front
        Assert.True(result.Channels[0].IsWbrbVirtual);
        Assert.True(result.Channels[0].IsLocal);
        Assert.Equal("2", result.Channels[0].Number);
        Assert.True(result.Channels[1].IsWbrbVirtual);
        Assert.Equal("101", result.Channels[1].Number);

        // FAST deduplicated winners are both from Tubi
        var fast = result.Channels.Where(c => !c.IsWbrbVirtual).ToList();
        Assert.All(fast, c => Assert.Equal("tubi", c.SourceId));
    }

    [Fact]
    public void CombinedLineup_RespectsMaxChannelsAndBuildM3u()
    {
        var virtuals = new[]
        {
            new CombinedChannel { Number = "2", Name = "WCBS", SourceId = "wbrb", TvgId = "rightback.2", StreamUrl = "http://emby/2" },
            new CombinedChannel { Number = "4", Name = "WNBC", SourceId = "wbrb", TvgId = "rightback.4", StreamUrl = "http://emby/4" }
        };
        var src = new M3uProxySource { Id = "pbs", Name = "PBS", SourceUrl = "https://example.com/p.m3u", Offset = 19000, Enabled = true };
        const string m3u = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-chno=\"19001\" tvg-id=\"pbs.e\" tvg-logo=\"https://img/p.png\" group-title=\"Public\",PBS East\nhttps://pbs/east.m3u8\n"
            + "#EXTINF:-1 tvg-chno=\"19002\" tvg-id=\"pbs.w\",PBS West\nhttps://pbs/west.m3u8\n";

        var result = CombinedLineupBuilder.Build(
            virtuals,
            new[] { new CombinedSourceInput { Source = src, RewrittenM3u = m3u } },
            null,
            new CombinedLineupOptions { MaxChannels = 3 });

        Assert.True(result.TruncatedByMaxChannels);
        Assert.Equal(3, result.Channels.Count);
        Assert.Equal("2", result.Channels[0].Number);
        Assert.Equal("4", result.Channels[1].Number);
        Assert.Equal("19001", result.Channels[2].Number);

        string outM3u = CombinedLineupBuilder.BuildM3u(result.Channels);
        Assert.StartsWith("#EXTM3U", outM3u);
        Assert.Contains("tvg-chno=\"19001\"", outM3u);
        Assert.Contains("tvg-logo=\"https://img/p.png\"", outM3u);
        Assert.Contains("https://pbs/east.m3u8", outM3u);
    }

    [Fact]
    public void XmltvMerger_MergesValidSources_IsolatesBrokenSource_AndDecompressesGzip()
    {
        const string wbrbXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <tv>
          <channel id="rightback.2"><display-name>WCBS</display-name></channel>
          <programme start="20261220180000 +0000" stop="20261220190000 +0000" channel="rightback.2">
            <title>Evening News</title>
            <desc>Local NYC news.</desc>
          </programme>
        </tv>
        """;

        const string xumoXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <tv>
          <channel id="xumo.1"><display-name>NBC News NOW</display-name></channel>
          <programme start="20261220180000 +0000" stop="20261220190000 +0000" channel="xumo.1">
            <title>Top Story</title>
            <icon src="https://img/top.jpg" />
          </programme>
          <programme start="20261220190000 +0000" stop="20261220200000 +0000" channel="xumo.1">
            <title>Next Hour</title>
          </programme>
        </tv>
        """;

        // Verify gzip decompression round-trip
        byte[] gzBytes;
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionMode.Compress, true))
            {
                var raw = System.Text.Encoding.UTF8.GetBytes(xumoXml);
                gz.Write(raw, 0, raw.Length);
            }
            gzBytes = ms.ToArray();
        }
        string decompressed = XmltvMerger.DecompressIfGzipped(gzBytes);
        Assert.Contains("Top Story", decompressed);

        var merged = XmltvMerger.Merge(new[]
        {
            new XmltvSourceInput { SourceId = "wbrb", XmlContent = wbrbXml },
            new XmltvSourceInput { SourceId = "broken", XmlContent = "<tv><unclosed>" },
            new XmltvSourceInput { SourceId = "xumo", XmlContent = decompressed }
        });

        Assert.Equal(2, merged.SourcesMerged);
        Assert.Single(merged.SourceErrors);
        Assert.Equal(2, merged.ChannelCount);
        Assert.Equal(3, merged.ProgrammeCount);
        Assert.Contains("Evening News", merged.MergedXml);
        Assert.Contains("Top Story", merged.MergedXml);

        // Extract Now/Next at 18:30 UTC (50% progress)
        var nowNext = XmltvMerger.ExtractNowNext(merged.MergedXml, new DateTime(2026, 12, 20, 18, 30, 0, DateTimeKind.Utc));
        Assert.True(nowNext.ContainsKey("xumo.1"));
        Assert.Equal("Top Story", nowNext["xumo.1"].Current.Title);
        Assert.Equal(50.0, nowNext["xumo.1"].Current.ProgressPercent);
        Assert.Equal("https://img/top.jpg", nowNext["xumo.1"].Current.IconUrl);
        Assert.Equal("Next Hour", nowNext["xumo.1"].Next.Title);
    }

    [Fact]
    public void CombinedLineup_HideOfflineAndSourceFilterAndGlobalNumberCollisions()
    {
        var virtuals = new[]
        {
            new CombinedChannel { Number = "2", Name = "WCBS", SourceId = "wbrb", TvgId = "rightback.2", StreamUrl = "http://emby/2" }
        };
        var srcA = new M3uProxySource { Id = "xumo", Name = "Xumo", SourceUrl = "https://example.com/x.m3u", Offset = 11000, Enabled = true };
        var srcB = new M3uProxySource { Id = "tubi", Name = "Tubi", SourceUrl = "https://example.com/t.m3u", Offset = 11000, Enabled = true };

        // Both sources emit channel 11001; xumo also has an offline stream
        const string m3uA = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-chno=\"11001\" tvg-id=\"x.1\",Xumo One\nhttps://xumo/1.m3u8\n"
            + "#EXTINF:-1 tvg-chno=\"11002\" tvg-id=\"x.2\",Xumo Dead\nhttps://xumo/dead.m3u8\n";
        const string m3uB = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-chno=\"11001\" tvg-id=\"t.1\",Tubi One\nhttps://tubi/1.m3u8\n";

        var tracker = new StreamHealthTracker();
        tracker.RecordProbeResult("xumo", "https://xumo/dead.m3u8", "Xumo Dead", new StreamProbeResult { IsOnline = false, StatusCode = 404 }, 1);

        var res = CombinedLineupBuilder.Build(
            virtuals,
            new[]
            {
                new CombinedSourceInput { Source = srcA, RewrittenM3u = m3uA },
                new CombinedSourceInput { Source = srcB, RewrittenM3u = m3uB }
            },
            tracker,
            new CombinedLineupOptions { HideOffline = true });

        Assert.Equal(1, res.OfflineExcluded);
        Assert.Equal(3, res.Channels.Count);
        var numbers = res.Channels.Select(c => c.Number).ToList();
        Assert.Equal(numbers.Count, numbers.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(res.Channels, c => c.Name == "Xumo Dead");

        // SourceFilter restricts to tubi only (plus WBRB virtual)
        var filtered = CombinedLineupBuilder.Build(
            virtuals,
            new[]
            {
                new CombinedSourceInput { Source = srcA, RewrittenM3u = m3uA },
                new CombinedSourceInput { Source = srcB, RewrittenM3u = m3uB }
            },
            tracker,
            new CombinedLineupOptions { SourceFilter = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tubi" } });

        Assert.Equal(2, filtered.Channels.Count);
        Assert.Contains(filtered.Channels, c => c.SourceId == "wbrb");
        Assert.Contains(filtered.Channels, c => c.SourceId == "tubi");
    }

    [Fact]
    public void XmltvMerger_FiltersAllowedChannelIds_AndParsesTimezoneOffsets()
    {
        const string xml = """
        <?xml version="1.0" encoding="utf-8"?>
        <tv>
          <channel id="keep.1"><display-name>Keep</display-name></channel>
          <channel id="drop.2"><display-name>Drop</display-name></channel>
          <programme start="20261220130000 -0500" stop="20261220140000 -0500" channel="keep.1">
            <title>Afternoon Show</title>
          </programme>
          <programme start="20261220130000 -0500" stop="20261220140000 -0500" channel="drop.2">
            <title>Ignored Show</title>
          </programme>
        </tv>
        """;

        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "keep.1" };
        var merged = XmltvMerger.Merge(new[] { new XmltvSourceInput { SourceId = "s", XmlContent = xml } }, allowed);
        Assert.Equal(1, merged.ChannelCount);
        Assert.Equal(1, merged.ProgrammeCount);
        Assert.Contains("Afternoon Show", merged.MergedXml);
        Assert.DoesNotContain("Ignored Show", merged.MergedXml);

        // 13:15 -0500 == 18:15 UTC -> 25% into 1-hour show
        var nn = XmltvMerger.ExtractNowNext(merged.MergedXml, new DateTime(2026, 12, 20, 18, 15, 0, DateTimeKind.Utc));
        Assert.True(nn.ContainsKey("keep.1"));
        Assert.Equal("Afternoon Show", nn["keep.1"].Current.Title);
        Assert.Equal(25.0, nn["keep.1"].Current.ProgressPercent);
    }
}
