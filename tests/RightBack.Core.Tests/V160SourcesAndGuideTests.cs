using System.Xml.Linq;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class V160SourcesAndGuideTests
{
    private static LiveTvContentItem Item(string id, string series, int season, int ep, string[]? collections = null, string[]? playlists = null, string[]? genres = null)
    {
        var i = V150TestKit.Ep(id, series, season, ep);
        if (collections != null) i.CollectionNames = collections.ToList();
        if (playlists != null) i.PlaylistNames = playlists.ToList();
        if (genres != null) i.Genres = genres.ToList();
        return i;
    }

    // ---------------- Collection / Playlist sources ----------------

    [Fact]
    public void CollectionName_MatchesCaseInsensitively_AndIgnoresOthers()
    {
        var ch = V150TestKit.Channel();
        ch.CollectionNames = new List<string> { " 90s nicktoons " };
        var items = new[] { Item("a", "Rugrats", 1, 1, new[] { "90s Nicktoons" }), Item("b", "Frasier", 1, 1), Item("c", "Doug", 1, 1, new[] { "Other" }) };
        var result = ChannelContentFilter.Apply(items, ch);
        Assert.True(result.FilterActive);
        Assert.Equal(new[] { "a" }, result.Items.Select(i => i.ItemId));
    }

    [Fact]
    public void PlaylistName_AndCollectionName_AreAUnion()
    {
        var ch = V150TestKit.Channel();
        ch.CollectionNames = new List<string> { "Holiday Specials" };
        ch.PlaylistNames = new List<string> { "Saturday Mix" };
        var items = new[] { Item("a", "X", 1, 1, new[] { "Holiday Specials" }), Item("b", "Y", 1, 1, null, new[] { "Saturday Mix" }), Item("c", "Z", 1, 1) };
        var kept = ChannelContentFilter.Apply(items, ch).Items.Select(i => i.ItemId).OrderBy(x => x).ToList();
        Assert.Equal(new[] { "a", "b" }, kept);
    }

    [Fact]
    public void PlaylistName_DoesNotMatchACollectionOfTheSameName()
    {
        var ch = V150TestKit.Channel();
        ch.PlaylistNames = new List<string> { "Mix" };
        var inCollection = Item("a", "X", 1, 1, new[] { "Mix" });
        Assert.False(ChannelContentFilter.Matches(inCollection, ch));
    }

    [Fact]
    public void SourceCollectionIds_MatchEitherCollectionOrPlaylistIds()
    {
        var ch = V150TestKit.Channel();
        ch.SourceCollectionIds = new List<string> { "77", "88" };
        var a = Item("a", "X", 1, 1); a.CollectionIds = new List<string> { "77" };
        var b = Item("b", "Y", 1, 1); b.PlaylistIds = new List<string> { "88" };
        var c = Item("c", "Z", 1, 1); c.CollectionIds = new List<string> { "99" };
        Assert.True(ChannelContentFilter.Matches(a, ch));
        Assert.True(ChannelContentFilter.Matches(b, ch));
        Assert.False(ChannelContentFilter.Matches(c, ch));
    }

    [Fact]
    public void Source_AndGenreFilter_MustBothPass()
    {
        var ch = V150TestKit.Channel();
        ch.CollectionNames = new List<string> { "Cartoons" };
        ch.IncludeGenres = new List<string> { "Comedy" };
        var both = Item("a", "X", 1, 1, new[] { "Cartoons" }, null, new[] { "Comedy" });
        var onlyCollection = Item("b", "Y", 1, 1, new[] { "Cartoons" }, null, new[] { "Drama" });
        var onlyGenre = Item("c", "Z", 1, 1, null, null, new[] { "Comedy" });
        Assert.Equal(new[] { "a" }, ChannelContentFilter.Apply(new[] { both, onlyCollection, onlyGenre }, ch).Items.Select(i => i.ItemId));
    }

    [Fact]
    public void EmptyCollection_IsStrictByDefault_AndFallsBackWhenAllowed()
    {
        var items = new[] { Item("a", "X", 1, 1), Item("b", "Y", 1, 1) };
        var strict = V150TestKit.Channel();
        strict.CollectionNames = new List<string> { "Missing" };
        Assert.Empty(ChannelContentFilter.Apply(items, strict).Items);

        var lenient = V150TestKit.Channel();
        lenient.CollectionNames = new List<string> { "Missing" };
        lenient.FallbackToAllWhenEmpty = true;
        var r = ChannelContentFilter.Apply(items, lenient);
        Assert.True(r.FellBack);
        Assert.Equal(2, r.Items.Count);
    }

    [Fact]
    public void NoSource_LeavesTheChannelUnfiltered_AndSignatureIsUnchanged()
    {
        var ch = V150TestKit.Channel();
        Assert.False(ch.HasSourceScope);
        Assert.False(ChannelContentFilter.HasFilters(ch));
        var before = ChannelContentFilter.Signature(ch);
        ch.CollectionNames = new List<string> { "A" };
        Assert.True(ch.HasSourceScope);
        Assert.NotEqual(before, ChannelContentFilter.Signature(ch));
    }

    [Fact]
    public void Scheduler_WithDayparts_OnlySchedulesTheCollection()
    {
        var ch = V150TestKit.Channel("cartoons");
        ch.CollectionNames = new List<string> { "90s Nicktoons" };
        ch.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "All Day", StartHour = 0, EndHour = 24 } };
        var items = new List<LiveTvContentItem>
        {
            Item("in1", "Rugrats", 1, 1, new[] { "90s Nicktoons" }),
            Item("in2", "Doug", 1, 1, new[] { "90s Nicktoons" }),
            Item("out1", "Frasier", 1, 1),
            Item("out2", "Seinfeld", 1, 1)
        };
        var schedule = V150TestKit.Scheduler().BuildSchedule(ch, items, V150TestKit.DayStartUtc, V150TestKit.DayStartUtc.AddHours(6));
        Assert.NotEmpty(schedule);
        Assert.All(schedule, p => Assert.StartsWith("in", p.ProgramItemId));
    }

    [Fact]
    public void ChannelJson_RoundTripsNewFields_AndOldJsonStillLoads()
    {
        var ch = V150TestKit.Channel("c1");
        ch.CollectionNames = new List<string> { "A", "B" };
        ch.PlaylistNames = new List<string> { "P" };
        ch.SourceCollectionIds = new List<string> { "12" };
        ch.SignOffSequence = new List<string> { "station-id", "anthem", "color-bars" };
        ch.LogoUrl = "https://example.org/logo.png";
        var back = VirtualChannelStore.Parse(VirtualChannelStore.ToJson(new[] { ch })).Single();
        Assert.Equal(new[] { "A", "B" }, back.CollectionNames);
        Assert.Equal(new[] { "P" }, back.PlaylistNames);
        Assert.Equal(new[] { "12" }, back.SourceCollectionIds);
        Assert.Equal(new[] { "station-id", "anthem", "color-bars" }, back.SignOffClipOrder);
        Assert.Equal("https://example.org/logo.png", back.LogoUrl);

        var old = VirtualChannelStore.Parse("[{\"id\":\"old\",\"number\":\"5\",\"name\":\"Old\",\"contentType\":\"Episode\"}]").Single();
        Assert.False(old.HasSourceScope);
        Assert.Null(old.SignOffSequence);
        Assert.Null(old.LogoUrl);
    }

    // ---------------- XMLTV polish ----------------

    private static (VirtualChannelDefinition ch, string xml) Guide(BroadcastProgram p, string? logo = null, string? baseUrl = null)
    {
        var ch = V150TestKit.Channel("nick");
        ch.Name = "Nick & Co";
        ch.LogoUrl = logo;
        var map = new Dictionary<string, List<BroadcastProgram>> { { "nick", new List<BroadcastProgram> { p } } };
        var xml = XmltvGuideBuilder.Build(new[] { ch }, map, baseUrl == null ? null : new XmltvGuideOptions { BaseUrl = baseUrl });
        return (ch, xml);
    }

    private static BroadcastProgram Prog() => new BroadcastProgram
    {
        ProgramItemId = "e1",
        Title = "The Big Move",
        SeriesName = "Rugrats",
        EpisodeTitle = "The Big Move",
        Overview = "Tommy's family moves.",
        StartUtc = V150TestKit.DayStartUtc,
        EndUtc = V150TestKit.DayStartUtc.AddMinutes(30)
    };

    [Fact]
    public void Xmltv_SubTitle_IsTheEpisodeTitle_WhenItDiffersFromTheSeries()
    {
        var (_, xml) = Guide(Prog());
        Assert.Contains("<title lang=\"en\">Rugrats</title>", xml);
        Assert.Contains("<sub-title lang=\"en\">The Big Move</sub-title>", xml);
    }

    [Fact]
    public void Xmltv_SubTitle_IsLeftOut_WhenItRepeatsTheSeriesTitle()
    {
        var p = Prog();
        p.EpisodeTitle = "rugrats ";
        var (_, xml) = Guide(p);
        Assert.DoesNotContain("<sub-title", xml);
    }

    [Theory]
    [InlineData(2, 5, 0, 0, "1.4.")]
    [InlineData(1, 1, 0, 0, "0.0.")]
    [InlineData(null, 3, 0, 0, ".2.")]
    [InlineData(1, 3, 1, 2, "0.2.0/2")]
    [InlineData(1, 3, 2, 2, "0.2.1/2")]
    public void XmltvNs_IsZeroBased(int? season, int? episode, int part, int parts, string expected)
    {
        Assert.Equal(expected, XmltvEpisodeNumber.Format(season, episode, part, parts));
    }

    [Fact]
    public void XmltvNs_IsOmitted_WhenTheEpisodeNumberIsUnknown()
    {
        Assert.Null(XmltvEpisodeNumber.Format(2, null));
        Assert.Null(XmltvEpisodeNumber.Format(2, 0));
        Assert.Equal("S02E05", XmltvEpisodeNumber.FormatOnScreen(2, 5, null));
        Assert.Equal("S02E05-E06", XmltvEpisodeNumber.FormatOnScreen(2, 5, 6));
        Assert.Null(XmltvEpisodeNumber.FormatOnScreen(null, 5, null));
    }

    [Fact]
    public void Xmltv_WritesDateRatingEpisodeNumAndIcons_InDtdOrder()
    {
        var p = Prog();
        p.SeasonNumber = 2; p.EpisodeNumber = 5; p.ProductionYear = 1994; p.OfficialRating = "TV-Y"; p.ImagePath = "/Items/12/Images/Primary?maxWidth=400";
        p.DaypartName = "Saturday Morning";
        var (_, xml) = Guide(p, "/Items/99/Images/Primary", "http://nas:8096/emby");
        Assert.Contains("<date>1994</date>", xml);
        Assert.Contains("<episode-num system=\"xmltv_ns\">1.4.</episode-num>", xml);
        Assert.Contains("<episode-num system=\"onscreen\">S02E05</episode-num>", xml);
        Assert.Contains("<rating><value>TV-Y</value></rating>", xml);
        Assert.Contains("<icon src=\"http://nas:8096/emby/Items/12/Images/Primary?maxWidth=400\" />", xml);
        Assert.Contains("<icon src=\"http://nas:8096/emby/Items/99/Images/Primary\" />", xml);

        int title = xml.IndexOf("<title", StringComparison.Ordinal);
        int sub = xml.IndexOf("<sub-title", StringComparison.Ordinal);
        int desc = xml.IndexOf("<desc", StringComparison.Ordinal);
        int date = xml.IndexOf("<date>", StringComparison.Ordinal);
        int cat = xml.IndexOf("<category", StringComparison.Ordinal);
        int icon = xml.LastIndexOf("<icon", StringComparison.Ordinal);
        int num = xml.IndexOf("<episode-num", StringComparison.Ordinal);
        int rating = xml.IndexOf("<rating>", StringComparison.Ordinal);
        Assert.True(title < sub && sub < desc && desc < date && date < cat && cat < icon && icon < num && num < rating);
    }

    [Fact]
    public void Xmltv_RelativeIcons_AreLeftOut_WithoutABaseUrl_AndAbsoluteOnesAreKept()
    {
        var p = Prog();
        p.ImagePath = "/Items/12/Images/Primary";
        var (_, noBase) = Guide(p, "/Items/1/Images/Primary");
        Assert.DoesNotContain("<icon", noBase);

        p.ImagePath = "https://img.example/p.jpg";
        var (_, abs) = Guide(p, "http://logos.example/n.png");
        Assert.Contains("<icon src=\"https://img.example/p.jpg\" />", abs);
        Assert.Contains("<icon src=\"http://logos.example/n.png\" />", abs);
    }

    [Fact]
    public void Xmltv_Output_IsWellFormed_AndPlainProgramsKeepTheirOldShape()
    {
        var plain = new BroadcastProgram { ProgramItemId = "m1", Title = "Big Movie", StartUtc = V150TestKit.DayStartUtc, EndUtc = V150TestKit.DayStartUtc.AddHours(2) };
        var (_, xml) = Guide(plain);
        var doc = XDocument.Parse(xml.Substring(xml.IndexOf("<tv", StringComparison.Ordinal)));
        var programme = doc.Root!.Elements("programme").Single();
        Assert.Equal(new[] { "title" }, programme.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("Nick & Co", doc.Root.Element("channel")!.Element("display-name")!.Value);

        var rich = Prog();
        rich.SeasonNumber = 1; rich.EpisodeNumber = 2; rich.ProductionYear = 1991; rich.OfficialRating = "TV-G";
        var (_, xml2) = Guide(rich);
        XDocument.Parse(xml2.Substring(xml2.IndexOf("<tv", StringComparison.Ordinal)));
    }

    [Fact]
    public void Xmltv_MultiPartEpisode_AddsThePartToXmltvNs()
    {
        var p = Prog();
        p.SeasonNumber = 1; p.EpisodeNumber = 4; p.PartNumber = 2; p.PartCount = 2;
        var (_, xml) = Guide(p);
        Assert.Contains("<episode-num system=\"xmltv_ns\">0.3.1/2</episode-num>", xml);
    }

    [Fact]
    public void Xmltv_SurvivesTheCombinedGuideMerger()
    {
        var p = Prog();
        p.SeasonNumber = 2; p.EpisodeNumber = 5; p.ProductionYear = 1994; p.OfficialRating = "TV-Y";
        var (_, xml) = Guide(p);
        var merged = XmltvMerger.Merge(new[] { new XmltvSourceInput { SourceId = "wbrb", XmlContent = xml } });
        Assert.Contains("xmltv_ns", merged.MergedXml);
        Assert.Contains("<date>1994</date>", merged.MergedXml);
        Assert.Contains("TV-Y", merged.MergedXml);
    }

    [Fact]
    public void Scheduler_CopiesGuideMetadataOntoPrograms()
    {
        var ch = V150TestKit.Channel("c");
        var e = V150TestKit.Ep("e1", "Show", 3, 7);
        e.ProductionYear = 1999; e.OfficialRating = "TV-PG"; e.ImagePath = "/Items/1/Images/Primary";
        var p = V150TestKit.Scheduler().BuildSchedule(ch, new[] { e }, V150TestKit.DayStartUtc, V150TestKit.DayStartUtc.AddHours(1)).First();
        Assert.Equal(3, p.SeasonNumber);
        Assert.Equal(7, p.EpisodeNumber);
        Assert.Equal(1999, p.ProductionYear);
        Assert.Equal("TV-PG", p.OfficialRating);
        Assert.Equal("/Items/1/Images/Primary", p.ImagePath);
    }
}
