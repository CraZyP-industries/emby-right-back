using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class ChannelProgrammingFitTests
{
    private static LiveTvContentItem Show(string series, string[]? studios = null, int? year = null)
    {
        return new LiveTvContentItem
        {
            ItemId = series + (year.HasValue ? "-" + year.Value : string.Empty),
            Title = series + " episode",
            SeriesName = series,
            EpisodeTitle = "Pilot",
            MediaPath = "/m/" + series + ".mkv",
            DurationSeconds = 1320,
            ProductionYear = year,
            SeriesStudios = (studios ?? Array.Empty<string>()).ToList(),
            Studios = (studios ?? Array.Empty<string>()).ToList()
        };
    }

    private static VirtualChannelDefinition Local(string id, string number, string name, string alias)
    {
        return new VirtualChannelDefinition
        {
            Id = id,
            Number = number,
            Name = name,
            StationAlias = alias,
            Tier = "local",
            ContentType = "Episode",
            FallbackToAllWhenEmpty = true,
            EnableBumpers = false,
            EnableIdents = false
        };
    }

    private static VirtualChannelDefinition Cable(string id, string name, string alias)
    {
        return new VirtualChannelDefinition
        {
            Id = id,
            Number = "200",
            Name = name,
            StationAlias = alias,
            Tier = "cable",
            ContentType = "Episode",
            FallbackToAllWhenEmpty = true,
            EnableBumpers = false,
            EnableIdents = false
        };
    }

    private static VirtualChannelDefinition Disney()
    {
        return new VirtualChannelDefinition
        {
            Id = "disney-channel",
            Number = "205",
            Name = "Disney Channel",
            StationAlias = "disney_channel",
            Tier = "cable",
            ContentType = "Episode",
            IncludeGenres = new List<string> { "Family", "Children", "Kids", "Animation" },
            FallbackToAllWhenEmpty = true,
            EnableBumpers = false,
            EnableIdents = false
        };
    }

    [Fact]
    public void HolidayChannel_DoesNotApplyProgrammingFit()
    {
        var christmas = HolidayChannelCatalog.CreateChannel(HolidayChannelCatalog.All()[0], "301");
        Assert.False(ChannelProgrammingFit.AppliesTo(christmas));
        Assert.Equal("generic", ChannelProgrammingFit.Resolve(christmas).Kind);
    }

    [Fact]
    public void CallSignOnlyChannel_StillResolvesFromStationHistory()
    {
        var wnbc = new VirtualChannelDefinition
        {
            Id = "wnbc",
            Number = "4",
            Name = "WNBC",
            Tier = "local",
            ContentType = "Episode"
        };
        var identity = ChannelProgrammingFit.Resolve(wnbc);
        Assert.True(identity.ApplyFit);
        Assert.Equal("nbc", identity.Brand);
    }


    [Theory]
    [InlineData("Xena Warrior Princess")]
    [InlineData("Xena: Warrior Princess")]
    public void TitleVariants_NormalizeToTheSameCatalogKey(string title)
    {
        Assert.Equal(SeriesTitleNormalizer.Normalize("Xena: Warrior Princess"), SeriesTitleNormalizer.Normalize(title));
        var origin = SeriesOriginCatalog.FindByTitle(title, title);
        Assert.NotNull(origin);
        Assert.Equal(SeriesCarriageKind.FirstRunSyndication, origin!.Kind);
    }

    [Fact]
    public void AmpersandTitles_NormalizeToTheSameCatalogKey()
    {
        Assert.Equal(
            SeriesTitleNormalizer.Normalize("The Adventures of Ozzie and Harriet"),
            SeriesTitleNormalizer.Normalize("The Adventures of Ozzie & Harriet"));
        var origin = SeriesOriginCatalog.FindByTitle("The Adventures of Ozzie & Harriet", "The Adventures of Ozzie & Harriet");
        Assert.NotNull(origin);
        Assert.Equal(SeriesCarriageKind.NetworkPrimetime, origin!.Kind);
        Assert.Equal("abc", origin.Brand);
    }

    [Fact]
    public void PrimetimeShows_StayOnTheirOriginalNetwork_InAnyMarket()
    {
        var foxNy = Local("wnyw", "5", "WNYW (FOX)", "fox");
        var foxCustom = Local("kxyz", "12", "KXYZ (FOX)", "fox");
        var nbc = Local("wnbc", "4", "WNBC (NBC)", "nbc");
        var abc = Local("wabc", "7", "WABC (ABC)", "abc");
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");

        Assert.True(ChannelProgrammingFit.Fits(foxNy, Show("The X-Files")));
        Assert.True(ChannelProgrammingFit.Fits(foxCustom, Show("The X-Files")));
        Assert.False(ChannelProgrammingFit.Fits(nbc, Show("The X-Files")));
        Assert.False(ChannelProgrammingFit.Fits(pbs, Show("The X-Files")));

        Assert.True(ChannelProgrammingFit.Fits(nbc, Show("Night Court")));
        Assert.False(ChannelProgrammingFit.Fits(abc, Show("Night Court")));
        Assert.True(ChannelProgrammingFit.Fits(abc, Show("Full House")));
        Assert.False(ChannelProgrammingFit.Fits(foxNy, Show("Full House")));
    }

    [Fact]
    public void FirstRunSyndication_MayAirOnAnyCommercialChannel_ButNotPbs()
    {
        var abc = Local("wabc", "7", "WABC (ABC)", "abc");
        var indie = Local("wpix", "11", "WPIX (IND)", "ind");
        var pbs = Local("kera", "13", "KERA (PBS)", "pbs");
        foreach (var series in new[] { "Hercules", "Xena: Warrior Princess", "Star Trek: The Next Generation" })
        {
            Assert.True(ChannelProgrammingFit.Fits(abc, Show(series)), series + " on ABC");
            Assert.True(ChannelProgrammingFit.Fits(indie, Show(series)), series + " on indie");
            Assert.False(ChannelProgrammingFit.Fits(pbs, Show(series)), series + " on PBS");
        }
    }

    [Fact]
    public void Pbs_RejectsTheReportedUnfittingGuideTitles()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        var rejected = new[]
        {
            "Hercules", "The X-Files", "Teen Wolf", "G.I. Joe", "Full House", "Roseanne", "Family Matters",
            "The Drew Carey Show", "Teenage Mutant Ninja Turtles", "The Twilight Zone", "seaQuest DSV",
            "American Gladiators", "Alfred Hitchcock Presents", "Top Gear", "Power Rangers", "Xena",
            "Night Court", "Kung Fu", "Little House on the Prairie", "Star Trek: TNG", "The Beverly Hillbillies",
            "Step by Step", "The Dick Van Dyke Show"
        };
        foreach (var series in rejected)
        {
            Assert.False(ChannelProgrammingFit.Fits(pbs, Show(series)), series);
        }
        Assert.True(ChannelProgrammingFit.Fits(pbs, Show("Sesame Street")));
        Assert.True(ChannelProgrammingFit.Fits(pbs, Show("Nova")));
        Assert.True(ChannelProgrammingFit.Fits(pbs, Show("Unknown Documentary", studios: new[] { "PBS" })));
    }

    [Fact]
    public void Disney_RejectsLowerDecksAndOtherUnfittingShows()
    {
        var disney = Disney();
        var rejected = new[]
        {
            "Star Trek: Lower Decks", "Step by Step", "Ozzie & Harriet", "I Dream of Jeannie",
            "The Beverly Hillbillies", "Little House on the Prairie", "G.I. Joe", "Power Rangers",
            "Leave It to Beaver", "seaQuest DSV", "Star Trek: Prodigy", "The Dick Van Dyke Show",
            "Nickelodeon Arcade"
        };
        foreach (var series in rejected)
        {
            Assert.False(ChannelProgrammingFit.Fits(disney, Show(series)), series);
        }
        Assert.True(ChannelProgrammingFit.Fits(disney, Show("DuckTales", year: 1987)));
        Assert.True(ChannelProgrammingFit.Fits(disney, Show("Adventures of the Gummi Bears")));
        Assert.False(ChannelProgrammingFit.Fits(disney, Show("Muppet Babies", year: 1984)));
        Assert.True(ChannelProgrammingFit.Fits(disney, Show("Muppet Babies", year: 2018)));
        Assert.False(ChannelProgrammingFit.Fits(disney, Show("Star Trek: Lower Decks", studios: new[] { "Paramount+" })));
    }

    [Fact]
    public void FallbackToAllWhenEmpty_DoesNotBorrowUnfittingShows()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        var items = new[] { Show("Hercules"), Show("The X-Files"), Show("Full House") };
        var result = ChannelContentFilter.Apply(items, pbs);
        Assert.Empty(result.Items);
        Assert.False(result.FellBack);
        Assert.Contains("unfitting", result.Note);
    }

    [Fact]
    public void ThinChannel_RepeatsFittingContent_AndIsReported()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        var items = new List<LiveTvContentItem> { Show("Sesame Street"), Show("Hercules"), Show("The X-Files") };
        var fitted = ChannelProgrammingFit.FilterItems(pbs, items);
        Assert.Single(fitted);
        var report = ChannelProgrammingFit.Measure(pbs, items, fitted);
        Assert.True(report.Thin);
        Assert.Contains("repeating fitting content", report.Note);

        var scheduler = new VirtualChannelScheduler(zone: TimeZoneInfo.Utc);
        var from = new DateTime(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc);
        var schedule = scheduler.BuildGuide(pbs, items, from, from.AddHours(6));
        Assert.NotEmpty(schedule);
        Assert.All(schedule, p => Assert.Equal("Sesame Street episode", p.Title));
    }

    [Fact]
    public void UnknownMetadata_IsSafe_OnCommercialLocals_AndRejectedOnPbsAndDisney()
    {
        var unknown = Show("Neighborhood Variety Hour");
        Assert.Equal(SeriesCarriageKind.Unknown, ChannelProgrammingFit.ResolveOrigin(unknown).Kind);
        Assert.False(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc"), unknown));
        Assert.False(ChannelProgrammingFit.Fits(Local("wnet", "13", "WNET (PBS)", "pbs"), unknown));
        Assert.False(ChannelProgrammingFit.Fits(Disney(), unknown));
    }

    [Fact]
    public void GuideAndLivePlan_Agree_AndKeepUnfittingShowsOffPbs()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        var items = new[] { Show("Sesame Street"), Show("Hercules"), Show("The X-Files"), Show("Nova") };
        var scheduler = new VirtualChannelScheduler(zone: TimeZoneInfo.Utc);
        var from = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var guide = scheduler.BuildGuide(pbs, items, from, from.AddHours(8));
        Assert.NotEmpty(guide);
        Assert.DoesNotContain(guide, p => (p.SeriesName ?? p.Title).IndexOf("Hercules", StringComparison.OrdinalIgnoreCase) >= 0);
        Assert.DoesNotContain(guide, p => (p.SeriesName ?? p.Title).IndexOf("X-Files", StringComparison.OrdinalIgnoreCase) >= 0);

        var plan = scheduler.GetCurrentPlaybackPlan(pbs, items, from.AddMinutes(20), 1800);
        Assert.NotNull(plan.CurrentProgram);
        Assert.Contains(guide, p => p.ProgramItemId == plan.CurrentProgram!.ProgramItemId && p.StartUtc == plan.CurrentProgram.StartUtc);
    }

    [Fact]
    public void PbsBreaks_SkipRegularCommercials_AndUseStationIdsOrNeutralFallback()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        var abc = Local("wabc", "7", "WABC (ABC)", "abc");
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(new[]
        {
            new FillerClip { ItemId = "ad1", Name = "Soda commercial", FilePath = "/f/ad1.mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 },
            new FillerClip { ItemId = "id1", Name = "WNET station ID", FilePath = "/f/id1.mp4", Type = FillerClipType.StationId, DurationSeconds = 10, Channel = "pbs" },
            new FillerClip { ItemId = "uw1", Name = "Viewers like you underwriting", FilePath = "/f/uw1.mp4", Type = FillerClipType.Commercial, DurationSeconds = 15, Channel = "pbs" }
        });
        var planner = VirtualChannelScheduler.FromPlanner(idx);
        var pbsBreak = planner(pbs, 1, 40);
        Assert.NotEmpty(pbsBreak);
        Assert.DoesNotContain(pbsBreak, c => c.ItemId == "ad1");
        Assert.Contains(pbsBreak, c => c.ItemId == "id1" || c.ItemId == "uw1");

        var abcBreak = planner(abc, 1, 40);
        Assert.Contains(abcBreak, c => c.ItemId == "ad1");

        var empty = new InMemoryFillerIndex();
        empty.ReplaceAll(Array.Empty<FillerClip>());
        var silentSafe = VirtualChannelScheduler.FromPlanner(empty)(pbs, 2, 40);
        Assert.Empty(silentSafe);
    }

    [Fact]
    public void GenericClassicTvChannel_StillPlaysTheLibrary()
    {
        var classic = VirtualChannelStore.DefaultChannels()[0];
        Assert.False(ChannelProgrammingFit.AppliesTo(classic));
        Assert.True(ChannelProgrammingFit.Fits(classic, Show("The X-Files")));
        Assert.True(ChannelProgrammingFit.Fits(classic, Show("Hercules")));
    }

    [Fact]
    public void CatalogOrigins_MatchOriginalNetworks_IncludingMultiNetworkAndYear()
    {
        AssertOrigin("Star Trek", 1966, SeriesCarriageKind.NetworkPrimetime, "nbc");
        AssertOrigin("Alfred Hitchcock Presents", null, SeriesCarriageKind.NetworkPrimetime, "cbs", "nbc");
        AssertOrigin("Teen Wolf", 2011, SeriesCarriageKind.CableOriginal, "mtv");
        AssertOrigin("Teen Wolf", 1986, SeriesCarriageKind.FirstRunSyndication, "syndication");
        AssertOrigin("Muppet Babies", 1984, SeriesCarriageKind.NetworkPrimetime, "cbs");
        AssertOrigin("Muppet Babies", 2018, SeriesCarriageKind.CableOriginal, "disney_channel");
        AssertOrigin("Leave It to Beaver", null, SeriesCarriageKind.NetworkPrimetime, "cbs", "abc");
        AssertOrigin("Family Matters", null, SeriesCarriageKind.NetworkPrimetime, "abc", "cbs");
        AssertOrigin("Step by Step", null, SeriesCarriageKind.NetworkPrimetime, "abc", "cbs");
        AssertOrigin("Star Trek: Voyager", null, SeriesCarriageKind.NetworkPrimetime, "upn");
        AssertOrigin("Star Trek: Enterprise", null, SeriesCarriageKind.NetworkPrimetime, "upn");
        AssertOrigin("The Addams Family", 1964, SeriesCarriageKind.NetworkPrimetime, "abc");
        AssertOrigin("The Addams Family", 1992, SeriesCarriageKind.NetworkPrimetime, "abc");
        AssertOrigin("Superman: The Animated Series", null, SeriesCarriageKind.NetworkPrimetime, "wb");
        AssertOrigin("Adventures of the Gummi Bears", null, SeriesCarriageKind.FirstRunSyndication, "syndication", "nbc", "abc");
        AssertOrigin("DuckTales", 1987, SeriesCarriageKind.FirstRunSyndication, "syndication");
        AssertOrigin("Top Gear", 2002, SeriesCarriageKind.CableOriginal, "discovery");
        AssertOrigin("Lucky Luke", null, SeriesCarriageKind.FirstRunSyndication, "syndication");
        AssertOrigin("Dominion Tank Police", null, SeriesCarriageKind.CableOriginal, "syfy");
        AssertOrigin("Neon Genesis Evangelion", null, SeriesCarriageKind.CableOriginal, "cartoon_network");
        AssertOrigin("Teenage Mutant Ninja Turtles", 1987, SeriesCarriageKind.FirstRunSyndication, "syndication");
        AssertOrigin("Teenage Mutant Ninja Turtles", 2003, SeriesCarriageKind.NetworkPrimetime, "fox", "cw");
        AssertOrigin("Star Trek: The Next Generation", null, SeriesCarriageKind.FirstRunSyndication, "syndication");
        AssertOrigin("Star Trek: Deep Space Nine", null, SeriesCarriageKind.FirstRunSyndication, "syndication");
        AssertOrigin("Star Trek: The Animated Series", null, SeriesCarriageKind.NetworkPrimetime, "nbc");
        AssertOrigin("Star Trek: Discovery", null, SeriesCarriageKind.StreamingOriginal, "paramount_plus");
        AssertOrigin("Star Trek: Prodigy", null, SeriesCarriageKind.StreamingOriginal, "paramount_plus");
    }

    [Fact]
    public void MultiNetworkAndSuccessorRules_KeepShowsOnTheRightAffiliates()
    {
        var cbs = Local("wcbs", "2", "WCBS (CBS)", "cbs");
        var nbc = Local("wnbc", "4", "WNBC (NBC)", "nbc");
        var abc = Local("wabc", "7", "WABC (ABC)", "abc");
        var fox = Local("wnyw", "5", "WNYW (FOX)", "fox");
        var indie = Local("kxyz", "9", "KXYZ (IND)", "ind");
        var wwor = Local("wwor", "9", "WWOR (IND)", "ind");
        var wpix = Local("wpix", "11", "WPIX (IND)", "ind");
        var cw = Local("ktla", "5", "KTLA (CW)", "cw");

        Assert.True(ChannelProgrammingFit.Fits(cbs, Show("Leave It to Beaver")));
        Assert.True(ChannelProgrammingFit.Fits(abc, Show("Leave It to Beaver")));
        Assert.False(ChannelProgrammingFit.Fits(nbc, Show("Leave It to Beaver")));

        Assert.True(ChannelProgrammingFit.Fits(abc, Show("Family Matters")));
        Assert.True(ChannelProgrammingFit.Fits(cbs, Show("Family Matters")));
        Assert.True(ChannelProgrammingFit.Fits(abc, Show("Step by Step")));
        Assert.True(ChannelProgrammingFit.Fits(cbs, Show("Step by Step")));

        Assert.True(ChannelProgrammingFit.Fits(cbs, Show("Alfred Hitchcock Presents")));
        Assert.True(ChannelProgrammingFit.Fits(nbc, Show("Alfred Hitchcock Presents")));
        Assert.False(ChannelProgrammingFit.Fits(fox, Show("Alfred Hitchcock Presents")));

        Assert.True(ChannelProgrammingFit.Fits(nbc, Show("Star Trek", year: 1966)));
        Assert.False(ChannelProgrammingFit.Fits(abc, Show("Star Trek", year: 1966)));
        Assert.False(ChannelProgrammingFit.Fits(indie, Show("Star Trek", year: 1966)));

        Assert.True(ChannelProgrammingFit.Fits(abc, Show("The Addams Family", year: 1992)));
        Assert.False(ChannelProgrammingFit.Fits(cbs, Show("The Addams Family", year: 1992)));
        Assert.False(ChannelProgrammingFit.Fits(nbc, Show("The Addams Family", year: 1992)));
        Assert.False(ChannelProgrammingFit.Fits(fox, Show("The Addams Family", year: 1992)));
        Assert.False(ChannelProgrammingFit.Fits(wwor, Show("The Addams Family", year: 1992)));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("The Addams Family", year: 1992)));

        Assert.True(ChannelProgrammingFit.Fits(cw, Show("Star Trek: Voyager")));
        Assert.True(ChannelProgrammingFit.Fits(cw, Show("Star Trek: Enterprise")));
        Assert.True(ChannelProgrammingFit.Fits(cw, Show("Superman: The Animated Series")));
        Assert.False(ChannelProgrammingFit.Fits(indie, Show("Star Trek: Voyager")));
        Assert.False(ChannelProgrammingFit.Fits(indie, Show("Superman: The Animated Series")));
        Assert.False(ChannelProgrammingFit.Fits(wwor, Show("Star Trek: Voyager")));
        Assert.False(ChannelProgrammingFit.Fits(wwor, Show("Star Trek: Enterprise")));
        Assert.False(ChannelProgrammingFit.Fits(wwor, Show("Superman: The Animated Series")));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("Superman: The Animated Series")));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("Star Trek: Voyager")));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("Star Trek: Enterprise")));
        Assert.Equal("cw", ChannelProgrammingFit.SuccessorBrand("upn"));
        Assert.Equal("cw", ChannelProgrammingFit.SuccessorBrand("wb"));
    }

    [Fact]
    public void CablePremiumAndStreamingOriginals_StayOffLocalBroadcastChannels()
    {
        var locals = NewYorkLocals();
        var cableOnly = new[]
        {
            Show("Boardwalk Empire"),
            Show("Tales from the Crypt"),
            Show("Teen Wolf", year: 2011),
            Show("Star Trek: Prodigy", year: 2021),
            Show("Nickelodeon Arcade"),
            Show("Batman: The Brave and the Bold"),
            Show("Dominion Tank Police"),
            Show("Neon Genesis Evangelion"),
            Show("Top Gear", year: 2002),
            Show("Star Trek: Lower Decks", year: 2020)
        };
        foreach (var channel in locals)
        {
            foreach (var item in cableOnly)
            {
                Assert.False(ChannelProgrammingFit.Fits(channel, item), item.SeriesName + " on " + channel.Name);
            }
            if (ChannelProgrammingFit.IsPbs(channel))
            {
                Assert.False(ChannelProgrammingFit.Fits(channel, Show("Hercules")));
                continue;
            }
            Assert.True(ChannelProgrammingFit.Fits(channel, Show("Hercules")), "Hercules on " + channel.Name);
            Assert.True(ChannelProgrammingFit.Fits(channel, Show("Lucky Luke")), "Lucky Luke on " + channel.Name);
        }

        Assert.True(ChannelProgrammingFit.Fits(Cable("hbo", "HBO", "hbo"), Show("Boardwalk Empire")));
        Assert.True(ChannelProgrammingFit.Fits(Cable("hbo", "HBO", "hbo"), Show("Tales from the Crypt")));
        Assert.True(ChannelProgrammingFit.Fits(Cable("mtv", "MTV", "mtv"), Show("Teen Wolf", year: 2011)));
        Assert.False(ChannelProgrammingFit.Fits(Cable("nickelodeon", "Nickelodeon", "nickelodeon"), Show("Star Trek: Prodigy", year: 2021)));
        Assert.True(ChannelProgrammingFit.Fits(Cable("nickelodeon", "Nickelodeon", "nickelodeon"), Show("Nickelodeon Arcade")));
        Assert.True(ChannelProgrammingFit.Fits(Cable("cartoon-network", "Cartoon Network", "cartoon_network"), Show("Batman: The Brave and the Bold")));
        Assert.True(ChannelProgrammingFit.Fits(Cable("cartoon-network", "Cartoon Network", "cartoon_network"), Show("Neon Genesis Evangelion")));
        Assert.True(ChannelProgrammingFit.Fits(Cable("syfy", "Sci-Fi (Syfy)", "syfy"), Show("Dominion Tank Police")));
        Assert.True(ChannelProgrammingFit.Fits(Cable("discovery", "Discovery Channel", "discovery"), Show("Top Gear", year: 2002)));
        Assert.False(ChannelProgrammingFit.Fits(Disney(), Show("Star Trek: Lower Decks", year: 2020)));
        Assert.True(ChannelProgrammingFit.Fits(Disney(), Show("DuckTales", year: 1987)));
        Assert.True(ChannelProgrammingFit.Fits(Disney(), Show("Adventures of the Gummi Bears")));
    }

    [Fact]
    public void Pre1970NetChannel_IsPublicTelevision()
    {
        var net = Local("wndt", "13", "WNDT (NET)", "net");
        var identity = ChannelProgrammingFit.Resolve(net);
        Assert.True(identity.IsPbs);
        Assert.False(identity.IsCommercial);
        Assert.Equal("pbs", identity.Kind);

        Assert.True(ChannelProgrammingFit.Fits(net, Show("Sesame Street")));
        Assert.False(ChannelProgrammingFit.Fits(net, Show("Hercules")));
        Assert.False(ChannelProgrammingFit.Fits(net, Show("The X-Files")));
        Assert.False(ChannelProgrammingFit.Fits(net, Show("Boardwalk Empire")));
        Assert.False(ChannelProgrammingFit.Fits(net, Show("Star Trek: Lower Decks", year: 2020)));

        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(new[]
        {
            new FillerClip { ItemId = "ad1", Name = "Soda commercial", FilePath = "/f/ad1.mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 },
            new FillerClip { ItemId = "id1", Name = "WNDT station ID", FilePath = "/f/id1.mp4", Type = FillerClipType.StationId, DurationSeconds = 10, Channel = "pbs" },
            new FillerClip { ItemId = "uw1", Name = "Viewers like you underwriting", FilePath = "/f/uw1.mp4", Type = FillerClipType.Commercial, DurationSeconds = 15, Channel = "pbs" }
        });
        var planner = VirtualChannelScheduler.FromPlanner(idx);
        var netBreak = planner(net, 1, 40);
        Assert.DoesNotContain(netBreak, c => c.ItemId == "ad1");
    }

    [Fact]
    public void HistoricalNetworkLabels_AreRecognized()
    {
        var paramount = ChannelProgrammingFit.Resolve(Local("ktla", "5", "KTLA (Paramount)", "paramount"));
        Assert.Equal("broadcast", paramount.Kind);
        Assert.Equal("paramount", paramount.Brand);
        Assert.True(paramount.IsCommercial);

        var mhz = ChannelProgrammingFit.Resolve(Local("wybe", "35", "WYBE (MHz Worldview)", "mhz worldview"));
        Assert.True(mhz.IsPbs);
        Assert.False(mhz.IsCommercial);
        Assert.False(ChannelProgrammingFit.Fits(Local("wybe", "35", "WYBE (MHz Worldview)", "mhz worldview"), Show("Hercules")));

        var streaming = ChannelProgrammingFit.Resolve(Local("paramount-plus", "300", "Paramount+", "paramount_plus"));
        Assert.Equal("streaming", streaming.Kind);
        Assert.Equal("paramount_plus", streaming.Brand);
    }

    [Fact]
    public void CurrentAffiliations_DriveCallSignProgrammingFit()
    {
        Assert.Equal("cw", ChannelProgrammingFit.Resolve(Local("wpix", "11", "WPIX", "wpix")).Brand);
        Assert.Equal("cw", ChannelProgrammingFit.Resolve(Local("wgn", "9", "WGN", "wgn")).Brand);
        Assert.Equal("ind", ChannelProgrammingFit.Resolve(Local("wgcl", "46", "WGCL", "wgcl")).Brand);
        Assert.Null(ChannelAliasMatcher.NetworkOf("wgcl"));
        Assert.Equal("ind", ChannelProgrammingFit.Resolve(Local("wplg", "10", "WPLG", "wplg")).Brand);

        var wpix = Local("wpix-cw", "11", "WPIX (CW)", "cw");
        Assert.True(ChannelProgrammingFit.Fits(wpix, Show("Superman: The Animated Series")));
        Assert.True(ChannelProgrammingFit.Fits(wpix, Show("Star Trek: Voyager", year: 1995)));
        Assert.True(ChannelProgrammingFit.Fits(wpix, Show("Hercules")));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("The X-Files")));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("Boardwalk Empire")));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("Star Trek: Lower Decks", year: 2020)));

        var foxPlus = Local("wwor", "9", "Fox 5+", "fox5plus");
        Assert.Equal("fox5plus", ChannelProgrammingFit.Resolve(foxPlus).Brand);
        Assert.False(ChannelProgrammingFit.Fits(foxPlus, Show("The X-Files")));
        Assert.True(ChannelProgrammingFit.Fits(foxPlus, Show("Hercules")));
    }

    [Fact]
    public void NewYorkUpnAndWbStations_CarryTheirOwnNetworkOriginals()
    {
        var wwor = Local("wwor", "9", "WWOR (IND)", "ind");
        var wor = Local("wor", "9", "WOR-TV (IND)", "ind");
        var wpix = Local("wpix", "11", "WPIX (IND)", "ind");
        var wizardWwor = Local("wwor", "9", "WWOR (IND)", "ind");
        wizardWwor.StationAlias = "ind";

        Assert.False(ChannelProgrammingFit.Fits(wwor, Show("Star Trek: Voyager", year: 1995)));
        Assert.False(ChannelProgrammingFit.Fits(wwor, Show("Star Trek: Enterprise", year: 2001)));
        Assert.False(ChannelProgrammingFit.Fits(wor, Show("Star Trek: Voyager", year: 1995)));
        Assert.False(ChannelProgrammingFit.Fits(wizardWwor, Show("Star Trek: Enterprise", year: 2001)));
        Assert.False(ChannelProgrammingFit.Fits(wwor, Show("Superman: The Animated Series")));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("Superman: The Animated Series")));
        Assert.False(ChannelProgrammingFit.Fits(wpix, Show("Star Trek: Voyager", year: 1995)));
        Assert.True(ChannelProgrammingFit.Fits(wwor, Show("Hercules")));
        Assert.True(ChannelProgrammingFit.Fits(wpix, Show("Xena")));
        Assert.False(ChannelProgrammingFit.Fits(Local("wcbs", "2", "WCBS (CBS)", "cbs"), Show("Star Trek: Voyager")));
        Assert.False(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc"), Show("Superman: The Animated Series")));
    }

    [Fact]
    public void ZeroFittingItems_FailCleanly_WithoutBorrowingUnfittingShows()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        pbs.Enabled = true;
        var library = OwnerLibrary();
        var fitted = ChannelProgrammingFit.FilterItems(pbs, library);
        Assert.Empty(fitted);

        var filtered = ChannelContentFilter.Apply(library, pbs);
        Assert.Empty(filtered.Items);
        Assert.False(filtered.FellBack);
        Assert.Contains("unfitting shows are not borrowed", filtered.Note);

        var report = ChannelProgrammingFit.Measure(pbs, library, fitted);
        Assert.Equal(0, report.FittingItemCount);
        Assert.True(report.Thin);

        var scheduler = new VirtualChannelScheduler(zone: TimeZoneInfo.Utc);
        var from = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var started = DateTime.UtcNow;
        var guide = scheduler.BuildGuide(pbs, library, from, from.AddHours(6));
        var plan = scheduler.GetCurrentPlaybackPlan(pbs, library, from.AddMinutes(10), 1800);
        Assert.True((DateTime.UtcNow - started).TotalSeconds < 5, "empty PBS schedule must return promptly");
        Assert.Empty(guide);
        Assert.Null(plan.CurrentProgram);
        Assert.Null(plan.CurrentSegment);
        Assert.Empty(plan.Queue);

        var schedules = new LineupSchedules(new[] { pbs }, from, from.AddHours(6));
        schedules.Set(pbs.Id, guide, fitted.Count);
        BroadcastProgram now;
        BroadcastProgram next;
        schedules.NowAndNext(pbs.Id, from.AddMinutes(10), out now, out next);
        Assert.Null(now);
        Assert.Null(next);
        Assert.Equal(0, schedules.ContentCount(pbs.Id));

        ChannelProgrammingFit.ApplyEmptyPbsHide(pbs, fitted.Count);
        Assert.True(pbs.Enabled);
        Assert.Equal("wnet", pbs.Id);
        Assert.Equal("13", pbs.Number);
        Assert.False(pbs.HiddenForEmptyPbs);
        Assert.True(pbs.StandbyScreen);
        Assert.True(ChannelMediaGate.IsLive(pbs));
        Assert.Equal(ChannelMediaGate.ReasonNoFittingPbs, pbs.AvailabilityReason);

        var offAir = OffAirScreen.BuildGuide(pbs, from, from.AddHours(6));
        var xmltv = XmltvGuideBuilder.Build(new[] { pbs }, new Dictionary<string, List<BroadcastProgram>> { [pbs.Id] = offAir });
        Assert.Contains("WNET (PBS)", xmltv);
        Assert.Contains("Off Air", xmltv);
        Assert.DoesNotContain("Hercules", xmltv);
        Assert.DoesNotContain("Star Trek", xmltv);

        var m3u = M3uPlaylistBuilder.Build(new[] { pbs }, "http://example.test");
        Assert.Contains("WNET (PBS)", m3u);
        Assert.Contains("/RightBack/LiveTv/stream/wnet", m3u);
    }

    [Fact]
    public void EmptyPbsChannel_HidesInEveryMarket_AndReturnsWithTheSameIdAndNumber()
    {
        var wnet = Local("wnet", "13", "WNET (PBS)", "pbs");
        var kera = Local("kera", "13", "KERA (PBS)", "pbs");
        var custom = Local("kxyz", "8", "KXYZ (PBS)", "pbs");
        var disney = Disney();
        var library = OwnerLibrary();

        foreach (var pbs in new[] { wnet, kera, custom })
        {
            var fitted = ChannelProgrammingFit.FilterItems(pbs, library);
            Assert.Empty(fitted);
            ChannelProgrammingFit.ApplyEmptyPbsHide(pbs, fitted.Count);
            Assert.True(pbs.Enabled);
            Assert.True(ChannelMediaGate.IsLive(pbs));
            Assert.True(pbs.StandbyScreen);
            Assert.Equal(ChannelMediaGate.ReasonNoFittingPbs, pbs.AvailabilityReason);
            Assert.NotNull(FindLiveChannel(pbs));
        }

        var disneyMiss = ChannelProgrammingFit.FilterItems(disney, new[] { Show("Hercules") });
        Assert.Empty(disneyMiss);
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(disney, disneyMiss.Count);
        Assert.False(disney.HiddenForEmptyPbs);
        Assert.True(disney.StandbyScreen);
        Assert.True(ChannelMediaGate.IsLive(disney));
        Assert.Equal(ChannelMediaGate.ReasonNoFittingProgramming, disney.AvailabilityReason);

        var disneyFit = ChannelProgrammingFit.FilterItems(disney, new[] { Show("DuckTales", year: 1987) });
        Assert.NotEmpty(disneyFit);
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(disney, disneyFit.Count);
        Assert.False(disney.HiddenForEmptyPbs);
        Assert.True(ChannelMediaGate.IsLive(disney));

        var saved = VirtualChannelStore.ToJson(new[] { wnet });
        Assert.DoesNotContain("hiddenForEmptyPbs", saved);
        Assert.DoesNotContain("HiddenForEmptyPbs", saved);
        var parsed = VirtualChannelStore.Parse(saved).Single(c => c.Id == "wnet");
        Assert.Equal("wnet", parsed.Id);
        Assert.Equal("13", parsed.Number);
        Assert.True(parsed.Enabled);

        var withPbs = library.Concat(new[] { Show("Sesame Street") }).ToList();
        var restored = ChannelProgrammingFit.FilterItems(wnet, withPbs);
        Assert.Single(restored);
        ChannelProgrammingFit.ApplyEmptyPbsHide(wnet, restored.Count);
        Assert.False(wnet.HiddenForEmptyPbs);
        Assert.False(wnet.StandbyScreen);
        Assert.True(ChannelMediaGate.IsLive(wnet));
        Assert.Equal("wnet", wnet.Id);
        Assert.Equal("13", wnet.Number);
        Assert.True(wnet.Enabled);
        Assert.NotNull(FindLiveChannel(wnet));
        Assert.Contains("WNET (PBS)", M3uPlaylistBuilder.Build(new[] { wnet }, "http://example.test"));
        Assert.Contains("WNET (PBS)", XmltvGuideBuilder.Build(new[] { wnet }, new Dictionary<string, List<BroadcastProgram>>()));
    }

    [Fact]
    public void DirectTune_ToEmptyPbs_StaysListedAndReturnsQuickly()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        ChannelProgrammingFit.ApplyEmptyPbsHide(pbs, 0);
        var started = DateTime.UtcNow;
        var live = FindLiveChannel(pbs);
        var plan = live == null
            ? null
            : OffAirScreen.BuildPlaybackPlan(pbs, DateTime.UtcNow);
        Assert.True((DateTime.UtcNow - started).TotalSeconds < 2);
        Assert.NotNull(live);
        Assert.NotNull(plan);
        Assert.True(OffAirScreen.IsOffAirPlan(plan));
    }

    private static VirtualChannelDefinition? FindLiveChannel(VirtualChannelDefinition channel)
    {
        return channel != null && ChannelMediaGate.IsLive(channel) ? channel : null;
    }

    [Fact]
    public void DisneyChannel_AirsDuckTalesAndGummiBears_FromTheOwnerLibrary()
    {
        var disney = Disney();
        var fitting = ChannelProgrammingFit.FilterItems(disney, OwnerLibrary())
            .Select(i => i.SeriesName + (i.ProductionYear.HasValue ? " (" + i.ProductionYear.Value + ")" : string.Empty))
            .Distinct()
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
        Assert.Equal(new[] { "Adventures of the Gummi Bears", "DuckTales (1987)" }, fitting);
    }

    [Fact]
    public void DefaultNewYorkChannels_QualifyTheOwnerLibraryAsDocumented()
    {
        var library = OwnerLibrary();
        var expected = ExpectedNewYorkFits();
        foreach (var channel in NewYorkLocals())
        {
            var actual = ChannelProgrammingFit.FilterItems(channel, library)
                .Select(LibraryLabel)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Assert.Equal(expected[channel.Number], actual);
        }
        var empty = NewYorkLocals()
            .Where(c => ChannelProgrammingFit.FilterItems(c, library).Count == 0)
            .Select(c => c.Number + " " + c.Name)
            .ToArray();
        Assert.Equal(new[] { "13 WNET (PBS)" }, empty);
    }

    private static void AssertOrigin(string title, int? year, SeriesCarriageKind kind, params string[] brands)
    {
        var origin = SeriesOriginCatalog.FindByTitle(title, title, year);
        Assert.NotNull(origin);
        Assert.Equal(kind, origin!.Kind);
        Assert.Equal(brands, origin.Brands.ToArray());
    }

    private static string LibraryLabel(LiveTvContentItem item)
    {
        return item.ProductionYear.HasValue
            ? item.SeriesName + " (" + item.ProductionYear.Value + ")"
            : item.SeriesName;
    }

    private static List<VirtualChannelDefinition> NewYorkLocals()
    {
        return new List<VirtualChannelDefinition>
        {
            Local("wcbs", "2", "WCBS (CBS)", "cbs"),
            Local("wnbc", "4", "WNBC (NBC)", "nbc"),
            Local("wnyw", "5", "WNYW (FOX)", "fox"),
            Local("wabc", "7", "WABC (ABC)", "abc"),
            Local("wwor", "9", "WWOR (IND)", "ind"),
            Local("wpix", "11", "WPIX (IND)", "ind"),
            Local("wnet", "13", "WNET (PBS)", "pbs")
        };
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
            Show("DuckTales", year: 1987),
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
            Show("Muppet Babies", year: 1984),
            Show("Neon Genesis Evangelion"),
            Show("Nickelodeon Arcade"),
            Show("Night Court"),
            Show("Power Rangers"),
            Show("Roseanne"),
            Show("Star Trek", year: 1966),
            Show("Star Trek: The Animated Series", year: 1973),
            Show("Star Trek: The Next Generation", year: 1987),
            Show("Star Trek: Deep Space Nine", year: 1993),
            Show("Star Trek: Voyager", year: 1995),
            Show("Star Trek: Enterprise", year: 2001),
            Show("Star Trek: Discovery", year: 2017),
            Show("Star Trek: Short Treks", year: 2018),
            Show("Star Trek: Picard", year: 2020),
            Show("Star Trek: Lower Decks", year: 2020),
            Show("Star Trek: Prodigy", year: 2021),
            Show("Star Trek: Strange New Worlds", year: 2022),
            Show("Step by Step"),
            Show("Superman: The Animated Series"),
            Show("Tales from the Crypt"),
            Show("Teen Wolf", year: 2011),
            Show("Teenage Mutant Ninja Turtles", year: 1987),
            Show("Teenage Mutant Ninja Turtles", year: 2003),
            Show("The Addams Family", year: 1964),
            Show("The Addams Family", year: 1992),
            Show("The Adventures of Ozzie & Harriet"),
            Show("The Beverly Hillbillies"),
            Show("The Centurions"),
            Show("The Dick Van Dyke Show"),
            Show("The Drew Carey Show"),
            Show("The Dukes of Hazzard"),
            Show("The Twilight Zone"),
            Show("The X-Files"),
            Show("Top Gear", year: 2002),
            Show("Xena"),
            Show("seaQuest DSV")
        };
    }

    private static Dictionary<string, string[]> ExpectedNewYorkFits()
    {
        var commercialShared = new[]
        {
            "Adventures of the Gummi Bears",
            "American Gladiators",
            "DuckTales (1987)",
            "G.I. Joe",
            "Hercules",
            "Lucky Luke",
            "Star Trek: Deep Space Nine (1993)",
            "Star Trek: The Next Generation (1987)",
            "Teenage Mutant Ninja Turtles (1987)",
            "The Centurions",
            "Xena"
        };
        string[] With(params string[] extra) => commercialShared.Concat(extra).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
        return new Dictionary<string, string[]>
        {
            ["2"] = With(
                "Alfred Hitchcock Presents", "Family Matters", "Leave It to Beaver", "Muppet Babies (1984)",
                "Step by Step", "The Beverly Hillbillies", "The Dick Van Dyke Show", "The Dukes of Hazzard",
                "The Twilight Zone"),
            ["4"] = With(
                "Alfred Hitchcock Presents", "I Dream of Jeannie", "Little House on the Prairie", "Night Court",
                "Star Trek (1966)", "Star Trek: The Animated Series (1973)", "seaQuest DSV"),
            ["5"] = With("Power Rangers", "Teenage Mutant Ninja Turtles (2003)", "The X-Files"),
            ["7"] = With(
                "Baby Talk", "Family Matters", "Full House", "Happy Days", "Kung Fu", "Leave It to Beaver",
                "Roseanne", "Step by Step", "The Addams Family (1964)", "The Addams Family (1992)",
                "The Adventures of Ozzie & Harriet",
                "The Drew Carey Show"),
            ["9"] = With(),
            ["11"] = With(),
            ["13"] = Array.Empty<string>()
        };
    }
}
