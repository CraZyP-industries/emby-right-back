using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class MovieChannelEmptyGuideTests
{
    public MovieChannelEmptyGuideTests()
    {
        ChannelMatchStore.ResetForTests();
    }

    [Fact]
    public void UnknownTheatricalMovie_AirsOnMovieAndIndependentChannels_NotOnNetworkPbsKidsMusicOrStreaming()
    {
        var movie = Movie("Gremlins", 1984);
        Assert.Equal(SeriesCarriageKind.Unknown, ChannelProgrammingFit.ResolveOrigin(movie).Kind);

        var classic = ClassicMovies();
        var foxPlus = FoxFivePlus("Mixed");
        var foxPlusMovies = FoxFivePlus("Movie");
        var independent = Local("wwor", "9", "WWOR (IND)", "ind", "Mixed");
        var movieNight = new VirtualChannelDefinition { Id = "movie-night", Number = "102", Name = "WBRB Movie Night", ContentType = "Movie" };

        Assert.True(ChannelProgrammingFit.Fits(classic, movie));
        Assert.True(ChannelProgrammingFit.Fits(foxPlus, movie));
        Assert.True(ChannelProgrammingFit.Fits(foxPlusMovies, movie));
        Assert.True(ChannelProgrammingFit.Fits(independent, movie));
        Assert.True(ChannelProgrammingFit.Fits(movieNight, movie));

        Assert.False(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc", "Mixed"), movie));
        Assert.False(ChannelProgrammingFit.Fits(Local("wnbc", "4", "WNBC (NBC)", "nbc", "Mixed"), movie));
        Assert.False(ChannelProgrammingFit.Fits(Local("wcbs", "2", "WCBS (CBS)", "cbs", "Mixed"), movie));
        Assert.False(ChannelProgrammingFit.Fits(Local("wnyw", "5", "WNYW (FOX)", "fox", "Mixed"), movie));
        Assert.False(ChannelProgrammingFit.Fits(Local("wnet", "13", "WNET (PBS)", "pbs", "Mixed"), movie));
        Assert.False(ChannelProgrammingFit.Fits(Disney(), movie));
        Assert.False(ChannelProgrammingFit.Fits(Vh1(), movie));
        Assert.False(ChannelProgrammingFit.Fits(StationEraOffer.CreateChannel(StationEraCatalog.FindById("netflix-180")), movie));
        Assert.False(ChannelProgrammingFit.Fits(Cable("tnt", "TNT", "tnt", "Mixed"), movie));
    }

    [Fact]
    public void KnownNetworkTvMovie_FollowsItsNetwork_AndOwnerChoiceStillWins()
    {
        var tvMovie = Movie("A CBS Sunday Movie", 1994, "CBS");
        Assert.Equal("cbs", ChannelProgrammingFit.ResolveOrigin(tvMovie).Brand);
        Assert.True(ChannelProgrammingFit.Fits(Local("wcbs", "2", "WCBS (CBS)", "cbs", "Mixed"), tvMovie));
        Assert.False(ChannelProgrammingFit.Fits(Local("wabc", "7", "WABC (ABC)", "abc", "Mixed"), tvMovie));
        Assert.False(ChannelProgrammingFit.Fits(ClassicMovies(), tvMovie));

        var theatrical = Movie("Gremlins", 1984);
        var abc = Local("wabc", "7", "WABC (ABC)", "abc", "Mixed");
        ChannelMatchStore.Set(SeriesOriginResolver.MatchKey(theatrical), "wabc", "Gremlins");
        Assert.True(ChannelProgrammingFit.Fits(abc, theatrical));
        Assert.False(ChannelProgrammingFit.Fits(ClassicMovies(), theatrical));
        ChannelMatchStore.Clear(SeriesOriginResolver.MatchKey(theatrical));
        Assert.True(ChannelProgrammingFit.Fits(ClassicMovies(), theatrical));
        Assert.False(ChannelProgrammingFit.Fits(abc, theatrical));
    }

    [Fact]
    public void UnknownMovieWithAHome_IsNotListedAsNeedingAChannel_UnknownSeriesStillIs()
    {
        var channels = new[]
        {
            ClassicMovies(),
            FoxFivePlus("Mixed"),
            Local("wabc", "7", "WABC (ABC)", "abc", "Episode")
        };
        var movie = Movie("Gremlins", 1984);
        var series = Show("Neighborhood Variety Hour");

        var movieRow = ChannelMatchBuilder.Describe(movie, channels);
        Assert.False(movieRow.NeedsChannel);
        Assert.False(string.IsNullOrWhiteSpace(movieRow.ChannelId));
        Assert.Contains("movie can air", movieRow.Reason);

        var seriesRow = ChannelMatchBuilder.Describe(series, channels);
        Assert.True(seriesRow.NeedsChannel);

        var report = ChannelMatchBuilder.Build(new[] { movie, series }, channels);
        Assert.DoesNotContain(report.NeedsChannel, row => row.Title == "Gremlins");
        Assert.Contains(report.NeedsChannel, row => row.Title == "Neighborhood Variety Hour");
    }

    [Fact]
    public void EmptyBrandedChannel_StaysListedWithAStandbyScreen_UntilSomethingFits()
    {
        var vh1 = Vh1();
        var miss = ChannelProgrammingFit.FilterItems(vh1, new[] { Show("Hercules", year: 1995), Movie("Gremlins", 1984) });
        Assert.Empty(miss);
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(vh1, miss.Count);
        Assert.True(vh1.Enabled);
        Assert.False(vh1.HiddenForEmptyPbs);
        Assert.True(vh1.StandbyScreen);
        Assert.True(ChannelMediaGate.IsLive(vh1));
        Assert.Equal(ChannelMediaGate.ReasonNoFittingProgramming, vh1.AvailabilityReason);
        Assert.Contains("VH1", M3uPlaylistBuilder.Build(LiveOnly(vh1), "http://example.test"));

        var vh1Show = Show("Behind the Music", year: 1998);
        ChannelMatchStore.Set(SeriesOriginResolver.MatchKey(vh1Show), "vh1", "Behind the Music");
        var restored = ChannelProgrammingFit.FilterItems(vh1, new[] { vh1Show });
        Assert.NotEmpty(restored);
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(vh1, restored.Count);
        Assert.False(vh1.HiddenForEmptyPbs);
        Assert.False(vh1.StandbyScreen);
        Assert.True(ChannelMediaGate.IsLive(vh1));
        Assert.Equal("vh1", vh1.Id);
        Assert.Equal("52", vh1.Number);

        var generic = new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV", Enabled = true };
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(generic, 0);
        Assert.False(generic.HiddenForEmptyPbs);
        Assert.True(ChannelMediaGate.IsLive(generic));
    }

    [Fact]
    public void ChannelList_DoesNotLeaveAChannelEmptyWhenSomethingFits()
    {
        var channels = Lineup();
        var library = RepresentativeLibrary();
        foreach (var channel in channels)
        {
            channel.MinimumItemCount = 0;
            channel.MinimumRuntimeMinutes = 0;
            channel.EnableBumpers = false;
            channel.EnableIdents = false;
        }
        var scheduler = new VirtualChannelScheduler(zone: TimeZoneInfo.Utc);
        var from = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

        foreach (var channel in channels)
        {
            var fitting = ChannelProgrammingFit.FilterItems(channel, library);
            ChannelProgrammingFit.ApplyEmptyProgrammingHide(channel, fitting.Count);
            if (fitting.Count == 0)
            {
                if (ChannelProgrammingFit.AppliesTo(channel))
                {
                    Assert.True(ChannelMediaGate.IsLive(channel), channel.Name + " should stay listed when nothing fits.");
                    Assert.True(channel.StandbyScreen, channel.Name + " should play a stand-by screen when nothing fits.");
                    Assert.Empty(scheduler.BuildGuide(channel, library, from, from.AddHours(6)));
                }
                continue;
            }

            Assert.True(ChannelMediaGate.IsLive(channel), channel.Name + " has fitting items and should stay listed.");
            var guide = scheduler.BuildGuide(channel, library, from, from.AddHours(6));
            Assert.NotEmpty(guide);
        }

        var classic = channels.Single(c => c.Id == "classic-movies");
        Assert.True(ChannelProgrammingFit.FilterItems(classic, library).Count > 0);
        Assert.Contains(scheduler.BuildGuide(classic, library, from, from.AddHours(6)), p => p.Title == "Gremlins");

        var foxPlus = channels.Single(c => c.Id == "wwor");
        Assert.Contains(ChannelProgrammingFit.FilterItems(foxPlus, library), item => item.Title == "Gremlins");

        var vh1 = channels.Single(c => c.Id == "vh1");
        Assert.Empty(ChannelProgrammingFit.FilterItems(vh1, library));
        Assert.True(ChannelMediaGate.IsLive(vh1));
        Assert.True(vh1.StandbyScreen);
    }

    [Fact]
    public void ShippedChannelNineName_IsRecognized_AndOwnerNameIsKept()
    {
        var shipped = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "wwor", Number = "9", Name = "WWOR 9 (My9)", StationAlias = "ind", Tier = "local", ContentType = "Movie" }
        };
        var preview = StationEraOffer.Preview(shipped, 501);
        Assert.Equal("Fox 5+", preview.RenameTo);
        int added;
        bool renamed;
        var merged = StationEraOffer.Apply(shipped, preview, out added, out renamed);
        Assert.True(renamed);
        Assert.Equal("Fox 5+", merged.Single(c => c.Id == "wwor").Name);

        var owned = new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "wwor", Number = "9", Name = "Paul's 9", StationAlias = "ind", Tier = "local", ContentType = "Movie" }
        };
        var ownedPreview = StationEraOffer.Preview(owned, 501);
        Assert.Null(ownedPreview.RenameTo);
        StationEraOffer.Apply(owned, ownedPreview, out added, out renamed);
        Assert.False(renamed);
        Assert.Equal("Paul's 9", owned[0].Name);
    }

    [Fact]
    public void EmbyM3u_PublishesANumericLetterFallback_AndKeepsTheLetteredNumberInTheName()
    {
        Assert.Equal("9.1", VirtualChannelNumbering.M3uChannelNumber("9A"));
        Assert.Equal("9.2", VirtualChannelNumbering.M3uChannelNumber("9B"));
        Assert.Equal("9.3", VirtualChannelNumbering.M3uChannelNumber("9C"));
        Assert.Equal("11.1", VirtualChannelNumbering.M3uChannelNumber("11A"));
        Assert.Equal("9", VirtualChannelNumbering.M3uChannelNumber("9"));
        Assert.Equal("9A My9", VirtualChannelNumbering.M3uChannelName("9A", "My9"));

        var nine = new VirtualChannelDefinition { Id = "wwor", Number = "9", Name = "Fox 5+", Enabled = true };
        var nineA = new VirtualChannelDefinition { Id = "my9-9a", Number = "9A", Name = "My9", Enabled = true };
        var m3u = M3uPlaylistBuilder.Build(new[] { nine, nineA }, "http://example.test");
        Assert.Contains("tvg-chno=\"9\"", m3u);
        Assert.Contains("tvg-chno=\"9.1\"", m3u);
        Assert.Contains("tvg-name=\"9A My9\"", m3u);
        Assert.Contains(",9A My9", m3u);
        Assert.DoesNotContain("tvg-chno=\"9A\"", m3u);

        var xmltv = XmltvGuideBuilder.Build(new[] { nineA }, new Dictionary<string, List<BroadcastProgram>>());
        Assert.Contains("<display-name>9A</display-name>", xmltv);
        Assert.Equal("9A", nineA.Number);

        var active = VirtualChannelNumbering.ActiveNumbers(new[] { nine, nineA });
        Assert.Contains("9A", active);
        Assert.Contains("9.1", active);
    }

    [Fact]
    public void TechnicalGuideTitle_FallsBackToAProperTitle()
    {
        const string technical = "MPEG-2 / 8222 kbps / 480i / 29.970 fps";
        Assert.True(GuideTitle.LooksTechnical(technical));
        Assert.False(GuideTitle.LooksTechnical("The Star Wars Holiday Special"));
        Assert.Equal("The Star Wars Holiday Special", GuideTitle.Choose(technical, "The Star Wars Holiday Special", null, null, null));
        Assert.Equal("Holiday Special", GuideTitle.Choose(technical, null, null, null, "/library/Holiday Special.mkv"));

        var item = Movie(technical, 1978);
        item.SeriesName = null;
        item.EpisodeTitle = "The Star Wars Holiday Special";
        item.MediaPath = "/library/star-wars-holiday-special.mkv";
        var channel = new VirtualChannelDefinition
        {
            Id = "movie-night",
            Number = "102",
            Name = "WBRB Movie Night",
            ContentType = "Movie",
            EnableBumpers = false,
            EnableIdents = false
        };
        var scheduler = new VirtualChannelScheduler(zone: TimeZoneInfo.Utc);
        var from = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var guide = scheduler.BuildGuide(channel, new[] { item }, from, from.AddHours(3));
        Assert.NotEmpty(guide);
        Assert.All(guide, program => Assert.Equal("The Star Wars Holiday Special", program.Title));
    }

    [Fact]
    public void SupermanOnWb11_FitsTheChannel_AndALargePoolCanOmitItFromATwoDayWindow()
    {
        var wb = StationEraOffer.CreateChannel(StationEraCatalog.FindById("wb11-11a"));
        wb.MinimumItemCount = 0;
        wb.MinimumRuntimeMinutes = 0;
        wb.EnableBumpers = false;
        wb.EnableIdents = false;

        var supermanOnly = Episodes("Superman: The Animated Series", 1996, 12);
        Assert.All(supermanOnly, item => Assert.True(ChannelProgrammingFit.Fits(wb, item)));

        var scheduler = new VirtualChannelScheduler(zone: TimeZoneInfo.Utc);
        var from = new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc);
        var shortGuide = scheduler.BuildGuide(wb, supermanOnly, from, from.AddHours(49));
        Assert.Contains(shortGuide, program => (program.SeriesName ?? program.Title).Contains("Superman"));

        var pool = new List<LiveTvContentItem>();
        pool.AddRange(Episodes("Superman: The Animated Series", 1996, 4));
        pool.AddRange(Episodes("Hercules", 1998, 400));
        pool.AddRange(Episodes("Xena: Warrior Princess", 1998, 400));
        Assert.Equal(804, pool.Count);
        Assert.Equal(804, ChannelProgrammingFit.FilterItems(wb, pool).Count);

        var twoDay = scheduler.BuildGuide(wb, pool, from, from.AddHours(49));
        Assert.NotEmpty(twoDay);
        var titles = twoDay.Select(program => program.SeriesName ?? program.Title).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(titles.Count <= 3);

        bool airedLater = titles.Any(title => title.Contains("Superman", StringComparison.OrdinalIgnoreCase));
        if (!airedLater)
        {
            var longer = scheduler.BuildGuide(wb, pool, from, from.AddDays(21));
            airedLater = longer.Any(program => (program.SeriesName ?? program.Title).Contains("Superman", StringComparison.OrdinalIgnoreCase));
        }
        Assert.True(airedLater, "Superman fits 11A, so rotation should air it after the first guide window if the first window skipped it.");
    }

    [Fact]
    public async Task ClientResponseCache_ConcurrentColdRequests_StaySingleFlightWithoutASlowBuilder()
    {
        for (int round = 0; round < 40; round++)
        {
            var cache = new ClientResponseCache(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
            int buildCalls = 0;
            var startGate = new ManualResetEventSlim(false);
            string key = "race-" + round;
            var tasks = new Task<ClientCacheResult>[8];
            for (int i = 0; i < tasks.Length; i++)
            {
                tasks[i] = Task.Run(() =>
                {
                    startGate.Wait();
                    return cache.GetOrAdd(key, () =>
                    {
                        Interlocked.Increment(ref buildCalls);
                        return System.Text.Encoding.UTF8.GetBytes("{\"ok\":true}");
                    });
                });
            }
            startGate.Set();
            var results = await Task.WhenAll(tasks);
            Assert.Equal(1, buildCalls);
            Assert.All(results, result => Assert.Equal("{\"ok\":true}", System.Text.Encoding.UTF8.GetString(result.UncompressedBytes)));
        }
    }

    private static List<VirtualChannelDefinition> LiveOnly(VirtualChannelDefinition channel)
    {
        return ChannelMediaGate.IsLive(channel) ? new List<VirtualChannelDefinition> { channel } : new List<VirtualChannelDefinition>();
    }

    private static List<VirtualChannelDefinition> Lineup()
    {
        return new List<VirtualChannelDefinition>
        {
            Local("wcbs", "2", "WCBS (CBS)", "cbs", "Episode"),
            Local("wnyw", "5", "WNYW (FOX)", "fox", "Episode"),
            FoxFivePlus("Mixed"),
            Local("wabc", "7", "WABC (ABC)", "abc", "Episode"),
            Local("wnet", "13", "WNET (PBS)", "pbs", "Episode"),
            ClassicMovies(),
            Vh1(),
            Disney(),
            new VirtualChannelDefinition { Id = "movie-night", Number = "102", Name = "WBRB Movie Night", ContentType = "Movie", EnableBumpers = false, EnableIdents = false },
            StationEraOffer.CreateChannel(StationEraCatalog.FindById("wb11-11a"))
        };
    }

    private static List<LiveTvContentItem> RepresentativeLibrary()
    {
        var library = new List<LiveTvContentItem>
        {
            Movie("Gremlins", 1984),
            Movie("Cocoon", 1985),
            Show("The X-Files", year: 1993),
            Show("Full House", year: 1987),
            Show("Sesame Street"),
            Show("DuckTales", year: 1987),
            Show("Neighborhood Variety Hour")
        };
        library.AddRange(Episodes("Superman: The Animated Series", 1996, 8));
        return library;
    }

    private static List<LiveTvContentItem> Episodes(string series, int year, int count)
    {
        var items = new List<LiveTvContentItem>();
        for (int i = 1; i <= count; i++)
        {
            items.Add(new LiveTvContentItem
            {
                ItemId = series + "-" + i,
                Title = series + " " + i,
                SeriesName = series,
                EpisodeTitle = "Episode " + i,
                MediaPath = "/m/" + series + "-" + i + ".mkv",
                DurationSeconds = 1320,
                ProductionYear = year,
                SeasonNumber = 1,
                EpisodeNumber = i
            });
        }
        return items;
    }

    private static LiveTvContentItem Movie(string title, int year, params string[] studios)
    {
        return new LiveTvContentItem
        {
            ItemId = title,
            Title = title,
            MediaPath = "/m/" + title + ".mkv",
            DurationSeconds = 5400,
            ProductionYear = year,
            IsMovie = true,
            Studios = studios.ToList()
        };
    }

    private static LiveTvContentItem Show(string series, int? year = null, string[]? studios = null)
    {
        return new LiveTvContentItem
        {
            ItemId = series,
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

    private static VirtualChannelDefinition ClassicMovies()
    {
        return Cable("classic-movies", "Classic Movies", "hbo", "Movie");
    }

    private static VirtualChannelDefinition Vh1()
    {
        var channel = Cable("vh1", "VH1", "vh1", "Episode");
        channel.Number = "52";
        return channel;
    }

    private static VirtualChannelDefinition Disney()
    {
        return Cable("disney-channel", "Disney Channel", "disney_channel", "Episode");
    }

    private static VirtualChannelDefinition FoxFivePlus(string contentType)
    {
        return new VirtualChannelDefinition
        {
            Id = "wwor",
            Number = "9",
            Name = "Fox 5+",
            StationAlias = "fox5plus",
            Tier = "local",
            ContentType = contentType,
            FallbackToAllWhenEmpty = true,
            EnableBumpers = false,
            EnableIdents = false
        };
    }

    private static VirtualChannelDefinition Local(string id, string number, string name, string alias, string contentType)
    {
        return new VirtualChannelDefinition
        {
            Id = id,
            Number = number,
            Name = name,
            StationAlias = alias,
            Tier = "local",
            ContentType = contentType,
            FallbackToAllWhenEmpty = true,
            EnableBumpers = false,
            EnableIdents = false
        };
    }

    private static VirtualChannelDefinition Cable(string id, string name, string alias, string contentType)
    {
        return new VirtualChannelDefinition
        {
            Id = id,
            Number = "200",
            Name = name,
            StationAlias = alias,
            Tier = "cable",
            ContentType = contentType,
            FallbackToAllWhenEmpty = true,
            EnableBumpers = false,
            EnableIdents = false
        };
    }
}
