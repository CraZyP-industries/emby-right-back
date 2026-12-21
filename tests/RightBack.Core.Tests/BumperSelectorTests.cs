using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class BumperSelectorTests
{
    private static int _id = 1;

    private static FillerClip Clip(FillerClipType type, string? channel = null, int? decade = null, double seconds = 8, string? name = null, string? market = null)
    {
        var id = "b" + (_id++);
        return new FillerClip { ItemId = id, Name = name ?? type + " " + id, Type = type, Channel = channel, Decade = decade, DurationSeconds = seconds, Market = market };
    }

    private static InMemoryFillerIndex Index(params FillerClip[] clips)
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(clips);
        return idx;
    }

    // ---- classification: folders ----

    [Theory]
    [InlineData("/media/Filler/bumpers/wcbs/1990s/brb.mp4", FillerClipType.Bump, "wcbs", 1990)]
    [InlineData("/media/Filler/bumpers/out/wcbs/1990s/brb.mp4", FillerClipType.PreBump, "wcbs", 1990)]
    [InlineData("/media/Filler/bumpers/in/wcbs/1990s/back.mp4", FillerClipType.PostBump, "wcbs", 1990)]
    [InlineData("/media/Filler/bumpers/wnbc/pre/x.mp4", FillerClipType.PreBump, "wnbc", null)]
    [InlineData("/media/Filler/bumpers/wnbc/post/x.mp4", FillerClipType.PostBump, "wnbc", null)]
    [InlineData("/media/Filler/idents/nickelodeon/1990s/a.mp4", FillerClipType.StationId, "nickelodeon", 1990)]
    [InlineData("/media/Filler/ident/mtv/a.mp4", FillerClipType.StationId, "mtv", null)]
    [InlineData("/media/Filler/station-ids/cartoon-network/2000s/a.mp4", FillerClipType.StationId, "cartoon-network", 2000)]
    [InlineData("/media/Filler/signoffs/wnbc/1980s/a.mp4", FillerClipType.SignOff, "wnbc", 1980)]
    [InlineData("/media/Filler/signoffs/a.mp4", FillerClipType.SignOff, null, null)]
    public void Folders_ClassifyBumpersIdentsAndSignoffs(string path, FillerClipType type, string? channel, int? decade)
    {
        var info = FillerPathParser.Parse(path);
        Assert.Equal(type, info.Type);
        Assert.Equal(channel, info.Channel);
        Assert.Equal(decade, info.Decade);
    }

    [Fact]
    public void Folders_ExistingCommercialAndBumpLayoutsAreUnchanged()
    {
        Assert.Equal(FillerClipType.Commercial, FillerPathParser.Parse("catalog/_shared/commercials/nbc/1980s/spot.mp4").Type);
        Assert.Equal(FillerClipType.PreBump, FillerPathParser.Parse("catalog/_shared/bumps/cbs/pre/x.mp4").Type);
        Assert.Equal(FillerClipType.SignOff, FillerPathParser.Parse("signoff/x.mp4").Type);
        Assert.Equal(FillerClipType.StationId, FillerPathParser.Parse("station_id/x.mp4").Type);
        Assert.Equal(FillerClipType.Unknown, FillerPathParser.Parse("/media/Filler/random/spot.mp4").Type);
    }

    // ---- classification: names and tags ----

    [Theory]
    [InlineData("WCBS_1990s_bumper", FillerClipType.Bump)]
    [InlineData("nick ident 1994", FillerClipType.StationId)]
    [InlineData("MTV-station_id-1992", FillerClipType.StationId)]
    [InlineData("wbrb_cartoon_network", FillerClipType.PreBump)]
    [InlineData("right_back_1985", FillerClipType.PreBump)]
    [InlineData("Be Right Back", FillerClipType.PreBump)]
    [InlineData("bumper_in_wnbc", FillerClipType.PostBump)]
    [InlineData("bumper_out_wnbc", FillerClipType.PreBump)]
    [InlineData("WNBC signoff 1984", FillerClipType.SignOff)]
    [InlineData("sign_off", FillerClipType.SignOff)]
    [InlineData("Some Commercial", FillerClipType.Unknown)]
    [InlineData("", FillerClipType.Unknown)]
    public void Names_ClassifyByToken(string name, FillerClipType expected)
    {
        Assert.Equal(expected, FillerPathParser.ClassifyName(name));
    }

    [Fact]
    public void Tags_ClassifyWhenTheNameSaysNothing()
    {
        Assert.Equal(FillerClipType.StationId, FillerPathParser.ClassifyNameOrTags("clip 42", new[] { "retro", "Station_ID" }));
        Assert.Equal(FillerClipType.PreBump, FillerPathParser.ClassifyNameOrTags("clip 42", new[] { "wbrb" }));
        Assert.Equal(FillerClipType.SignOff, FillerPathParser.ClassifyNameOrTags("clip 42", new[] { "signoff" }));
        Assert.Equal(FillerClipType.Bump, FillerPathParser.ClassifyNameOrTags("clip 42", new[] { "bumper" }));
        Assert.Equal(FillerClipType.Unknown, FillerPathParser.ClassifyNameOrTags("clip 42", new[] { "funny" }));
        Assert.Equal(FillerClipType.Unknown, FillerPathParser.ClassifyNameOrTags("clip 42", null));
        // the name wins over tags
        Assert.Equal(FillerClipType.StationId, FillerPathParser.ClassifyNameOrTags("wcbs ident", new[] { "signoff" }));
    }

    [Fact]
    public void NamedClipOutsideFolders_GetsStationAndDecadeFromTheFileName()
    {
        var info = FillerPathParser.Parse("/media/Filler/misc/WCBS_1990s_bumper.mp4");
        Assert.Equal(FillerClipType.Bump, info.Type);
        Assert.Equal("wcbs", info.Channel);
        Assert.Equal(1990, info.Decade);

        var two = FillerPathParser.Parse("/media/Filler/misc/cartoon_network_ident_2000s.mp4");
        Assert.Equal(FillerClipType.StationId, two.Type);
        Assert.Equal("cartoon_network", two.Channel);
        Assert.Equal(2000, two.Decade);
    }

    [Fact]
    public void Classify_MapsClipTypesToRoles()
    {
        Assert.Equal(FillerKind.Commercial, BumperSelector.Classify(Clip(FillerClipType.Commercial)));
        Assert.Equal(FillerKind.BumperOut, BumperSelector.Classify(Clip(FillerClipType.PreBump)));
        Assert.Equal(FillerKind.BumperIn, BumperSelector.Classify(Clip(FillerClipType.PostBump)));
        Assert.Equal(FillerKind.Ident, BumperSelector.Classify(Clip(FillerClipType.StationId)));
        Assert.Equal(FillerKind.SignOff, BumperSelector.Classify(Clip(FillerClipType.SignOff)));
        Assert.Equal(FillerKind.Promo, BumperSelector.Classify(Clip(FillerClipType.Promo)));
        Assert.Equal(FillerKind.OffAir, BumperSelector.Classify(Clip(FillerClipType.OffAir)));
        Assert.Equal(FillerKind.Unknown, BumperSelector.Classify(Clip(FillerClipType.Unknown)));
        Assert.Equal(FillerKind.Unknown, BumperSelector.Classify(null!));
        Assert.Equal(FillerKind.Bump, BumperSelector.Classify(Clip(FillerClipType.Bump, name: "station bumper")));
        Assert.Equal(FillerKind.BumperOut, BumperSelector.Classify(Clip(FillerClipType.Bump, name: "WBRB wcbs")));
        Assert.Equal(FillerKind.BumperIn, BumperSelector.Classify(Clip(FillerClipType.Bump, name: "bumper_in wcbs")));
    }

    [Fact]
    public void Role_IsExposedOnTheClip()
    {
        Assert.Equal(FillerKind.Ident, Clip(FillerClipType.StationId).Role);
    }

    [Fact]
    public void FillerKind_NewRolesMapToTheStoredClipTypes()
    {
        Assert.Equal(FillerClipType.PreBump, new FillerClip { Kind = FillerKind.BumperOut }.Type);
        Assert.Equal(FillerClipType.PostBump, new FillerClip { Kind = FillerKind.BumperIn }.Type);
        Assert.Equal(FillerClipType.StationId, new FillerClip { Kind = FillerKind.Ident }.Type);
        // old values are untouched
        Assert.Equal(FillerKind.PreBump, new FillerClip { Type = FillerClipType.PreBump }.Kind);
        Assert.Equal(FillerKind.StationId, new FillerClip { Type = FillerClipType.StationId }.Kind);
    }

    // ---- selection: fallback chain ----

    [Fact]
    public void Chain_1_ExactStationAndDecade()
    {
        var exact = Clip(FillerClipType.PreBump, "wcbs", 1990);
        var idx = Index(
            Clip(FillerClipType.PreBump, "wcbs", 1980),
            exact,
            Clip(FillerClipType.PreBump, null, 1990),
            Clip(FillerClipType.PreBump, "wnbc", 1990));

        var pick = BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1));

        Assert.Equal(BumperTier.StationDecade, pick.Tier);
        Assert.Same(exact, pick.Clip);
    }

    [Fact]
    public void Chain_2_StationAnyDecade()
    {
        var idx = Index(
            Clip(FillerClipType.PreBump, "wcbs", 1980),
            Clip(FillerClipType.PreBump, null, 1990),
            Clip(FillerClipType.PreBump, "wnbc", 1990));

        var pick = BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1));

        Assert.Equal(BumperTier.StationAnyDecade, pick.Tier);
        Assert.Equal("wcbs", pick.Clip!.Channel);
    }

    [Fact]
    public void Chain_3_GenericDecade()
    {
        var idx = Index(
            Clip(FillerClipType.PreBump, null, 1980),
            Clip(FillerClipType.PreBump, null, 1990),
            Clip(FillerClipType.PreBump, "wnbc", 1990));

        var pick = BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1));

        Assert.Equal(BumperTier.GenericDecade, pick.Tier);
        Assert.Null(pick.Clip!.Channel);
        Assert.Equal(1990, pick.Clip.Decade);
    }

    [Fact]
    public void Chain_4_GenericAnyDecade()
    {
        var idx = Index(Clip(FillerClipType.PreBump, null, 1980), Clip(FillerClipType.PreBump, "wnbc", 1990));

        var pick = BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1));

        Assert.Equal(BumperTier.Generic, pick.Tier);
        Assert.Null(pick.Clip!.Channel);
    }

    [Fact]
    public void Chain_5_NothingSuitable_SkipsGracefully()
    {
        var idx = Index(Clip(FillerClipType.PreBump, "wnbc", 1990), Clip(FillerClipType.Commercial, null, 1990));

        var pick = BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1));

        Assert.Equal(BumperTier.None, pick.Tier);
        Assert.Null(pick.Clip);
        Assert.False(pick.Found);
    }

    [Fact]
    public void EmptyOrMissingIndex_NeverThrows()
    {
        Assert.False(BumperSelector.SelectBumperOut(new InMemoryFillerIndex(), "wcbs", 1990, null, new Random(1)).Found);
        Assert.False(BumperSelector.SelectBumperIn(null, "wcbs", 1990, null, null!).Found);
        Assert.False(BumperSelector.SelectIdent(new InMemoryFillerIndex(), null, null, null, new Random(1)).Found);
        Assert.False(BumperSelector.SelectSignOff(new InMemoryFillerIndex(), "wcbs", 1980, null, new Random(1)).Found);
    }

    [Fact]
    public void NoStationRequested_UsesGenericClipsOnly()
    {
        var generic = Clip(FillerClipType.PostBump, null, 1990);
        var idx = Index(Clip(FillerClipType.PostBump, "wcbs", 1990), generic);

        var pick = BumperSelector.SelectBumperIn(idx, null, 1990, null, new Random(1));

        Assert.Equal(BumperTier.GenericDecade, pick.Tier);
        Assert.Same(generic, pick.Clip);
    }

    [Fact]
    public void NoDecadeRequested_SkipsTheDecadeSteps()
    {
        var idx = Index(Clip(FillerClipType.PreBump, "wcbs", 1990));
        var pick = BumperSelector.SelectBumperOut(idx, "wcbs", null, null, new Random(1));
        Assert.Equal(BumperTier.StationAnyDecade, pick.Tier);
    }

    [Fact]
    public void BumperIn_AndBumperOut_AreKeptApart()
    {
        var outClip = Clip(FillerClipType.PreBump, "wcbs", 1990);
        var inClip = Clip(FillerClipType.PostBump, "wcbs", 1990);
        var idx = Index(outClip, inClip);

        Assert.Same(outClip, BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1)).Clip);
        Assert.Same(inClip, BumperSelector.SelectBumperIn(idx, "wcbs", 1990, null, new Random(1)).Clip);
    }

    [Fact]
    public void GenericBump_IsUsedOnBothSides_WhenNoSidedClipExists()
    {
        var bump = Clip(FillerClipType.Bump, "wcbs", 1990, name: "station bumper");
        var idx = Index(bump);

        Assert.Same(bump, BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1)).Clip);
        Assert.Same(bump, BumperSelector.SelectBumperIn(idx, "wcbs", 1990, null, new Random(1)).Clip);
    }

    [Fact]
    public void SidedClip_BeatsGenericBump_EvenWhenTheGenericOneIsABetterStationMatch()
    {
        var sided = Clip(FillerClipType.PreBump, null, null);
        var idx = Index(Clip(FillerClipType.Bump, "wcbs", 1990, name: "bumper"), sided);

        Assert.Same(sided, BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1)).Clip);
    }

    [Fact]
    public void GenericBump_NamedForOneSide_OnlyServesThatSide()
    {
        var brb = Clip(FillerClipType.Bump, null, null, name: "wbrb bumper");
        var idx = Index(brb);

        Assert.Same(brb, BumperSelector.SelectBumperOut(idx, null, null, null, new Random(1)).Clip);
        Assert.False(BumperSelector.SelectBumperIn(idx, null, null, null, new Random(1)).Found);
    }

    [Fact]
    public void StationNames_AreFolded()
    {
        var nick = Clip(FillerClipType.StationId, "nick", 1990);
        Assert.Same(nick, BumperSelector.SelectIdent(Index(nick), "nickelodeon", 1990, null, new Random(1)).Clip);

        var cn = Clip(FillerClipType.StationId, "cartoon-network", 1990);
        Assert.Same(cn, BumperSelector.SelectIdent(Index(cn), "cartoon_network", 1990, null, new Random(1)).Clip);

        var sci = Clip(FillerClipType.StationId, "scifi", 1990);
        Assert.Same(sci, BumperSelector.SelectIdent(Index(sci), "syfy", 1990, null, new Random(1)).Clip);
    }

    [Fact]
    public void CallSign_FindsMarketPrefixedAndNetworkClips()
    {
        var prefixed = Clip(FillerClipType.StationId, "ny_wcbs", 1990);
        Assert.Same(prefixed, BumperSelector.SelectIdent(Index(prefixed), "wcbs", 1990, null, new Random(1)).Clip);

        var network = Clip(FillerClipType.StationId, "cbs", 1990);
        var pick = BumperSelector.SelectIdent(Index(network), "wcbs", 1990, null, new Random(1));
        Assert.Equal(BumperTier.StationDecade, pick.Tier);
        Assert.Same(network, pick.Clip);
    }

    [Fact]
    public void ExactStation_BeatsAnAffiliateOfTheSameNetwork()
    {
        var exact = Clip(FillerClipType.StationId, "wcbs", 1990);
        var idx = Index(Clip(FillerClipType.StationId, "kcbs", 1990), exact, Clip(FillerClipType.StationId, "wbbm", 1990));

        for (int seed = 0; seed < 10; seed++)
        {
            Assert.Same(exact, BumperSelector.SelectIdent(idx, "wcbs", 1990, null, new Random(seed)).Clip);
        }
    }

    [Fact]
    public void Ident_IsCappedAtFortyFiveSeconds()
    {
        var idx = Index(Clip(FillerClipType.StationId, "wcbs", 1990, 90), Clip(FillerClipType.StationId, "wcbs", 1990, 60));
        Assert.False(BumperSelector.SelectIdent(idx, "wcbs", 1990, null, new Random(1)).Found);

        var ok = Clip(FillerClipType.StationId, "wcbs", 1990, 10);
        Assert.Same(ok, BumperSelector.SelectIdent(Index(ok, Clip(FillerClipType.StationId, "wcbs", 1990, 90)), "wcbs", 1990, null, new Random(1)).Clip);
    }

    [Fact]
    public void SignOff_UsesTheSameChain()
    {
        var a = Clip(FillerClipType.SignOff, "wnbc", 1980);
        var generic = Clip(FillerClipType.SignOff, null, null);
        var idx = Index(a, generic);

        Assert.Equal(BumperTier.StationDecade, BumperSelector.SelectSignOff(idx, "wnbc", 1980, null, new Random(1)).Tier);
        Assert.Equal(BumperTier.StationAnyDecade, BumperSelector.SelectSignOff(idx, "wnbc", 1990, null, new Random(1)).Tier);
        Assert.Equal(BumperTier.Generic, BumperSelector.SelectSignOff(idx, "wabc", 1990, null, new Random(1)).Tier);
    }

    [Fact]
    public void ExcludedIdsAndZeroLengthClips_AreSkipped()
    {
        var first = Clip(FillerClipType.PreBump, "wcbs", 1990);
        var second = Clip(FillerClipType.PreBump, "wcbs", 1990);
        var zero = Clip(FillerClipType.PreBump, "wcbs", 1990, 0);
        var idx = Index(first, second, zero);

        var used = new HashSet<string> { first.ItemId! };
        Assert.Same(second, BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1), used).Clip);
        used.Add(second.ItemId!);
        Assert.False(BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1), used).Found);
    }

    [Fact]
    public void MaxSeconds_FiltersLongBumpers()
    {
        var idx = Index(Clip(FillerClipType.PreBump, "wcbs", 1990, 20));
        Assert.False(BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1), null, 10).Found);
        Assert.True(BumperSelector.SelectBumperOut(idx, "wcbs", 1990, null, new Random(1), null, 20).Found);
    }

    [Fact]
    public void Market_FilterMatchesTheBreakPlannerRule()
    {
        var nyc = Clip(FillerClipType.PreBump, "wcbs", 1990, market: "nyc");
        var la = Clip(FillerClipType.PreBump, "wcbs", 1990, market: "la");
        var idx = Index(nyc, la);

        Assert.Same(nyc, BumperSelector.SelectBumperOut(idx, "wcbs", 1990, "nyc", new Random(1)).Clip);
    }

    [Fact]
    public void SameSeed_GivesTheSamePick()
    {
        var clips = Enumerable.Range(0, 6).Select(_ => Clip(FillerClipType.StationId, "wcbs", 1990)).ToArray();
        var idx = Index(clips);
        var a = BumperSelector.SelectIdent(idx, "wcbs", 1990, null, new Random(7)).Clip;
        var b = BumperSelector.SelectIdent(idx, "wcbs", 1990, null, new Random(7)).Clip;
        Assert.Same(a, b);
    }

    // ---- break assembly ----

    [Fact]
    public void BreakPlanner_WrapsCommercialsInBumperOutAndBumperIn_WithinTheTarget()
    {
        var bOut = Clip(FillerClipType.PreBump, "wcbs", 1990, 6);
        var bIn = Clip(FillerClipType.PostBump, "wcbs", 1990, 6);
        var spots = Enumerable.Range(0, 8).Select(_ => Clip(FillerClipType.Commercial, "wcbs", 1990, 30)).ToArray();
        var idx = Index(spots.Concat(new[] { bOut, bIn }).ToArray());

        var plan = new BreakPlanner(idx, new Random(3)).Build(new BreakRequest { Seconds = 90, Channel = "wcbs", Decade = 1990 });

        Assert.Same(bOut, plan.Clips.First());
        Assert.Same(bIn, plan.Clips.Last());
        Assert.Equal(BumperTier.StationDecade, plan.BumperOutTier);
        Assert.Equal(BumperTier.StationDecade, plan.BumperInTier);
        Assert.InRange(plan.TotalSeconds, 60, 90 + 15);
    }

    [Fact]
    public void BreakPlanner_WithoutBumpers_StillBuildsABreak()
    {
        var idx = Index(Clip(FillerClipType.Commercial, null, null, 30), Clip(FillerClipType.Commercial, null, null, 30), Clip(FillerClipType.Commercial, null, null, 30));

        var plan = new BreakPlanner(idx, new Random(3)).Build(new BreakRequest { Seconds = 60, Channel = "wcbs", Decade = 1990 });

        Assert.All(plan.Clips, c => Assert.Equal(FillerClipType.Commercial, c.Type));
        Assert.Equal(BumperTier.None, plan.BumperOutTier);
        Assert.Equal(BumperTier.None, plan.BumperInTier);
        Assert.NotEmpty(plan.Clips);
    }

    [Fact]
    public void BreakPlanner_BumpersDisabled_SkipsThem()
    {
        var idx = Index(Clip(FillerClipType.PreBump, null, null, 5), Clip(FillerClipType.PostBump, null, null, 5), Clip(FillerClipType.Commercial, null, null, 30));

        var plan = new BreakPlanner(idx, new Random(3)).Build(new BreakRequest { Seconds = 30, Bumps = false });

        Assert.All(plan.Clips, c => Assert.Equal(FillerClipType.Commercial, c.Type));
    }

    [Fact]
    public void BreakPlanner_DropsBumpersThatDoNotFitTheBreak()
    {
        var idx = Index(Clip(FillerClipType.PreBump, null, null, 60), Clip(FillerClipType.PostBump, null, null, 60), Clip(FillerClipType.Commercial, null, null, 15));

        var plan = new BreakPlanner(idx, new Random(3)).Build(new BreakRequest { Seconds = 30 });

        Assert.All(plan.Clips, c => Assert.Equal(FillerClipType.Commercial, c.Type));
        Assert.Equal(BumperTier.None, plan.BumperOutTier);
    }
}
