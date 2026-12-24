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

        var applied = LineupYearApplier.Apply(channels, 501, 1985, false);
        Assert.False(applied.DryRun);
        Assert.Equal("WNEW-TV (IND)", channels[0].Name);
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
}
