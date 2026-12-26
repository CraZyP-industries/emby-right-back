using RightBack.Core.LiveTv;
using RightBack.Core.Onboarding;

namespace RightBack.Core.Tests;

public class HolidayPresetWizardTests
{
    private static readonly string[] ThemedIds =
    {
        "xmas-movies", "xmas-alt", "xmas-sitcoms", "creepmas", "henson-xmas", "rankin-bass", "xmas-tv"
    };

    [Fact]
    public void ThemedPresets_AreDisabledByDefault_AndExistingHolidayDefaultsStayUnchanged()
    {
        var classic = HolidayChannelCatalog.All();
        Assert.Equal(12, classic.Count);
        Assert.Contains(classic, p => p.Id == "christmas" && p.DefaultSelected);
        Assert.Contains(classic, p => p.Id == "halloween" && p.DefaultSelected);
        Assert.Contains(classic, p => p.Id == "hanukkah" && !p.DefaultSelected);
        Assert.True(HolidayChannelGroups.DefaultSelected(HolidayChannelGroups.Christian));
        Assert.True(HolidayChannelGroups.DefaultSelected(HolidayChannelGroups.American));
        Assert.True(HolidayChannelGroups.DefaultSelected(HolidayChannelGroups.ChristianAndAmerican));

        var presets = HolidaySubChannelCatalog.All();
        foreach (var id in ThemedIds)
        {
            var preset = Assert.Single(presets, p => p.Id == id);
            Assert.False(preset.DefaultSelected);
            Assert.False(preset.Staged);
            Assert.Equal(240, preset.MinimumRuntimeMinutes);
            if (id == "xmas-alt" || id == "henson-xmas")
            {
                Assert.Equal(4, preset.MinimumItemCount);
            }
            else
            {
                Assert.Equal(8, preset.MinimumItemCount);
            }
        }
        Assert.Equal(8, ChannelMediaGate.RecommendedMinimumItemCount);
        Assert.Equal(240, ChannelMediaGate.RecommendedMinimumRuntimeMinutes);
        Assert.Equal("Movie", HolidaySubChannelCatalog.Find("xmas-movies").ContentType);
        Assert.Equal("Movie", HolidaySubChannelCatalog.Find("xmas-alt").ContentType);
        Assert.Equal("Episode", HolidaySubChannelCatalog.Find("xmas-sitcoms").ContentType);
        Assert.Equal("Mixed", HolidaySubChannelCatalog.Find("creepmas").ContentType);
        Assert.Equal("Mixed", HolidaySubChannelCatalog.Find("xmas-tv").ContentType);
        Assert.Equal("Movie", HolidaySubChannelCatalog.Find("henson-xmas").ContentType);
        Assert.Equal(DuplicateCutPolicy.PreferOriginalBroadcast, HolidaySubChannelCatalog.Find("xmas-tv").DuplicateCutPolicy);
        Assert.True(HolidaySubChannelCatalog.Find("xmas-tv").PairsSeasonalAdPool);
        Assert.Contains("episode", HolidaySubChannelCatalog.Find("xmas-tv").Note, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("seasonal ad", HolidaySubChannelCatalog.Find("xmas-tv").Note, StringComparison.OrdinalIgnoreCase);
        Assert.True(HolidaySubChannelCatalog.Find("halloween-family").Staged);
        Assert.True(HolidaySubChannelCatalog.Find("halloween-after-dark").Staged);
        Assert.False(HolidaySubChannelCatalog.Find("halloween-family").DefaultSelected);
    }

    [Fact]
    public void Wizard_DoesNotAddThemedPresetsUnlessSelected()
    {
        var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
        {
            IncludeClassicCablePresets = false,
            IncludeLocalStations = false,
            SelectedHolidayIds = new List<string>(),
            LibraryItems = FullMovieLibrary("christmas special", 8, 40)
        });

        Assert.Equal(0, rec.HolidayPresetChannelCount);
        Assert.DoesNotContain(rec.RecommendedChannels, c => c.Id == "xmas-movies");
        Assert.Equal(HolidaySubChannelCatalog.All().Count, rec.HolidayPresets.Count);
        Assert.All(rec.HolidayPresets, p => Assert.False(p.DefaultSelected));
    }

    [Fact]
    public void ThresholdGating_AutoHidesThinPresets()
    {
        var thin = HolidaySubChannelCatalog.MeasureOne(
            HolidaySubChannelCatalog.Find("xmas-movies"),
            FullMovieLibrary("christmas special", 3, 20));
        Assert.False(thin.MeetsMediaThreshold);
        Assert.False(thin.Selectable);
        Assert.True(thin.AutoHidden);
        Assert.Contains("Needs more media", thin.StatusLabel);

        var full = HolidaySubChannelCatalog.MeasureOne(
            HolidaySubChannelCatalog.Find("xmas-movies"),
            FullMovieLibrary("christmas special", 8, 40));
        Assert.True(full.MeetsMediaThreshold);
        Assert.True(full.Selectable);
        Assert.False(full.AutoHidden);
        Assert.Equal(8, full.MatchingItemCount);
        Assert.True(full.MatchingRuntimeMinutes >= 240);
    }

    [Fact]
    public void CultAndHensonPresets_UseFourItemMinimum_WithRuntimeFloorIntact()
    {
        Assert.Equal(8, ChannelMediaGate.RecommendedMinimumItemCount);
        Assert.Equal(8, HolidaySubChannelCatalog.Find("xmas-movies").MinimumItemCount);
        Assert.Equal(8, HolidaySubChannelCatalog.Find("xmas-tv").MinimumItemCount);
        Assert.Equal(4, HolidaySubChannelCatalog.Find("xmas-alt").MinimumItemCount);
        Assert.Equal(4, HolidaySubChannelCatalog.Find("henson-xmas").MinimumItemCount);
        Assert.Equal(240, HolidaySubChannelCatalog.Find("xmas-alt").MinimumRuntimeMinutes);
        Assert.Equal(240, HolidaySubChannelCatalog.Find("henson-xmas").MinimumRuntimeMinutes);

        var altReady = HolidaySubChannelCatalog.MeasureOne(
            HolidaySubChannelCatalog.Find("xmas-alt"),
            CultMovieLibrary(4, 62.25));
        Assert.Equal(4, altReady.MatchingItemCount);
        Assert.True(altReady.MatchingRuntimeMinutes >= 249);
        Assert.True(altReady.MeetsMediaThreshold);
        Assert.True(altReady.Selectable);
        Assert.False(altReady.AutoHidden);

        var altShort = HolidaySubChannelCatalog.MeasureOne(
            HolidaySubChannelCatalog.Find("xmas-alt"),
            CultMovieLibrary(4, 50));
        Assert.Equal(4, altShort.MatchingItemCount);
        Assert.Equal(200, altShort.MatchingRuntimeMinutes);
        Assert.False(altShort.MeetsMediaThreshold);
        Assert.False(altShort.Selectable);
        Assert.Contains("Needs more media", altShort.StatusLabel);
        Assert.Contains("/240 min", altShort.StatusLabel);

        var hensonReady = HolidaySubChannelCatalog.MeasureOne(
            HolidaySubChannelCatalog.Find("henson-xmas"),
            HensonMovieLibrary(4, 62.25));
        Assert.Equal(4, hensonReady.MatchingItemCount);
        Assert.True(hensonReady.MatchingRuntimeMinutes >= 249);
        Assert.True(hensonReady.MeetsMediaThreshold);
        Assert.True(hensonReady.Selectable);

        var hensonShort = HolidaySubChannelCatalog.MeasureOne(
            HolidaySubChannelCatalog.Find("henson-xmas"),
            HensonMovieLibrary(4, 50));
        Assert.Equal(4, hensonShort.MatchingItemCount);
        Assert.Equal(200, hensonShort.MatchingRuntimeMinutes);
        Assert.False(hensonShort.MeetsMediaThreshold);
        Assert.Contains("Needs more media", hensonShort.StatusLabel);
        Assert.Contains("/240 min", hensonShort.StatusLabel);

        var moviesStillNeedEight = HolidaySubChannelCatalog.MeasureOne(
            HolidaySubChannelCatalog.Find("xmas-movies"),
            FullMovieLibrary("christmas special", 4, 70));
        Assert.Equal(4, moviesStillNeedEight.MatchingItemCount);
        Assert.True(moviesStillNeedEight.MatchingRuntimeMinutes >= 240);
        Assert.False(moviesStillNeedEight.MeetsMediaThreshold);
        Assert.Contains("/8 items", moviesStillNeedEight.StatusLabel);
    }

    [Fact]
    public void ContentTypeFiltering_SeparatesMoviesAndEpisodes()
    {
        var library = new List<LiveTvContentItem>
        {
            Movie("m1", "Christmas Movie Night", 90),
            Episode("e1", "Holiday Sitcom", "Christmas Episode", 24),
            Movie("m2", "Cult Christmas Horror", 95, "horror")
        };

        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-movies"), library[0]));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-movies"), library[1]));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-movies"), library[2]));

        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-sitcoms"), library[1]));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-sitcoms"), library[0]));

        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-alt"), library[2]));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-alt"), library[0]));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-alt"), library[1]));

        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-tv"), library[0]));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-tv"), library[1]));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-tv"), library[2]));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-movies"), library[1]));
    }

    [Fact]
    public void DuplicateCutPolicy_PrefersLongestOrOriginalBroadcast()
    {
        var theatrical = Movie("t1", "Holiday Story", 90);
        var extended = Movie("t2", "Holiday Story Extended Cut", 110);
        var broadcast = Movie("t3", "Holiday Story Original Broadcast", 88);
        broadcast.Tags.Add("original broadcast");
        var items = new List<LiveTvContentItem> { theatrical, extended, broadcast };

        var longest = DuplicateCutSelector.Preview(items, DuplicateCutPolicy.PreferLongest);
        Assert.Equal("t2", Assert.Single(longest.Selected).ItemId);
        Assert.Equal(2, longest.Skipped.Count);

        var aired = DuplicateCutSelector.Preview(items, DuplicateCutPolicy.PreferOriginalBroadcast);
        Assert.Equal("t3", Assert.Single(aired.Selected).ItemId);

        var keep = DuplicateCutSelector.Apply(items, DuplicateCutPolicy.KeepAll);
        Assert.Equal(3, keep.Count);

        var channel = HolidaySubChannelCatalog.CreateChannel(HolidaySubChannelCatalog.Find("xmas-movies"), "401");
        var filtered = ChannelContentFilter.Apply(items, channel);
        Assert.Single(filtered.Items);
        Assert.Equal("t2", filtered.Items[0].ItemId);
    }

    [Fact]
    public void ChannelAllocator_AssignsContiguousOpenNumbers_SkippingReservedAndUsed()
    {
        var used = new[] { "401", "4.1", "5001" };
        var numbers = ChannelNumberAllocator.AllocateContiguous(3, used, ChannelNumberAllocator.DefaultReservedRanges(), 401);
        Assert.Equal(new[] { "402", "403", "404" }, numbers);

        var skipReserved = ChannelNumberAllocator.AllocateContiguous(2, Array.Empty<string>(), ChannelNumberAllocator.DefaultReservedRanges(), 98);
        Assert.Equal(new[] { "100", "101" }, skipReserved);

        Assert.False(ChannelNumberAllocator.IsAvailable(36, Array.Empty<string>()));
        Assert.False(ChannelNumberAllocator.IsAvailable(5000, Array.Empty<string>()));
        Assert.True(ChannelNumberAllocator.IsAvailable(401, Array.Empty<string>()));
        Assert.Equal(401, ChannelNumberAllocator.NormalizeStart(null));
        Assert.Equal(401, ChannelNumberAllocator.NormalizeStart(0));
        Assert.Equal(124, ChannelNumberAllocator.NormalizeStart(124));
    }

    [Fact]
    public void StartingChannelNumber_124_AllocatesSevenPresets_SkippingOccupiedSlots()
    {
        var preview = HolidayPresetSetupPlanner.Preview(new HolidayPresetSetupRequest
        {
            SelectedPresetIds = new List<string>(ThemedIds),
            StartingChannelNumber = 124,
            LibraryItems = FullMovieLibrary("christmas special", 8, 40),
            ExistingChannels = new List<VirtualChannelDefinition>
            {
                new VirtualChannelDefinition { Id = "taken", Number = "126", Name = "Taken" }
            }
        });

        Assert.Equal(124, preview.StartingChannelNumber);
        Assert.Equal(new[] { "127", "128", "129", "130", "131", "132", "133" }, preview.ProposedChannels.Select(c => c.Number).ToArray());

        var open = HolidayPresetSetupPlanner.Preview(new HolidayPresetSetupRequest
        {
            SelectedPresetIds = new List<string>(ThemedIds),
            StartingChannelNumber = 124,
            LibraryItems = FullMovieLibrary("christmas special", 8, 40)
        });
        Assert.Equal(new[] { "124", "125", "126", "127", "128", "129", "130" }, open.ProposedChannels.Select(c => c.Number).ToArray());
    }

    [Fact]
    public void HolidayPresets_MatchAndExcludeLiveLibraryTitles()
    {
        var family = Movie("fam", "Christmas Vacation", 90);
        var elf = Movie("elf", "Elf", 97);
        elf.Overview = "A Christmas comedy.";
        var scissorhands = Movie("ed", "Edward Scissorhands", 105);
        var gremlins = Movie("gr", "Gremlins", 106);
        var holidaySpecial = Movie("sw", "Star Wars Holiday Special", 97);
        var turtles = Movie("tm", "Turtle Christmas", 45);
        var nbc = Movie("nbc", "The Nightmare Before Christmas", 76);
        var krampus = Movie("kr", "Krampus", 98);
        var black = Movie("bc", "Black Christmas", 92);
        var silent = Movie("sn", "Silent Night Deadly Night", 79);
        var violent = Movie("vn", "Violent Night", 112);
        var dieHard = Movie("dh", "Die Hard", 132);
        var scrooged = Movie("sc", "Scrooged", 101);
        var badSanta = Movie("bs", "Bad Santa", 91);
        var muppetCarol = Movie("mc", "The Muppet Christmas Carol", 85);
        muppetCarol.Studios.Add("Jim Henson Productions");
        var emmet = Movie("eo", "Emmet Otter's Jug-Band Christmas", 48);
        var together = Movie("jd", "John Denver & the Muppets: A Christmas Together", 50);
        together.Studios.Add("Henson Associates");
        var rudolph = Movie("ru", "Rudolph the Red-Nosed Reindeer", 52);
        var frosty = Movie("fr", "Frosty the Snowman", 50);
        var year = Movie("yr", "The Year Without a Santa Claus", 51);
        var sitcom = Episode("ep", "Holiday Sitcom", "Christmas Episode", 24);
        var creep = Movie("cp", "Christmas Horror Night", 90, "horror");
        var library = new List<LiveTvContentItem>
        {
            family, elf, scissorhands, gremlins, holidaySpecial, turtles, nbc, krampus, black, silent, violent,
            dieHard, scrooged, badSanta, muppetCarol, emmet, together, rudolph, frosty, year, sitcom, creep
        };

        var movies = HolidaySubChannelCatalog.Find("xmas-movies");
        Assert.True(HolidaySubChannelCatalog.ItemMatches(movies, family));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(movies, elf));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, scissorhands));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, gremlins));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, holidaySpecial));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, turtles));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, nbc));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, krampus));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, black));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, silent));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, violent));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, dieHard));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, muppetCarol));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, emmet));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(movies, together));

        var alt = HolidaySubChannelCatalog.Find("xmas-alt");
        Assert.True(HolidaySubChannelCatalog.ItemMatches(alt, gremlins));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(alt, scissorhands));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(alt, holidaySpecial));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(alt, turtles));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(alt, dieHard));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(alt, scrooged));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(alt, badSanta));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(alt, nbc));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(alt, family));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(alt, elf));
        Assert.True(HolidaySubChannelCatalog.MatchItems(alt, library).Count >= 8);

        var christmasToy = Movie("toy", "The Christmas Toy", 50);
        var muppetFamily = Movie("mf", "A Muppet Family Christmas", 48);
        var henson = HolidaySubChannelCatalog.Find("henson-xmas");
        Assert.True(HolidaySubChannelCatalog.ItemMatches(henson, muppetCarol));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(henson, emmet));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(henson, together));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(henson, christmasToy));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(henson, muppetFamily));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(henson, family));
        Assert.Contains(henson.TitleKeywords, k => string.Equals(k, "the christmas toy", StringComparison.OrdinalIgnoreCase));
        var christmasToyEpisode = Episode("toy-ep", "Holiday Specials", "The Christmas Toy", 50);
        Assert.True(HolidaySubChannelCatalog.ItemMatches(henson, christmasToyEpisode));
        var christmasToyPunctuated = Movie("toy-punct", "The Christmas Toy!", 50);
        Assert.True(HolidaySubChannelCatalog.ItemMatches(henson, christmasToyPunctuated));
        var preview = HolidayPresetSetupPlanner.Preview(new HolidayPresetSetupRequest
        {
            LibraryItems = new List<LiveTvContentItem> { christmasToyEpisode, muppetCarol, emmet, together, muppetFamily }
        });
        var hensonStatus = Assert.Single(preview.Presets, p => p.Id == "henson-xmas");
        Assert.Contains(hensonStatus.Keywords, k => string.Equals(k, "the christmas toy", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(hensonStatus.TitleKeywords, k => string.Equals(k, "the christmas toy", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(5, hensonStatus.MatchingItemCount);
        var hensonChannel = HolidaySubChannelCatalog.CreateChannel(henson, "405");
        Assert.True(ChannelContentFilter.Matches(christmasToy, hensonChannel));
        Assert.True(ChannelContentFilter.MatchesTitleKeywords(christmasToyEpisode, hensonChannel));
        Assert.Contains(henson.ThemeKeywords, k => string.Equals(k, "muppet", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(henson.ThemeKeywords, k => string.Equals(k, "henson", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(henson.ThemeKeywords, k => string.Equals(k, "puppet", StringComparison.OrdinalIgnoreCase));
        var altChannel = HolidaySubChannelCatalog.CreateChannel(alt, "402");
        Assert.True(ChannelContentFilter.Matches(dieHard, altChannel));
        Assert.True(ChannelContentFilter.Matches(gremlins, altChannel));
        Assert.False(ChannelContentFilter.Matches(family, altChannel));
        var movieChannel = HolidaySubChannelCatalog.CreateChannel(movies, "401");
        Assert.True(ChannelContentFilter.Matches(family, movieChannel));
        Assert.False(ChannelContentFilter.Matches(dieHard, movieChannel));
        Assert.False(ChannelContentFilter.Matches(muppetCarol, movieChannel));

        var rankin = HolidaySubChannelCatalog.Find("rankin-bass");
        Assert.True(HolidaySubChannelCatalog.ItemMatches(rankin, rudolph));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(rankin, frosty));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(rankin, year));
        Assert.Contains(rankin.TitleKeywords, k => k.IndexOf("rudolph", StringComparison.OrdinalIgnoreCase) >= 0);
        Assert.Contains(rankin.ThemeKeywords, k => k.IndexOf("rankin", StringComparison.OrdinalIgnoreCase) >= 0);

        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-sitcoms"), sitcom));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-sitcoms"), family));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("creepmas"), creep));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-tv"), family));
        Assert.True(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-tv"), sitcom));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-movies"), sitcom));
        Assert.False(HolidaySubChannelCatalog.ItemMatches(HolidaySubChannelCatalog.Find("xmas-tv"), dieHard));
    }

    [Fact]
    public void DryRunPreview_ReturnsNumbersCountsCutsAndAdPool()
    {
        var library = FullMovieLibrary("christmas special", 8, 40);
        library.Add(Movie("dup-short", "Holiday Story", 90));
        library[0] = Movie("dup-long", "Holiday Story Extended Cut", 120);

        var preview = HolidayPresetSetupPlanner.Preview(new HolidayPresetSetupRequest
        {
            SelectedPresetIds = new List<string> { "xmas-movies", "xmas-tv" },
            DuplicateCutPolicy = DuplicateCutPolicy.PreferLongest,
            SeasonalAdPool = "christmas",
            LibraryItems = library,
            ExistingChannels = new List<VirtualChannelDefinition>
            {
                new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "Classic TV" },
                new VirtualChannelDefinition { Id = "taken", Number = "401", Name = "Taken" }
            }
        });

        Assert.True(preview.DryRun);
        Assert.Equal("None", preview.CommercialSkip);
        Assert.Equal("christmas", preview.SeasonalAdPool);
        Assert.Equal(2, preview.Assignments.Count);
        Assert.Equal("402", preview.Assignments[0].Number);
        Assert.Equal("403", preview.Assignments[1].Number);
        Assert.Contains(preview.Assignments[0].SkippedCuts, s => s.IndexOf("dup-short", StringComparison.OrdinalIgnoreCase) >= 0
            || s.IndexOf("Holiday Story [dup-short]", StringComparison.OrdinalIgnoreCase) >= 0);
        Assert.All(preview.ProposedChannels, c => Assert.Equal(8, c.MinimumItemCount));
        Assert.All(preview.ProposedChannels, c => Assert.NotNull(c.FillerPools));
        Assert.Contains(preview.Notes, n => n.IndexOf("Commercial skip = None", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    [Fact]
    public void PresetLogos_RenderUnclippedBadges()
    {
        foreach (var preset in HolidaySubChannelCatalog.All())
        {
            Assert.True(ChannelLogoCatalog.TryGetStyle(preset.Id, out var style), preset.Id);
            Assert.False(string.IsNullOrWhiteSpace(style.Title));
            Assert.True(style.Title.Length <= 8, preset.Id + " title " + style.Title);
            AssertLogoTitleFitsPill(preset.Id);
        }
    }

    private static List<LiveTvContentItem> FullMovieLibrary(string titlePrefix, int count, double minutesEach)
    {
        var items = new List<LiveTvContentItem>();
        for (int i = 0; i < count; i++)
        {
            items.Add(Movie("c" + i, titlePrefix + " " + i, minutesEach));
        }
        return items;
    }

    private static List<LiveTvContentItem> CultMovieLibrary(int count, double minutesEach)
    {
        var items = new List<LiveTvContentItem>();
        for (int i = 0; i < count; i++)
        {
            items.Add(Movie("cult" + i, "Cult Christmas Horror " + i, minutesEach, "horror"));
        }
        return items;
    }

    private static List<LiveTvContentItem> HensonMovieLibrary(int count, double minutesEach)
    {
        var items = new List<LiveTvContentItem>();
        for (int i = 0; i < count; i++)
        {
            var item = Movie("henson" + i, "Muppet Christmas Special " + i, minutesEach);
            item.Studios.Add("Jim Henson Productions");
            items.Add(item);
        }
        return items;
    }

    private static LiveTvContentItem Movie(string id, string title, double minutes, string? genre = null)
    {
        var item = new LiveTvContentItem
        {
            ItemId = id,
            Title = title,
            DurationSeconds = minutes * 60,
            IsMovie = true,
            ProductionYear = 1988
        };
        if (!string.IsNullOrWhiteSpace(genre))
        {
            item.Genres.Add(genre);
        }
        return item;
    }

    private static LiveTvContentItem Episode(string id, string series, string episode, double minutes)
    {
        return new LiveTvContentItem
        {
            ItemId = id,
            Title = episode,
            SeriesName = series,
            EpisodeTitle = episode,
            DurationSeconds = minutes * 60,
            IsMovie = false
        };
    }

    private static void AssertLogoTitleFitsPill(string key)
    {
        var png = ChannelLogoRenderer.RenderPng(key);
        Assert.NotNull(png);
        Assert.True(png.Length > 32, key);
        var rgba = PngCodec.TryDecodeRgba(png, out var w, out var h);
        Assert.NotNull(rgba);
        Assert.Equal(ChannelLogoCatalog.LogoWidth, w);
        Assert.Equal(ChannelLogoCatalog.LogoHeight, h);
        var style = ChannelLogoCatalog.ResolveStyle(key);
        for (int y = 0; y < h; y++)
        {
            Assert.False(IsForegroundText(rgba, w, 319, y, style), key + " text pixel at x=319 y=" + y);
            for (int x = 293; x < w; x++)
            {
                Assert.False(IsForegroundText(rgba, w, x, y, style), key + " title overflow at x=" + x + " y=" + y);
            }
        }
        Assert.False(IsForegroundText(rgba, w, 309, 90, style), key + " right pill border overwritten at x=309");
    }

    private static bool IsForegroundText(byte[] rgba, int width, int x, int y, ChannelLogoStyle style)
    {
        int o = (y * width + x) * 4;
        return rgba[o] == style.FgR && rgba[o + 1] == style.FgG && rgba[o + 2] == style.FgB && rgba[o + 3] == 255;
    }
}
