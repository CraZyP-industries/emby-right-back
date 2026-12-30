using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class OffAirScreenTests
{
    [Fact]
    public void EmptyPbsVh1AndStreamingChannels_StayListed_AndUseTheRightStandbyLook()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        var vh1 = Cable("vh1", "52", "VH1", "vh1");
        var streaming = StationEraOffer.CreateChannel(StationEraCatalog.FindById("netflix-180"));
        streaming.MinimumItemCount = 0;
        streaming.MinimumRuntimeMinutes = 0;
        var oldBranding = StationEraOffer.CreateChannel(StationEraCatalog.FindById("wb11-11a"));

        foreach (var channel in new[] { pbs, vh1, streaming })
        {
            ChannelProgrammingFit.ApplyEmptyProgrammingHide(channel, 0);
            Assert.True(channel.Enabled);
            Assert.True(ChannelMediaGate.IsLive(channel), channel.Name);
            Assert.True(channel.StandbyScreen, channel.Name);
            Assert.Contains(channel.Name, M3uPlaylistBuilder.Build(new[] { channel }, "http://example.test"));
        }

        Assert.Equal(OffAirLookCatalog.PresentDay, OffAirScreen.LookFor(pbs));
        Assert.Equal(OffAirLookCatalog.PresentDay, OffAirScreen.LookFor(vh1));
        Assert.Equal(OffAirLookCatalog.PresentDay, OffAirScreen.LookFor(streaming));
        Assert.Equal(OffAirLookCatalog.CharacterGenerator, OffAirScreen.LookFor(oldBranding));

        var modern = OffAirScreen.BuildFilter(vh1, 1920, 1080, null);
        Assert.Contains("TECHNICAL DIFFICULTIES", modern);
        Assert.Contains("PLEASE STAND BY", modern);
        Assert.Contains("52", modern);
        Assert.Contains("VH1", modern);

        var painted = Path.Combine(Path.GetTempPath(), "offair-old-branding.png");
        Assert.True(OffAirScreen.TryWriteSamplePng(oldBranding, true, painted, null, null));
        Assert.True(new FileInfo(painted).Length > 0);

        var bars = OffAirScreen.BuildFilter(oldBranding, 640, 480, null, OffAirLookCatalog.ColorBars);
        Assert.Contains("OFF AIR", bars);
        Assert.Contains(oldBranding.Number, bars);
    }

    [Fact]
    public void BelowMinimumChannel_StaysListed_UntilTheMinimumIsMet()
    {
        var channel = EraMinimum("upn-9b");
        ChannelMediaGate.Apply(channel, new ChannelMediaStats { UniqueItemCount = 2, RuntimeMinutes = 40 });
        Assert.True(ChannelMediaGate.IsLive(channel));
        Assert.True(channel.StandbyScreen);
        Assert.Equal(ChannelMediaGate.ReasonNeedsMoreMedia, channel.AvailabilityReason);
        Assert.Contains(channel.Name, M3uPlaylistBuilder.Build(new[] { channel }, "http://example.test"));

        var from = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var guide = OffAirScreen.GuideForChannel(channel, new List<BroadcastProgram>(), from, from.AddHours(2));
        AssertContinuousOffAir(guide, from, from.AddHours(2));

        ChannelMediaGate.Apply(channel, new ChannelMediaStats { UniqueItemCount = 8, RuntimeMinutes = 12 * 60 });
        Assert.True(ChannelMediaGate.IsLive(channel));
        Assert.False(channel.StandbyScreen);
        Assert.Null(channel.AvailabilityReason);
    }

    [Fact]
    public void ContentArriving_ClearsTheStandbyScreen_WithoutBorrowingUnfittingShows()
    {
        var vh1 = Cable("vh1", "52", "VH1", "vh1");
        var unfitting = Show("Hercules", 1995);
        Assert.False(ChannelProgrammingFit.Fits(vh1, unfitting));
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(vh1, ChannelProgrammingFit.FilterItems(vh1, new[] { unfitting }).Count);
        Assert.True(vh1.StandbyScreen);

        var fitting = Show("Behind the Music", 1998);
        ChannelMatchStore.Set(SeriesOriginResolver.MatchKey(fitting), "vh1", "Behind the Music");
        var chosen = ChannelProgrammingFit.FilterItems(vh1, new[] { unfitting, fitting });
        Assert.Single(chosen);
        Assert.Equal("Behind the Music", chosen[0].SeriesName);
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(vh1, chosen.Count);
        Assert.False(vh1.StandbyScreen);
        Assert.True(ChannelMediaGate.IsLive(vh1));
        Assert.Null(vh1.AvailabilityReason);

        var scheduler = new VirtualChannelScheduler(zone: TimeZoneInfo.Utc);
        var from = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var guide = scheduler.BuildGuide(vh1, chosen, from, from.AddHours(3));
        Assert.NotEmpty(guide);
        Assert.DoesNotContain(guide, program => (program.SeriesName ?? program.Title).Contains("Hercules"));
        ChannelMatchStore.Clear(SeriesOriginResolver.MatchKey(fitting));
    }

    [Fact]
    public void OffAirGuide_HasNoHoles_AndHideSettingStillRemovesTheChannel()
    {
        var pbs = Local("wnet", "13", "WNET (PBS)", "pbs");
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(pbs, 0);
        var from = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc);
        var to = from.AddHours(6);
        var guide = OffAirScreen.BuildGuide(pbs, from, to);
        AssertContinuousOffAir(guide, from, to);

        var xmltv = XmltvGuideBuilder.Build(new[] { pbs }, new Dictionary<string, List<BroadcastProgram>> { [pbs.Id] = guide });
        Assert.Contains("Off Air", xmltv);
        Assert.Contains("WNET (PBS)", xmltv);

        pbs.HideWhenEmpty = true;
        ChannelProgrammingFit.ApplyEmptyProgrammingHide(pbs, 0);
        Assert.True(pbs.HiddenForEmptyPbs);
        Assert.False(ChannelMediaGate.IsLive(pbs));
        Assert.DoesNotContain("WNET (PBS)", M3uPlaylistBuilder.Build(new[] { pbs }, "http://example.test"));
    }

    [Fact]
    public void StandbyLoop_UsesSilentAudio_AndCrtUsesTheNtscFrame()
    {
        int width;
        int height;
        OffAirScreen.FrameSize(LiveTvStreamProfile.CrtNtsc, out width, out height);
        Assert.Equal(720, width);
        Assert.Equal(480, height);
        OffAirScreen.SampleFrameSize(true, out width, out height);
        Assert.Equal(640, width);
        Assert.Equal(480, height);

        var args = OffAirScreen.BuildLoopArguments("/tmp/offair.png", "/tmp/offair.ts", LiveTvStreamProfile.LowPower);
        Assert.Contains("anullsrc", args);
        Assert.Contains("setsar=8/9", args);
        Assert.DoesNotContain("sine", args);
    }

    [Theory]
    [InlineData(1949, "test-card")]
    [InlineData(1969, "test-card")]
    [InlineData(1970, "stand-by-slide")]
    [InlineData(1979, "stand-by-slide")]
    [InlineData(1980, "color-bars")]
    [InlineData(1989, "color-bars")]
    [InlineData(1990, "character-generator")]
    [InlineData(1999, "character-generator")]
    [InlineData(2000, "digital-cable")]
    [InlineData(2009, "digital-cable")]
    [InlineData(2010, "present-day")]
    [InlineData(2026, "present-day")]
    public void AutomaticYearBoundaries_PickThePeriodLook(int year, string look)
    {
        Assert.Equal(look, OffAirLookCatalog.LookForYear(year));
    }

    [Fact]
    public void Automatic_UsesOldBrandingStartYear_OrAppliedStationYear_ElsePresentDay()
    {
        var wor = StationEraOffer.CreateChannel(StationEraCatalog.FindById("wor-tv-9c"));
        var wb = StationEraOffer.CreateChannel(StationEraCatalog.FindById("wb11-11a"));
        var my9 = StationEraOffer.CreateChannel(StationEraCatalog.FindById("my9-9a"));
        var wnew = StationEraOffer.CreateChannel(StationEraCatalog.FindById("wnew-tv-5a"));
        Assert.Equal(OffAirLookCatalog.TestCard, OffAirLookCatalog.AutomaticLook(wor));
        Assert.Equal(OffAirLookCatalog.CharacterGenerator, OffAirLookCatalog.AutomaticLook(wb));
        Assert.Equal(OffAirLookCatalog.DigitalCable, OffAirLookCatalog.AutomaticLook(my9));
        Assert.Equal(OffAirLookCatalog.TestCard, OffAirLookCatalog.AutomaticLook(wnew));

        var decade = Cable("vh1", "52", "VH1", "vh1");
        decade.StationYear = 1974;
        Assert.Equal(OffAirLookCatalog.StandBySlide, OffAirLookCatalog.AutomaticLook(decade));
        decade.StationYear = 1986;
        Assert.Equal(OffAirLookCatalog.ColorBars, OffAirLookCatalog.AutomaticLook(decade));

        var plain = Cable("vh1", "52", "VH1", "vh1");
        Assert.Equal(OffAirLookCatalog.PresentDay, OffAirLookCatalog.AutomaticLook(plain));
    }

    [Fact]
    public void LookPriority_ClientBeatsSetting_SettingBeatsAutomatic_UnknownQueryIsIgnored()
    {
        var channel = Cable("vh1", "52", "VH1", "vh1");
        channel.StationYear = 1974;

        Assert.Equal(OffAirLookCatalog.StandBySlide, OffAirLookCatalog.Resolve(channel, "automatic", null));
        Assert.Equal(OffAirLookCatalog.StandBySlide, OffAirLookCatalog.Resolve(channel, null, ""));
        Assert.Equal(OffAirLookCatalog.ListingsBlue, OffAirLookCatalog.Resolve(channel, "automatic", "listings-blue"));
        Assert.Equal(OffAirLookCatalog.RecorderIndigo, OffAirLookCatalog.Resolve(channel, "present-day", "recorder-indigo"));
        Assert.Equal(OffAirLookCatalog.CableNavy, OffAirLookCatalog.Resolve(channel, "cable-navy", null));
        Assert.Equal(OffAirLookCatalog.CableNavy, OffAirLookCatalog.Resolve(channel, "cable-navy", "not-a-look"));
        Assert.Equal(OffAirLookCatalog.StandBySlide, OffAirLookCatalog.Resolve(channel, "nope", "also-nope"));
        Assert.Null(OffAirLookCatalog.TryParseLook("not-a-look"));
        Assert.Equal(OffAirLookCatalog.Automatic, OffAirLookCatalog.NormalizeSetting("not-a-look"));
        Assert.Equal(OffAirLookCatalog.SatelliteSlate, OffAirLookCatalog.TryParseLook("Satellite-Slate"));
    }

    [Fact]
    public void CacheKeys_DifferByLook_AndPlaylistSegmentsCarryTheLook()
    {
        var channel = Cable("vh1", "52", "VH1", "vh1");
        var blue = OffAirMediaCache.Key(channel, LiveTvStreamProfile.Default, OffAirLookCatalog.ListingsBlue);
        var navy = OffAirMediaCache.Key(channel, LiveTvStreamProfile.Default, OffAirLookCatalog.CableNavy);
        var crtBlue = OffAirMediaCache.Key(channel, LiveTvStreamProfile.CrtNtsc, OffAirLookCatalog.ListingsBlue);
        Assert.NotEqual(blue, navy);
        Assert.NotEqual(blue, crtBlue);
        Assert.Equal("6", OffAirMediaCache.CardVersion);
        Assert.Equal(blue, OffAirMediaCache.Key(channel, LiveTvStreamProfile.Default, "listings-blue"));

        var playlist = OffAirMediaCache.BuildHlsPlaylist(OffAirScreen.HlsSegmentFileName, new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        playlist = LiveTvHls.PreparePlaylist(playlist, "test-key", "crt", HlsViewerMark.Parse("viewer1", "active"));
        playlist = LiveTvHls.AppendQueryToSegmentLines(playlist, OffAirLookCatalog.QueryName, OffAirLookCatalog.ListingsBlue);
        Assert.Contains("offair.ts?", playlist);
        Assert.Contains("offAirLook=listings-blue", playlist);
        Assert.Contains("profile=crt", playlist);
        foreach (var line in playlist.Split('\n'))
        {
            if (line.StartsWith("offair.ts", StringComparison.Ordinal))
            {
                Assert.Contains("offAirLook=listings-blue", line);
            }
        }
    }

    [Fact]
    public void EveryLook_DrawsTheChannelNumberAndName()
    {
        var channel = Cable("vh1", "9.3", "WOR-TV", "ind");
        foreach (var look in OffAirLookCatalog.LookKeys)
        {
            if (look == OffAirLookCatalog.ColorBars || look == OffAirLookCatalog.PresentDay)
            {
                var filter = OffAirScreen.BuildFilter(channel, 640, 480, null, look);
                Assert.Contains("9.3", filter);
                Assert.Contains("WOR-TV", filter);
                continue;
            }
            var path = Path.Combine(Path.GetTempPath(), "offair-" + look + ".png");
            Assert.True(OffAirScreen.TryWriteSamplePng(channel, true, path, look, null), look);
            Assert.True(new FileInfo(path).Length > 0, look);
        }
    }

    private static void AssertContinuousOffAir(List<BroadcastProgram> guide, DateTime from, DateTime to)
    {
        Assert.NotEmpty(guide);
        Assert.Equal(from, guide[0].StartUtc);
        Assert.Equal(to, guide[guide.Count - 1].EndUtc);
        for (int i = 0; i < guide.Count; i++)
        {
            Assert.Equal(OffAirScreen.GuideTitle, guide[i].Title);
            Assert.True(guide[i].EndUtc > guide[i].StartUtc);
            if (i > 0)
            {
                Assert.Equal(guide[i - 1].EndUtc, guide[i].StartUtc);
            }
        }
    }

    private static VirtualChannelDefinition EraMinimum(string eraId)
    {
        var channel = StationEraOffer.CreateChannel(StationEraCatalog.FindById(eraId));
        channel.EnableBumpers = false;
        channel.EnableIdents = false;
        return channel;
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
            Enabled = true,
            EnableBumpers = false,
            EnableIdents = false
        };
    }

    private static VirtualChannelDefinition Cable(string id, string number, string name, string alias)
    {
        return new VirtualChannelDefinition
        {
            Id = id,
            Number = number,
            Name = name,
            StationAlias = alias,
            Tier = "cable",
            ContentType = "Episode",
            Enabled = true,
            EnableBumpers = false,
            EnableIdents = false
        };
    }

    private static LiveTvContentItem Show(string series, int year)
    {
        return new LiveTvContentItem
        {
            ItemId = series,
            Title = series + " episode",
            SeriesName = series,
            EpisodeTitle = "Pilot",
            MediaPath = "/m/" + series + ".mkv",
            DurationSeconds = 1320,
            ProductionYear = year
        };
    }
}
