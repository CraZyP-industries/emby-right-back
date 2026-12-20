using System.Text.RegularExpressions;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class CableProxyAndLineupTests
{
    private static string Entry(string chno, string name) => "#EXTINF:-1 tvg-chno=\"" + chno + "\" tvg-id=\"" + name + "\"," + name + "\nhttp://example.com/" + name + "\n";

    private static Dictionary<string, string> Numbers(string m3u)
    {
        var map = new Dictionary<string, string>();
        foreach (var raw in m3u.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("#EXTINF")) continue;
            var m = Regex.Match(line, "tvg-chno=\"([^\"]*)\".*,(.*)$");
            map[m.Groups[2].Value] = m.Groups[1].Value;
        }
        return map;
    }

    private static List<VirtualChannelDefinition> Configured()
    {
        var locals = new[] { "2", "4", "5", "7", "9", "11", "13" }
            .Select(n => new VirtualChannelDefinition { Id = "local-" + n, Number = n, Name = "Local " + n, Tier = "local" }).ToList();
        locals.Add(new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV" });
        locals.Add(new VirtualChannelDefinition { Id = "movie-night", Number = "102", Name = "WBRB Movie Night" });
        locals.AddRange(CableChannelCatalog.BuildChannels(new[] { "mtv", "nickelodeon", "tnt" }, CableNumberingMode.Digital, new string[0],
            new Dictionary<string, string> { { "tnt", "250" } }));
        return locals;
    }

    [Fact]
    public void ActiveNumbers_IncludeLocals_Defaults_CablePresets_AndUserAdjustedNumbers()
    {
        var nums = VirtualChannelNumbering.ActiveNumbers(Configured());
        foreach (var n in new[] { "2", "4", "5", "7", "9", "11", "13", "101", "102", "201", "203", "250" })
        {
            Assert.Contains(n, nums);
        }
        Assert.DoesNotContain("208", nums); // TNT was moved to 250 by the user
    }

    [Fact]
    public void ActiveNumbers_SkipDisabledNonCable_ButKeepDisabledCable()
    {
        var list = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "off-custom", Number = "300", Name = "Off", Enabled = false },
            new VirtualChannelDefinition { Id = "off-cable", Number = "301", Name = "OffCable", Tier = "cable", Enabled = false },
            new VirtualChannelDefinition { Id = "on", Number = "302", Name = "On" },
            new VirtualChannelDefinition { Id = "dupe", Number = "302", Name = "Dupe" }
        };
        var nums = VirtualChannelNumbering.ActiveNumbers(list);
        Assert.Equal(new[] { "301", "302" }, nums.ToArray());
    }

    [Fact]
    public void Rewriter_KeepsFastIptvChannels_OffEveryActiveWbrbNumber_IncludingCable()
    {
        var active = VirtualChannelNumbering.ActiveNumbers(Configured());
        var m3u = "#EXTM3U\n"
            + Entry("5", "LowFive")        // inside 1-99
            + Entry("33", "Thirty3")       // inside 1-99 (classic cable slot)
            + Entry("101", "Hundred1")     // WBRB default channel
            + Entry("201", "TwoOhOne")     // cable preset MTV
            + Entry("203", "TwoOhThree")   // cable preset Nickelodeon
            + Entry("250", "TwoFifty")     // user-adjusted TNT
            + Entry("260", "TwoSixty")     // free
            + Entry("150", "OneFifty");    // free
        var result = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource { Id = "pluto" }, active);
        var n = Numbers(result.RewrittenM3u);
        var activeMajors = new HashSet<string>(active);
        foreach (var kv in n)
        {
            Assert.DoesNotContain(kv.Value, activeMajors);
        }
        foreach (var moved in new[] { "LowFive", "Thirty3", "Hundred1", "TwoOhOne", "TwoOhThree", "TwoFifty" })
        {
            Assert.NotEqual(moved switch { "LowFive" => "5", "Thirty3" => "33", "Hundred1" => "101", "TwoOhOne" => "201", "TwoOhThree" => "203", _ => "250" }, n[moved]);
        }
        Assert.Equal("260", n["TwoSixty"]);
        Assert.Equal("150", n["OneFifty"]);
        Assert.Equal(6, result.ShiftedChannels);
        Assert.Equal(8, n.Values.Distinct().Count());
    }

    [Fact]
    public void Rewriter_WithoutCableNumbersReserved_WouldCollide_ProvingTheReservationMatters()
    {
        var m3u = "#EXTM3U\n" + Entry("201", "TwoOhOne");
        var onlyLocals = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource { Id = "x" }, new[] { "2", "101" });
        Assert.Equal("201", Numbers(onlyLocals.RewrittenM3u)["TwoOhOne"]);
        var withCable = M3uProxyRewriter.Rewrite(m3u, new M3uProxySource { Id = "x" }, VirtualChannelNumbering.ActiveNumbers(Configured()));
        Assert.NotEqual("201", Numbers(withCable.RewrittenM3u)["TwoOhOne"]);
    }

    [Fact]
    public void CombinedLineup_ExposesTier_AndCrtStreamPath_ForVirtualChannels()
    {
        var virtuals = new[]
        {
            new CombinedChannel { Number = "2", Name = "WCBS", SourceId = "wbrb", TvgId = "rightback.wcbs", ChannelId = "wcbs", Tier = "local", StreamUrl = "http://emby/stream/wcbs" },
            new CombinedChannel { Number = "33", Name = "MTV", SourceId = "wbrb", TvgId = "rightback.mtv", ChannelId = "mtv", Tier = "cable", StreamUrl = "http://emby/stream/mtv" },
            new CombinedChannel { Number = "250", Name = "Mine", SourceId = "wbrb", TvgId = "rightback.mine", ChannelId = "mine", Tier = "custom", StreamUrl = "http://emby/stream/mine" },
            new CombinedChannel { Number = "101", Name = "Classic", SourceId = "wbrb", TvgId = "rightback.classic-tv", StreamUrl = "http://emby/stream/classic-tv" }
        };
        var result = CombinedLineupBuilder.Build(virtuals, new CombinedSourceInput[0]);
        var wcbs = result.Channels.First(c => c.ChannelId == "wcbs");
        var mtv = result.Channels.First(c => c.ChannelId == "mtv");
        var mine = result.Channels.First(c => c.ChannelId == "mine");
        var classic = result.Channels.First(c => c.Number == "101");

        Assert.Equal("local", wcbs.Tier);
        Assert.True(wcbs.IsLocal);
        Assert.Equal("cable", mtv.Tier);
        Assert.False(mtv.IsLocal); // number 33 is below 100, but its tier is cable
        Assert.Equal("custom", mine.Tier);
        Assert.Equal("custom", classic.Tier);

        Assert.Equal("/RightBack/LiveTv/stream/wcbs?profile=crt", wcbs.CrtStreamPath);
        Assert.Equal("/RightBack/LiveTv/stream/mtv?profile=crt", mtv.CrtStreamPath);
        Assert.Equal("/RightBack/LiveTv/stream/classic-tv?profile=crt", classic.CrtStreamPath);
        Assert.All(result.Channels, c => Assert.True(c.IsWbrbVirtual));
    }

    [Fact]
    public void CombinedLineup_KeepsExplicitCrtStreamPath_AndLeavesProxyChannelsWithout()
    {
        var virtuals = new[] { new CombinedChannel { Number = "2", Name = "WCBS", SourceId = "wbrb", TvgId = "rightback.wcbs", ChannelId = "wcbs", CrtStreamPath = "/custom/crt" } };
        var src = new M3uProxySource { Id = "pluto", Name = "Pluto", SourceUrl = "https://example.com/p.m3u", Offset = 5000, Enabled = true };
        var result = CombinedLineupBuilder.Build(virtuals, new[] { new CombinedSourceInput { Source = src, RewrittenM3u = "#EXTM3U\n" + Entry("5001", "Pluto One") } });
        Assert.Equal("/custom/crt", result.Channels.First(c => c.ChannelId == "wcbs").CrtStreamPath);
        var proxy = result.Channels.First(c => !c.IsWbrbVirtual);
        Assert.Null(proxy.CrtStreamPath);
        Assert.Equal("fast", proxy.Tier);
    }

    [Fact]
    public void CombinedLineup_CableChannelNumber_IsReservedAgainstProxyChannels()
    {
        var virtuals = new[] { new CombinedChannel { Number = "201", Name = "MTV", SourceId = "wbrb", TvgId = "rightback.mtv", ChannelId = "mtv", Tier = "cable" } };
        var src = new M3uProxySource { Id = "pluto", Name = "Pluto", SourceUrl = "https://example.com/p.m3u", Offset = 0, MinChannelNumber = 100, Enabled = true };
        var result = CombinedLineupBuilder.Build(virtuals, new[] { new CombinedSourceInput { Source = src, RewrittenM3u = "#EXTM3U\n" + Entry("201", "Pluto Clash") } });
        var proxy = result.Channels.First(c => !c.IsWbrbVirtual);
        Assert.NotEqual("201", proxy.Number);
    }
}
