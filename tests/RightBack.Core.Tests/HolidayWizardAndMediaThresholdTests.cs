using RightBack.Core.LiveTv;
using RightBack.Core.Onboarding;

namespace RightBack.Core.Tests;

public class HolidayWizardAndMediaThresholdTests
{
    [Theory]
    [InlineData(HolidayChannelGroups.Christian, true)]
    [InlineData(HolidayChannelGroups.American, true)]
    [InlineData(HolidayChannelGroups.ChristianAndAmerican, true)]
    [InlineData(HolidayChannelGroups.Jewish, false)]
    [InlineData(HolidayChannelGroups.Muslim, false)]
    [InlineData(HolidayChannelGroups.Hindu, false)]
    [InlineData(HolidayChannelGroups.Cultural, false)]
    [InlineData(HolidayChannelGroups.Seasonal, false)]
    [InlineData(HolidayChannelGroups.Civic, false)]
    [InlineData(HolidayChannelGroups.PopCulture, false)]
    public void DefaultSelected_IsTrueOnlyForChristianAndAmericanGroups(string group, bool expected)
    {
        Assert.Equal(expected, HolidayChannelGroups.DefaultSelected(group));
    }

    [Fact]
    public void Catalog_PreservesClassicPresetNames_AndAppliesDefaultSelectedRule()
    {
        var classicNames = HolidayPresets.Classic().Select(r => r.Name).ToList();
        Assert.Equal(new[] { "Halloween", "Thanksgiving", "Christmas", "New Year's", "Fourth of July" }, classicNames);

        var catalog = HolidayChannelCatalog.All();
        Assert.Equal(12, catalog.Count);
        Assert.Equal("christmas", catalog.Single(p => p.Id == "christmas").Id);
        Assert.Contains(catalog, p => p.Id == "halloween" && p.Group == HolidayChannelGroups.American);
        Assert.Contains(catalog, p => p.Id == "valentines-day" && p.DefaultSelected);
        Assert.Contains(catalog, p => p.Id == "hanukkah" && !p.DefaultSelected && p.Group == HolidayChannelGroups.Jewish);
        Assert.Contains(catalog, p => p.Id == "dia-de-los-muertos" && !p.DefaultSelected);
        Assert.All(catalog, p => Assert.Equal(HolidayChannelGroups.DefaultSelected(p.Group), p.DefaultSelected));
        Assert.All(catalog.Where(p => p.BuiltIn), p => Assert.True(p.DefaultSelected));
    }

    [Fact]
    public void Wizard_DefaultSelectedDoesNotForceEnableThinHolidayChannels()
    {
        var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
        {
            ZipCode = "12590",
            IncludeClassicCablePresets = false,
            IncludeLocalStations = false,
            LibraryItems = ThinChristmasLibrary()
        });

        var christmas = rec.HolidayChannels.Single(h => h.Id == "christmas");
        Assert.True(christmas.DefaultSelected);
        Assert.False(christmas.MeetsMediaThreshold);
        Assert.False(christmas.Selectable);
        Assert.Contains("Needs more media", christmas.StatusLabel);
        Assert.Contains(rec.RecommendedChannels, c => c.Id == "christmas" && c.Enabled && c.MinimumItemCount == 8 && c.MinimumRuntimeMinutes == 240);

        var created = rec.RecommendedChannels.Single(c => c.Id == "christmas");
        ChannelMediaGate.Apply(created, ChannelMediaGate.Measure(ThinChristmasLibrary()));
        Assert.True(ChannelMediaGate.IsLive(created));
        Assert.True(created.StandbyScreen);
        Assert.Equal(ChannelMediaGate.ReasonNeedsMoreMedia, created.AvailabilityReason);
    }

    [Fact]
    public void Wizard_EmptySelectionAddsNoHolidayChannels_AndPayloadKeepsCatalogMetadata()
    {
        var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
        {
            IncludeClassicCablePresets = false,
            IncludeLocalStations = false,
            SelectedHolidayIds = new List<string>(),
            LibraryItems = FullHolidayLibrary("christmas", 8, 30)
        });

        Assert.Equal(0, rec.HolidayChannelCount);
        Assert.DoesNotContain(rec.RecommendedChannels, c => c.Id == "christmas");
        Assert.Equal(HolidayChannelCatalog.All().Count, rec.HolidayChannels.Count);
        Assert.Contains(rec.HolidayChannels, h => h.Id == "easter" && h.Keywords.Contains("easter"));
        Assert.Empty(rec.SelectedHolidayIds);
    }

    [Fact]
    public void Threshold_KeepsChannelBelowItemOrRuntime_ListedWithAStandbyScreen()
    {
        var channel = GatedChannel();
        ChannelMediaGate.Apply(channel, new ChannelMediaStats { UniqueItemCount = 3, RuntimeMinutes = 90 });
        Assert.True(ChannelMediaGate.IsLive(channel));
        Assert.True(channel.StandbyScreen);

        var m3u = M3uPlaylistBuilder.Build(new[] { channel, LiveChannel() }, "http://emby");
        Assert.Contains("wbrb.holiday-xmas", m3u);
        Assert.Contains("wbrb.classic-tv", m3u);

        var xml = XmltvGuideBuilder.Build(new[] { channel, LiveChannel() }, new Dictionary<string, List<BroadcastProgram>>());
        Assert.Contains("wbrb.holiday-xmas", xml);
        Assert.Contains("wbrb.classic-tv", xml);

        var live = new[] { channel, LiveChannel() }.Where(ChannelMediaGate.IsLive).Select(c => c.Id).ToList();
        Assert.Equal(new[] { "holiday-xmas", "classic-tv" }, live);
    }

    [Fact]
    public void Threshold_HideSetting_HidesChannelBelowMinimum()
    {
        var channel = GatedChannel();
        channel.HideWhenEmpty = true;
        ChannelMediaGate.Apply(channel, new ChannelMediaStats { UniqueItemCount = 3, RuntimeMinutes = 90 });
        Assert.False(ChannelMediaGate.IsLive(channel));
        Assert.DoesNotContain("wbrb.holiday-xmas", M3uPlaylistBuilder.Build(new[] { channel }, "http://emby"));
    }

    [Fact]
    public void Threshold_ReincludesChannelWhenRebuildCrossesMinimums()
    {
        var channel = GatedChannel();
        ChannelMediaGate.Apply(channel, ChannelMediaGate.Measure(ThinChristmasLibrary()));
        Assert.True(ChannelMediaGate.IsLive(channel));
        Assert.True(channel.StandbyScreen);
        Assert.Contains("wbrb.holiday-xmas", M3uPlaylistBuilder.Build(new[] { channel }, "http://emby"));

        ChannelMediaGate.Apply(channel, ChannelMediaGate.Measure(FullHolidayLibrary("christmas special", 8, 30)));
        Assert.True(ChannelMediaGate.IsLive(channel));
        Assert.False(channel.StandbyScreen);
        Assert.Contains("wbrb.holiday-xmas", M3uPlaylistBuilder.Build(new[] { channel }, "http://emby"));
        Assert.Contains("wbrb.holiday-xmas", XmltvGuideBuilder.Build(new[] { channel }, new Dictionary<string, List<BroadcastProgram>>()));
    }

    [Fact]
    public void ManualDisabled_WinsEvenWhenMediaExceedsThresholds()
    {
        var channel = GatedChannel();
        channel.Enabled = false;
        ChannelMediaGate.Apply(channel, ChannelMediaGate.Measure(FullHolidayLibrary("christmas special", 8, 30)));
        Assert.False(channel.Enabled);
        Assert.False(ChannelMediaGate.IsLive(channel));
        Assert.Equal(ChannelMediaGate.ReasonManuallyDisabled, channel.AvailabilityReason);
        Assert.DoesNotContain("holiday-xmas", M3uPlaylistBuilder.Build(new[] { channel }, "http://emby"));
    }

    [Fact]
    public void NullOrZeroThresholds_PreserveExistingEnabledBehavior()
    {
        var plain = LiveChannel();
        Assert.Null(plain.MinimumItemCount);
        Assert.Null(plain.MinimumRuntimeMinutes);
        Assert.True(ChannelMediaGate.IsLive(plain));

        var zero = LiveChannel();
        zero.MinimumItemCount = 0;
        zero.MinimumRuntimeMinutes = 0;
        ChannelMediaGate.Apply(zero, new ChannelMediaStats());
        Assert.True(ChannelMediaGate.IsLive(zero));

        var json = VirtualChannelStore.ToJson(new[] { plain });
        Assert.DoesNotContain("minimumItemCount", json);
        Assert.DoesNotContain("minimumRuntimeMinutes", json);
        var parsed = VirtualChannelStore.Parse("[{\"id\":\"classic-tv\",\"name\":\"Classic TV\",\"number\":\"101\",\"contentType\":\"Episode\"}]");
        Assert.Null(parsed.Single(c => c.Id == "classic-tv").MinimumItemCount);
        Assert.True(parsed.Single(c => c.Id == "classic-tv").Enabled);
    }

    [Fact]
    public void DiaDeLosMuertos_DoesNotMatchGenericZombieTitles()
    {
        var preset = HolidayChannelCatalog.Find("dia-de-los-muertos");
        Assert.False(HolidayChannelCatalog.ItemMatches(preset, Item("z1", "Day of the Dead", 90)));
        Assert.False(HolidayChannelCatalog.ItemMatches(preset, Item("z2", "Dawn of the Dead", 90)));
        Assert.True(HolidayChannelCatalog.ItemMatches(preset, Item("d1", "Día de Muertos Parade", 90)));
        Assert.True(HolidayChannelCatalog.ItemMatches(preset, Item("d2", "Dia de los Muertos", 90)));
    }

    private static VirtualChannelDefinition LiveChannel() => new VirtualChannelDefinition
    {
        Id = "classic-tv",
        Number = "101",
        Name = "WBRB Classic TV",
        ContentType = "Episode",
        Enabled = true
    };

    private static VirtualChannelDefinition GatedChannel() => new VirtualChannelDefinition
    {
        Id = "holiday-xmas",
        Number = "301",
        Name = "Christmas",
        ContentType = "Mixed",
        Enabled = true,
        MinimumItemCount = 8,
        MinimumRuntimeMinutes = 240,
        IncludeKeywords = new List<string> { "christmas" }
    };

    private static List<LiveTvContentItem> ThinChristmasLibrary() => FullHolidayLibrary("christmas special", 3, 20);

    private static List<LiveTvContentItem> FullHolidayLibrary(string titlePrefix, int count, double minutesEach)
    {
        var items = new List<LiveTvContentItem>();
        for (int i = 0; i < count; i++)
        {
            items.Add(Item("c" + i, titlePrefix + " " + i, minutesEach * 60));
        }
        return items;
    }

    private static LiveTvContentItem Item(string id, string title, double seconds) => new LiveTvContentItem
    {
        ItemId = id,
        Title = title,
        DurationSeconds = seconds
    };
}
