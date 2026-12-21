using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class DaypartCompatAndPresetTests
{
    // A real v1.2.x channel list: no dayparts, no enableBumpers / enableIdents, no sign-off window.
    private const string V12Json = "[{\"id\":\"wcbs-2\",\"number\":\"2\",\"name\":\"WCBS\",\"contentType\":\"Episode\",\"stationAlias\":\"wcbs\",\"decade\":\"1990s\",\"breakTargetSeconds\":90,\"enabled\":true,\"tier\":\"local\"},"
        + "{\"id\":\"mtv\",\"number\":\"53\",\"name\":\"MTV\",\"contentType\":\"Episode\",\"stationAlias\":\"mtv\",\"decade\":\"1990\",\"breakTargetSeconds\":60,\"tier\":\"cable\",\"includeGenres\":[\"Music\"],\"fallbackToAllWhenEmpty\":true},"
        + "{\"id\":\"classic-tv\",\"number\":\"101\",\"name\":\"WBRB Classic TV\",\"contentType\":\"Episode\",\"breakTargetSeconds\":90}]";

    [Fact]
    public void V12Json_LoadsCleanly_WithV13Defaults()
    {
        var list = VirtualChannelStore.Parse(V12Json);

        Assert.Equal(3, list.Count);
        foreach (var c in list)
        {
            Assert.True(c.EnableBumpers);
            Assert.True(c.EnableIdents);
            Assert.Null(c.Dayparts);
            Assert.False(c.HasDayparts);
            Assert.False(c.HasSignOffWindow);
            Assert.True(c.Enabled);
        }
        Assert.Equal("wcbs-2", list[0].Id);
        Assert.Equal("local", list[0].EffectiveTier);
        Assert.Equal(1990, list[0].DecadeValue);
        Assert.Equal(new List<string> { "Music" }, list[1].IncludeGenres);
        Assert.True(list[1].FallbackToAllWhenEmpty);
        Assert.Equal(60, list[1].BreakTargetSeconds);
    }

    [Fact]
    public void V12Json_RoundTrips_WithoutInventingDayparts()
    {
        var json = VirtualChannelStore.ToJson(VirtualChannelStore.Parse(V12Json));
        Assert.DoesNotContain("dayparts", json);
        Assert.DoesNotContain("signOff", json);
        var again = VirtualChannelStore.Parse(json);
        Assert.Equal(3, again.Count);
        Assert.All(again, c => { Assert.True(c.EnableBumpers); Assert.True(c.EnableIdents); Assert.Null(c.Dayparts); });
    }

    [Fact]
    public void ExplicitFalse_IsKept()
    {
        var json = "[{\"id\":\"a\",\"name\":\"A\",\"enableBumpers\":false,\"enableIdents\":false}]";
        var c = VirtualChannelStore.Parse(json)[0];
        Assert.False(c.EnableBumpers);
        Assert.False(c.EnableIdents);
        var again = VirtualChannelStore.Parse(VirtualChannelStore.ToJson(new[] { c }))[0];
        Assert.False(again.EnableBumpers);
        Assert.False(again.EnableIdents);
    }

    [Fact]
    public void MixedList_OneOldOneNew_EachGetsItsOwnValues()
    {
        var json = "[{\"id\":\"old\",\"name\":\"Old\"},{\"id\":\"new\",\"name\":\"New\",\"enableBumpers\":false}]";
        var list = VirtualChannelStore.Parse(json);
        Assert.True(list[0].EnableBumpers);
        Assert.False(list[1].EnableBumpers);
        Assert.True(list[1].EnableIdents);
    }

    [Fact]
    public void Dayparts_RoundTripThroughJson()
    {
        var c = new VirtualChannelDefinition
        {
            Id = "nick", Name = "Nick", Number = "33", SignOffStartHour = 3, SignOffEndHour = 5,
            Dayparts = new List<DaypartRule>
            {
                new DaypartRule { Name = "Nick at Nite", StartHour = 21, EndHour = 5, DaysOfWeek = new List<string> { "Friday", "Saturday" }, IncludeGenres = new List<string> { "Comedy" },
                    IncludeTags = new List<string> { "classic" }, IncludeStudios = new List<string> { "CBS" }, Decade = "1980s", ContentType = "Mixed", BlockLabel = "Nick at Nite" }
            }
        };

        var json = VirtualChannelStore.ToJson(new[] { c });
        Assert.Contains("\"dayparts\"", json);
        Assert.Contains("\"startHour\":21", json);
        var back = VirtualChannelStore.Parse(json)[0];

        Assert.Equal(3, back.SignOffStartHour);
        Assert.Equal(5, back.SignOffEndHour);
        var d = Assert.Single(back.Dayparts!);
        Assert.Equal("Nick at Nite", d.Name);
        Assert.Equal(21, d.StartHour);
        Assert.Equal(5, d.EndHour);
        Assert.Equal(new[] { "Friday", "Saturday" }, d.DaysOfWeek);
        Assert.Equal(new[] { "Comedy" }, d.IncludeGenres);
        Assert.Equal(new[] { "classic" }, d.IncludeTags);
        Assert.Equal(new[] { "CBS" }, d.IncludeStudios);
        Assert.Equal(1980, d.DecadeValue);
        Assert.Equal("Mixed", d.ContentType);
        Assert.Equal("Nick at Nite", d.BlockLabel);
    }

    [Fact]
    public void HandWrittenDaypartJson_Parses_AndMinimalRulesWork()
    {
        var json = "[{\"id\":\"a\",\"name\":\"A\",\"dayparts\":[{\"name\":\"Prime Time\",\"startHour\":20,\"endHour\":23},{\"name\":\"Cartoons\",\"daysOfWeek\":[\"Saturday\"],\"startHour\":7,\"endHour\":11,\"includeGenres\":[\"Animation\"]}]}]";
        var c = VirtualChannelStore.Parse(json)[0];
        Assert.True(c.HasDayparts);
        Assert.Equal(2, c.Dayparts!.Count);
        Assert.Null(c.Dayparts[0].DaysOfWeek);
        Assert.True(c.Dayparts[0].AppliesOn(DayOfWeek.Monday));
        Assert.False(c.Dayparts[1].AppliesOn(DayOfWeek.Monday));
    }

    [Fact]
    public void MalformedDaypartRules_AreIgnored_NotFatal()
    {
        var json = "[{\"id\":\"a\",\"name\":\"A\",\"dayparts\":[{\"name\":\"No hours\"}]}]";
        var c = VirtualChannelStore.Parse(json)[0];
        Assert.False(c.HasDayparts);
        Assert.Equal("a", c.Id);
    }

    [Fact]
    public void Defaults_StillLoadWhenJsonIsBlank()
    {
        var list = VirtualChannelStore.Parse("");
        Assert.Equal(2, list.Count);
        Assert.All(list, c => { Assert.True(c.EnableBumpers); Assert.Null(c.Dayparts); });
    }

    // ---- presets ----

    [Fact]
    public void Nickelodeon_HasDaytimeKids_AndNickAtNite_21_to_05()
    {
        var nick = CableChannelCatalog.FindById("nickelodeon")!;
        Assert.NotNull(nick.Dayparts);
        var nite = nick.Dayparts!.Single(d => d.Name == "Nick at Nite");
        Assert.Equal(21, nite.StartHour);
        Assert.Equal(5, nite.EndHour);
        Assert.Contains("Sitcom", nite.IncludeGenres!);
        Assert.Contains(nick.Dayparts, d => d.Name == "Daytime Kids" && d.IncludeGenres!.Contains("Animation"));
    }

    [Fact]
    public void CartoonNetwork_HasDaytimeAnimation_AndLateNightAdultAnimation_22_to_05()
    {
        var cn = CableChannelCatalog.FindById("cartoon-network")!;
        var late = cn.Dayparts!.Single(d => d.Name.StartsWith("Late Night"));
        Assert.Equal(22, late.StartHour);
        Assert.Equal(5, late.EndHour);
        Assert.Contains(cn.Dayparts, d => d.Name == "Daytime Animation");
    }

    [Theory]
    [InlineData("tnt")]
    [InlineData("tbs")]
    [InlineData("usa-network")]
    public void MovieChannels_GetAWeekendMatinee_13_to_18(string id)
    {
        var p = CableChannelCatalog.FindById(id)!;
        var matinee = Assert.Single(p.Dayparts!);
        Assert.Equal("Weekend Movie Matinee", matinee.Name);
        Assert.Equal(13, matinee.StartHour);
        Assert.Equal(18, matinee.EndHour);
        Assert.Equal(new[] { "Saturday", "Sunday" }, matinee.DaysOfWeek);
        Assert.Equal("Movie", matinee.ContentType);
    }

    [Fact]
    public void PresetsWithoutADefault_HaveNoDayparts()
    {
        Assert.Null(CableChannelCatalog.FindById("mtv")!.Dayparts);
        Assert.Null(CableChannelCatalog.FindById("discovery")!.Dayparts);
    }

    [Fact]
    public void LocalBroadcast_Defaults_AreSaturdayCartoons_PrimeTime_LateNight()
    {
        var local = DaypartPresets.ForLocal();
        var cartoons = local.Single(d => d.Name == "Saturday Morning Cartoons");
        Assert.Equal((7, 11), (cartoons.StartHour, cartoons.EndHour));
        Assert.Equal(new[] { "Saturday" }, cartoons.DaysOfWeek);
        var prime = local.Single(d => d.Name == "Prime Time");
        Assert.Equal((20, 23), (prime.StartHour, prime.EndHour));
        var late = local.Single(d => d.Name == "Late Night");
        Assert.Equal((23, 2), (late.StartHour, late.EndHour));
        Assert.True(late.WrapsMidnight);
        Assert.All(local, d => Assert.True(d.IsValid));
    }

    [Fact]
    public void EveryDefaultRule_IsValid()
    {
        foreach (var p in CableChannelCatalog.All)
        {
            foreach (var d in p.Dayparts ?? new List<DaypartRule>())
            {
                Assert.True(d.IsValid, p.Id + " " + d.Name);
            }
        }
    }

    [Fact]
    public void ToChannel_CarriesPresetDayparts_AsIndependentCopies()
    {
        var a = CableChannelCatalog.BuildChannels(new[] { "nickelodeon" }, CableNumberingMode.Digital, new string[0])[0];
        var b = CableChannelCatalog.BuildChannels(new[] { "nickelodeon" }, CableNumberingMode.Digital, new string[0])[0];
        Assert.True(a.HasDayparts);
        Assert.NotSame(a.Dayparts, b.Dayparts);
        a.Dayparts![0].Name = "Changed";
        Assert.NotEqual("Changed", b.Dayparts![0].Name);
        Assert.True(a.EnableBumpers && a.EnableIdents);
    }

    [Fact]
    public void ApplyDefaults_FillsOnlyChannelsWithoutDayparts_ByTier()
    {
        var channels = VirtualChannelStore.Parse(V12Json);
        channels.Add(new VirtualChannelDefinition { Id = "nickelodeon", Number = "33", Name = "Nick", Tier = "cable" });

        var changed = DaypartPresets.ApplyDefaults(channels, false);

        Assert.Equal(new[] { "wcbs-2", "nickelodeon" }, changed);
        Assert.True(channels[0].HasDayparts);     // local
        Assert.Null(channels[1].Dayparts);        // MTV has no default
        Assert.Null(channels[2].Dayparts);        // custom channel
        Assert.True(channels[3].HasDayparts);
        Assert.Empty(DaypartPresets.ApplyDefaults(channels, false));   // second run changes nothing
    }

    [Fact]
    public void ApplyDefaults_KeepsEditedDayparts_UnlessOverwrite()
    {
        var local = new VirtualChannelDefinition { Id = "wnbc", Number = "4", Name = "WNBC", Tier = "local", Dayparts = new List<DaypartRule> { new DaypartRule { Name = "Mine", StartHour = 1, EndHour = 2 } } };

        Assert.Empty(DaypartPresets.ApplyDefaults(new[] { local }, false));
        Assert.Equal("Mine", local.Dayparts![0].Name);

        Assert.Equal(new[] { "wnbc" }, DaypartPresets.ApplyDefaults(new[] { local }, true));
        Assert.Equal(3, local.Dayparts.Count);
    }

    [Fact]
    public void ReApplyingCablePresets_KeepsTheUsersBumperSwitchesAndEditedDayparts()
    {
        var existing = CableChannelCatalog.BuildChannels(new[] { "nickelodeon", "tnt" }, CableNumberingMode.Digital, new string[0]);
        existing[0].EnableBumpers = false;
        existing[0].EnableIdents = false;
        existing[0].Dayparts = new List<DaypartRule> { new DaypartRule { Name = "Mine", StartHour = 6, EndHour = 9 } };
        existing[0].SignOffStartHour = 3;
        existing[0].SignOffEndHour = 5;
        existing[1].Dayparts = null;   // a v1.2 channel: no dayparts yet

        var result = CableChannelCatalog.Apply(existing, new[] { "nickelodeon", "tnt" }, CableNumberingMode.Digital, new string[0], null, false);

        var nick = result.Channels.Single(c => c.Id == "nickelodeon");
        Assert.False(nick.EnableBumpers);
        Assert.False(nick.EnableIdents);
        Assert.Equal("Mine", Assert.Single(nick.Dayparts!).Name);
        Assert.Equal(3, nick.SignOffStartHour);
        var tnt = result.Channels.Single(c => c.Id == "tnt");
        Assert.Equal("Weekend Movie Matinee", Assert.Single(tnt.Dayparts!).Name);   // new default arrives for a channel without dayparts
        Assert.True(tnt.EnableBumpers);
    }

    [Fact]
    public void Summarize_ListsOneLinePerBlock()
    {
        var lines = DaypartPresets.Summarize(CableChannelCatalog.FindById("nickelodeon")!.Dayparts);
        Assert.Equal(2, lines.Count);
        Assert.Contains("Nick at Nite: Every day 21:00-05:00", lines);
        Assert.Empty(DaypartPresets.Summarize(null));
        Assert.Contains("invalid", DaypartPresets.Summarize(new[] { new DaypartRule { Name = "bad", StartHour = 3, EndHour = 3 } })[0]);
    }

    [Fact]
    public void CombinedChannel_CarriesDaypartFields()
    {
        var c = new CombinedChannel { Number = "2", Name = "WCBS", IsWbrbVirtual = true, HasDayparts = true, ActiveDaypart = "Prime Time", TvgId = "rightback.wcbs", ChannelId = "wcbs" };
        var result = CombinedLineupBuilder.Build(new[] { c }, new CombinedSourceInput[0]);
        var copy = result.Channels.Single();
        Assert.True(copy.HasDayparts);
        Assert.Equal("Prime Time", copy.ActiveDaypart);
    }
}
