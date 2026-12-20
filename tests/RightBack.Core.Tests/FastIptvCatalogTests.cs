using System;
using System.Collections.Generic;
using System.Linq;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests;

public class FastIptvCatalogTests
{
    [Fact]
    public void Catalog_Has12VerifiedSources_WithSafeUrlsAndUniqueOffsets()
    {
        var all = FastIptvCatalog.All;
        Assert.Equal(12, all.Count);

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var offsets = new HashSet<int>();
        foreach (var entry in all)
        {
            Assert.True(ids.Add(entry.Id), $"Duplicate catalog id {entry.Id}");
            Assert.True(offsets.Add(entry.Offset), $"Duplicate catalog offset {entry.Offset}");
            Assert.True(entry.Offset >= 5000);
            Assert.Equal("broadcast", entry.ReservePreset);

            var src = entry.ToProxySource();
            Assert.True(src.HasSafeUrl, $"Unsafe M3U URL for {entry.Id}");
            Assert.True(src.HasSafeEpgUrl, $"Unsafe EPG URL for {entry.Id}");
            Assert.Equal(100, src.EffectiveMinChannelNumber);
        }

        var lg = FastIptvCatalog.FindById("lg");
        Assert.NotNull(lg);
        Assert.True(lg!.ShiftAll);
        Assert.Equal(21000, lg.Offset);

        var tubi = FastIptvCatalog.FindById("tubi");
        Assert.NotNull(tubi);
        Assert.False(string.IsNullOrWhiteSpace(tubi!.Caveat));
    }

    [Fact]
    public void FreshInstall_EmptyEnabledCatalog_ReturnsNoSources()
    {
        var resolved = FastIptvCatalog.ResolveEffectiveSources(string.Empty, string.Empty);
        Assert.Empty(resolved);
    }

    [Fact]
    public void ParseEnabledIds_SupportsCommaSeparatedAndJsonArray()
    {
        var csv = FastIptvCatalog.ParseEnabledIds("Xumo, tubi; pbs, unknown_source");
        Assert.Equal(3, csv.Count);
        Assert.Contains("xumo", csv);
        Assert.Contains("tubi", csv);
        Assert.Contains("pbs", csv);

        var json = FastIptvCatalog.ParseEnabledIds("[\"pluto\", \"TCL\", \"nope\"]");
        Assert.Equal(2, json.Count);
        Assert.Contains("pluto", json);
        Assert.Contains("tcl", json);
    }

    [Fact]
    public void CustomSources_AlwaysTakePrecedenceOverCatalogDefaults()
    {
        string customJson = """
        [
          {"id":"xumo","name":"My Custom Xumo","sourceUrl":"https://example.com/xumo.m3u","offset":11900,"enabled":true},
          {"id":"tubi","name":"Disabled Tubi","sourceUrl":"https://example.com/tubi.m3u","offset":13900,"enabled":false},
          {"id":"custom1","name":"Custom Feed","sourceUrl":"https://example.com/c.m3u","epgUrl":"https://example.com/c.xml","offset":35000,"enabled":true}
        ]
        """;

        var resolved = FastIptvCatalog.ResolveEffectiveSources(customJson, "xumo,tubi,pbs");

        Assert.Equal(4, resolved.Count);

        var xumo = resolved.Single(r => r.Source.Id == "xumo");
        Assert.False(xumo.FromCatalog);
        Assert.True(xumo.HasCustomOverride);
        Assert.Equal(11900, xumo.Source.Offset);
        Assert.Equal("https://example.com/xumo.m3u", xumo.Source.SourceUrl);
        // Inherits catalog EPG URL fallback when custom omits epgUrl
        Assert.Equal(FastIptvCatalog.FindById("xumo")!.EpgUrl, xumo.Source.EpgUrl);

        var tubi = resolved.Single(r => r.Source.Id == "tubi");
        Assert.False(tubi.Source.Enabled);
        Assert.True(tubi.HasCustomOverride);

        var pbs = resolved.Single(r => r.Source.Id == "pbs");
        Assert.True(pbs.FromCatalog);
        Assert.False(pbs.HasCustomOverride);
        Assert.Equal(19000, pbs.Source.Offset);

        var custom1 = resolved.Single(r => r.Source.Id == "custom1");
        Assert.Equal("https://example.com/c.xml", custom1.Source.EpgUrl);
    }

    [Fact]
    public void AllCatalogSources_ProtectBroadcastChannels1To99()
    {
        const string lowNumberPlaylist = "#EXTM3U\n"
            + "#EXTINF:-1 tvg-chno=\"2\" tvg-id=\"ch2\",Low Ch 2\nhttps://example.com/2.m3u8\n"
            + "#EXTINF:-1 tvg-chno=\"13\" tvg-id=\"ch13\",Low Ch 13\nhttps://example.com/13.m3u8\n"
            + "#EXTINF:-1 tvg-id=\"unnum\",Unnumbered\nhttps://example.com/u.m3u8\n";

        var locals = new[] { "2", "4", "5", "7", "9", "11", "13", "101", "102" };

        foreach (var entry in FastIptvCatalog.All)
        {
            var rewritten = M3uProxyRewriter.Rewrite(lowNumberPlaylist, entry.ToProxySource(), locals);
            var parsed = M3uProxyRewriter.ParseEntries(rewritten.RewrittenM3u);
            Assert.Equal(3, parsed.Count);
            foreach (var p in parsed)
            {
                Assert.True(int.TryParse(p.Number, out int num));
                Assert.True(num >= 100, $"Catalog source {entry.Id} produced reserved channel number {num}");
                Assert.NotEqual(101, num);
                Assert.NotEqual(102, num);
            }
        }
    }
}
