using System.Xml.Linq;

using RightBack.Core.LiveTv;
using RightBack.Core.Weather;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class M3uGroupAndGuideGenreTests
{
    private static VirtualChannelDefinition Custom(string number = "150", params string[] genres)
        => new() { Id = "custom", Name = "Custom", Number = number, IncludeGenres = genres.ToList() };

    private static XElement Programme(BroadcastProgram program)
    {
        var channel = Channel("guide");
        program.StartUtc = DayStartUtc;
        program.EndUtc = DayStartUtc.AddMinutes(30);
        var xml = XmltvGuideBuilder.Build(new[] { channel }, new Dictionary<string, List<BroadcastProgram>> { { channel.Id!, new List<BroadcastProgram> { program } } });
        return XDocument.Parse(xml).Root!.Element("programme")!;
    }

    private static string[] Categories(XElement programme) => programme.Elements("category").Select(e => e.Value).ToArray();

    [Theory]
    [InlineData("mtv", "Music")]
    [InlineData("vh1", "Music")]
    [InlineData("nickelodeon", "Kids")]
    [InlineData("cartoon-network", "Kids")]
    [InlineData("disney-channel", "Kids")]
    [InlineData("comedy-central", "Comedy")]
    [InlineData("usa-network", "Drama")]
    [InlineData("tnt", "Drama")]
    [InlineData("tbs", "Comedy")]
    [InlineData("syfy", "Sci-Fi")]
    [InlineData("discovery", "Documentary")]
    [InlineData("classic-movies", "Movies")]
    [InlineData("classic-sports", "Sports")]
    [InlineData("tv-land", "Classic TV")]
    public void CablePresets_HaveAGroup(string presetId, string expected)
    {
        var channel = CableChannelCatalog.ToChannel(CableChannelCatalog.FindById(presetId), "201", true);
        Assert.Equal(expected, ChannelGroupResolver.Resolve(channel));
    }

    [Fact]
    public void EveryCablePreset_HasAGroupOtherThanTheFallback()
        => Assert.All(CableChannelCatalog.All, p => Assert.NotEqual(ChannelGroupResolver.Fallback, ChannelGroupResolver.Resolve(CableChannelCatalog.ToChannel(p, "201", true))));

    [Fact]
    public void DefaultAndSyntheticChannels_HaveAGroup()
    {
        var defaults = VirtualChannelStore.DefaultChannels();
        Assert.Equal(new[] { "Classic TV", "Movies" }, defaults.Select(ChannelGroupResolver.Resolve));
        Assert.Equal("Guide", ChannelGroupResolver.Resolve(TvGuideChannelBuilder.CreateChannelDefinition(null, null, defaults)));
        Assert.Equal("Weather", ChannelGroupResolver.Resolve(WeatherSlideRenderer.CreateChannelDefinition(null, defaults)));
    }

    [Theory]
    [InlineData("Children", "Kids")]
    [InlineData("sitcom", "Comedy")]
    [InlineData("Crime", "Drama")]
    [InlineData(" Science Fiction ", "Sci-Fi")]
    [InlineData("Horror", "Horror")]
    [InlineData("Documentary", "Documentary")]
    [InlineData("News", "News")]
    public void CustomChannels_AreGroupedByGenreFilter(string genre, string expected)
        => Assert.Equal(expected, ChannelGroupResolver.Resolve(Custom("150", genre)));

    [Fact]
    public void GenreFilters_TheFirstKnownGenreWins()
    {
        Assert.Equal("Comedy", ChannelGroupResolver.Resolve(Custom("150", "Unheard Of", "Comedy", "Family")));
        Assert.Equal("Kids", ChannelGroupResolver.Resolve(Custom("150", "Family", "Comedy")));
    }

    [Fact]
    public void MovieOnlyChannels_AreMovies_WhateverTheirGenres()
    {
        var channel = Custom("150", "Comedy");
        channel.ContentType = " movie ";
        Assert.Equal("Movies", ChannelGroupResolver.Resolve(channel));
        channel.ContentType = "Mixed";
        Assert.Equal("Comedy", ChannelGroupResolver.Resolve(channel));
    }

    [Fact]
    public void Locals_ComeFromTheTier_OrADialNumberBelow100()
    {
        var station = Custom("4", "Comedy");
        station.Tier = "Local";
        station.Id = "mtv";
        Assert.Equal("Locals", ChannelGroupResolver.Resolve(station));

        Assert.Equal("Locals", ChannelGroupResolver.Resolve(Custom("4.1")));
        Assert.Equal("Comedy", ChannelGroupResolver.Resolve(Custom("4", "Comedy")));

        var cable = Custom("33");
        cable.Tier = "cable";
        Assert.Equal(ChannelGroupResolver.Fallback, ChannelGroupResolver.Resolve(cable));
    }

    [Fact]
    public void OlderChannelsWithoutFilters_AreClassicTv()
    {
        var decade = Custom();
        decade.Decade = "1980s";
        Assert.Equal("Classic TV", ChannelGroupResolver.Resolve(decade));

        var years = Custom();
        years.MaxYear = 1999;
        Assert.Equal("Classic TV", ChannelGroupResolver.Resolve(years));

        var recent = Custom();
        recent.Decade = "2000s";
        Assert.Equal(ChannelGroupResolver.Fallback, ChannelGroupResolver.Resolve(recent));
        Assert.Equal(ChannelGroupResolver.Fallback, ChannelGroupResolver.Resolve(Custom()));
        Assert.Equal(ChannelGroupResolver.Fallback, ChannelGroupResolver.Resolve(null));
    }

    [Fact]
    public void GroupTitleOverride_WinsAndRoundTripsThroughChannelJson()
    {
        var channel = VirtualChannelStore.Parse("[{\"id\":\"mtv\",\"number\":\"201\",\"name\":\"MTV\",\"tier\":\"local\",\"groupTitle\":\"  My Favorites \"}]")[0];
        Assert.Equal("My Favorites", ChannelGroupResolver.Resolve(channel));
        Assert.Contains("\"groupTitle\":\"  My Favorites \"", VirtualChannelStore.ToJson(new[] { channel }));

        channel.GroupTitle = "   ";
        Assert.Equal("Locals", ChannelGroupResolver.Resolve(channel));
        channel.GroupTitle = null;
        Assert.DoesNotContain("groupTitle", VirtualChannelStore.ToJson(new[] { channel }));
    }

    [Fact]
    public void ReapplyingCablePresets_KeepsTheGroupOverride()
    {
        var existing = CableChannelCatalog.BuildChannels(new[] { "mtv" }, CableNumberingMode.Digital, Array.Empty<string>());
        existing[0].GroupTitle = "Favorites";
        var result = CableChannelCatalog.Apply(existing, new[] { "mtv" }, CableNumberingMode.Digital, Array.Empty<string>(), null, false);
        Assert.Equal("Favorites", Assert.Single(result.Channels).GroupTitle);
    }

    [Fact]
    public void M3u_WritesTheGroup_AndKeepsTheOtherAttributes()
    {
        var channel = new VirtualChannelDefinition { Id = "nickelodeon", Number = "203", Name = "Nickelodeon", Tier = "cable" };
        var m3u = M3uPlaylistBuilder.Build(new[] { channel }, "http://emby:8096/emby");
        Assert.Contains("#EXTINF:-1 tvg-id=\"wbrb.nickelodeon\" tvg-name=\"Nickelodeon\" tvg-chno=\"203\" "
            + "tvg-logo=\"http://emby:8096/emby/RightBack/Logos/nickelodeon.png\" group-title=\"Kids\",Nickelodeon\n"
            + "http://emby:8096/emby/RightBack/LiveTv/stream/nickelodeon\n", m3u);
    }

    [Fact]
    public void M3u_SanitizesAGroupOverride()
    {
        var channel = Custom();
        channel.GroupTitle = "The \"Best\"\r\nShows";
        Assert.Contains("group-title=\"The 'Best'  Shows\",Custom\n", M3uPlaylistBuilder.Build(new[] { channel }, "http://x"));
    }

    [Fact]
    public void CombinedM3u_WritesEachVirtualChannelsGroup_AndKeepsUpstreamGroups()
    {
        var virtuals = new[] { "nickelodeon", "comedy-central" }
            .Select(id => CableChannelCatalog.ToChannel(CableChannelCatalog.FindById(id), id == "nickelodeon" ? "203" : "206", true))
            .Select(c => new CombinedChannel { Number = c.Number, Name = c.Name, ChannelId = c.Id, Group = ChannelGroupResolver.Resolve(c), StreamUrl = "http://emby/stream/" + c.Id });
        var proxy = new CombinedSourceInput
        {
            Source = new M3uProxySource { Id = "x", Name = "Source", Enabled = true },
            RewrittenM3u = "#EXTM3U\n#EXTINF:-1 tvg-chno=\"5001\" group-title=\"Public\",PBS\nhttps://pbs/a.m3u8\n"
        };
        var m3u = CombinedLineupBuilder.BuildM3u(CombinedLineupBuilder.Build(virtuals, new[] { proxy }).Channels);
        Assert.Contains("group-title=\"Kids\",Nickelodeon\n", m3u);
        Assert.Contains("group-title=\"Comedy\",Comedy Central\n", m3u);
        Assert.Contains("group-title=\"Public\",PBS\n", m3u);
    }

    [Fact]
    public void Scheduler_MergesItemAndSeriesGenres()
    {
        var item = Ep("e1", "Show", 1, 1);
        item.Genres = new List<string> { "Comedy", " ", "Family" };
        item.SeriesGenres = new List<string> { "comedy", "Animation" };
        item.GuideSeriesGenres = new List<string> { " Animation ", "Kids" };
        var schedule = Scheduler().BuildSchedule(Channel(), new[] { item }, DayStartUtc, DayStartUtc.AddHours(1));
        Assert.Equal(new[] { "Comedy", "Family", "Animation", "Kids" }, schedule[0].Genres);
    }

    [Fact]
    public void GuideSeriesGenres_DoNotChangeFiltering()
    {
        var item = Ep("e1", "Show", 1, 1);
        item.GuideSeriesGenres = new List<string> { "Comedy" };
        var channel = Custom("150", "Comedy");
        Assert.Empty(ChannelContentFilter.Apply(new[] { item }.ToList(), channel).Items);
    }

    [Fact]
    public void Xmltv_WritesGenresAfterTheOtherCategories_WithoutDuplicates()
    {
        var programme = Programme(new BroadcastProgram
        {
            Title = "Episode",
            DaypartName = "Prime Time",
            ActiveHoliday = "Christmas",
            MarathonIndex = 1,
            MarathonSize = 2,
            Genres = new List<string> { "Comedy", "christmas", "HOLIDAY", "comedy", " Family ", "", null! }
        });
        Assert.Equal(new[] { "Prime Time", "Christmas", "Holiday", "Marathon", "Comedy", "Family" }, Categories(programme));
        Assert.All(programme.Elements("category"), e => Assert.Equal("en", (string?)e.Attribute("lang")));
    }

    [Fact]
    public void Xmltv_EscapesGenres()
    {
        var genres = new List<string> { "Sci-Fi & Fantasy", "<Kids>", "\"Rock\" 'n' Roll" };
        Assert.Equal(genres, Categories(Programme(new BroadcastProgram { Title = "T", Genres = genres })));
    }

    [Fact]
    public void Xmltv_GenresKeepTheDtdElementOrder()
    {
        var programme = Programme(new BroadcastProgram
        {
            Title = "Show",
            SeriesName = "Show",
            EpisodeTitle = "Pilot",
            Overview = "About",
            ProductionYear = 1990,
            Genres = new List<string> { "Drama" },
            ImagePath = "http://x/p.jpg",
            SeasonNumber = 1,
            EpisodeNumber = 2,
            OfficialRating = "TV-PG"
        });
        Assert.Equal(new[] { "title", "sub-title", "desc", "date", "category", "icon", "episode-num", "episode-num", "rating" },
            programme.Elements().Select(e => e.Name.LocalName));
    }

    [Fact]
    public void CombinedXmltv_KeepsGenreCategories()
    {
        var channel = Channel("m");
        var program = new BroadcastProgram { Title = "T", Genres = new List<string> { "Sci-Fi & Fantasy" }, StartUtc = DayStartUtc, EndUtc = DayStartUtc.AddHours(1) };
        var xml = XmltvGuideBuilder.Build(new[] { channel }, new Dictionary<string, List<BroadcastProgram>> { { channel.Id!, new List<BroadcastProgram> { program } } });
        var merged = XmltvMerger.Merge(new[] { new XmltvSourceInput { SourceId = "wbrb", XmlContent = xml } }).MergedXml;
        Assert.Equal("Sci-Fi & Fantasy", XDocument.Parse(merged).Descendants("category").Single().Value);
    }
}
