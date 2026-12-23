using System.Text.RegularExpressions;
using RightBack.Core.Diagnostics;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class ChannelFillerPoolTests
{
    private static FillerClip Clip(string id, FillerClipType type, double seconds, string? tag = null, string? collection = null, string? station = null, int? decade = null)
    {
        var c = new FillerClip { ItemId = id, Name = id, FilePath = "/f/" + id + ".mp4", Type = type, DurationSeconds = seconds, Channel = station, Decade = decade };
        if (tag != null) c.Tags.Add(tag);
        if (collection != null) c.Collections.Add(collection);
        return c;
    }

    private static InMemoryFillerIndex Index(params FillerClip[] clips)
    {
        var index = new InMemoryFillerIndex();
        index.ReplaceAll(clips);
        return index;
    }

    private static FillerPoolSource Tags(params string[] tags) => new FillerPoolSource { Tags = tags.ToList() };

    private static FillerPoolSource Collections(params string[] names) => new FillerPoolSource { Collections = names.ToList() };

    private static VirtualChannelDefinition WithPools(FillerPoolSource? commercials = null, FillerPoolSource? bumpers = null, FillerPoolSource? idents = null)
    {
        var c = Channel();
        c.EnableBumpers = true;
        c.EnableIdents = true;
        c.FillerPools = new ChannelFillerPoolSettings { Commercials = commercials, Bumpers = bumpers, Idents = idents };
        return c;
    }

    private static FillerClip[] NormalLibrary() => new[]
    {
        Clip("ad1", FillerClipType.Commercial, 30), Clip("ad2", FillerClipType.Commercial, 30), Clip("ad3", FillerClipType.Commercial, 30),
        Clip("out1", FillerClipType.PreBump, 5), Clip("in1", FillerClipType.PostBump, 5), Clip("id1", FillerClipType.StationId, 10),
        Clip("so1", FillerClipType.SignOff, 20)
    };

    private static List<string> Ids(IEnumerable<FillerClip> clips) => clips.Select(c => c.ItemId).ToList();

    private static List<string> BreakIds(ChannelFillerPools pools, InMemoryFillerIndex index, VirtualChannelDefinition channel, double seconds = 70, int breakIndex = 1)
        => Ids(VirtualChannelScheduler.FromPlanner(index, pools: pools)(channel, breakIndex, seconds));

    [Fact]
    public void WithoutPools_TheChannelUsesTheNormalIndexItself()
    {
        var index = Index(NormalLibrary());
        var pools = new ChannelFillerPools(index);
        Assert.Same(index, pools.For(Channel()));
        Assert.Same(index, pools.For(WithPools()));
        Assert.Same(index, pools.For(WithPools(Tags(" ", ""), new FillerPoolSource())));
        Assert.Empty(pools.EmptyPools(WithPools()));
    }

    [Fact]
    public void OutsideClips_AreNeverSeenByChannelsWithoutAPool()
    {
        var index = Index(NormalLibrary());
        var pools = new ChannelFillerPools(index, new[] { Clip("x1", FillerClipType.Unknown, 30, "retro") });
        var channel = Channel();
        for (int b = 0; b < 20; b++)
        {
            Assert.Equal(BreakIds(new ChannelFillerPools(index), index, channel, 90, b), BreakIds(pools, index, channel, 90, b));
            Assert.DoesNotContain("x1", BreakIds(pools, index, channel, 90, b));
        }
    }

    [Fact]
    public void CommercialTag_ReplacesOnlyTheCommercials()
    {
        var index = Index(NormalLibrary().Append(Clip("t1", FillerClipType.Commercial, 30, "Retro Ads")).Append(Clip("t2", FillerClipType.Commercial, 30, "retro ads")).ToArray());
        var ids = BreakIds(new ChannelFillerPools(index), index, WithPools(Tags(" RETRO ads ")));
        Assert.Equal("out1", ids.First());
        Assert.Equal("in1", ids.Last());
        Assert.Equal(new[] { "t1", "t2" }, ids.Skip(1).Take(ids.Count - 2).OrderBy(x => x));
    }

    [Fact]
    public void TagsAndCollections_AddToEachOther()
    {
        var index = Index(Clip("a", FillerClipType.Commercial, 30, tag: "x"), Clip("b", FillerClipType.Commercial, 30, collection: "Nick Ads"), Clip("c", FillerClipType.Commercial, 30));
        var channel = WithPools(new FillerPoolSource { Tags = new List<string> { "x" }, Collections = new List<string> { "nick ads" } });
        Assert.Equal(new[] { "a", "b" }, Ids(new ChannelFillerPools(index).For(channel).FindClips(null, FillerKind.Commercial, null)));
    }

    [Fact]
    public void OneCollection_CanFeedAllThreePools()
    {
        var index = Index(NormalLibrary().Concat(new[]
        {
            Clip("cad", FillerClipType.Commercial, 30, collection: "Nick"), Clip("cout", FillerClipType.PreBump, 5, collection: "Nick"),
            Clip("cin", FillerClipType.PostBump, 5, collection: "Nick"), Clip("cid", FillerClipType.StationId, 8, collection: "Nick")
        }).ToArray());
        var nick = Collections("Nick");
        var channel = WithPools(nick, nick, nick);
        var pools = new ChannelFillerPools(index);
        Assert.Equal(new[] { "cout", "cad", "cin" }, BreakIds(pools, index, channel, 40));
        Assert.Equal("cid", VirtualChannelScheduler.FromSlotPlanner(index, pools)(channel, 7, FillerKind.Ident)!.ItemId);
        Assert.Equal("so1", VirtualChannelScheduler.FromSlotPlanner(index, pools)(channel, 7, FillerKind.SignOff)!.ItemId);
    }

    [Fact]
    public void ClipsOfUnknownKind_PlayAsWhatTheyWereChosenFor()
    {
        var index = Index(NormalLibrary());
        var pools = new ChannelFillerPools(index, new[] { Clip("u1", FillerClipType.Unknown, 20, "ad"), Clip("u2", FillerClipType.Unknown, 6, "bump"), Clip("u3", FillerClipType.Unknown, 7, "ident"), Clip("p1", FillerClipType.Promo, 20, "promo") });
        var view = pools.For(WithPools(Tags("ad", "promo"), Tags("bump"), Tags("ident")));
        Assert.Equal(new[] { "u1", "p1" }, Ids(view.FindClips(null, FillerKind.Commercial, null)));
        Assert.Equal(new[] { "u2" }, Ids(view.FindClips(null, FillerKind.Bump, null)));
        Assert.Equal(new[] { "u3" }, Ids(view.FindClips(null, FillerKind.StationId, null)));
    }

    [Fact]
    public void PoolClips_CountWhateverStationFolderTheyAreIn_AndTheLibraryClipIsNotChanged()
    {
        var clip = Clip("nbc1", FillerClipType.Commercial, 30, "mine", station: "nbc", decade: 1990);
        var index = Index(NormalLibrary().Append(clip).ToArray());
        var channel = WithPools(Tags("mine"));
        channel.StationAlias = "cbs";
        channel.EnableBumpers = false;
        Assert.Equal(new[] { "nbc1" }, BreakIds(new ChannelFillerPools(index), index, channel, 30));
        Assert.Equal("nbc", clip.Channel);
        Assert.Equal(1990, new ChannelFillerPools(index).For(channel).FindClips(null, FillerKind.Commercial, null).Single().Decade);
    }

    [Fact]
    public void EmptyPools_PlayTheNormalFiller()
    {
        var index = Index(NormalLibrary());
        var pools = new ChannelFillerPools(index);
        var none = Tags("no such tag");
        var channel = WithPools(none, none, Collections("no such collection"));
        var plain = WithPools();
        for (int b = 0; b < 10; b++)
        {
            Assert.Equal(BreakIds(pools, index, plain, 70, b), BreakIds(pools, index, channel, 70, b));
        }
        Assert.Equal("id1", VirtualChannelScheduler.FromSlotPlanner(index, pools)(channel, 3, FillerKind.Ident)!.ItemId);
        Assert.Equal(new[] { "commercials", "bumpers", "idents" }, pools.EmptyPools(channel));
    }

    [Fact]
    public void UnusableClips_CountAsEmpty()
    {
        var index = Index(NormalLibrary().Append(Clip("long-ident", FillerClipType.StationId, 60, "i")).Append(Clip("zero", FillerClipType.Commercial, 0, "z")).ToArray());
        var pools = new ChannelFillerPools(index, new[] { Clip("whole-movie", FillerClipType.Unknown, 5400, "z") });
        var channel = WithPools(Tags("z"), null, Tags("i"));
        Assert.Equal(new[] { "commercials", "idents" }, pools.EmptyPools(channel));
        Assert.Equal("id1", VirtualChannelScheduler.FromSlotPlanner(index, pools)(channel, 3, FillerKind.Ident)!.ItemId);
        Assert.Equal(3, pools.For(channel).FindClips(null, FillerKind.Commercial, null).Count(c => c.DurationSeconds > 0));
    }

    [Fact]
    public void ABreakNoPoolCommercialFits_PlaysNormalCommercials()
    {
        var index = Index(NormalLibrary().Append(Clip("infomercial", FillerClipType.Commercial, 240, "info")).ToArray());
        var pools = new ChannelFillerPools(index);
        var channel = WithPools(Tags("info"));
        Assert.Empty(pools.EmptyPools(channel));
        var ids = BreakIds(pools, index, channel, 70);
        Assert.Contains(ids, id => id.StartsWith("ad"));
        Assert.DoesNotContain("infomercial", ids);
        Assert.Contains("infomercial", BreakIds(pools, index, channel, 260));
    }

    [Fact]
    public void ABumperPoolForOneSide_LeavesTheOtherSideToTheNormalBumpers()
    {
        var index = Index(NormalLibrary().Append(Clip("mybrb", FillerClipType.PreBump, 5, "b")).ToArray());
        var pools = new ChannelFillerPools(index);
        for (int b = 0; b < 10; b++)
        {
            var ids = BreakIds(pools, index, WithPools(null, Tags("b")), 70, b);
            Assert.Equal("mybrb", ids.First());
            Assert.Equal("in1", ids.Last());
        }
    }

    [Fact]
    public void AWholeDay_UsesOnlyThePool_AndIsRepeatable_AlsoInsideADaypartWithItsOwnDecade()
    {
        var index = Index(NormalLibrary().Concat(Enumerable.Range(1, 8).Select(i => Clip("t" + i, FillerClipType.Commercial, 30, "retro"))).ToArray());
        var channel = WithPools(Tags("retro"));
        channel.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "Day", StartHour = 6, EndHour = 18, Decade = "1980s" } };
        var items = Enumerable.Range(1, 10).Select(i => Ep("e" + i, "Show", 1, i, null, 1320, 400, 800)).ToList();
        List<string> Run()
        {
            var pools = new ChannelFillerPools(index);
            return new VirtualChannelScheduler(VirtualChannelScheduler.FromPlanner(index, pools: pools), VirtualChannelScheduler.FromSlotPlanner(index, pools), Est)
                .BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddDays(1)).SelectMany(p => p.Segments).Where(s => s.Kind == SegmentKind.Filler).Select(s => s.ItemId).ToList();
        }
        var filler = Run();
        Assert.Contains(filler, id => id.StartsWith("t"));
        Assert.DoesNotContain(filler, id => id.StartsWith("ad"));
        Assert.Equal(filler, Run());
    }

    [Fact]
    public void ChannelJson_RoundTrips_AndOldJsonHasNoPools()
    {
        var channel = WithPools(new FillerPoolSource { Tags = new List<string> { "retro" }, Collections = new List<string> { "90s Ads" } }, Tags("bump"));
        var json = VirtualChannelStore.ToJson(new[] { channel });
        Assert.Contains("\"fillerPools\":{\"commercials\":{\"tags\":[\"retro\"],\"collections\":[\"90s Ads\"]},\"bumpers\":{\"tags\":[\"bump\"]}}", json);
        Assert.Equal(json, VirtualChannelStore.ToJson(VirtualChannelStore.Parse(json)));
        Assert.DoesNotContain("fillerPools", VirtualChannelStore.ToJson(VirtualChannelStore.DefaultChannels()));
        Assert.Null(VirtualChannelStore.Parse("[{\"id\":\"a\",\"name\":\"A\",\"number\":\"5\"}]").Single().FillerPools);
    }

    [Theory]
    [InlineData(ChannelPackExchange.ModeMerge)]
    [InlineData(ChannelPackExchange.ModeReplace)]
    public void ChannelPack_KeepsTheFillerPools(string mode)
    {
        var json = ChannelPackExchange.Serialize(ChannelPackExchange.Export(new[] { WithPools(Tags("retro"), Collections("Bumps"), Tags("id")) }, null, null, "1.9.1", DayStartUtc));
        Assert.True(ChannelPackExchange.TryDeserialize(json, out var pack, out _));
        var imported = ChannelPackExchange.Import(pack, new[] { Channel() }, null, mode, dryRun: false).ResultingChannels.Single().FillerPools;
        Assert.Equal(new[] { "retro" }, imported.Commercials.Tags);
        Assert.Equal(new[] { "Bumps" }, imported.Bumpers.Collections);
        Assert.Equal(new[] { "id" }, imported.Idents.Tags);
    }

    [Fact]
    public void ReapplyingCablePresets_KeepsTheFillerPools()
    {
        var existing = CableChannelCatalog.BuildChannels(new[] { "nickelodeon" }, CableNumberingMode.Digital, null);
        existing[0].FillerPools = new ChannelFillerPoolSettings { Commercials = Tags("nick") };
        var again = CableChannelCatalog.Apply(existing, new[] { "nickelodeon" }, CableNumberingMode.Digital, null, null, false).Channels.Single();
        Assert.Equal(new[] { "nick" }, again.FillerPools.Commercials.Tags);
    }

    [Fact]
    public void Lookup_ListsWhatEnabledChannelsName_Once()
    {
        var off = WithPools(Tags("unused"));
        off.Enabled = false;
        var lookup = FillerPoolLookup.From(new[] { WithPools(Tags("Retro", " retro "), Collections("Nick")), Channel(), off });
        Assert.Equal(new[] { "Retro" }, lookup.Tags);
        Assert.Equal(new[] { "Nick" }, lookup.Collections);
        Assert.Equal(lookup.Key, FillerPoolLookup.From(new[] { WithPools(Tags("RETRO"), null, Collections("nick")) }).Key);
        Assert.NotEqual(lookup.Key, FillerPoolLookup.From(new[] { WithPools(Tags("Retro", "Nick")) }).Key);
        Assert.Equal(new FillerPoolLookup().Key, FillerPoolLookup.From(new[] { Channel() }).Key);
    }

    [Fact]
    public void BreakAudit_ReportsEmptyPools()
    {
        var input = new BreakAuditChannelInput { ChannelId = "a", ProgramCount = 5, CommercialPoolCount = 9, BumperPoolCount = 2, EmptyFillerPools = new List<string> { "commercials", "idents" } };
        var finding = Assert.Single(BreakPacingAuditor.Audit(new[] { input }).Findings);
        Assert.Equal(BreakAuditFinding.CategoryEmptyFillerPool, finding.Category);
        Assert.Contains("commercials, idents", finding.Message);
        input.EmptyFillerPools = new List<string>();
        Assert.Empty(BreakPacingAuditor.Audit(new[] { input }).Findings);
    }

    [Fact]
    public void SettingsPage_ReadsAndWritesEveryPool()
    {
        var js = File.ReadAllText(Path.Combine(V160LiveStateTests.FindRepoRoot(), "src", "RightBack.Emby", "Configuration", "configPage.js"));
        foreach (var key in new[] { "commercials", "bumpers", "idents" })
        {
            Assert.Matches("FILLER_POOLS = .*'" + key + "'", js);
        }
        Assert.Contains("c.fillerPools = nextPools", js);
        Assert.Equal(2, Regex.Matches(js, "FILLER_POOLS\\.forEach").Count);
    }
}
