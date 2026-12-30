using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class ChannelProgrammingFitTests
{
    private static LiveTvContentItem Show(string series, string[]? studios = null)
    {
        return new LiveTvContentItem
        {
            ItemId = series,
            Title = series + " episode",
            SeriesName = series,
            EpisodeTitle = "Pilot",
            MediaPath = "/m/" + series + ".mkv",
            DurationSeconds = 1320,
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
        Assert.True(ChannelProgrammingFit.Fits(disney, Show("DuckTales")));
        Assert.True(ChannelProgrammingFit.Fits(disney, Show("Muppet Babies")));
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
        Assert.True(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc"), unknown));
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
}
