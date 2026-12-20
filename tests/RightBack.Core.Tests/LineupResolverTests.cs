using RightBack.Core.Lineup;

namespace RightBack.Core.Tests;

public class LineupResolverTests
{
    [Theory]
    [InlineData("10001", 501, "WCBS")]
    [InlineData("90001", 803, "KCBS")]
    [InlineData("60601", 602, "WBBM")]
    [InlineData("19102", 504, "KYW")]
    [InlineData("75201", 623, "KDFW")]
    [InlineData("94102", 807, "KTVU")]
    [InlineData("20001", 511, "WRC")]
    [InlineData("77002", 618, "KPRC")]
    [InlineData("02108", 506, "WBZ")]
    [InlineData("30303", 524, "WSB")]
    [InlineData("10001-1234", 501, "WCBS")]
    public void ResolvesStarterZips(string zip, int dma, string firstCall)
    {
        var l = new LineupResolver().Resolve(zip);
        Assert.Equal(dma, l.DmaCode);
        Assert.False(l.IsOverride);
        Assert.Contains(l.Stations, s => s.CallSign == firstCall);
    }

    [Fact]
    public void NycHasIconicLineup()
    {
        var l = new LineupResolver().Resolve("10001");
        var pairs = l.Stations.Select(s => s.ChannelNumber + " " + s.CallSign).ToList();
        Assert.Equal(new[] { "2 WCBS", "4 WNBC", "5 WNYW", "7 WABC", "9 WWOR", "11 WPIX", "13 WNET" }, pairs);
    }

    [Fact]
    public void ParsesTsvAndCsv()
    {
        var table = new ZipToDmaTable();
        int n = table.LoadText("zip_code\tdma_code\tdma_description\n59001\t756\tBillings\n00501\t501\tNew York\n");
        Assert.Equal(2, n);
        Assert.Equal(756, table.FindByZip("59001")!.DmaCode);
        Assert.Equal(501, table.FindByZip("00501")!.DmaCode);

        var csv = new ZipToDmaTable();
        Assert.Equal(1, csv.LoadText("zip_code,dma_code,dma_description\n82001,759,Cheyenne-Scottsbluff\n"));
        Assert.Equal("Cheyenne-Scottsbluff", csv.FindByZip("82001")!.Name);
    }

    [Fact]
    public void BorderZipManualOverrideWins()
    {
        var l = new LineupResolver().Resolve("10001", 504);
        Assert.True(l.IsOverride);
        Assert.Equal(504, l.DmaCode);
        Assert.Contains(l.Stations, s => s.CallSign == "WPVI");
        Assert.DoesNotContain(l.Stations, s => s.CallSign == "WCBS");
    }

    [Fact]
    public void RenumbersConflictingChannels()
    {
        var l = new LineupResolver().Resolve("10001", null, new[] { "2", "5" });
        var wcbs = l.Stations.Single(s => s.CallSign == "WCBS");
        var wnyw = l.Stations.Single(s => s.CallSign == "WNYW");
        Assert.NotEqual("2", wcbs.ChannelNumber);
        Assert.NotEqual("5", wnyw.ChannelNumber);
        Assert.Equal(l.Stations.Count, l.Stations.Select(s => s.ChannelNumber).Distinct().Count());
        Assert.DoesNotContain(l.Stations, s => s.ChannelNumber == "2" || s.ChannelNumber == "5");
        Assert.Equal("4", l.Stations.Single(s => s.CallSign == "WNBC").ChannelNumber);
        Assert.Contains("Moved from channel 2", wcbs.Notes ?? "");
    }

    [Fact]
    public void UnknownZipIsHandled()
    {
        var l = new LineupResolver().Resolve("99999");
        Assert.Null(l.DmaCode);
        Assert.Empty(l.Stations);
        Assert.NotEmpty(l.Notes);

        var bad = new LineupResolver().Resolve("abc");
        Assert.Null(bad.DmaCode);
        Assert.NotEmpty(bad.Notes);
    }
}
