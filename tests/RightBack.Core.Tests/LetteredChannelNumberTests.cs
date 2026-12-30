using System.Globalization;
using RightBack.Core.HdHomeRun;
using RightBack.Core.LiveTv;
using RightBack.Core.Xtream;

namespace RightBack.Core.Tests;

public class LetteredChannelNumberTests
{
    [Fact]
    public void OfferedChannels_UseDecimalNumbers_AndKeepTheirIds()
    {
        Assert.Equal("2.1", StationEraCatalog.FindById("paramount-plus-2a")!.Number);
        Assert.Equal("4.1", StationEraCatalog.FindById("peacock-4a")!.Number);
        Assert.Equal("5.1", StationEraCatalog.FindById("wnew-tv-5a")!.Number);
        Assert.Equal("7.1", StationEraCatalog.FindById("disney-plus-7a")!.Number);
        Assert.Equal("7.2", StationEraCatalog.FindById("hulu-7b")!.Number);
        Assert.Equal("9.1", StationEraCatalog.FindById("my9-9a")!.Number);
        Assert.Equal("9.2", StationEraCatalog.FindById("upn-9b")!.Number);
        Assert.Equal("9.3", StationEraCatalog.FindById("wor-tv-9c")!.Number);
        Assert.Equal("11.1", StationEraCatalog.FindById("wb11-11a")!.Number);
        Assert.Equal("11.2", StationEraCatalog.FindById("wpix-11b")!.Number);
        Assert.Equal("180", StationEraCatalog.FindById("netflix-180")!.Number);
        Assert.Equal("my9-9a", StationEraOffer.CreateChannel(StationEraCatalog.FindById("my9-9a"))!.Id);
        Assert.Equal("9A", StationEraCatalog.FindById("my9-9a")!.ShippedNumber);
    }

    [Fact]
    public void Migration_RewritesShippedLetters_Once_AndLeavesOwnerNumbers()
    {
        var channels = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "my9-9a", EraId = "my9-9a", Number = "9A", Name = "My9" },
            new VirtualChannelDefinition { Id = "wor-tv-9c", Number = "9C", Name = "WOR-TV" },
            new VirtualChannelDefinition { Id = "paramount-plus-2a", Number = "2A", Name = "Paramount+" },
            new VirtualChannelDefinition { Id = "custom", Number = "77", Name = "Owner channel" },
            new VirtualChannelDefinition { Id = "upn-9b", EraId = "upn-9b", Number = "44", Name = "UPN 9" }
        };

        var first = LetteredChannelNumberMigration.Apply(channels);
        Assert.True(first.Changed);
        Assert.Empty(first.Conflicts);
        Assert.Equal("9.1", channels.Single(c => c.Id == "my9-9a").Number);
        Assert.Equal("9.3", channels.Single(c => c.Id == "wor-tv-9c").Number);
        Assert.Equal("2.1", channels.Single(c => c.Id == "paramount-plus-2a").Number);
        Assert.Equal("77", channels.Single(c => c.Id == "custom").Number);
        Assert.Equal("44", channels.Single(c => c.Id == "upn-9b").Number);
        Assert.Equal("my9-9a", channels.Single(c => c.Id == "my9-9a").Id);

        var second = LetteredChannelNumberMigration.Apply(channels);
        Assert.False(second.Changed);
        Assert.Equal("9.1", channels.Single(c => c.Id == "my9-9a").Number);
        Assert.Equal("77", channels.Single(c => c.Id == "custom").Number);
        Assert.Equal("44", channels.Single(c => c.Id == "upn-9b").Number);
    }

    [Fact]
    public void Migration_DoesNotReuseADecimalThatAnotherChannelAlreadyHas()
    {
        var channels = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "my9-9a", EraId = "my9-9a", Number = "9A", Name = "My9" },
            new VirtualChannelDefinition { Id = "taken", Number = "9.1", Name = "Already 9.1" }
        };
        var result = LetteredChannelNumberMigration.Apply(channels);
        Assert.False(result.Changed);
        Assert.Single(result.Conflicts);
        Assert.Contains("9.1", result.Conflicts[0]);
        Assert.Equal("9A", channels[0].Number);
        Assert.Equal("9.1", channels[1].Number);
        Assert.NotNull(VirtualChannelNumbering.FindByIdOrNumber(channels, "9A"));
        Assert.Equal("taken", VirtualChannelNumbering.FindByIdOrNumber(channels, "9.1")!.Id);
    }

    [Fact]
    public void DecimalNumbers_SortAsChannelAndSubchannel_AndSurviveACommaLocale()
    {
        var numbers = new List<string> { "11.1", "9.10", "10", "9.2", "9", "9.1", "11" };
        numbers.Sort(VirtualChannelNumbering.Compare);
        Assert.Equal(new[] { "9", "9.1", "9.2", "9.10", "10", "11", "11.1" }, numbers);

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var channel = new VirtualChannelDefinition { Id = "my9-9a", Number = "9.1", Name = "My9" };
            var json = VirtualChannelStore.ToJson(new[] { channel });
            Assert.Contains("\"number\":\"9.1\"", json.Replace(" ", string.Empty));
            Assert.DoesNotContain("9,1", json);
            Assert.Equal("9.1", VirtualChannelStore.Parse(json).Single().Number);
            Assert.Equal("9.1", VirtualChannelNumbering.ToDecimal("9A"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void LegacyLetter_StillFindsTheMigratedChannel()
    {
        var channels = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "my9-9a", Number = "9.1", Name = "My9", Enabled = true }
        };
        Assert.Equal("my9-9a", VirtualChannelNumbering.FindByIdOrNumber(channels, "9A")!.Id);
        Assert.Equal("my9-9a", VirtualChannelNumbering.FindByIdOrNumber(channels, "9.1")!.Id);
        Assert.Equal("my9-9a", HdHomeRunLineup.Find(channels, "9A")!.Id);
        Assert.Equal("my9-9a", HdHomeRunLineup.Find(channels, "v9.1")!.Id);
    }

    [Fact]
    public void XtreamPlaylist_UsesTheDecimal_AndTheCatalogKeepsAWholeNumber()
    {
        var channel = new VirtualChannelDefinition { Id = "my9-9a", Number = "9.1", Name = "My9", Enabled = true, Tier = "local" };
        var catalog = new XtreamCatalog(new[] { channel });
        Assert.True(catalog.Channels[0].Number >= 1);
        Assert.NotEqual(0, catalog.Channels[0].Number);
        var urls = XtreamUrls.FromRequest("http://example.test/RightBack/xtream/get.php", "/get.php");
        var playlist = XtreamResponses.Playlist(catalog, urls, "user", "password", "m3u_plus", "ts");
        Assert.Contains("tvg-chno=\"9.1\"", playlist);
        Assert.DoesNotContain("tvg-chno=\"9A\"", playlist);
    }

    [Fact]
    public void MigratedLogoKey_StaysOnTheShippedLetter()
    {
        var channel = StationEraOffer.CreateChannel(StationEraCatalog.FindById("my9-9a"));
        Assert.Equal("9.1", channel!.Number);
        Assert.Equal("local-wwor-9a", ChannelLogoResolver.ResolveKey(channel));
    }
}
