using System.Runtime.Serialization.Json;

using RightBack.Core.LiveTv;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class V150MetadataTests
{
    private static string Guide(VirtualChannelDefinition channel, List<BroadcastProgram> schedule)
        => XmltvGuideBuilder.Build(new[] { channel }, new Dictionary<string, List<BroadcastProgram>> { { channel.Id!, schedule } });

    [Fact]
    public void Xmltv_MarathonAndMultiPart_AreInTheDescriptionAndCategories_WithTheOverviewKept()
    {
        var channel = Channel("sit");
        channel.MarathonBlockSize = 2;
        var items = new[]
        {
            Ep("a1", "Sitcom", 1, 1, "The Move (Part 1)"), Ep("a2", "Sitcom", 1, 2, "The Move (Part 2)"),
            Ep("a3", "Sitcom", 1, 3, "Lunch"), Ep("a4", "Sitcom", 1, 4, "Dinner")
        };
        var schedule = Scheduler().BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(4));
        var xml = Guide(channel, schedule);
        Assert.Contains("Part 1 of 2", xml);
        Assert.Contains("Part 2 of 2", xml);
        Assert.Contains("<category lang=\"en\">Multi-Part Episode</category>", xml);
        Assert.Contains("<category lang=\"en\">Marathon</category>", xml);
        Assert.Contains("About a1", xml);                                  // the overview is still there
        Assert.Contains("<title lang=\"en\">Sitcom</title>", xml);         // titles are untouched
    }

    [Fact]
    public void Xmltv_Holiday_AddsTheNameAndHolidayCategories()
    {
        var channel = Channel("xm");
        var options = new SchedulerOptions { GlobalHolidayOverrides = HolidayPresets.Classic() };
        var items = new[] { Ep("e1", "Show", 1, 1) };
        var schedule = Scheduler(null, options).BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(2));    // Dec 18-19 local: Christmas
        var xml = Guide(channel, schedule);
        Assert.Contains("[Christmas]", xml);
        Assert.Contains("<category lang=\"en\">Christmas</category>", xml);
        Assert.Contains("<category lang=\"en\">Holiday</category>", xml);
    }

    [Fact]
    public void Xmltv_OrdinaryPrograms_KeepTheirV14Output_WithNoExtraCategoriesOrTags()
    {
        var channel = Channel("plain");
        var schedule = Scheduler().BuildSchedule(channel, new[] { Ep("e1", "Show", 1, 1), Ep("e2", "Show", 1, 2) }, DayStartUtc, DayStartUtc.AddHours(2));
        var xml = Guide(channel, schedule);
        Assert.DoesNotContain("<category", xml);
        Assert.DoesNotContain("Marathon", xml);
        Assert.DoesNotContain("Holiday", xml);
        Assert.DoesNotContain("Part ", xml);
        Assert.All(schedule, p => { Assert.False(p.IsMarathon); Assert.False(p.IsMultiPart); Assert.False(p.IsHoliday); Assert.Equal(0, p.PadSeconds); Assert.Null(p.MarathonLabel); Assert.Null(p.MultiPartLabel); });
    }

    [Fact]
    public void BroadcastProgram_Labels_AreHumanReadable()
    {
        var channel = Channel("lab");
        channel.MarathonBlockSize = 3;
        var items = Enumerable.Range(1, 9).Select(i => Ep("e" + i, "Show", 1, i, "Story " + i)).ToList();
        var schedule = Scheduler().BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(4));
        var first = schedule[0];
        Assert.True(first.IsMarathon);
        Assert.Equal("Marathon " + first.MarathonIndex + " of 3", first.MarathonLabel);
        Assert.Equal(3, first.MarathonSize);
    }

    [Fact]
    public void ChannelJson_WithoutTheNewFields_StillLoads_AndSavesWithoutThem()
    {
        var old = "[{\"id\":\"classic-tv\",\"name\":\"Classic TV\",\"number\":\"101\",\"contentType\":\"Episode\"}]";
        var channels = VirtualChannelStore.Parse(old);
        var ch = channels.Single(c => c.Id == "classic-tv");
        Assert.Null(ch.MarathonBlockSize);
        Assert.Null(ch.ClockAlignMinutes);
        Assert.Null(ch.FillerCooldownCount);
        Assert.Null(ch.UnscannedFallbackBreakIntervalMinutes);
        Assert.Null(ch.HolidayOverrides);
        Assert.Null(ch.UseHolidayOverrides);
        Assert.Equal(1, new SchedulerOptions().ResolveMarathonBlockSize(ch, null));

        var serializer = new DataContractJsonSerializer(typeof(List<VirtualChannelDefinition>));
        using var ms = new MemoryStream();
        serializer.WriteObject(ms, channels);
        var json = System.Text.Encoding.UTF8.GetString(ms.ToArray());
        Assert.DoesNotContain("marathonBlockSize", json);
        Assert.DoesNotContain("clockAlignMinutes", json);
        Assert.DoesNotContain("holidayOverrides", json);
        Assert.DoesNotContain("useHolidayOverrides", json);
        Assert.DoesNotContain("fillerCooldownCount", json);
    }

    [Fact]
    public void ChannelJson_NewFields_RoundTrip()
    {
        var json = "[{\"id\":\"x\",\"name\":\"X\",\"number\":\"150\",\"marathonBlockSize\":3,\"clockAlignMinutes\":30,\"fillerCooldownCount\":7,"
            + "\"unscannedFallbackBreakIntervalMinutes\":10,\"useHolidayOverrides\":false,"
            + "\"holidayOverrides\":[{\"name\":\"Mine\",\"startMonth\":12,\"startDay\":24,\"endMonth\":1,\"endDay\":2,\"tagKeywords\":[\"xmas\"],\"priority\":4}],"
            + "\"dayparts\":[{\"name\":\"Morning\",\"startHour\":6,\"endHour\":12,\"marathonBlockSize\":4}]}]";
        var ch = VirtualChannelStore.Parse(json).Single(c => c.Id == "x");
        Assert.Equal(3, ch.MarathonBlockSize);
        Assert.Equal(30, ch.ClockAlignMinutes);
        Assert.Equal(7, ch.FillerCooldownCount);
        Assert.Equal(10, ch.UnscannedFallbackBreakIntervalMinutes);
        Assert.False(ch.UseHolidayOverrides);
        Assert.Equal(4, ch.Dayparts![0].MarathonBlockSize);
        var rule = Assert.Single(ch.HolidayOverrides!);
        Assert.Equal("Mine", rule.Name);
        Assert.True(rule.Enabled);
        Assert.True(rule.WrapsYear);
        Assert.Equal(4, rule.Priority);
        Assert.Equal(3, ch.EpisodesPerBlock);

        var serializer = new DataContractJsonSerializer(typeof(List<VirtualChannelDefinition>));
        using var ms = new MemoryStream();
        serializer.WriteObject(ms, new List<VirtualChannelDefinition> { ch });
        var back = VirtualChannelStore.Parse(System.Text.Encoding.UTF8.GetString(ms.ToArray())).Single(c => c.Id == "x");
        Assert.Equal(3, back.MarathonBlockSize);
        Assert.Equal("Mine", back.HolidayOverrides![0].Name);
        Assert.False(back.UseHolidayOverrides);
    }

    [Fact]
    public void Options_ResolveFromDaypartThenChannelThenGlobal_AndAreClamped()
    {
        var channel = Channel();
        var rule = new DaypartRule { Name = "Block", StartHour = 0, EndHour = 24 };
        var options = new SchedulerOptions { MarathonBlockSize = 2 };
        Assert.Equal(2, options.ResolveMarathonBlockSize(channel, null));
        channel.MarathonBlockSize = 3;
        Assert.Equal(3, options.ResolveMarathonBlockSize(channel, null));
        rule.MarathonBlockSize = 5;
        Assert.Equal(5, options.ResolveMarathonBlockSize(channel, rule));
        rule.MarathonBlockSize = 99;
        Assert.Equal(6, options.ResolveMarathonBlockSize(channel, rule));
        rule.MarathonBlockSize = -4;
        Assert.Equal(3, options.ResolveMarathonBlockSize(channel, rule));   // a non-positive value means "not set": the channel value applies
        Assert.Equal(1, new SchedulerOptions { MarathonBlockSize = 0 }.ResolveMarathonBlockSize(Channel(), null));

        Assert.Equal(0, new SchedulerOptions().ResolveClockAlignMinutes(Channel()));
        Assert.Equal(15, new SchedulerOptions { ClockAlignMinutes = 15 }.ResolveClockAlignMinutes(Channel()));
        var c2 = Channel(); c2.ClockAlignMinutes = 30;
        Assert.Equal(30, new SchedulerOptions { ClockAlignMinutes = 15 }.ResolveClockAlignMinutes(c2));
        c2.ClockAlignMinutes = 20;                                              // snaps to the nearest supported grid
        Assert.Equal(15, new SchedulerOptions { ClockAlignMinutes = 30 }.ResolveClockAlignMinutes(c2));
        c2.ClockAlignMinutes = 0;                                               // an explicit 0 turns it off for this channel
        Assert.Equal(0, new SchedulerOptions { ClockAlignMinutes = 30 }.ResolveClockAlignMinutes(c2));

        Assert.Equal(0, new SchedulerOptions().ResolveFallbackIntervalMinutes(Channel()));
        var c3 = Channel(); c3.UnscannedFallbackBreakIntervalMinutes = 11;
        Assert.Equal(11, new SchedulerOptions().ResolveFallbackIntervalMinutes(c3));
        Assert.Equal(5, new SchedulerOptions { FillerCooldownCount = 5 }.ResolveCooldownCount(Channel()));
        Assert.Equal(0, new SchedulerOptions { FillerCooldownCount = -2 }.ResolveCooldownCount(Channel()));
    }

    [Fact]
    public void Defaults_MatchTheV14Behaviour()
    {
        var o = new SchedulerOptions();
        Assert.Equal(1, o.MarathonBlockSize);
        Assert.Equal(0, o.ClockAlignMinutes);
        Assert.Equal(0, o.UnscannedFallbackBreakIntervalMinutes);
        Assert.True(o.KeepMultiPartEpisodesTogether);
        Assert.True(o.HolidayOverridesEnabled);
        Assert.Empty(o.ActiveGlobalHolidays);
        Assert.Equal(12, o.UnscannedFallbackMinDurationMinutes);
    }

    [Fact]
    public void CombinedLineup_CarriesTheV15Fields_AndDefaultsStayQuiet()
    {
        var virtuals = new[]
        {
            new CombinedChannel { Number = "101", Name = "Xmas", SourceId = "wbrb", TvgId = "rightback.xmas", ChannelId = "xmas", StreamUrl = "http://emby/stream/xmas",
                HasHolidayOverrides = true, ActiveHoliday = "Christmas", MarathonBlockSize = 3, ClockAlignMinutes = 30 },
            new CombinedChannel { Number = "102", Name = "Plain", SourceId = "wbrb", TvgId = "rightback.plain", ChannelId = "plain", StreamUrl = "http://emby/stream/plain" }
        };
        var result = CombinedLineupBuilder.Build(virtuals, new CombinedSourceInput[0]);
        var xmas = result.Channels.First(c => c.ChannelId == "xmas");
        var plain = result.Channels.First(c => c.ChannelId == "plain");
        Assert.True(xmas.HasHolidayOverrides);
        Assert.Equal("Christmas", xmas.ActiveHoliday);
        Assert.Equal(3, xmas.MarathonBlockSize);
        Assert.Equal(30, xmas.ClockAlignMinutes);
        Assert.False(plain.HasHolidayOverrides);
        Assert.Null(plain.ActiveHoliday);
        Assert.Equal(1, plain.MarathonBlockSize);
        Assert.Equal(0, plain.ClockAlignMinutes);
    }

    [Fact]
    public void Scheduler_SameInputsGiveTheSameWholeGuide_WithEveryV15FeatureOn()
    {
        var options = new SchedulerOptions { MarathonBlockSize = 2, ClockAlignMinutes = 30, UnscannedFallbackBreakIntervalMinutes = 10, FillerCooldownCount = 5, GlobalHolidayOverrides = HolidayPresets.Classic() };
        var items = Enumerable.Range(1, 12).Select(i => Ep("e" + i, "Show " + (i % 3), 1, i, "Story " + i, 1320)).ToList();
        string Run()
        {
            var channel = Channel();
            var s = Scheduler(Commercials(30), options).BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(48));
            return string.Join(";", s.Select(p => p.ProgramItemId + "@" + p.StartUtc.Ticks + "+" + p.PadSeconds + p.MarathonLabel + p.ActiveHoliday));
        }
        Assert.Equal(Run(), Run());
        // And a later window re-derives the same programs as a longer window that covers it.
        var channel2 = Channel();
        var wide = Scheduler(Commercials(30), options).BuildSchedule(channel2, items, DayStartUtc, DayStartUtc.AddHours(48));
        var narrow = Scheduler(Commercials(30), options).BuildSchedule(channel2, items, DayStartUtc, DayStartUtc.AddHours(24));
        Assert.True(narrow.Count > 5);
        for (int i = 0; i < narrow.Count - 1; i++)
        {
            Assert.Equal(wide[i].ProgramItemId, narrow[i].ProgramItemId);
            Assert.Equal(wide[i].StartUtc, narrow[i].StartUtc);
        }
    }

    [Fact]
    public void Grouper_IgnoresPlaceholderTitles_AndTitlesSharedByManyEpisodes()
    {
        var tba = Enumerable.Range(1, 3).Select(i => Ep("t" + i, "Show", 1, i, "TBA")).ToList();
        Assert.All(MultiPartGrouper.Group(tba, true), u => Assert.Single(u.Items));
        var many = Enumerable.Range(1, 8).Select(i => Ep("m" + i, "Show", 1, i, "Tonight")).ToList();
        Assert.All(MultiPartGrouper.Group(many, true), u => Assert.Single(u.Items));
        var pair = new[] { Ep("p1", "Show", 1, 1, "The Wedding"), Ep("p2", "Show", 1, 2, "The Wedding") };
        Assert.Single(MultiPartGrouper.Group(pair, true));
    }
}
