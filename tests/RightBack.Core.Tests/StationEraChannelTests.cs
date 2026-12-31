using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class StationEraChannelTests
{
    [Fact]
    public void LetteredNumbers_ParseAndSortBetweenNeighbors()
    {
        Assert.True(VirtualChannelNumbering.TryParseMajor("9A", out var major));
        Assert.Equal(9, major);
        Assert.True(VirtualChannelNumbering.TryParseMajor("9", out _));
        Assert.False(VirtualChannelNumbering.TryParseMajor("A9", out _));

        var numbers = new List<string> { "10", "9.2", "9", "9.1", "9.10", "11", "2.1" };
        numbers.Sort(VirtualChannelNumbering.Compare);
        Assert.Equal(new[] { "2.1", "9", "9.1", "9.2", "9.10", "10", "11" }, numbers);
        Assert.False(VirtualChannelNumbering.SameNumber("9.10", "9.1"));
    }

    [Fact]
    public void LetteredNumber_IsLocal_AndKeepsItsOwnLogoKey()
    {
        var channel = StationEraOffer.CreateChannel(StationEraCatalog.FindById("my9-9a"));
        Assert.Equal("local", channel!.EffectiveTier);
        Assert.Equal("9a", ChannelLogoCatalog.LocalKey("WWOR", "9A").Split('-').Last());
        Assert.NotEqual(ChannelLogoCatalog.LocalKey("WWOR", "9"), ChannelLogoResolver.ResolveKey(channel));
        Assert.Equal("fox-5-plus", ChannelLogoResolver.ResolveKey(new VirtualChannelDefinition
        {
            Id = "wwor",
            Number = "9",
            Name = "Fox 5+",
            StationAlias = "fox5plus",
            Tier = "local"
        }));
    }

    [Fact]
    public void Offer_AddsMissingChannels_WithoutRewritingSavedOnes()
    {
        var saved = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "wwor", Number = "9", Name = "Paul's 9", StationAlias = "ind", Tier = "local", ContentType = "Movie" },
            new VirtualChannelDefinition { Id = "wabc", Number = "7", Name = "WABC (ABC)", StationAlias = "abc", Tier = "local" }
        };
        var preview = StationEraOffer.Preview(saved, 501);
        Assert.Contains(preview.Channels, c => c.Number == "9.1");
        Assert.Contains(preview.Channels, c => c.Number == "9.2");
        Assert.Contains(preview.Channels, c => c.Number == "180");
        Assert.Null(preview.RenameTo);

        int added;
        bool renamed;
        var merged = StationEraOffer.Apply(saved, preview, out added, out renamed);
        Assert.False(renamed);
        Assert.Equal("Paul's 9", merged.Single(c => c.Id == "wwor").Name);
        Assert.Equal("Movie", merged.Single(c => c.Id == "wwor").ContentType);
        Assert.True(added >= 10);
        Assert.Equal(8, merged.Single(c => c.Number == "9.1").MinimumItemCount);
        Assert.Equal(720, merged.Single(c => c.Number == "9.1").MinimumRuntimeMinutes);
    }

    [Fact]
    public void DefaultChannelNineName_IsOfferedFoxFivePlus()
    {
        var saved = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "wwor", Number = "9", Name = "WWOR (IND)", StationAlias = "ind", Tier = "local", ContentType = "Movie" }
        };
        var preview = StationEraOffer.Preview(saved, 501);
        Assert.Equal("Fox 5+", preview.RenameTo);
        int added;
        bool renamed;
        var merged = StationEraOffer.Apply(saved, preview, out added, out renamed);
        Assert.True(renamed);
        var nine = merged.Single(c => c.Id == "wwor");
        Assert.Equal("Fox 5+", nine.Name);
        Assert.Equal("Movie", nine.ContentType);
        Assert.Equal("fox5plus", nine.StationAlias);
    }

    [Fact]
    public void NewYorkEraChannels_CarryTheOwnerLibraryTitlesThatBelongThere()
    {
        var upn = StationEraOffer.CreateChannel(StationEraCatalog.FindById("upn-9b"));
        var my9 = StationEraOffer.CreateChannel(StationEraCatalog.FindById("my9-9a"));
        var wb = StationEraOffer.CreateChannel(StationEraCatalog.FindById("wb11-11a"));
        var foxPlus = new VirtualChannelDefinition { Id = "wwor", Number = "9", Name = "Fox 5+", StationAlias = "fox5plus", Tier = "local" };
        var fox = new VirtualChannelDefinition { Id = "wnyw", Number = "5", Name = "WNYW (FOX)", StationAlias = "fox", Tier = "local" };
        var paramount = StationEraOffer.CreateChannel(StationEraCatalog.FindById("paramount-plus-2a"));
        var wnew = StationEraOffer.CreateChannel(StationEraCatalog.FindById("wnew-tv-5a"));

        Assert.True(ChannelProgrammingFit.Fits(upn, Show("Star Trek: Voyager", 1995)));
        Assert.True(ChannelProgrammingFit.Fits(upn, Show("Star Trek: Enterprise", 2001)));
        Assert.False(ChannelProgrammingFit.Fits(my9, Show("Star Trek: Voyager", 1995)));
        Assert.False(ChannelProgrammingFit.Fits(foxPlus, Show("Star Trek: Voyager", 1995)));
        Assert.True(ChannelProgrammingFit.Fits(wb, Show("Superman: The Animated Series", 1996)));
        Assert.True(ChannelProgrammingFit.Fits(wb, Show("Superman: The Animated Series")));
        Assert.False(ChannelProgrammingFit.Fits(foxPlus, Show("The X-Files", 1993)));
        Assert.True(ChannelProgrammingFit.Fits(fox, Show("The X-Files", 1993)));
        Assert.True(ChannelProgrammingFit.Fits(foxPlus, Show("Hercules", 1995)));
        Assert.True(ChannelProgrammingFit.Fits(paramount, Show("Star Trek: Prodigy", 2021)));
        Assert.True(ChannelProgrammingFit.Fits(paramount, Show("Star Trek: Lower Decks", 2020)));
        Assert.False(ChannelProgrammingFit.Fits(wnew, Show("Hercules", 1995)));
        Assert.False(ChannelProgrammingFit.Fits(wnew, Show("Star Trek: The Next Generation", 1987)));
        Assert.True(ChannelProgrammingFit.Fits(wnew, Show("Star Trek: The Next Generation", 1985)));
        Assert.True(ChannelProgrammingFit.Fits(wnew, Movie("Airplane", 1980)));
        Assert.False(ChannelProgrammingFit.Fits(wnew, Movie("Heat", 1995)));
        Assert.False(ChannelProgrammingFit.Fits(wnew, Show("Night Court", 1984)));
    }

    [Fact]
    public void Syndication_UsesEpisodeAirDate_WhenTheLibraryHasOne()
    {
        var upn = StationEraOffer.CreateChannel(StationEraCatalog.FindById("upn-9b"));
        var item = Show("Hercules", 1995);
        item.PremiereDate = new DateTime(1998, 3, 1);
        Assert.True(ChannelProgrammingFit.Fits(upn, item));
        item.PremiereDate = new DateTime(1994, 3, 1);
        Assert.False(ChannelProgrammingFit.Fits(upn, item));
    }

    [Fact]
    public void ReservedStreamingBlock_IsNotAllocatedToGeneratedChannels()
    {
        var ranges = ChannelNumberAllocator.DefaultReservedRanges();
        Assert.Contains(ranges, r => r.Contains(180) && r.Contains(199));
        Assert.True(StationEraCatalog.IsReservedStreamingNumber("180"));
        Assert.True(StationEraCatalog.IsReservedStreamingNumber("183"));
    }

    [Fact]
    public void GuideListings_SortLetteredNumbersBetweenNeighbors()
    {
        var rows = TvGuideChannelBuilder.BuildListings(new[]
        {
            new TvGuideListingRow { ChannelNumber = "10", ChannelName = "Ten" },
            new TvGuideListingRow { ChannelNumber = "9.1", ChannelName = "My9" },
            new TvGuideListingRow { ChannelNumber = "9", ChannelName = "Nine" }
        }, 10);
        Assert.Equal(new[] { "9", "9.1", "10" }, rows.Select(r => r.ChannelNumber).ToArray());
    }

    [Fact]
    public void CustomChannelNumbered180_DoesNotBecomeNetflix()
    {
        var custom = new VirtualChannelDefinition { Id = "my-movies", Number = "180", Name = "Paul movies", Tier = "custom" };
        Assert.Null(StationEraCatalog.FindForChannel(custom));
        var netflix = StationEraOffer.CreateChannel(StationEraCatalog.FindById("netflix-180"));
        Assert.Equal("netflix-180", StationEraCatalog.FindForChannel(netflix)!.Id);
    }

    [Fact]
    public void OwnerLibrary_EraChannels_CarryOnlyTitlesThatBelongThere()
    {
        var library = OwnerLibrary();
        Assert.Equal(new[] { "Star Trek: Enterprise (2001)", "Star Trek: Voyager (1995)" }, Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("upn-9b")), library));
        Assert.Equal(new[] { "Superman: The Animated Series" }, Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("wb11-11a")), library));
        Assert.Equal(
            new[] { "Star Trek: Discovery (2017)", "Star Trek: Lower Decks (2020)", "Star Trek: Picard (2020)", "Star Trek: Prodigy (2021)", "Star Trek: Short Treks (2018)", "Star Trek: Strange New Worlds (2022)" },
            Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("paramount-plus-2a")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("my9-9a")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("peacock-4a")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("disney-plus-7a")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("hulu-7b")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("netflix-180")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("apple-tv-181")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("prime-video-182")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("hbo-max-183")), library));
        Assert.Equal(
            new[] { "DuckTales (1987)", "Star Trek: Deep Space Nine (1993)", "Star Trek: The Next Generation (1987)", "Teenage Mutant Ninja Turtles (1987)" },
            Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("wpix-11b")), library));
        Assert.Equal(
            new[] { "DuckTales (1987)", "Star Trek: The Next Generation (1987)", "Teenage Mutant Ninja Turtles (1987)" },
            Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("wor-tv-9c")), library));
        Assert.Empty(Labels(StationEraOffer.CreateChannel(StationEraCatalog.FindById("wnew-tv-5a")), library));
    }

    private static string[] Labels(VirtualChannelDefinition channel, List<LiveTvContentItem> library)
    {
        return ChannelProgrammingFit.FilterItems(channel, library)
            .Select(item => item.ProductionYear.HasValue ? item.SeriesName + " (" + item.ProductionYear.Value + ")" : item.SeriesName)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static List<LiveTvContentItem> OwnerLibrary()
    {
        return new List<LiveTvContentItem>
        {
            Show("Adventures of the Gummi Bears"),
            Show("Alfred Hitchcock Presents"),
            Show("American Gladiators"),
            Show("Atom Man vs. Superman"),
            Show("Baby Talk"),
            Show("Batman: The Brave and the Bold"),
            Show("Boardwalk Empire"),
            Show("Dominion Tank Police"),
            Show("DuckTales", 1987),
            Show("Family Matters"),
            Show("Full House"),
            Show("G.I. Joe"),
            Show("Happy Days"),
            Show("Hercules"),
            Show("I Dream of Jeannie"),
            Show("Kung Fu"),
            Show("Leave It to Beaver"),
            Show("Little House on the Prairie"),
            Show("Lucky Luke"),
            Show("Muppet Babies", 1984),
            Show("Neon Genesis Evangelion"),
            Show("Nickelodeon Arcade"),
            Show("Night Court"),
            Show("Power Rangers"),
            Show("Roseanne"),
            Show("Star Trek", 1966),
            Show("Star Trek: The Animated Series", 1973),
            Show("Star Trek: The Next Generation", 1987),
            Show("Star Trek: Deep Space Nine", 1993),
            Show("Star Trek: Voyager", 1995),
            Show("Star Trek: Enterprise", 2001),
            Show("Star Trek: Discovery", 2017),
            Show("Star Trek: Short Treks", 2018),
            Show("Star Trek: Picard", 2020),
            Show("Star Trek: Lower Decks", 2020),
            Show("Star Trek: Prodigy", 2021),
            Show("Star Trek: Strange New Worlds", 2022),
            Show("Step by Step"),
            Show("Superman: The Animated Series"),
            Show("Tales from the Crypt"),
            Show("Teen Wolf", 2011),
            Show("Teenage Mutant Ninja Turtles", 1987),
            Show("Teenage Mutant Ninja Turtles", 2003),
            Show("The Addams Family", 1964),
            Show("The Addams Family", 1992),
            Show("The Adventures of Ozzie & Harriet"),
            Show("The Beverly Hillbillies"),
            Show("The Centurions"),
            Show("The Dick Van Dyke Show"),
            Show("The Drew Carey Show"),
            Show("The Dukes of Hazzard"),
            Show("The Twilight Zone"),
            Show("The X-Files"),
            Show("Top Gear", 2002),
            Show("Xena"),
            Show("seaQuest DSV")
        };
    }

    private static LiveTvContentItem Show(string series, int? year = null)
    {
        return new LiveTvContentItem
        {
            ItemId = series + (year.HasValue ? year.Value.ToString() : string.Empty),
            Title = series,
            SeriesName = series,
            ProductionYear = year,
            DurationSeconds = 1320
        };
    }

    private static LiveTvContentItem Movie(string title, int year)
    {
        return new LiveTvContentItem
        {
            ItemId = title,
            Title = title,
            IsMovie = true,
            ProductionYear = year,
            DurationSeconds = 5400
        };
    }
}
