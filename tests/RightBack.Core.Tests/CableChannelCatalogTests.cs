using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class CableChannelCatalogTests
{
    private static readonly string[] Nyc = { "2", "4", "5", "7", "9", "11", "13" };
    private static readonly string[] Chicago = { "2", "5", "7", "9", "11", "32", "50" };

    private static string[] AllIds() => CableChannelCatalog.All.Select(p => p.Id).ToArray();

    private static Dictionary<string, string> Numbers(IEnumerable<CableChannelAssignment> a)
        => a.ToDictionary(x => x.Preset.Id, x => x.Number);

    [Fact]
    public void Catalog_HasFourteenCablePresets_WithDocumentedDefaults()
    {
        var all = CableChannelCatalog.All;
        Assert.Equal(14, all.Count);
        Assert.Equal(Enumerable.Range(201, 14), all.Select(p => p.DefaultDigitalNumber));
        Assert.Equal(all.Count, all.Select(p => p.Id).Distinct().Count());
        Assert.All(all, p =>
        {
            Assert.Equal("cable", p.Tier);
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.False(string.IsNullOrWhiteSpace(p.StationAlias));
            Assert.False(string.IsNullOrWhiteSpace(p.Description));
            Assert.Contains(p.ContentType, new[] { "Episode", "Movie", "Mixed" });
            Assert.NotEmpty(p.IncludeGenres);
            Assert.InRange(p.BreakTargetSeconds, VirtualChannelDefinition.MinBreakSeconds, VirtualChannelDefinition.MaxBreakSeconds);
        });
        var classic = all.ToDictionary(p => p.Id, p => p.DefaultClassicCableNumber);
        Assert.Equal(25, classic["nickelodeon"]);
        Assert.Equal(30, classic["usa-network"]);
        Assert.Equal(33, classic["mtv"]);
        Assert.Equal(35, classic["tbs"]);
        Assert.Equal(36, classic["tnt"]);
        Assert.Equal(40, classic["comedy-central"]);
        Assert.Equal(42, classic["cartoon-network"]);
        Assert.Equal(45, classic["syfy"]);
        Assert.Equal(48, classic["discovery"]);
        Assert.Equal(50, classic["vh1"]);
        Assert.Equal(52, classic["disney-channel"]);
        Assert.Equal(55, classic["classic-movies"]);
        Assert.Equal(58, classic["classic-sports"]);
        Assert.Equal(60, classic["tv-land"]);
        Assert.Equal("Movie", all.First(p => p.Id == "classic-movies").ContentType);
    }

    [Fact]
    public void All_ReturnsCopies_SoCallersCannotChangeTheCatalog()
    {
        CableChannelCatalog.All[0].Name = "Changed";
        CableChannelCatalog.All[0].IncludeGenres.Clear();
        Assert.Equal("MTV", CableChannelCatalog.All[0].Name);
        Assert.NotEmpty(CableChannelCatalog.All[0].IncludeGenres);
    }

    [Theory]
    [InlineData(null, CableNumberingMode.Digital)]
    [InlineData("", CableNumberingMode.Digital)]
    [InlineData("digital", CableNumberingMode.Digital)]
    [InlineData("classic-cable", CableNumberingMode.ClassicCable)]
    [InlineData("Classic_Cable", CableNumberingMode.ClassicCable)]
    [InlineData("crt-uhf", CableNumberingMode.CrtUhf)]
    [InlineData("CRT UHF", CableNumberingMode.CrtUhf)]
    [InlineData("bogus", CableNumberingMode.Digital)]
    public void ParseMode_AcceptsApiSpellings(string? value, CableNumberingMode expected)
    {
        Assert.Equal(expected, CableChannelCatalog.ParseMode(value));
        Assert.Equal(expected, CableChannelCatalog.ParseMode(CableChannelCatalog.ModeToString(expected)));
    }

    [Theory]
    [InlineData("501")]
    [InlineData("602")]
    public void Digital_Mode_Uses201To214_NeverShifts_InAnyMarket(string dma)
    {
        var locals = dma == "501" ? Nyc : Chicago;
        var a = CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.Digital, locals);
        Assert.Equal(Enumerable.Range(201, 14).Select(n => n.ToString()), a.Select(x => x.Number));
        Assert.All(a, x => Assert.False(x.Shifted));
    }

    [Fact]
    public void Digital_Mode_ShiftsToNextFreeNumber_WhenAnotherChannelHoldsTheSlot()
    {
        var n = Numbers(CableChannelCatalog.Resolve(new[] { "mtv", "vh1" }, CableNumberingMode.Digital, new[] { "201" }));
        Assert.Equal("202", n["mtv"]); // 201 reserved -> next free
        Assert.Equal("203", n["vh1"]); // its own 202 was taken by MTV
    }

    [Fact]
    public void ClassicCable_Nyc_KeepsIconicSlots_BecauseNoLocalUsesThem()
    {
        var a = CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.ClassicCable, Nyc);
        Assert.All(a, x => Assert.False(x.Shifted));
        Assert.All(a, x => Assert.Equal(x.Preset.DefaultClassicCableNumber.ToString(), x.Number));
    }

    [Fact]
    public void ClassicCable_Chicago_ShiftsVh1OffLocalUhf50_AndLeavesTheRestAlone()
    {
        var a = CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.ClassicCable, Chicago);
        var n = Numbers(a);
        Assert.Equal("51", n["vh1"]);                    // 50 is WFLD-style local UHF 50 -> next free is 51
        Assert.True(a.First(x => x.Preset.Id == "vh1").Shifted);
        Assert.Equal("50", a.First(x => x.Preset.Id == "vh1").PreferredNumber);
        Assert.Equal("33", n["mtv"]);
        Assert.Equal("52", n["disney-channel"]);
        Assert.DoesNotContain(a, x => Chicago.Contains(x.Number));
        Assert.Equal(1, a.Count(x => x.Shifted));
    }

    [Fact]
    public void ClassicCable_LocalOnMtvSlot33_MovesMtvTo34()
    {
        var n = Numbers(CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.ClassicCable, new[] { "33" }));
        Assert.Equal("34", n["mtv"]);
        Assert.Equal("35", n["tbs"]);
    }

    [Fact]
    public void ClassicCable_CascadingCollisions_StayUnique()
    {
        // Locals on 35 and 36 push TBS to 37, TNT to 38 (TNT is assigned before TBS in catalog order).
        var a = CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.ClassicCable, new[] { "35", "36" });
        var n = Numbers(a);
        Assert.Equal(a.Count, n.Values.Distinct().Count());
        Assert.DoesNotContain("35", n.Values);
        Assert.DoesNotContain("36", n.Values);
        Assert.Equal("37", n["tnt"]);
        Assert.Equal("38", n["tbs"]);
    }

    [Fact]
    public void ClassicCable_SubchannelLocal_ReservesItsMajorNumber()
    {
        var n = Numbers(CableChannelCatalog.Resolve(new[] { "mtv" }, CableNumberingMode.ClassicCable, new[] { "33.1" }));
        Assert.Equal("34", n["mtv"]);
    }

    [Fact]
    public void CrtUhf_Nyc_UsesNonAdjacentEvenUhfSlots_14To40()
    {
        var a = CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.CrtUhf, Nyc);
        Assert.Equal(Enumerable.Range(0, 14).Select(i => (14 + 2 * i).ToString()), a.Select(x => x.Number));
        Assert.All(a, x => Assert.False(x.Shifted));
        var nums = a.Select(x => int.Parse(x.Number)).ToList();
        for (int i = 1; i < nums.Count; i++)
        {
            Assert.True(nums[i] - nums[i - 1] >= 2, "adjacent UHF channels " + nums[i - 1] + "/" + nums[i]);
        }
    }

    [Fact]
    public void CrtUhf_Chicago_SkipsUhfLocals32And50_AndTheirNeighbours()
    {
        var a = CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.CrtUhf, Chicago);
        var nums = a.Select(x => int.Parse(x.Number)).ToList();
        foreach (var local in new[] { 32, 50 })
        {
            Assert.DoesNotContain(nums, x => Math.Abs(x - local) <= 1);
        }
        Assert.Equal(nums.Count, nums.Distinct().Count());
        for (int i = 1; i < nums.Count; i++)
        {
            Assert.True(Math.Abs(nums[i] - nums[i - 1]) >= 2);
        }
        Assert.All(nums, x => Assert.InRange(x, 14, 69));
        // Syfy would have been slot 32; it and everything after it move up, deterministically.
        var n = Numbers(a);
        Assert.Equal("14", n["mtv"]);
        Assert.Equal("30", n["tbs"]);
        Assert.Equal("34", n["syfy"]);
        Assert.Equal("42", n["tv-land"]);
        Assert.True(a.First(x => x.Preset.Id == "syfy").Shifted);
        Assert.False(a.First(x => x.Preset.Id == "tbs").Shifted);
    }

    [Fact]
    public void CrtUhf_VhfLocals_DoNotAffectUhfSlots()
    {
        // 13 is VHF high; channel 14 is a different band (470 MHz vs 210 MHz), so it is not an RF neighbour.
        var n = Numbers(CableChannelCatalog.Resolve(new[] { "mtv" }, CableNumberingMode.CrtUhf, new[] { "13" }));
        Assert.Equal("14", n["mtv"]);
    }

    [Fact]
    public void CrtUhf_SelectedSubset_KeepsEachPresetsOwnSlot()
    {
        var n = Numbers(CableChannelCatalog.Resolve(new[] { "nickelodeon", "tnt" }, CableNumberingMode.CrtUhf, Nyc));
        Assert.Equal("18", n["nickelodeon"]); // third preset -> 14 + 2*2
        Assert.Equal("28", n["tnt"]);         // eighth preset -> 14 + 2*7
    }

    [Fact]
    public void CustomNumbers_AreUsed_ForEveryChannel()
    {
        var custom = AllIds().Select((id, i) => (id, n: (300 + i).ToString())).ToDictionary(x => x.id, x => x.n);
        foreach (var mode in new[] { CableNumberingMode.Digital, CableNumberingMode.ClassicCable, CableNumberingMode.CrtUhf })
        {
            var a = CableChannelCatalog.Resolve(AllIds(), mode, Nyc, custom);
            Assert.All(a, x => { Assert.True(x.IsCustom); Assert.False(x.Shifted); Assert.Equal(custom[x.Preset.Id], x.Number); });
        }
    }

    [Fact]
    public void CustomNumber_OnALocal_IsMovedToNextFreeNumber()
    {
        var a = CableChannelCatalog.Resolve(new[] { "mtv" }, CableNumberingMode.Digital, Nyc, new Dictionary<string, string> { { "mtv", "7" } });
        Assert.Equal("8", a[0].Number);
        Assert.True(a[0].Shifted);
        Assert.True(a[0].IsCustom);
        Assert.Equal("7", a[0].PreferredNumber);
    }

    [Fact]
    public void CustomNumber_ClaimsItsSlot_BeforeDefaults_SoOthersMoveAside()
    {
        var a = CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.ClassicCable, Nyc, new Dictionary<string, string> { { "mtv", "35" } });
        var n = Numbers(a);
        Assert.Equal("35", n["mtv"]);
        Assert.Equal("36", n["tnt"]);
        Assert.Equal("37", n["tbs"]);
        Assert.Equal(a.Count, n.Values.Distinct().Count());
    }

    [Fact]
    public void CustomNumber_InvalidValues_AreIgnored()
    {
        var a = CableChannelCatalog.Resolve(new[] { "mtv" }, CableNumberingMode.Digital, Nyc, new Dictionary<string, string> { { "mtv", "abc" }, { "ghost", "5" } });
        Assert.Equal("201", a[0].Number);
        Assert.False(a[0].IsCustom);
        Assert.Null(CableChannelCatalog.NormalizeNumber("0"));
        Assert.Null(CableChannelCatalog.NormalizeNumber("12a"));
        Assert.Null(CableChannelCatalog.NormalizeNumber("1.2.3"));
        Assert.Equal("33", CableChannelCatalog.NormalizeNumber(" 33 "));
        Assert.Equal("33.1", CableChannelCatalog.NormalizeNumber("33.1"));
    }

    [Fact]
    public void Resolve_IsDeterministic_IgnoresUnknownAndDuplicateIds()
    {
        var one = Numbers(CableChannelCatalog.Resolve(new[] { "tnt", "mtv", "MTV", "nope" }, CableNumberingMode.ClassicCable, Chicago));
        var two = Numbers(CableChannelCatalog.Resolve(new[] { "mtv", "tnt" }, CableNumberingMode.ClassicCable, Chicago));
        Assert.Equal(2, one.Count);
        Assert.Equal(one, two);
    }

    [Fact]
    public void BuildChannels_ReturnsCableTierChannels_WithFiltersAndFallback()
    {
        var channels = CableChannelCatalog.BuildChannels(new[] { "mtv", "classic-movies" }, CableNumberingMode.ClassicCable, Chicago);
        Assert.Equal(2, channels.Count);
        var mtv = channels.First(c => c.Id == "mtv");
        Assert.Equal("33", mtv.Number);
        Assert.Equal("cable", mtv.Tier);
        Assert.Equal("cable", mtv.EffectiveTier);
        Assert.True(mtv.Enabled);
        Assert.True(mtv.FallbackToAllWhenEmpty);
        Assert.Contains("Music", mtv.IncludeGenres!);
        Assert.Equal("mtv", mtv.StationAlias);
        Assert.Equal("Movie", channels.First(c => c.Id == "classic-movies").ContentType);
    }

    [Fact]
    public void RealMarketLineups_FromZip_NeverCollideWithCableChannels_InAnyMode()
    {
        var resolver = new LineupResolver();
        foreach (var zip in new[] { "12590", "60601", "90001", "19102", "75201", "20001", "77002" })
        {
            var lineup = resolver.Resolve(zip);
            Assert.NotEmpty(lineup.Stations);
            var locals = lineup.Stations.Select(s => s.ChannelNumber).ToList();
            foreach (var mode in new[] { CableNumberingMode.Digital, CableNumberingMode.ClassicCable, CableNumberingMode.CrtUhf })
            {
                var a = CableChannelCatalog.Resolve(AllIds(), mode, locals);
                Assert.Equal(14, a.Count);
                Assert.DoesNotContain(a, x => locals.Contains(x.Number));
                Assert.Equal(14, a.Select(x => x.Number).Distinct().Count());
            }
        }
    }

    [Fact]
    public void WappingersFalls_ZipResolvesToNyc_AndClassicCableKeepsIconicSlots()
    {
        var lineup = new LineupResolver().Resolve("12590");
        Assert.Equal(501, lineup.DmaCode);
        Assert.Equal(Nyc, lineup.Stations.Select(s => s.ChannelNumber).ToArray());
        var n = Numbers(CableChannelCatalog.Resolve(AllIds(), CableNumberingMode.ClassicCable, lineup.Stations.Select(s => s.ChannelNumber)));
        Assert.Equal("33", n["mtv"]);
    }

    // ---- Apply / merge ----

    private static List<VirtualChannelDefinition> ExistingLineup() => new List<VirtualChannelDefinition>
    {
        new VirtualChannelDefinition { Id = "wcbs", Number = "2", Name = "WCBS 2", Tier = "local" },
        new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV" },
        new VirtualChannelDefinition { Id = "movie-night", Number = "102", Name = "WBRB Movie Night", ContentType = "Movie" }
    };

    [Fact]
    public void Apply_AddsCableChannels_WithoutTouchingLocalsOrCustom()
    {
        var r = CableChannelCatalog.Apply(ExistingLineup(), new[] { "mtv", "tnt" }, CableNumberingMode.Digital, Nyc, null, false);
        Assert.Equal(new[] { "wcbs", "classic-tv", "movie-night", "mtv", "tnt" }, r.Channels.Select(c => c.Id).ToArray());
        Assert.Equal(new[] { "mtv", "tnt" }, r.AddedIds.ToArray());
        Assert.Equal("201", r.Channels.First(c => c.Id == "mtv").Number);
        Assert.Equal("208", r.Channels.First(c => c.Id == "tnt").Number);
        Assert.Equal("2", r.Channels.First(c => c.Id == "wcbs").Number);
    }

    [Fact]
    public void Apply_ExistingCustomChannelNumbers_AreReservedAgainstCableNumbers()
    {
        var existing = ExistingLineup();
        existing.Add(new VirtualChannelDefinition { Id = "my-channel", Number = "33", Name = "Mine" });
        var r = CableChannelCatalog.Apply(existing, new[] { "mtv" }, CableNumberingMode.ClassicCable, Nyc, null, false);
        Assert.Equal("34", r.Channels.First(c => c.Id == "mtv").Number);
    }

    [Fact]
    public void Apply_Twice_UpdatesInPlace_AndRenumbersFromTheNewMode()
    {
        var first = CableChannelCatalog.Apply(ExistingLineup(), new[] { "mtv" }, CableNumberingMode.Digital, Nyc, null, false);
        var second = CableChannelCatalog.Apply(first.Channels, new[] { "mtv" }, CableNumberingMode.ClassicCable, Nyc, null, false);
        Assert.Equal(first.Channels.Count, second.Channels.Count);
        Assert.Equal(new[] { "mtv" }, second.UpdatedIds.ToArray());
        Assert.Empty(second.AddedIds);
        Assert.Equal("33", second.Channels.First(c => c.Id == "mtv").Number);
    }

    [Fact]
    public void Apply_RemoveUnselected_RemovesOnlyCablePresets()
    {
        var first = CableChannelCatalog.Apply(ExistingLineup(), new[] { "mtv", "tnt" }, CableNumberingMode.Digital, Nyc, null, false);
        var second = CableChannelCatalog.Apply(first.Channels, new[] { "tnt" }, CableNumberingMode.Digital, Nyc, null, true);
        Assert.Equal(new[] { "mtv" }, second.RemovedIds.ToArray());
        Assert.DoesNotContain(second.Channels, c => c.Id == "mtv");
        Assert.Contains(second.Channels, c => c.Id == "wcbs");
        Assert.Contains(second.Channels, c => c.Id == "classic-tv");
        Assert.Contains(second.Channels, c => c.Id == "tnt");
        // Without the flag nothing is removed.
        var third = CableChannelCatalog.Apply(first.Channels, new[] { "tnt" }, CableNumberingMode.Digital, Nyc, null, false);
        Assert.Contains(third.Channels, c => c.Id == "mtv");
    }

    [Fact]
    public void Apply_NeverOverwritesACustomChannelThatUsesAPresetId()
    {
        var existing = ExistingLineup();
        existing.Add(new VirtualChannelDefinition { Id = "mtv", Number = "150", Name = "My own MTV", Tier = "custom" });
        var r = CableChannelCatalog.Apply(existing, new[] { "mtv", "vh1" }, CableNumberingMode.Digital, Nyc, null, true);
        Assert.Equal(new[] { "mtv" }, r.SkippedIds.ToArray());
        Assert.Equal("My own MTV", r.Channels.First(c => c.Id == "mtv").Name);
        Assert.Equal("150", r.Channels.First(c => c.Id == "mtv").Number);
        Assert.Contains(r.Channels, c => c.Id == "vh1");
    }

    [Fact]
    public void Apply_UserEditedNumbers_AndMarketLocals_AreHonored()
    {
        var r = CableChannelCatalog.Apply(ExistingLineup(), new[] { "mtv", "vh1" }, CableNumberingMode.ClassicCable, Chicago,
            new Dictionary<string, string> { { "mtv", "77" } }, false, fallbackToAllWhenEmpty: false);
        Assert.Equal("77", r.Channels.First(c => c.Id == "mtv").Number);
        Assert.Equal("51", r.Channels.First(c => c.Id == "vh1").Number); // Chicago local on 50
        Assert.False(r.Channels.First(c => c.Id == "vh1").FallbackToAllWhenEmpty);
    }

    [Fact]
    public void Apply_ResultSerializesAndReloadsThroughVirtualChannelStore()
    {
        var r = CableChannelCatalog.Apply(ExistingLineup(), AllIds(), CableNumberingMode.Digital, Nyc, null, false);
        var json = VirtualChannelStore.ToJson(r.Channels);
        var back = VirtualChannelStore.Parse(json);
        Assert.Equal(r.Channels.Count, back.Count);
        var mtv = back.First(c => c.Id == "mtv");
        Assert.Equal("cable", mtv.Tier);
        Assert.Contains("Music", mtv.IncludeGenres!);
        Assert.True(mtv.FallbackToAllWhenEmpty);
        Assert.Equal("1990", mtv.Decade);
    }
}
