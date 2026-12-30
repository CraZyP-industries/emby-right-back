using RightBack.Core.Filler;
using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class StationHistoryTests
{
    private static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
            {
                dir = dir.Parent;
            }
            return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    [Fact]
    public void Catalog_LoadsEmbeddedDataset()
    {
        var catalog = StationHistoryCatalog.Default;
        Assert.Equal(1, catalog.Document.SchemaVersion);
        Assert.Equal(12, catalog.Document.Markets!.Count);
        Assert.True(catalog.Document.Stations!.Count >= 70);
        Assert.NotNull(catalog.FindMarket(501));
        Assert.Equal("new-york-ny", catalog.FindMarket(501)!.Slug);
    }

    [Fact]
    public void Catalog_RejectsMissingSource()
    {
        var json = """
            {"schemaVersion":1,"generatedUtc":"2026-12-24T00:00:00Z","markets":[],"stations":[{"stationId":"x","marketCode":501,"rfChannel":"5","virtualChannel":"5","fccFacilityId":null,"history":[{"callSign":"WABD","network":"DuMont","startYear":1944,"endYear":1958,"source":"","notes":null}]}],"zipToMarket":[]}
            """;
        var ex = Assert.Throws<InvalidOperationException>(() => StationHistoryCatalog.Parse(json));
        Assert.Contains("permitted source", ex.Message);
    }

    [Theory]
    [InlineData(1955, "5", "WABD", "DuMont")]
    [InlineData(1978, "5", "WNEW-TV", "IND")]
    [InlineData(1995, "5", "WNYW", "FOX")]
    [InlineData(1980, "9", "WOR-TV", "IND")]
    [InlineData(1987, "9", "WWOR", "IND")]
    [InlineData(1995, "11", "WPIX", "WB")]
    [InlineData(2006, "11", "WPIX", "CW")]
    public void NycHistory_ResolvesCallSignAndNetwork(int year, string channel, string call, string network)
    {
        var identity = StationHistoryCatalog.Default.Resolve(501, channel, year);
        Assert.NotNull(identity);
        Assert.Equal(call, identity!.CallSign);
        Assert.Equal(network, identity.Network);
    }

    [Fact]
    public void AsOfYearNull_KeepsCurrentBuiltInCallSigns()
    {
        var current = new LineupResolver().Resolve("10001");
        var again = new LineupResolver().Resolve("10001", null, null, null);
        Assert.Null(current.AsOfYear);
        Assert.Equal(
            current.Stations.Select(s => s.ChannelNumber + " " + s.CallSign + " " + s.Network).ToArray(),
            again.Stations.Select(s => s.ChannelNumber + " " + s.CallSign + " " + s.Network).ToArray());
        Assert.Equal(new[] { "2 WCBS", "4 WNBC", "5 WNYW", "7 WABC", "9 WWOR", "11 WPIX", "13 WNET" },
            current.Stations.Select(s => s.ChannelNumber + " " + s.CallSign).ToArray());
        Assert.All(current.Stations, s =>
        {
            Assert.Null(s.AsOfYear);
            Assert.Null(s.HistoricalCallSign);
            Assert.Null(s.HistoricalNetwork);
        });
        Assert.Equal("new-york-ny", current.MarketSlug);
    }

    [Fact]
    public void AsOfYear_SwitchesNycChannel5()
    {
        var lineup = new LineupResolver().Resolve("10001", null, null, 1978);
        var ch5 = lineup.Stations.Single(s => s.ChannelNumber == "5");
        Assert.Equal(1978, lineup.AsOfYear);
        Assert.Equal("WNEW-TV", ch5.CallSign);
        Assert.Equal("IND", ch5.Network);
        Assert.Equal("WNEW-TV", ch5.HistoricalCallSign);
        Assert.Equal("IND", ch5.HistoricalNetwork);
        Assert.Equal("ind", ch5.FillerChannelKey);
    }

    [Fact]
    public void AliasMatcher_MapsWnewToWnywFolder()
    {
        var keys = ChannelAliasMatcher.Resolve("wnew", new[] { "ny_wnyw" });
        Assert.Contains("ny_wnyw", keys);
        var reverse = ChannelAliasMatcher.Resolve("wnyw", new[] { "ny_wnew" });
        Assert.Contains("ny_wnew", reverse);
        Assert.True(ChannelAliasMatcher.IsKnownStation("wabd"));
    }

    [Fact]
    public void StarterTable_StillMaps10001_WhenUsedAlone()
    {
        var table = ZipToDmaTable.CreateStarter();
        Assert.Equal(501, table.FindByZip("10001")!.DmaCode);
        Assert.Equal(501, table.FindByZip("10118")!.DmaCode);
        Assert.Null(table.FindByZip("10002"));
    }

    [Fact]
    public void DefaultTable_IncludesBundledPublicDomainMap()
    {
        var table = ZipToDmaTable.CreateDefault();
        Assert.Equal(501, table.FindByZip("10001")!.DmaCode);
        Assert.Equal(501, table.FindByZip("10118")!.DmaCode);
        Assert.Equal(501, table.FindByZip("10002")!.DmaCode);
        Assert.True(table.Count > 1000);
    }

    [Fact]
    public void AdminZipFile_OverridesBundledRow()
    {
        var table = ZipToDmaTable.CreateDefault();
        table.LoadText("10002\t504\tPhiladelphia, PA\n", true);
        Assert.Equal(504, table.FindByZip("10002")!.DmaCode);
        Assert.Equal(501, table.FindByZip("10001")!.DmaCode);
    }

    [Fact]
    public void ApplyYear_RenamesOnlyEraChannels_AndHonorsDryRun()
    {
        var channels = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "local-5", Number = "5", Name = "WNYW (FOX)", StationAlias = "fox", Decade = "1980s", Tier = "local" },
            new VirtualChannelDefinition { Id = "local-5-now", Number = "5", Name = "WNYW (FOX)", StationAlias = "fox", Tier = "local" },
            new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV" }
        };

        var preview = LineupYearApplier.Apply(channels, 501, 1985, true);
        Assert.True(preview.DryRun);
        Assert.Single(preview.Changes);
        Assert.Equal("WNEW-TV (IND)", preview.Changes[0].NewName);
        Assert.Equal("WNYW (FOX)", channels[0].Name);
        Assert.Null(channels[0].StationYear);

        var applied = LineupYearApplier.Apply(channels, 501, 1985, false);
        Assert.False(applied.DryRun);
        Assert.Equal("WNEW-TV (IND)", channels[0].Name);
        Assert.Equal(1985, channels[0].StationYear);
        Assert.Null(channels[1].StationYear);
        Assert.Equal("WNYW (FOX)", channels[1].Name);
        Assert.Equal("fox", channels[0].StationAlias);
    }

    [Fact]
    public void HistoricalLogos_ResolveForWnewTv()
    {
        Assert.True(ChannelLogoCatalog.TryGetStyle("local-wnew-tv-5", out var style));
        Assert.Equal("WNEW-TV", style!.CallSign);
        Assert.True(ChannelLogoCatalog.TryFindStation("WNEW-TV", out var station));
        Assert.Equal("5", station!.ChannelNumber);
    }

    [Fact]
    public void DatasetFiles_ContainNoProprietaryAttribution()
    {
        var files = new[]
        {
            Path.Combine(Root, "src", "RightBack.Core", "Lineup", "Data", "station-history.v1.json"),
            Path.Combine(Root, "src", "RightBack.Core", "Lineup", "Data", "zip-to-market.v1.tsv"),
            Path.Combine(Root, "src", "RightBack.Core", "Lineup", "Data", "county-to-market.v1.csv")
        };
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("Nielsen", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("RabbitEars", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void CoreAssembly_HasNoHostReferences()
    {
        var names = typeof(StationHistoryCatalog).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty);
        Assert.DoesNotContain(names, n => n.StartsWith("MediaBrowser", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.StartsWith("Jellyfin", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(803, 1978, "2", "KNXT", "CBS")]
    [InlineData(803, 1978, "9", "KHJ-TV", "IND")]
    [InlineData(803, 1986, "11", "KTTV", "FOX")]
    [InlineData(602, 1978, "32", "WFLD", "IND")]
    [InlineData(602, 1986, "32", "WFLD", "FOX")]
    [InlineData(504, 1985, "29", "WTAF", "IND")]
    [InlineData(504, 1988, "29", "WTXF", "FOX")]
    [InlineData(511, 1978, "9", "WDVM-TV", "CBS")]
    [InlineData(511, 1986, "9", "WUSA", "CBS")]
    [InlineData(506, 1978, "7", "WNAC-TV", "CBS")]
    [InlineData(506, 1985, "25", "WXNE", "IND")]
    [InlineData(506, 1987, "25", "WFXT", "FOX")]
    [InlineData(505, 1977, "4", "WWJ-TV", "NBC")]
    [InlineData(505, 1978, "4", "WDIV", "NBC")]
    [InlineData(528, 1978, "4", "WTVJ", "CBS")]
    [InlineData(528, 1978, "6", "WCIX", "IND")]
    [InlineData(528, 1995, "4", "WFOR", "CBS")]
    [InlineData(528, 1995, "6", "WTVJ", "NBC")]
    public void OtherMarketHistory_ResolvesCallSignAndNetwork(int market, int year, string channel, string call, string network)
    {
        var identity = StationHistoryCatalog.Default.Resolve(market, channel, year);
        Assert.NotNull(identity);
        Assert.Equal(call, identity!.CallSign);
        Assert.Equal(network, identity.Network);
    }

    [Theory]
    [InlineData("90001", "2 KCBS", "4 KNBC", "5 KTLA", "7 KABC", "9 KCAL", "11 KTTV", "13 KCOP")]
    [InlineData("60601", "2 WBBM", "5 WMAQ", "7 WLS", "9 WGN", "11 WTTW", "32 WFLD")]
    [InlineData("19102", "3 KYW", "6 WPVI", "10 WCAU", "17 WPHL", "29 WTXF", "35 WYBE")]
    [InlineData("02108", "4 WBZ", "5 WCVB", "7 WHDH", "25 WFXT", "38 WSBK", "44 WGBX")]
    [InlineData("20001", "4 WRC", "5 WTTG", "7 WJLA", "9 WUSA", "20 WDCA", "26 WETA")]
    [InlineData("48201", "2 WJBK", "4 WDIV", "7 WXYZ", "20 WMYD", "56 WTVS", "62 WWJ")]
    [InlineData("33101", "2 WPBT", "4 WFOR", "6 WTVJ", "7 WSVN", "10 WPLG", "33 WBFS")]
    public void AsOfYearNull_KeepsCurrentBuiltInCallSigns_OtherMarkets(string zip, params string[] expected)
    {
        var lineup = new LineupResolver().Resolve(zip);
        Assert.Null(lineup.AsOfYear);
        Assert.Equal(expected, lineup.Stations.Select(s => s.ChannelNumber + " " + s.CallSign).ToArray());
        Assert.All(lineup.Stations, s =>
        {
            Assert.Null(s.AsOfYear);
            Assert.Null(s.HistoricalCallSign);
            Assert.Null(s.HistoricalNetwork);
        });
    }

    [Fact]
    public void NycYearLookup_RemainsUnchanged()
    {
        var identity = StationHistoryCatalog.Default.Resolve(501, "5", 1978);
        Assert.NotNull(identity);
        Assert.Equal("WNEW-TV", identity!.CallSign);
        Assert.Equal("IND", identity.Network);

        var lineup = new LineupResolver().Resolve("10001", null, null, 1978);
        var ch5 = lineup.Stations.Single(s => s.ChannelNumber == "5");
        Assert.Equal("WNEW-TV", ch5.CallSign);
        Assert.Equal("IND", ch5.Network);
        Assert.Equal("fox", new LineupResolver().Resolve("10001").Stations.Single(s => s.ChannelNumber == "5").FillerChannelKey);
    }

    [Fact]
    public void FindStationByCallSign_PrefersCurrentWtvjAndWwj()
    {
        var catalog = StationHistoryCatalog.Default;
        Assert.Equal("6", catalog.FindStationByCallSign("WTVJ")!.VirtualChannel);
        Assert.Equal(528, catalog.FindStationByCallSign("WTVJ")!.MarketCode);
        Assert.Equal("62", catalog.FindStationByCallSign("WWJ")!.VirtualChannel);
        Assert.Equal(505, catalog.FindStationByCallSign("WWJ")!.MarketCode);
        Assert.Equal("6", catalog.FindStationByCallSign("WCIX")!.VirtualChannel);
        Assert.Equal("4", catalog.FindStationByCallSign("WWJ-TV")!.VirtualChannel);
    }

    [Theory]
    [InlineData(504, 1965, "3", "KYW", "NBC")]
    [InlineData(504, 1994, "3", "KYW", "NBC")]
    [InlineData(504, 1995, "3", "KYW", "CBS")]
    [InlineData(506, 1989, "7", "WNEV-TV", "CBS")]
    [InlineData(506, 1990, "7", "WHDH", "CBS")]
    [InlineData(506, 1994, "7", "WHDH", "CBS")]
    [InlineData(506, 1995, "7", "WHDH", "NBC")]
    [InlineData(506, 2016, "7", "WHDH", "NBC")]
    [InlineData(506, 2017, "7", "WHDH", "IND")]
    [InlineData(528, 1982, "7", "WCKT", "NBC")]
    [InlineData(528, 1983, "7", "WSVN", "NBC")]
    [InlineData(528, 1988, "7", "WSVN", "NBC")]
    [InlineData(528, 1989, "7", "WSVN", "FOX")]
    [InlineData(602, 1994, "9", "WGN", "IND")]
    [InlineData(602, 1995, "9", "WGN", "WB")]
    [InlineData(602, 2005, "9", "WGN", "WB")]
    [InlineData(602, 2006, "9", "WGN", "CW")]
    [InlineData(602, 2015, "9", "WGN", "CW")]
    [InlineData(602, 2016, "9", "WGN", "IND")]
    [InlineData(602, 2023, "9", "WGN", "IND")]
    [InlineData(602, 2024, "9", "WGN", "CW")]
    [InlineData(501, 1994, "9", "WWOR", "IND")]
    [InlineData(501, 1995, "9", "WWOR", "UPN")]
    [InlineData(501, 2005, "9", "WWOR", "UPN")]
    [InlineData(501, 2006, "9", "WWOR", "MNT")]
    [InlineData(501, 2027, "9", "WWOR", "IND")]
    [InlineData(501, 2024, "11", "WPIX", "CW")]
    [InlineData(501, 2025, "11", "WPIX", "CW")]
    [InlineData(501, 2026, "11", "WPIX", "CW")]
    [InlineData(528, 1978, "4", "WTVJ", "CBS")]
    [InlineData(528, 1989, "4", "WTVJ", "NBC")]
    [InlineData(528, 1995, "4", "WFOR", "CBS")]
    [InlineData(528, 1986, "6", "WCIX", "FOX")]
    [InlineData(528, 1995, "6", "WTVJ", "NBC")]
    [InlineData(807, 2001, "11", "KNTV", "WB")]
    [InlineData(807, 2002, "11", "KNTV", "NBC")]
    [InlineData(501, 1969, "13", "WNDT", "NET")]
    [InlineData(501, 1970, "13", "WNET", "PBS")]
    public void CorrectedHistory_ResolvesCallSignAndNetwork(int market, int year, string channel, string call, string network)
    {
        var identity = StationHistoryCatalog.Default.Resolve(market, channel, year);
        Assert.NotNull(identity);
        Assert.Equal(call, identity!.CallSign);
        Assert.Equal(network, identity.Network);
    }

    [Fact]
    public void BuiltInLineup_MatchesCurrentHistoryAffiliations()
    {
        foreach (var market in LineupResolver.AllBuiltInStations())
        {
            foreach (var station in market.Value)
            {
                var record = StationHistoryCatalog.Default.Document.Stations!.Single(s => s.MarketCode == market.Key && s.VirtualChannel == station.ChannelNumber);
                var current = record.History![record.History.Count - 1];
                Assert.Equal(station.CallSign, current.CallSign);
                Assert.Equal(station.Network, current.Network);
            }
        }

        var nyc = new LineupResolver().Resolve("10001");
        Assert.Equal("CW", nyc.Stations.Single(s => s.ChannelNumber == "11").Network);
        Assert.Equal("IND", nyc.Stations.Single(s => s.ChannelNumber == "9").Network);
    }

    [Fact]
    public void GeneratorSources_ReproduceBundledStationHistory()
    {
        var spans = File.ReadAllText(Path.Combine(Root, "tools", "station_history_spans.py"));
        var generator = File.ReadAllText(Path.Combine(Root, "tools", "generate-zip-market-map.py"));
        Assert.DoesNotContain("(\"11\", \"WPIX\", \"IND\")", generator);
        Assert.Contains("(\"11\", \"WPIX\", \"CW\")", generator);
        Assert.Contains("(\"46\", \"WGCL\", \"IND\")", generator);
        Assert.DoesNotContain("Current built-in lineup lists WPIX as IND.", generator);

        foreach (var station in StationHistoryCatalog.Default.Document.Stations!)
        {
            var source = station.MarketCode == 501 ? generator : spans;
            foreach (var span in station.History!)
            {
                var signature = "\"callSign\": \"" + span.CallSign + "\", \"network\": \"" + span.Network
                    + "\", \"startYear\": " + YearLiteral(span.StartYear)
                    + ", \"endYear\": " + YearLiteral(span.EndYear);
                Assert.Contains(signature, source);
            }
        }
    }

    private static string YearLiteral(int? year)
    {
        return year.HasValue ? year.Value.ToString() : "None";
    }

    [Fact]
    public void Catalog_HistorySpansHaveValidNonOverlappingYears()
    {
        foreach (var station in StationHistoryCatalog.Default.Document.Stations!)
        {
            Assert.NotNull(station.History);
            Assert.NotEmpty(station.History!);
            StationHistorySpan? previous = null;
            foreach (var span in station.History!)
            {
                Assert.False(string.IsNullOrWhiteSpace(span.CallSign));
                Assert.False(string.IsNullOrWhiteSpace(span.Network));
                if (span.StartYear.HasValue && span.EndYear.HasValue)
                {
                    Assert.True(span.StartYear.Value <= span.EndYear.Value, station.StationId);
                }
                if (previous != null)
                {
                    Assert.True(previous.EndYear.HasValue, station.StationId + " open span before the last row");
                    Assert.True(span.StartYear.HasValue, station.StationId + " later span missing startYear");
                    // New York keeps inclusive same-year handoffs such as WNBT/WRCA-TV in 1954.
                    Assert.True(
                        span.StartYear!.Value >= previous.EndYear!.Value,
                        station.StationId + " overlapping years");
                    if (station.MarketCode != 501)
                    {
                        Assert.Equal(previous.EndYear.Value + 1, span.StartYear.Value);
                    }
                }
                previous = span;
            }
            Assert.Null(station.History![station.History.Count - 1].EndYear);
        }
    }
}
