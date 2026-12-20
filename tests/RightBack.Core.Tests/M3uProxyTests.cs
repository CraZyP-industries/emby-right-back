using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class M3uProxyTests
{
    private static string Entry(string attrs, string name, string url) => "#EXTINF:-1 " + attrs + "," + name + "\n" + url + "\n";

    private static Dictionary<string, string> Numbers(string m3u)
    {
        var map = new Dictionary<string, string>();
        foreach (var raw in m3u.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("#EXTINF")) continue;
            int comma = line.LastIndexOf(',');
            var name = line.Substring(comma + 1);
            var m = System.Text.RegularExpressions.Regex.Match(line.Substring(0, comma), "(tvg-chno|channel-number|chno)=\"([^\"]*)\"|(tvg-chno|channel-number|chno)=([^\\s,]+)");
            map[name] = m.Success ? (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value) : "";
        }
        return map;
    }

    private static readonly string[] Wbrb = { "2", "4", "5", "7", "9", "11", "13", "101", "102" };

    [Fact]
    public void ShiftsLowChannels_LeavesHighOnesAlone()
    {
        var m3u = "#EXTM3U\n"
            + Entry("tvg-chno=\"5\"", "P5", "http://a/5")
            + Entry("tvg-chno=\"10\"", "P10", "http://a/10")
            + Entry("tvg-chno=\"15\"", "P15", "http://a/15")
            + Entry("tvg-chno=\"24\"", "P24", "http://a/24")
            + Entry("tvg-chno=\"50\"", "P50", "http://a/50")
            + Entry("tvg-chno=\"80\"", "P80", "http://a/80")
            + Entry("tvg-chno=\"83\"", "UHF83", "http://a/83")
            + Entry("tvg-chno=\"150\"", "P150", "http://a/150")
            + Entry("tvg-chno=\"200\"", "P200", "http://a/200")
            + Entry("tvg-chno=\"9000\"", "P9000", "http://a/9000");
        var r = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource { Id = "pluto" }, Wbrb);
        var n = Numbers(r.RewrittenM3u);
        Assert.Equal("5005", n["P5"]);
        Assert.Equal("5010", n["P10"]);
        Assert.Equal("5015", n["P15"]);
        Assert.Equal("5024", n["P24"]);
        Assert.Equal("5050", n["P50"]);
        Assert.Equal("5080", n["P80"]);
        Assert.Equal("5083", n["UHF83"]);
        Assert.Equal("150", n["P150"]);
        Assert.Equal("200", n["P200"]);
        Assert.Equal("9000", n["P9000"]);
        Assert.Equal(10, r.TotalChannels);
        Assert.Equal(7, r.ShiftedChannels);
        Assert.Equal(0, r.UnnumberedAssigned);
    }

    [Fact]
    public void ShiftsChannelsMatchingActiveWbrbNumbersAboveMin()
    {
        var m3u = "#EXTM3U\n" + Entry("tvg-chno=\"101\"", "X101", "http://a/1") + Entry("tvg-chno=\"102\"", "X102", "http://a/2") + Entry("tvg-chno=\"103\"", "X103", "http://a/3");
        var r = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource(), Wbrb);
        var n = Numbers(r.RewrittenM3u);
        Assert.Equal("5101", n["X101"]);
        Assert.Equal("5102", n["X102"]);
        Assert.Equal("103", n["X103"]);
    }

    [Fact]
    public void PreservesEverythingElseVerbatim()
    {
        var m3u = "#EXTM3U url-tvg=\"https://epg.example/guide.xml\" x-tvg-url=\"https://epg.example/g2.xml\"\n"
            + "#EXTINF:-1 tvg-id=\"pluto-5\" tvg-name=\"Pluto TV Trending\" tvg-logo=\"https://img/logo.png\" tvg-chno=\"5\" group-title=\"Pluto\",Pluto TV Trending Now\n"
            + "#EXTVLCOPT:http-user-agent=Mozilla/5.0\n"
            + "#KODIPROP:inputstream.adaptive.manifest_type=hls\n"
            + "#EXTGRP:Group\n"
            + "# a comment\n"
            + "\n"
            + "https://stream.example/live/5.m3u8?token=abc\n";
        var r = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource(), Wbrb);
        var expected = m3u.Replace("tvg-chno=\"5\"", "tvg-chno=\"5005\"");
        Assert.Equal(expected, r.RewrittenM3u);
    }

    [Fact]
    public void HandlesSubchannels_Unquoted_ChannelNumber_Chno_AndCrlf()
    {
        var m3u = "#EXTM3U\r\n"
            + "#EXTINF:-1 tvg-chno=\"5.1\",Sub51\r\nhttp://a/1\r\n"
            + "#EXTINF:-1 tvg-chno=13.2,Sub132\r\nhttp://a/2\r\n"
            + "#EXTINF:-1 tvg-chno=\"2-1\",Sub21\r\nhttp://a/3\r\n"
            + "#EXTINF:-1 channel-number=\"7\",Chan7\r\nhttp://a/4\r\n"
            + "#EXTINF:-1 chno=\"9\",Chno9\r\nhttp://a/5\r\n"
            + "#EXTINF:-1 tvg-chno=\"20.3\",High\r\nhttp://a/6\r\n";
        var r = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource(), null);
        var n = Numbers(r.RewrittenM3u);
        Assert.Equal("5005.1", n["Sub51"]);
        Assert.Equal("5013.2", n["Sub132"]);
        Assert.Equal("5002-1", n["Sub21"]);
        Assert.Equal("5007", n["Chan7"]);
        Assert.Equal("5009", n["Chno9"]);
        Assert.Equal("5020.3", n["High"]);
        Assert.Contains("channel-number=\"5007\"", r.RewrittenM3u);
        Assert.Contains("\r\n", r.RewrittenM3u);
        Assert.DoesNotContain("\n\n", r.RewrittenM3u.Replace("\r\n", "\n"));
    }

    [Fact]
    public void MissingNumbers_GetSafeHighNumbers()
    {
        var m3u = "#EXTM3U\n" + Entry("tvg-id=\"a\"", "NoNum1", "http://a/1") + Entry("", "NoNum2", "http://a/2") + Entry("tvg-chno=\"5900\"", "Taken", "http://a/3");
        var r = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource(), null);
        var n = Numbers(r.RewrittenM3u);
        Assert.Equal("5901", n["NoNum1"]);
        Assert.Equal("5902", n["NoNum2"]);
        Assert.Equal("5900", n["Taken"]);
        Assert.Equal(2, r.UnnumberedAssigned);
        Assert.Contains("#EXTINF:-1 tvg-chno=\"5901\" tvg-id=\"a\",NoNum1", r.RewrittenM3u);
    }

    [Fact]
    public void ShiftAll_ShiftsEveryNumberedChannel()
    {
        var m3u = "#EXTM3U\n" + Entry("tvg-chno=\"5\"", "A", "u1") + Entry("tvg-chno=\"150\"", "B", "u2") + Entry("tvg-chno=\"9000\"", "C", "u3");
        var r = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource { ShiftAll = true }, null);
        var n = Numbers(r.RewrittenM3u);
        Assert.Equal("5005", n["A"]);
        Assert.Equal("5150", n["B"]);
        Assert.Equal("14000", n["C"]);
        Assert.Equal(3, r.ShiftedChannels);
    }

    [Fact]
    public void Collisions_AreResolved_NoDuplicateOutputNumbers()
    {
        var m3u = "#EXTM3U\n"
            + Entry("tvg-chno=\"5005\"", "High5005", "u1")
            + Entry("tvg-chno=\"5\"", "Low5", "u2")
            + Entry("tvg-chno=\"6\"", "Low6a", "u3")
            + Entry("tvg-chno=\"6\"", "Low6b", "u4")
            + Entry("tvg-chno=\"150\"", "Dup150a", "u5")
            + Entry("tvg-chno=\"150\"", "Dup150b", "u6");
        var r = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource(), null);
        var n = Numbers(r.RewrittenM3u);
        Assert.Equal("5005", n["High5005"]);
        Assert.NotEqual("5005", n["Low5"]);
        var all = n.Values.ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        foreach (var v in all) Assert.True(int.Parse(v) >= 100, v);
    }

    [Fact]
    public void ReservedRanges_AreRespected()
    {
        var src = new M3uProxySource { ReservedNumbers = new List<string> { "5105", "5200-5210" } };
        var m3u = "#EXTM3U\n" + Entry("tvg-chno=\"105\"", "A", "u1") + Entry("tvg-chno=\"200\"", "B", "u2") + Entry("tvg-chno=\"205\"", "C", "u3");
        src.MinChannelNumber = 300;
        var n = Numbers(M3uProxyRewriter.Rewrite(m3u, src, null).RewrittenM3u);
        Assert.Equal("5106", n["A"]);
        Assert.Equal("5211", n["B"]);
        Assert.Equal("5212", n["C"]);
    }

    [Fact]
    public void BroadcastPreset_Reserves1To99_CablePreset_Reserves1To999()
    {
        var m3u = "#EXTM3U\n" + Entry("tvg-chno=\"50\"", "A", "u1") + Entry("tvg-chno=\"250\"", "B", "u2") + Entry("tvg-chno=\"999\"", "C", "u3") + Entry("tvg-chno=\"1200\"", "D", "u4");
        var broadcast = Numbers(M3uProxyRewriter.Rewrite(m3u, new M3uProxySource { ReservePreset = "broadcast" }, null).RewrittenM3u);
        Assert.Equal("5050", broadcast["A"]);
        Assert.Equal("250", broadcast["B"]);
        Assert.Equal("999", broadcast["C"]);

        var cable = new M3uProxySource { ReservePreset = "cable" };
        Assert.Equal(1000, cable.EffectiveMinChannelNumber);
        var c = Numbers(M3uProxyRewriter.Rewrite(m3u, cable, null).RewrittenM3u);
        Assert.Equal("5050", c["A"]);
        Assert.Equal("5250", c["B"]);
        Assert.Equal("5999", c["C"]);
        Assert.Equal("1200", c["D"]);

        var custom = new M3uProxySource { ReservePreset = "cable", MinChannelNumber = 100 };
        Assert.Equal(100, custom.EffectiveMinChannelNumber); // explicit min overrides preset
        Assert.Equal(100, new M3uProxySource().EffectiveMinChannelNumber);
    }

    [Fact]
    public void SourceStore_ParsesDefaults_AndRejectsUnsafeUrls()
    {
        var list = M3uProxySourceStore.Parse("[{\"id\":\"Pluto TV\",\"sourceUrl\":\"https://example.com/p.m3u?token=abc\"},{\"id\":\"bad\",\"sourceUrl\":\"file:///etc/passwd\"},{\"id\":\"ftp\",\"sourceUrl\":\"ftp://x/y\"}]");
        Assert.Single(list);
        Assert.Equal("pluto-tv", list[0].Id);
        Assert.True(list[0].Enabled);
        Assert.Equal(5000, list[0].Offset);
        Assert.False(list[0].ShiftAll);
        Assert.Empty(M3uProxySourceStore.Parse("not json"));
        Assert.Equal("https://example.com/p.m3u?token=***", M3uProxySourceStore.MaskUrl("https://example.com/p.m3u?token=abc"));
    }

    [Fact]
    public void VirtualChannel_Tier_IsOptionalAndRoundTrips()
    {
        var parsed = VirtualChannelStore.Parse("[{\"id\":\"mtv\",\"number\":\"301\",\"name\":\"MTV Classic\",\"tier\":\"cable\"},{\"id\":\"wcbs-2\",\"number\":\"2\",\"name\":\"WCBS\"}]");
        Assert.Equal("cable", parsed[0].Tier);
        Assert.Null(parsed[1].Tier);
        Assert.DoesNotContain("tier", VirtualChannelStore.ToJson(new[] { parsed[1] }));
    }

    [Fact]
    public void Zip12590_AndNearbyHudsonValleyZips_ResolveToNewYork501()
    {
        var resolver = new LineupResolver(ZipToDmaTable.CreateStarter());
        foreach (var zip in new[] { "12590", "12533", "12601" })
        {
            var lineup = resolver.Resolve(zip);
            Assert.Equal(501, lineup.DmaCode);
            Assert.Contains(lineup.Stations, s => s.CallSign == "WCBS");
            Assert.Contains(lineup.Stations, s => s.CallSign == "WNET");
        }
    }
}
