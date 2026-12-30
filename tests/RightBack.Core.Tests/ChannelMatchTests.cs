using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class ChannelMatchTests
{
    public ChannelMatchTests()
    {
        ChannelMatchStore.ResetForTests();
    }

    [Fact]
    public void MadeUpCbsSitcom_AirsOnCbsOnly()
    {
        var show = Show("Harbor Street", 1994, "CBS");
        Assert.Equal("cbs", ChannelProgrammingFit.ResolveOrigin(show).Brand);
        Assert.True(ChannelProgrammingFit.Fits(Local("wcbs", "2", "WCBS (CBS)", "cbs"), show));
        Assert.False(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc"), show));
    }

    [Fact]
    public void MadeUpUpnDrama_AirsOnUpnEra_NotOnFox()
    {
        var show = Show("Night Precinct", 1999, "UPN");
        var upn = StationEraOffer.CreateChannel(StationEraCatalog.FindById("upn-9b"));
        Assert.Equal("upn", ChannelProgrammingFit.ResolveOrigin(show).Brand);
        Assert.True(ChannelProgrammingFit.Fits(upn, show));
        Assert.False(ChannelProgrammingFit.Fits(Local("wnyw", "5", "WNYW (FOX)", "fox"), show));
    }

    [Fact]
    public void MadeUpNetflixOriginal_StaysOffLocalChannels()
    {
        var show = Show("Glass Harbor", 2018, "Netflix");
        var netflix = StationEraOffer.CreateChannel(StationEraCatalog.FindById("netflix-180"));
        Assert.Equal(SeriesCarriageKind.StreamingOriginal, ChannelProgrammingFit.ResolveOrigin(show).Kind);
        Assert.True(ChannelProgrammingFit.Fits(netflix, show));
        Assert.False(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc"), show));
    }

    [Fact]
    public void MadeUpSyndicatedShow_AirsOnCommercialLocals()
    {
        var show = Show("County Fair", 1991, "Syndication");
        Assert.Equal(SeriesCarriageKind.FirstRunSyndication, ChannelProgrammingFit.ResolveOrigin(show).Kind);
        Assert.True(ChannelProgrammingFit.Fits(Local("wwor", "9", "WWOR (IND)", "ind"), show));
        Assert.False(ChannelProgrammingFit.Fits(Local("wnet", "13", "WNET (PBS)", "pbs"), show));
    }

    [Fact]
    public void NetworkSwitchShow_UsesTheYear()
    {
        Assert.Equal("cbs", ChannelProgrammingFit.ResolveOrigin(Show("The Twilight Zone", 1961)).Brand);
        Assert.Equal(SeriesCarriageKind.FirstRunSyndication, ChannelProgrammingFit.ResolveOrigin(Show("The Twilight Zone", 1986)).Kind);
        Assert.Equal("upn", ChannelProgrammingFit.ResolveOrigin(Show("The Twilight Zone", 2002)).Brand);
    }

    [Fact]
    public void ForeignShow_StaysOffLocalChannels()
    {
        var show = Show("Foreign Desk", 2004, "BBC");
        Assert.False(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc"), show));
        var report = ChannelMatchBuilder.Describe(show, new[] { Local("wabc", "7", "WABC (ABC)", "abc") });
        Assert.True(report.NeedsChannel);
    }

    [Fact]
    public void NoMetadataShow_NeedsAChannel_AndStaysOffLocals()
    {
        var show = Show("Neighborhood Variety Hour");
        Assert.Equal(SeriesCarriageKind.Unknown, ChannelProgrammingFit.ResolveOrigin(show).Kind);
        Assert.False(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc"), show));
        Assert.True(ChannelMatchBuilder.Describe(show, new[] { Local("wabc", "7", "WABC (ABC)", "abc") }).NeedsChannel);
    }

    [Fact]
    public void StudioListOrder_DoesNotBeatTheOriginalNetwork()
    {
        var dukes = Show("The Dukes of Hazzard", 1979, "ABC Family", "CBS");
        Assert.Equal("cbs", ChannelProgrammingFit.ResolveOrigin(dukes).Brand);

        var uncatalogued = Show("River Town", 1979, "YouTube", "CBS");
        Assert.Equal("cbs", ChannelProgrammingFit.ResolveOrigin(uncatalogued).Brand);

        var cartoons = Show("DuckTales", 1987, "Disney Channel");
        Assert.Equal(SeriesCarriageKind.FirstRunSyndication, ChannelProgrammingFit.ResolveOrigin(cartoons).Kind);

        var glad = Show("American Gladiators", 1989, "USA Network");
        Assert.Equal(SeriesCarriageKind.FirstRunSyndication, ChannelProgrammingFit.ResolveOrigin(glad).Kind);
    }

    [Fact]
    public void OwnerChoice_Wins_AndCanReturnToAutomatic()
    {
        var show = Show("Harbor Street", 1994, "CBS");
        var abc = Local("wabc", "7", "WABC (ABC)", "abc");
        var cbs = Local("wcbs", "2", "WCBS (CBS)", "cbs");
        ChannelMatchStore.Set(SeriesOriginResolver.MatchKey(show), "wabc", "Harbor Street");
        Assert.True(ChannelProgrammingFit.Fits(abc, show));
        Assert.False(ChannelProgrammingFit.Fits(cbs, show));
        ChannelMatchStore.Clear(SeriesOriginResolver.MatchKey(show));
        Assert.True(ChannelProgrammingFit.Fits(cbs, show));
        Assert.False(ChannelProgrammingFit.Fits(abc, show));
    }

    [Fact]
    public void NetworkThatDidNotExistYet_CannotBeTheOrigin()
    {
        var show = Show("Old Town", 1980, "Fox", "CBS");
        Assert.Equal("cbs", ChannelProgrammingFit.ResolveOrigin(show).Brand);
    }

    private static LiveTvContentItem Show(string title, int? year = null, params string[] studios)
    {
        return new LiveTvContentItem
        {
            ItemId = title,
            Title = title,
            SeriesName = title,
            ProductionYear = year,
            SeriesStudios = studios.ToList(),
            DurationSeconds = 1320
        };
    }

    private static VirtualChannelDefinition Local(string id, string number, string name, string alias)
    {
        return new VirtualChannelDefinition { Id = id, Number = number, Name = name, StationAlias = alias, Tier = "local" };
    }
}
