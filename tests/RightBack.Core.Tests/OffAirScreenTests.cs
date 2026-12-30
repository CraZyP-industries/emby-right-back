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

        Assert.Equal(OffAirLook.TechnicalDifficulties, OffAirScreen.LookFor(pbs));
        Assert.Equal(OffAirLook.TechnicalDifficulties, OffAirScreen.LookFor(vh1));
        Assert.Equal(OffAirLook.TechnicalDifficulties, OffAirScreen.LookFor(streaming));
        Assert.Equal(OffAirLook.ClassicOffAir, OffAirScreen.LookFor(oldBranding));

        var modern = OffAirScreen.BuildFilter(vh1, 1920, 1080, null);
        Assert.Contains("TECHNICAL DIFFICULTIES", modern);
        Assert.Contains("PLEASE STAND BY", modern);
        Assert.Contains("52", modern);
        Assert.Contains("VH1", modern);

        var classic = OffAirScreen.BuildFilter(oldBranding, 640, 480, null);
        Assert.Contains("OFF AIR", classic);
        Assert.Contains(oldBranding.Number, classic);
        Assert.DoesNotContain("TECHNICAL DIFFICULTIES", classic);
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
