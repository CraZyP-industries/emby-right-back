using System.Collections.Generic;
using System.Linq;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests;

public class CombinedSourceMergeTests
{
    [Fact]
    public void Apply_WhenDisabled_LeavesGroupsAndTvgIdsUnchanged()
    {
        var lineup = Lineup(
            Proxy("pluto", "CNN", "News Local", "pluto.cnn", "5001"),
            Proxy("xumo", "ESPN", "Live Sports HD", "xumo.espn", "11001"));

        var report = CombinedSourceMerge.Apply(lineup, new CombinedSourceMergeOptions { Enabled = false });

        Assert.False(report.Enabled);
        Assert.Equal("News Local", lineup.Channels[0].Group);
        Assert.Equal("Live Sports HD", lineup.Channels[1].Group);
        Assert.Equal("pluto.cnn", lineup.Channels[0].TvgId);
        Assert.False(lineup.Channels[1].IsSports);
        Assert.DoesNotContain("tvg-type", CombinedLineupBuilder.BuildM3u(lineup.Channels));
    }

    [Fact]
    public void Apply_NormalizesGroups_TagsSports_AndKeepsNumberRanges()
    {
        var lineup = Lineup(
            Proxy("pluto", "CNN", "News Local", "pluto.cnn", "5001"),
            Proxy("xumo", "ESPN Deportes", "Deportes HD", "xumo.espn", "11001"),
            Proxy("tubi", "Cartoon Network", "Kids Zone", "tubi.cn", "13001"));

        var report = CombinedSourceMerge.Apply(lineup, new CombinedSourceMergeOptions { Enabled = true });

        Assert.Equal(3, report.GroupsNormalized);
        Assert.Equal("News", lineup.Channels[0].Group);
        Assert.Equal("Spanish", lineup.Channels[1].Group);
        Assert.Equal("Kids", lineup.Channels[2].Group);
        Assert.True(lineup.Channels[1].IsSports);
        Assert.False(lineup.Channels[0].IsSports);
        Assert.Equal("5001", lineup.Channels[0].Number);
        Assert.Equal("11001", lineup.Channels[1].Number);
        Assert.Equal("13001", lineup.Channels[2].Number);
        Assert.Contains("tvg-type=\"sports\"", CombinedLineupBuilder.BuildM3u(lineup.Channels));
        Assert.Contains("group-title=\"News\"", CombinedLineupBuilder.BuildM3u(lineup.Channels));
    }

    [Fact]
    public void Apply_SafeDedupe_RequiresMatchingTvgIds_AndHonorsPreferenceOrder()
    {
        var lineup = Lineup(
            Proxy("xumo", "NBC News NOW", "News", "shared.nbc", "11001", health: "Online", hasEpg: true),
            Proxy("tubi", "NBC News Now (HD)", "News", "shared.nbc", "13001", health: "Online", hasEpg: true),
            Proxy("pluto", "NBC News NOW", "News", "other.nbc", "5001", health: "Online", hasEpg: true));

        var report = CombinedSourceMerge.Apply(lineup, new CombinedSourceMergeOptions
        {
            Enabled = true,
            Deduplicate = true,
            PreferenceOrder = "tubi,xumo,pluto"
        });

        Assert.Equal(1, report.DuplicatesRemoved);
        var names = lineup.Channels.Select(c => c.SourceId + ":" + c.TvgId).ToList();
        Assert.Contains("tubi:shared.nbc", names);
        Assert.DoesNotContain("xumo:shared.nbc", names);
        Assert.Contains("pluto:other.nbc", names);
    }

    [Fact]
    public void Apply_RewritesCollidingTvgIds_AndXmltvKeepsTheSameIds()
    {
        var lineup = Lineup(
            Proxy("pluto", "Local Now", "News", "shared.local", "5001"),
            Proxy("xumo", "City Desk", "News", "shared.local", "11001"));

        CombinedSourceMerge.Apply(lineup, new CombinedSourceMergeOptions { Enabled = true, Deduplicate = false });

        Assert.Equal("shared.local", lineup.Channels[0].TvgId);
        Assert.Equal("xumo.shared.local", lineup.Channels[1].TvgId);

        const string xml = """
            <tv>
              <channel id="shared.local"><display-name>City Desk</display-name></channel>
              <programme start="20261231180000 +0000" stop="20261231190000 +0000" channel="shared.local">
                <title>Evening Report</title>
              </programme>
            </tv>
            """;
        var map = CombinedSourceMerge.BuildTvgIdMap(lineup);
        string rewritten = CombinedSourceMerge.RewriteXmltv(xml, "xumo", map, CombinedSourceMerge.SportsTvgIds(lineup));
        Assert.Contains("channel id=\"xumo.shared.local\"", rewritten);
        Assert.Contains("programme start=\"20261231180000 +0000\" stop=\"20261231190000 +0000\" channel=\"xumo.shared.local\"", rewritten);
        Assert.DoesNotContain("channel=\"shared.local\"", rewritten);
    }

    [Fact]
    public void RewriteXmltv_StampsSportsCategoryFromProgrammeTitle()
    {
        const string xml = """
            <tv>
              <channel id="espn"><display-name>ESPN</display-name></channel>
              <programme start="20261231180000 +0000" stop="20261231200000 +0000" channel="espn">
                <title>NBA Tonight</title>
                <category>Entertainment</category>
              </programme>
            </tv>
            """;
        string rewritten = CombinedSourceMerge.RewriteXmltv(xml, "xumo", new Dictionary<string, string>(), new HashSet<string> { "espn" });
        Assert.Contains("<category>Sports</category>", rewritten);
    }

    [Fact]
    public void ChannelGroupNormalizer_MapsProviderGroups_AndLeavesUnknownWhenAsked()
    {
        Assert.Equal("News", ChannelGroupNormalizer.Normalize("News Local"));
        Assert.Equal("Sports", ChannelGroupNormalizer.Normalize("Live Sports HD"));
        Assert.Equal("Movies", ChannelGroupNormalizer.Normalize("Cinema"));
        Assert.Equal("Kids", ChannelGroupNormalizer.Normalize("Children"));
        Assert.Equal("Music", ChannelGroupNormalizer.Normalize("Radio"));
        Assert.Equal("Local", ChannelGroupNormalizer.Normalize("Locals"));
        Assert.Equal("Spanish", ChannelGroupNormalizer.Normalize("Latino"));
        Assert.Equal("Entertainment", ChannelGroupNormalizer.Normalize("Variety"));
        string canonical;
        Assert.False(ChannelGroupNormalizer.TryNormalize("Favorites", "Owner Pick", null, out canonical));
    }

    private static CombinedLineupResult Lineup(params CombinedChannel[] channels)
    {
        return new CombinedLineupResult
        {
            Channels = channels.ToList(),
            TotalProxyChannels = channels.Length
        };
    }

    private static CombinedChannel Proxy(string source, string name, string group, string tvgId, string number, string health = "Unknown", bool hasEpg = false)
    {
        return new CombinedChannel
        {
            SourceId = source,
            Name = name,
            Group = group,
            TvgId = tvgId,
            Number = number,
            StreamUrl = "https://example.test/" + source,
            Health = health,
            HasEpg = hasEpg,
            IsWbrbVirtual = false
        };
    }
}
