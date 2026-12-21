using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class CableMarketCatalogTests
{
    private static readonly string[] Ids =
    {
        "mtv", "vh1", "nickelodeon", "cartoon-network", "disney-channel", "comedy-central", "usa-network",
        "tnt", "tbs", "syfy", "discovery", "classic-movies", "classic-sports", "tv-land"
    };

    private static string[] LocalsFor(string zip)
    {
        var l = new LineupResolver().Resolve(zip);
        return l.Stations.Where(s => !string.IsNullOrWhiteSpace(s.ChannelNumber)).Select(s => s.ChannelNumber.Trim()).ToArray();
    }

    private static Dictionary<string, string> Classic(string zip, string? provider, IDictionary<string, string>? custom = null, IEnumerable<string>? extraReserved = null)
    {
        var l = new LineupResolver().Resolve(zip);
        var p = CableMarketCatalog.ResolveProvider(l.DmaCode?.ToString(), provider);
        var reserved = LocalsFor(zip).Concat(extraReserved ?? Array.Empty<string>());
        return CableChannelCatalog.Resolve(Ids, CableNumberingMode.ClassicCable, reserved, custom, p)
            .ToDictionary(a => a.Preset.Id, a => a.Number);
    }

    [Fact]
    public void Zip12590_ResolvesFourNyProviders_ClassicCablevisionFirst_NationalLast()
    {
        var l = new LineupResolver().Resolve("12590");
        Assert.Equal(501, l.DmaCode);
        var providers = CableMarketCatalog.GetProvidersForMarket(l.DmaCode.ToString());
        Assert.Equal(new[] { "cablevision-hudson-valley-classic", "optimum-hudson", "spectrum-nyc", "fios-ny", CableMarketCatalog.NationalProviderId }, providers.Select(p => p.ProviderId));
        Assert.Equal(5, providers.Count);
        Assert.Equal("Cablevision Hudson Valley (Classic 90s/2000s)", providers[0].ProviderName);
        Assert.Contains("Optimum", providers[1].ProviderName);
        Assert.Contains("Spectrum", providers[2].ProviderName);
        Assert.Contains("Fios", providers[3].ProviderName);
        Assert.True(providers[4].IsNationalFallback);
        Assert.Equal(1, providers.Count(p => p.IsNationalFallback));
        Assert.All(providers, p => Assert.False(string.IsNullOrWhiteSpace(p.EraNote)));
    }

    [Fact]
    public void NyProviders_HaveDistinctRealHometownDials()
    {
        var optimum = Classic("12590", "optimum-hudson");
        var spectrum = Classic("12590", "spectrum-nyc");
        var fios = Classic("12590", "fios-ny");

        // Researched numbers (see README for sources).
        Assert.Equal("53", optimum["mtv"]);
        Assert.Equal("121", optimum["nickelodeon"]);
        Assert.Equal("37", optimum["tnt"]);
        Assert.Equal("301", optimum["classic-movies"]);
        Assert.Equal("20", spectrum["mtv"]);
        Assert.Equal("6", spectrum["nickelodeon"]);
        Assert.Equal("3", spectrum["tnt"]);
        Assert.Equal("511", spectrum["classic-movies"]);
        Assert.Equal("210", fios["mtv"]);
        Assert.Equal("252", fios["nickelodeon"]);
        Assert.Equal("51", fios["tnt"]);
        Assert.Equal("400", fios["classic-movies"]);

        Assert.NotEqual(optimum["mtv"], spectrum["mtv"]);
        Assert.NotEqual(spectrum["mtv"], fios["mtv"]);
        Assert.NotEqual(optimum["mtv"], fios["mtv"]);
        Assert.NotEqual(string.Join(",", optimum.Values), string.Join(",", spectrum.Values));
        Assert.NotEqual(string.Join(",", spectrum.Values), string.Join(",", fios.Values));
    }

    [Fact]
    public void ClassicCablevisionHudsonValley_IsDistinctFromOptimum2026()
    {
        var classic = Classic("12590", "cablevision-hudson-valley-classic");
        var optimum = Classic("12590", "optimum-hudson");
        var defaultDial = Classic("12590", null);
        Assert.Equal(classic, defaultDial);

        // Verified Dutchess County lineup (3/26/2009, Cablevision of Wappingers Falls).
        Assert.Equal("53", classic["mtv"]);
        Assert.Equal("52", classic["vh1"]);
        Assert.Equal("33", classic["nickelodeon"]);
        Assert.Equal("32", classic["cartoon-network"]);
        Assert.Equal("56", classic["disney-channel"]);
        Assert.Equal("50", classic["comedy-central"]);
        Assert.Equal("38", classic["usa-network"]);
        Assert.Equal("37", classic["tnt"]);
        Assert.Equal("39", classic["tbs"]);
        Assert.Equal("48", classic["syfy"]);
        Assert.Equal("27", classic["discovery"]);
        Assert.Equal("82", classic["classic-movies"]);
        Assert.Equal("36", classic["classic-sports"]);
        Assert.Equal("34", classic["tv-land"]);

        // What changed by Optimum 2026: Nickelodeon, Disney Channel, Sci-Fi/Syfy and HBO moved; the rest stayed put.
        var changed = Ids.Where(i => classic[i] != optimum[i]).OrderBy(i => i).ToArray();
        Assert.Equal(new[] { "classic-movies", "disney-channel", "nickelodeon", "syfy" }, changed);
        Assert.NotEqual(string.Join(",", classic.Values), string.Join(",", optimum.Values));
    }

    [Fact]
    public void DefaultProviderForZip12590_IsClassicCablevisionHudsonValley()
    {
        var p = CableMarketCatalog.ResolveProvider("501");
        Assert.Equal("cablevision-hudson-valley-classic", p.ProviderId);
        Assert.Equal("cablevision-hudson-valley-classic", CableMarketCatalog.ResolveProvider("501", "").ProviderId);
        Assert.Equal("optimum-hudson", CableMarketCatalog.ResolveProvider("501", "optimum-hudson").ProviderId);
        Assert.Equal("fios-ny", CableMarketCatalog.ResolveProvider("501", "FIOS-NY").ProviderId);
    }

    [Fact]
    public void EveryProvider_ListsAll14Presets_WithUniquePositiveNumbers()
    {
        foreach (var dma in new[] { "501", "602", "506", "511", "504", "803", "999" })
        {
            foreach (var p in CableMarketCatalog.GetProvidersForMarket(dma))
            {
                Assert.Equal(14, p.ChannelNumbers.Count);
                foreach (var id in Ids)
                {
                    Assert.True(p.ChannelNumbers.ContainsKey(id), p.ProviderId + " lacks " + id);
                    Assert.True(p.ChannelNumbers[id] > 0);
                }
                Assert.Equal(14, p.ChannelNumbers.Values.Distinct().Count());
            }
        }
    }

    [Fact]
    public void DifferentMarkets_ProduceDifferentAuthenticDials()
    {
        var ny = Classic("12590", null);          // Classic Cablevision Hudson Valley (default)
        var chicago = Classic("60601", "xfinity-chicago");     // Xfinity Chicago (2026)
        var boston = Classic("02108", "xfinity-boston");      // Xfinity Boston (no longer the default)
        var dc = Classic("20001", "fios-dc");          // Fios DC (no longer the default)

        Assert.Equal("53", ny["mtv"]);
        Assert.Equal("76", chicago["mtv"]);
        Assert.Equal("28", boston["mtv"]);
        Assert.Equal("210", dc["mtv"]);
        Assert.Equal("54", chicago["nickelodeon"]);
        // Boston Xfinity dial has Nick on 25, but 25 is also a Boston local (WFXT) in the OTA lineup, so the resolved number moves.
        Assert.Equal(25, CableMarketCatalog.ResolveProvider("506", "xfinity-boston").ChannelNumbers["nickelodeon"]);
        Assert.NotEqual("25", boston["nickelodeon"]);
        Assert.Equal("3", chicago["classic-sports"]);
        Assert.Equal("49", boston["classic-sports"]);

        var dials = new[] { ny, chicago, boston, dc }.Select(d => string.Join(",", Ids.Select(i => d[i]))).ToArray();
        Assert.Equal(4, dials.Distinct().Count());
    }

    [Fact]
    public void ProviderFromAnotherMarket_IsIgnored()
    {
        Assert.Equal("comcast-chicago-classic", CableMarketCatalog.ResolveProvider("602", "fios-ny").ProviderId);
        Assert.False(CableMarketCatalog.IsProviderForMarket("602", "fios-ny"));
        Assert.True(CableMarketCatalog.IsProviderForMarket("501", "spectrum-nyc"));
        Assert.True(CableMarketCatalog.IsProviderForMarket("602", CableMarketCatalog.NationalProviderId));
        Assert.False(CableMarketCatalog.IsProviderForMarket("501", ""));
    }

    [Theory]
    [InlineData("999")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("abc")]
    public void UnknownDma_FallsBackToNationalClassicCable(string? dma)
    {
        var providers = CableMarketCatalog.GetProvidersForMarket(dma!);
        Assert.Single(providers);
        var p = CableMarketCatalog.ResolveProvider(dma!, "optimum-hudson");
        Assert.Equal(CableMarketCatalog.NationalProviderId, p.ProviderId);
        Assert.True(p.IsNationalFallback);
        foreach (var preset in CableChannelCatalog.All)
        {
            Assert.Equal(preset.DefaultClassicCableNumber, p.ChannelNumbers[preset.Id]);
        }
    }

    [Fact]
    public void NationalFallback_MatchesTheOldV12ClassicNumbers()
    {
        var old = CableChannelCatalog.Resolve(Ids, CableNumberingMode.ClassicCable, Array.Empty<string>()).ToDictionary(a => a.Preset.Id, a => a.Number);
        var national = CableChannelCatalog.Resolve(Ids, CableNumberingMode.ClassicCable, Array.Empty<string>(), null, CableMarketCatalog.National()).ToDictionary(a => a.Preset.Id, a => a.Number);
        Assert.Equal(old, national);
        Assert.Equal("33", national["mtv"]);
        Assert.Equal("25", national["nickelodeon"]);
    }

    [Fact]
    public void LocalCollision_StillShiftsRealDial()
    {
        // Boston Xfinity puts Nickelodeon on 25; pretend a local uses 25.
        var provider = CableMarketCatalog.ResolveProvider("506", "xfinity-boston");
        var a = CableChannelCatalog.Resolve(Ids, CableNumberingMode.ClassicCable, new[] { "25" }, null, provider)
            .First(x => x.Preset.Id == "nickelodeon");
        Assert.True(a.Shifted);
        Assert.Equal("25", a.PreferredNumber);
        Assert.Equal("26", a.Number);
    }

    [Theory]
    [InlineData("60601")]
    [InlineData("02108")]
    [InlineData("20001")]
    [InlineData("12590")]
    public void RealMarketLocals_AreNeverUsed_AndNumbersStayUnique(string zip)
    {
        var locals = LocalsFor(zip);
        foreach (var provider in CableMarketCatalog.GetProvidersForMarket(new LineupResolver().Resolve(zip).DmaCode.ToString()))
        {
            var result = CableChannelCatalog.Resolve(Ids, CableNumberingMode.ClassicCable, locals, null, provider);
            Assert.Equal(14, result.Count);
            Assert.Equal(14, result.Select(r => r.Number).Distinct().Count());
            var majors = locals.Select(l => int.Parse(l.Split('.', '-')[0])).ToHashSet();
            Assert.All(result, r => Assert.DoesNotContain(int.Parse(r.Number), majors));
        }
    }

    [Fact]
    public void ChicagoTnt_OnLocal32_MovesOffTheLocal()
    {
        // Xfinity Chicago has TNT on 32, which is also a local UHF station in the Chicago lineup.
        var locals = LocalsFor("60601");
        Assert.Contains("32", locals);
        var tnt = Classic("60601", "xfinity-chicago")["tnt"];
        Assert.NotEqual("32", tnt);
    }

    [Fact]
    public void CustomNumbers_TakeTopPriority_OverTheProviderDial()
    {
        // Boston: MTV 28, VH1 29. The user puts VH1 on 28 and MTV on 99.
        var custom = new Dictionary<string, string> { ["vh1"] = "28", ["mtv"] = "99" };
        var d = Classic("02108", "xfinity-boston", custom);
        Assert.Equal("28", d["vh1"]);
        Assert.Equal("99", d["mtv"]);

        // A provider slot taken by a custom number moves the provider preset instead of the user's number.
        var custom2 = new Dictionary<string, string> { ["vh1"] = "28" };
        var d2 = Classic("02108", "xfinity-boston", custom2);
        Assert.Equal("28", d2["vh1"]);
        Assert.NotEqual("28", d2["mtv"]);
        Assert.Equal(14, d2.Values.Distinct().Count());
    }

    [Fact]
    public void CustomNumber_OnALocal_StillMoves()
    {
        var custom = new Dictionary<string, string> { ["mtv"] = "4" };
        var a = CableChannelCatalog.Resolve(Ids, CableNumberingMode.ClassicCable, new[] { "4" }, custom, CableMarketCatalog.ResolveProvider("501"))
            .First(x => x.Preset.Id == "mtv");
        Assert.True(a.IsCustom);
        Assert.True(a.Shifted);
        Assert.NotEqual("4", a.Number);
    }

    [Fact]
    public void DigitalAndCrtUhf_AreUnchangedByTheProvider()
    {
        var provider = CableMarketCatalog.ResolveProvider("501", "fios-ny");
        var locals = LocalsFor("12590");

        var digitalWith = CableChannelCatalog.Resolve(Ids, CableNumberingMode.Digital, locals, null, provider).Select(a => a.Number);
        var digitalWithout = CableChannelCatalog.Resolve(Ids, CableNumberingMode.Digital, locals).Select(a => a.Number);
        Assert.Equal(digitalWithout, digitalWith);
        Assert.Equal(Enumerable.Range(201, 14).Select(n => n.ToString()), digitalWith);

        var crtWith = CableChannelCatalog.Resolve(Ids, CableNumberingMode.CrtUhf, locals, null, provider).Select(a => a.Number);
        var crtWithout = CableChannelCatalog.Resolve(Ids, CableNumberingMode.CrtUhf, locals).Select(a => a.Number);
        Assert.Equal(crtWithout, crtWith);
        Assert.Equal("14", crtWith.First());
    }

    [Fact]
    public void Apply_UsesTheProviderDial_AndKeepsOtherChannels()
    {
        var existing = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "Classic TV" }
        };
        var provider = CableMarketCatalog.ResolveProvider("501", "spectrum-nyc");
        var result = CableChannelCatalog.Apply(existing, new[] { "mtv", "nickelodeon" }, CableNumberingMode.ClassicCable,
            LocalsFor("12590"), null, false, true, provider);
        Assert.Equal("20", result.Channels.First(c => c.Id == "mtv").Number);
        Assert.Equal("6", result.Channels.First(c => c.Id == "nickelodeon").Number);
        Assert.Contains(result.Channels, c => c.Id == "classic-tv" && c.Number == "101");
    }

    [Fact]
    public void ReservedNumbers_HaveNoDuplicates()
    {
        var merged = VirtualChannelNumbering.DistinctNumbers(new[] { "2", "4", "5", " 4 ", "2", "", null!, "11", "5" });
        Assert.Equal(new[] { "2", "4", "5", "11" }, merged);
        Assert.Empty(VirtualChannelNumbering.DistinctNumbers(null!));
    }
}
