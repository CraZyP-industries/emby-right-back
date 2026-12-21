using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

/// <summary>v1.3.1: eight verified classic provider dials for Boston, DC, San Francisco, Detroit and Miami,
/// Detroit/Miami ZIP + local stations, and the raised Live TV stream cap (16).</summary>
public class ClassicMarketV131Tests
{
    private static readonly string[] Ids =
    {
        "mtv", "vh1", "nickelodeon", "cartoon-network", "disney-channel", "comedy-central", "usa-network",
        "tnt", "tbs", "syfy", "discovery", "classic-movies", "classic-sports", "tv-land"
    };

    // Order: mtv, vh1, nickelodeon, cartoon-network, disney-channel, comedy-central, usa-network, tnt, tbs, syfy,
    // discovery, classic-movies (HBO), classic-sports (ESPN), tv-land. 0 = the source did not list the network.
    public static IEnumerable<object[]> Dials() => new[]
    {
        new object[] { "506", "att-broadband-boston-classic", new[] { 36, 49, 24, 50, 67, 29, 33, 32, 22, 55, 21, 62, 30, 72 } },
        new object[] { "511", "comcast-dc-classic", new[] { 37, 38, 48, 46, 45, 69, 35, 49, 50, 75, 52, 3, 36, 67 } },
        new object[] { "511", "comcast-montgomery-classic", new[] { 72, 73, 59, 58, 56, 69, 47, 48, 12, 75, 53, 38, 42, 74 } },
        new object[] { "511", "cox-fairfax-classic", new[] { 112, 110, 64, 62, 65, 63, 75, 100, 17, 99, 96, 74, 85, 48 } },
        new object[] { "807", "att-cable-sf-classic", new[] { 43, 44, 45, 0, 39, 53, 42, 37, 41, 54, 15, 33, 38, 163 } },
        new object[] { "505", "comcast-detroit-classic", new[] { 55, 56, 46, 47, 19, 13, 49, 26, 24, 69, 25, 20, 11, 1 } },
        new object[] { "505", "twc-farmington-hills-classic", new[] { 52, 54, 57, 58, 72, 63, 60, 35, 36, 56, 44, 0, 29, 64 } },
        new object[] { "528", "adelphia-south-dade-classic", new[] { 62, 63, 59, 60, 20, 61, 55, 54, 14, 0, 57, 2, 44, 0 } },
    };

    [Theory]
    [MemberData(nameof(Dials))]
    public void ClassicProvider_HasTheExactVerifiedDial(string dma, string providerId, int[] expected)
    {
        var p = CableMarketCatalog.ResolveProvider(dma, providerId);
        Assert.Equal(providerId, p.ProviderId);
        Assert.Equal(dma, p.DmaCode);
        Assert.False(p.IsNationalFallback);
        Assert.False(string.IsNullOrWhiteSpace(p.EraNote));
        for (int i = 0; i < Ids.Length; i++)
        {
            if (expected[i] > 0)
            {
                Assert.Equal(expected[i], p.ChannelNumbers[Ids[i]]);
                Assert.DoesNotContain(Ids[i], p.FallbackPresetIds);
            }
            else
            {
                // Not listed by the source: the National Classic Cable number, recorded as a fallback.
                Assert.Contains(Ids[i], p.FallbackPresetIds);
                var preset = CableChannelCatalog.All.First(x => x.Id == Ids[i]);
                Assert.Equal(preset.DefaultClassicCableNumber, p.ChannelNumbers[Ids[i]]);
            }
        }
        Assert.Equal(expected.Count(n => n == 0), p.FallbackPresetIds.Count);
    }

    [Theory]
    [MemberData(nameof(Dials))]
    public void ClassicProvider_ResolvesToFourteenUniqueNumbers_AwayFromLocals(string dma, string providerId, int[] expected)
    {
        Assert.Equal(14, expected.Length);
        var zip = dma switch { "506" => "02108", "511" => "20001", "807" => "94102", "505" => "48226", _ => "33101" };
        var l = new LineupResolver().Resolve(zip);
        Assert.Equal(int.Parse(dma), l.DmaCode);
        var locals = l.Stations.Select(s => s.ChannelNumber.Trim()).ToArray();
        var p = CableMarketCatalog.ResolveProvider(dma, providerId);
        var r = CableChannelCatalog.Resolve(Ids, CableNumberingMode.ClassicCable, locals, null, p);
        Assert.Equal(14, r.Count);
        Assert.Equal(14, r.Select(x => x.Number).Distinct().Count());
        var majors = locals.Select(x => int.Parse(x.Split('.', '-')[0])).ToHashSet();
        Assert.All(r, x => Assert.DoesNotContain(int.Parse(x.Number), majors));
        // A number that is not a local keeps the provider's real dial.
        foreach (var a in r.Where(x => !x.Shifted))
        {
            Assert.Equal(CableMarketCatalog.NumberFor(p, a.Preset).ToString(), a.Number);
        }
    }

    [Theory]
    [InlineData("02108", "506", new[] { "att-broadband-boston-classic", "xfinity-boston" })]
    [InlineData("20001", "511", new[] { "comcast-dc-classic", "comcast-montgomery-classic", "cox-fairfax-classic", "fios-dc" })]
    [InlineData("94102", "807", new[] { "att-cable-sf-classic" })]
    [InlineData("48226", "505", new[] { "comcast-detroit-classic", "twc-farmington-hills-classic" })]
    [InlineData("33101", "528", new[] { "adelphia-south-dade-classic" })]
    public void Markets_ListClassicProvidersFirst_NationalLast(string zip, string dma, string[] expectedIds)
    {
        var l = new LineupResolver().Resolve(zip);
        Assert.Equal(int.Parse(dma), l.DmaCode);
        var providers = CableMarketCatalog.GetProvidersForMarket(l.DmaCode.ToString());
        Assert.Equal(expectedIds.Concat(new[] { CableMarketCatalog.NationalProviderId }), providers.Select(p => p.ProviderId));
        Assert.Equal(expectedIds[0], CableMarketCatalog.ResolveProvider(dma).ProviderId); // default
        Assert.Single(providers.Where(p => p.IsNationalFallback));
    }

    [Fact]
    public void ExistingProviders_AreStillSelectable()
    {
        Assert.Equal("xfinity-boston", CableMarketCatalog.ResolveProvider("506", "xfinity-boston").ProviderId);
        Assert.Equal("fios-dc", CableMarketCatalog.ResolveProvider("511", "fios-dc").ProviderId);
        Assert.Equal(210, CableMarketCatalog.ResolveProvider("511", "fios-dc").ChannelNumbers["mtv"]);
        Assert.Equal(28, CableMarketCatalog.ResolveProvider("506", "xfinity-boston").ChannelNumbers["mtv"]);
        foreach (var id in new[] { "cablevision-hudson-valley-classic", "optimum-hudson", "spectrum-nyc", "fios-ny" })
        {
            Assert.Equal(id, CableMarketCatalog.ResolveProvider("501", id).ProviderId);
        }
        Assert.Equal("comcast-chicago-classic", CableMarketCatalog.ResolveProvider("602").ProviderId);
        Assert.Equal("xfinity-chicago", CableMarketCatalog.ResolveProvider("602", "xfinity-chicago").ProviderId);
        Assert.Equal("comcast-philadelphia-classic", CableMarketCatalog.ResolveProvider("504").ProviderId);
        Assert.Equal("twc-la-conejo-classic", CableMarketCatalog.ResolveProvider("803").ProviderId);
    }

    [Fact]
    public void ProviderFromAnotherNewMarket_IsIgnored()
    {
        Assert.Equal("comcast-detroit-classic", CableMarketCatalog.ResolveProvider("505", "adelphia-south-dade-classic").ProviderId);
        Assert.False(CableMarketCatalog.IsProviderForMarket("528", "comcast-detroit-classic"));
        Assert.True(CableMarketCatalog.IsProviderForMarket("511", "cox-fairfax-classic"));
    }

    [Theory]
    [InlineData("48226", 505, "Detroit, MI")]
    [InlineData("48201", 505, "Detroit, MI")]
    [InlineData("48224", 505, "Detroit, MI")]
    [InlineData("48331", 505, "Detroit, MI")]
    [InlineData("33101", 528, "Miami-Ft. Lauderdale, FL")]
    [InlineData("33131", 528, "Miami-Ft. Lauderdale, FL")]
    [InlineData("33139", 528, "Miami-Ft. Lauderdale, FL")]
    [InlineData("33301", 528, "Miami-Ft. Lauderdale, FL")]
    [InlineData("48226-1234", 505, "Detroit, MI")]
    public void DetroitAndMiamiZips_ResolveToTheirDma(string zip, int dma, string name)
    {
        var l = new LineupResolver().Resolve(zip);
        Assert.Equal(dma, l.DmaCode);
        Assert.Equal(name, l.MarketName);
        Assert.Equal(6, l.Stations.Count);
        Assert.DoesNotContain(l.Notes, n => n.Contains("No built-in station lineup"));
    }

    [Fact]
    public void Detroit_LocalStations_AreTheRealMajorNetworks()
    {
        var l = new LineupResolver().Resolve("48226");
        var map = l.Stations.ToDictionary(s => s.CallSign, s => (s.ChannelNumber, s.Network));
        Assert.Equal(("2", "FOX"), map["WJBK"]);
        Assert.Equal(("4", "NBC"), map["WDIV"]);
        Assert.Equal(("7", "ABC"), map["WXYZ"]);
        Assert.Equal(("62", "CBS"), map["WWJ"]);
        Assert.Equal(("20", "MNT"), map["WMYD"]);
        Assert.Equal(("56", "PBS"), map["WTVS"]);
    }

    [Fact]
    public void Miami_LocalStations_AreTheRealMajorNetworks()
    {
        var l = new LineupResolver().Resolve("33101");
        var map = l.Stations.ToDictionary(s => s.CallSign, s => (s.ChannelNumber, s.Network));
        Assert.Equal(("4", "CBS"), map["WFOR"]);
        Assert.Equal(("6", "NBC"), map["WTVJ"]);
        Assert.Equal(("7", "FOX"), map["WSVN"]);
        Assert.Equal(("10", "ABC"), map["WPLG"]);
        Assert.Equal(("2", "PBS"), map["WPBT"]);
        Assert.Equal(("33", "MNT"), map["WBFS"]);
    }

    [Theory]
    [InlineData(505)]
    [InlineData(528)]
    public void DmaOverride_UsesTheNewStationLineups(int dma)
    {
        var l = new LineupResolver().Resolve("10001", dma);
        Assert.True(l.IsOverride);
        Assert.Equal(6, l.Stations.Count);
        Assert.Equal(l.Stations.Count, l.Stations.Select(s => s.ChannelNumber).Distinct().Count());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(8, 8)]
    [InlineData(9, 9)]
    [InlineData(12, 12)]
    [InlineData(16, 16)]
    [InlineData(17, 16)]
    [InlineData(500, 16)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    public void LiveTvMaxConcurrentStreams_IsClampedToOneThroughSixteen(int value, int expected)
    {
        var src = ReadRepoFile("src/RightBack.Emby/PluginConfiguration.cs");
        Assert.Contains("Math.Max(1, Math.Min(16, value))", src);
        Assert.Equal(expected, Math.Max(1, Math.Min(16, value)));
    }

    [Fact]
    public void StreamCap16_IsConsistentAcrossConfigPageReadmeAndDefault()
    {
        var cfg = ReadRepoFile("src/RightBack.Emby/PluginConfiguration.cs");
        var html = ReadRepoFile("src/RightBack.Emby/Configuration/configPage.html");
        var js = ReadRepoFile("src/RightBack.Emby/Configuration/configPage.js");
        var readme = ReadRepoFile("README.md");
        Assert.DoesNotContain("Math.Min(8, value)", cfg);
        Assert.Contains("private int _liveTvMaxConcurrentStreams = 2;", cfg); // default unchanged
        Assert.Contains("id=\"txtLiveTvMaxConcurrentStreams\" label=\"Maximum simultaneous Live TV streams (1-16)\" min=\"1\" max=\"16\"", html);
        Assert.Contains("Math.max(1, Math.min(16, Math.round(num(page, '#txtLiveTvMaxConcurrentStreams'", js);
        Assert.DoesNotContain("Math.min(8, Math.round(num(page, '#txtLiveTvMaxConcurrentStreams'", js);
        Assert.Contains("`LiveTvMaxConcurrentStreams` (1-16)", readme);
        Assert.DoesNotContain("`LiveTvMaxConcurrentStreams` (1-8)", readme);
    }

    private static string ReadRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, relative.Replace('/', Path.DirectorySeparatorChar)));
    }
}
