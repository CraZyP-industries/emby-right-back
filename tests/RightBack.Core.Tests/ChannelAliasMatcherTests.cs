using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class ChannelAliasMatcherTests
{
    private static readonly string[] Nyc =
    {
        "ny_wnbc", "ny_wor", "ny_wpix", "ny_wnew", "ny_wcbs", "ny_wabc",
        "ny_local", "ny_wliw", "ny_wnet", "ny_news12", "ny_wnju", "ny_wxtv"
    };

    [Theory]
    [InlineData("nbc", "ny_wnbc")]
    [InlineData("wnbc", "ny_wnbc")]
    [InlineData("cbs", "ny_wcbs")]
    [InlineData("wcbs", "ny_wcbs")]
    [InlineData("abc", "ny_wabc")]
    [InlineData("wabc", "ny_wabc")]
    [InlineData("fox", "ny_wnew")]
    [InlineData("wnyw", "ny_wnew")]
    [InlineData("wnew", "ny_wnew")]
    [InlineData("wpix", "ny_wpix")]
    [InlineData("wor", "ny_wor")]
    [InlineData("wwor", "ny_wor")]
    [InlineData("pbs", "ny_wnet")]
    [InlineData("wnet", "ny_wnet")]
    [InlineData("NBC", "ny_wnbc")]
    public void ResolvesNycAliases(string requested, string expected)
    {
        var keys = ChannelAliasMatcher.Resolve(requested, Nyc);
        Assert.Contains(expected, keys);
    }

    [Fact]
    public void ExactMatchWinsOverAliases()
    {
        var keys = ChannelAliasMatcher.Resolve("nbc", new[] { "nbc", "ny_wnbc" });
        Assert.Equal(new[] { "nbc" }, keys);
        var exact = ChannelAliasMatcher.Resolve("ny_wnbc", Nyc);
        Assert.Equal(new[] { "ny_wnbc" }, exact);
    }

    [Fact]
    public void UnknownChannelResolvesToNothing()
    {
        Assert.Empty(ChannelAliasMatcher.Resolve("hbo", Nyc));
    }

    [Fact]
    public void MarketPrefersMarketPrefix()
    {
        var keys = ChannelAliasMatcher.Resolve("nbc", new[] { "ny_wnbc", "la_knbc" }, "nyc");
        Assert.Equal(new[] { "ny_wnbc" }, keys);
        var la = ChannelAliasMatcher.Resolve("nbc", new[] { "ny_wnbc", "la_knbc" }, "la");
        Assert.Equal(new[] { "la_knbc" }, la);
    }

    private static InMemoryFillerIndex Index()
    {
        var idx = new InMemoryFillerIndex();
        var clips = new List<FillerClip>();
        int id = 1;
        foreach (var ch in new[] { "ny_wnbc", "ny_wnew", "ny_wor", "ny_wnet" })
        {
            for (int i = 0; i < 6; i++)
            {
                clips.Add(new FillerClip { ItemId = (id++).ToString(), Channel = ch, Type = FillerClipType.Commercial, DurationSeconds = 30, FilePath = "/f/" + ch + "/" + i + ".mp4" });
            }
        }
        for (int i = 0; i < 6; i++)
        {
            clips.Add(new FillerClip { ItemId = (id++).ToString(), Channel = null, Type = FillerClipType.Commercial, DurationSeconds = 30, FilePath = "/f/shared/" + i + ".mp4" });
        }
        idx.ReplaceAll(clips);
        return idx;
    }

    [Theory]
    [InlineData("nbc", "ny_wnbc")]
    [InlineData("wnbc", "ny_wnbc")]
    [InlineData("fox", "ny_wnew")]
    [InlineData("wwor", "ny_wor")]
    [InlineData("pbs", "ny_wnet")]
    public void BreakUsesAliasedChannel(string requested, string expected)
    {
        var plan = new BreakPlanner(Index(), new Random(12345)).Build(new BreakRequest { Seconds = 120, Channel = requested, IncludeBumps = false });
        var commercials = plan.Clips.Where(c => c.Type == FillerClipType.Commercial).ToList();
        Assert.NotEmpty(commercials);
        Assert.StartsWith("channel", plan.FallbackUsed);
        Assert.Contains(commercials, c => c.Channel == expected);
        Assert.DoesNotContain(commercials, c => !string.IsNullOrEmpty(c.Channel) && c.Channel != expected);
    }

    [Fact]
    public void ClipsQueryUsesAlias()
    {
        var clips = Index().Query(new FillerQuery { Channel = "nbc", ChannelExact = true });
        Assert.Equal(6, clips.Count);
        Assert.All(clips, c => Assert.Equal("ny_wnbc", c.Channel));
    }

    [Fact]
    public void FallsBackToSharedWhenNoChannelMatches()
    {
        var plan = new BreakPlanner(Index()).Build(new BreakRequest { Seconds = 120, Channel = "hbo", IncludeBumps = false });
        var commercials = plan.Clips.Where(c => c.Type == FillerClipType.Commercial).ToList();
        Assert.NotEmpty(commercials);
        Assert.All(commercials, c => Assert.True(string.IsNullOrEmpty(c.Channel)));
    }
}
