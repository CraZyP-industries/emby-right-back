using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class V150HolidayTests
{
    private static HolidayOverrideRule Rule(string name, int sm, int sd, int em, int ed, int priority = 0, params string[] keywords)
        => new HolidayOverrideRule
        {
            Name = name, StartMonth = sm, StartDay = sd, EndMonth = em, EndDay = ed, Priority = priority,
            TagKeywords = keywords.ToList(), ProgramKeywords = keywords.ToList(), FillerKeywords = keywords.ToList()
        };

    private static DateTimeOffset Local(int y, int m, int d, int h = 12) => new DateTimeOffset(y, m, d, h, 0, 0, TimeSpan.FromHours(-5));

    [Theory]
    [InlineData(12, 23, false)]
    [InlineData(12, 24, true)]
    [InlineData(12, 31, true)]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, true)]
    [InlineData(1, 3, false)]
    [InlineData(6, 15, false)]
    public void YearWrappingRange_DecTwentyFourToJanTwo(int month, int day, bool expected)
    {
        var rule = Rule("Holidays", 12, 24, 1, 2);
        Assert.True(rule.WrapsYear);
        Assert.Equal(expected, SeasonalOverrideMatcher.Matches(rule, month, day));
    }

    [Fact]
    public void YearWrappingRange_DecFifteenToJanOne()
    {
        var rule = Rule("Long", 12, 15, 1, 1);
        Assert.True(SeasonalOverrideMatcher.Matches(rule, Local(2026, 12, 15)));
        Assert.True(SeasonalOverrideMatcher.Matches(rule, Local(2027, 1, 1)));
        Assert.False(SeasonalOverrideMatcher.Matches(rule, Local(2027, 1, 2)));
        Assert.False(SeasonalOverrideMatcher.Matches(rule, Local(2026, 12, 14)));
    }

    [Theory]
    [InlineData(10, 24, false)]
    [InlineData(10, 25, true)]
    [InlineData(10, 31, true)]
    [InlineData(11, 1, false)]
    public void PlainRange_HalloweenIsInclusiveOnBothEnds(int month, int day, bool expected)
    {
        Assert.False(Rule("Halloween", 10, 25, 10, 31).WrapsYear);
        Assert.Equal(expected, SeasonalOverrideMatcher.Matches(Rule("Halloween", 10, 25, 10, 31), month, day));
    }

    [Fact]
    public void SingleDayRange_AndDisabledOrInvalidRulesNeverMatchWrongly()
    {
        var july4 = Rule("July 4", 7, 4, 7, 4);
        Assert.True(SeasonalOverrideMatcher.Matches(july4, 7, 4));
        Assert.False(SeasonalOverrideMatcher.Matches(july4, 7, 5));
        july4.Enabled = false;
        Assert.False(SeasonalOverrideMatcher.Matches(july4, 7, 4));
        Assert.False(SeasonalOverrideMatcher.Matches(Rule("Bad", 13, 1, 13, 5), 13, 2));
        Assert.False(Rule("Bad", 4, 31, 5, 2).IsValid);
        Assert.False(Rule("Bad", 2, 30, 3, 2).IsValid);
        Assert.False(Rule("Bad", 0, 1, 1, 1).IsValid);
    }

    [Fact]
    public void LeapDay_FebTwentyNine_IsHandledInLeapAndNonLeapYears()
    {
        var around = Rule("Around leap day", 2, 28, 3, 2);
        Assert.True(SeasonalOverrideMatcher.Matches(around, Local(2028, 2, 29)));          // 2028 is a leap year
        Assert.True(SeasonalOverrideMatcher.Matches(around, Local(2027, 2, 28)));
        Assert.True(SeasonalOverrideMatcher.Matches(around, Local(2027, 3, 1)));           // no Feb 29 in 2027: Feb 28 runs straight into Mar 1
        Assert.False(SeasonalOverrideMatcher.Matches(around, Local(2027, 3, 3)));

        var leapOnly = Rule("Leap Day", 2, 29, 2, 29);
        Assert.True(leapOnly.IsValid);
        Assert.True(SeasonalOverrideMatcher.Matches(leapOnly, Local(2028, 2, 29)));
        Assert.False(SeasonalOverrideMatcher.Matches(leapOnly, Local(2027, 2, 28)));        // never matches in a non-leap year
        Assert.False(SeasonalOverrideMatcher.Matches(leapOnly, Local(2027, 3, 1)));

        // A range that ENDS on Feb 29 covers through Feb 28 in a common year; one that STARTS there begins on Mar 1.
        var endsOnLeap = Rule("Ends", 2, 20, 2, 29);
        Assert.True(SeasonalOverrideMatcher.Matches(endsOnLeap, Local(2027, 2, 28)));
        Assert.False(SeasonalOverrideMatcher.Matches(endsOnLeap, Local(2027, 3, 1)));
        var startsOnLeap = Rule("Starts", 2, 29, 3, 5);
        Assert.False(SeasonalOverrideMatcher.Matches(startsOnLeap, Local(2027, 2, 28)));
        Assert.True(SeasonalOverrideMatcher.Matches(startsOnLeap, Local(2027, 3, 1)));
        Assert.True(SeasonalOverrideMatcher.Matches(startsOnLeap, Local(2028, 2, 29)));
    }

    [Fact]
    public void Resolve_HigherPriorityWins()
    {
        var christmas = Rule("Christmas", 12, 15, 12, 26, 5);
        var newYear = Rule("New Year's", 12, 24, 1, 2, 10);
        var rules = new[] { christmas, newYear };
        Assert.Same(christmas, SeasonalOverrideMatcher.Resolve(rules, Local(2026, 12, 20)));
        Assert.Same(newYear, SeasonalOverrideMatcher.Resolve(rules, Local(2026, 12, 25)));      // both on: priority 10 beats 5
        Assert.Same(newYear, SeasonalOverrideMatcher.Resolve(rules, Local(2027, 1, 1)));
        Assert.Null(SeasonalOverrideMatcher.Resolve(rules, Local(2027, 3, 1)));
    }

    [Fact]
    public void Resolve_PriorityTie_PrefersTheNarrowerRange_ThenChannelOverGlobal_ThenFirstListed()
    {
        var wide = Rule("December", 12, 1, 12, 31, 1);
        var narrow = Rule("Christmas Eve Week", 12, 20, 12, 26, 1);
        Assert.Same(narrow, SeasonalOverrideMatcher.Resolve(new[] { wide, narrow }, Local(2026, 12, 22)));
        Assert.Same(narrow, SeasonalOverrideMatcher.Resolve(new[] { narrow, wide }, Local(2026, 12, 22)));
        Assert.Same(wide, SeasonalOverrideMatcher.Resolve(new[] { narrow, wide }, Local(2026, 12, 10)));

        var a = Rule("A", 12, 20, 12, 26, 3);
        var b = Rule("B", 12, 20, 12, 26, 3);
        Assert.Same(a, SeasonalOverrideMatcher.Resolve(new[] { a, b }, Local(2026, 12, 22)));        // same priority and span: first listed
        Assert.Same(b, SeasonalOverrideMatcher.Resolve(new[] { b, a }, Local(2026, 12, 22)));

        var channelRule = Rule("Channel Xmas", 12, 20, 12, 26, 3);
        var globalRule = Rule("Global Xmas", 12, 20, 12, 26, 3);
        Assert.Same(channelRule, SeasonalOverrideMatcher.Resolve(new[] { channelRule }, new[] { globalRule }, Local(2026, 12, 22)));
    }

    [Fact]
    public void Resolve_ChannelCanTurnHolidaysOff()
    {
        var channel = Channel();
        var global = new[] { Rule("Christmas", 12, 15, 12, 26) };
        Assert.NotNull(SeasonalOverrideMatcher.Resolve(channel, global, Local(2026, 12, 20)));
        channel.UseHolidayOverrides = false;
        Assert.Null(SeasonalOverrideMatcher.Resolve(channel, global, Local(2026, 12, 20)));
        Assert.False(SeasonalOverrideMatcher.HasAnyRules(channel, global));
        channel.UseHolidayOverrides = null;
        channel.HolidayOverrides = new List<HolidayOverrideRule> { Rule("Only Here", 10, 1, 10, 3) };
        Assert.Equal("Only Here", SeasonalOverrideMatcher.Resolve(channel, null, Local(2026, 10, 2))!.Name);
    }

    [Fact]
    public void Scheduler_ReadsTheHolidayOnTheLocalClock_NotUtc()
    {
        var options = new SchedulerOptions { GlobalHolidayOverrides = new List<HolidayOverrideRule> { Rule("New Year's", 12, 31, 1, 2) } };
        var scheduler = Scheduler(null, options);
        var channel = Channel();
        // Jan 3 02:00 UTC is still Jan 2, 21:00 in the schedule zone: the rule is still on.
        Assert.Equal("New Year's", scheduler.ResolveHoliday(channel, new DateTime(2027, 1, 3, 2, 0, 0, DateTimeKind.Utc))!.Name);
        // Jan 3 06:00 UTC is Jan 3, 01:00 local: over.
        Assert.Null(scheduler.ResolveHoliday(channel, new DateTime(2027, 1, 3, 6, 0, 0, DateTimeKind.Utc)));
        // Dec 31 03:00 UTC is Dec 30, 22:00 local: not started yet.
        Assert.Null(scheduler.ResolveHoliday(channel, new DateTime(2026, 12, 31, 3, 0, 0, DateTimeKind.Utc)));
    }

    private static LiveTvContentItem Tagged(string id, string series, int ep, params string[] tags)
    {
        var e = Ep(id, series, 1, ep);
        e.Tags = tags.ToList();
        return e;
    }

    [Fact]
    public void SelectPool_MatchesTagsTitlesAndGenres_AndFallsBackWhenNothingMatches()
    {
        var rule = Rule("Halloween", 10, 25, 10, 31, 0, "halloween", "spooky");
        var tagged = Tagged("t", "Show", 1, "Halloween");
        var seriesTag = Ep("s", "Show", 1, 2); seriesTag.SeriesTags = new List<string> { "SPOOKY season" };
        var titled = Ep("ti", "The Spooky House", 1, 3);
        var genre = Ep("g", "Show", 1, 4); genre.Genres = new List<string> { "Halloween Special" };
        var plain = Ep("p", "Show", 1, 5);

        var result = SeasonalOverrideMatcher.SelectPool(rule, new[] { tagged, seriesTag, titled, genre, plain });
        Assert.False(result.FellBack);
        Assert.Equal(4, result.MatchedCount);
        Assert.DoesNotContain(plain, result.Items);

        var nothing = SeasonalOverrideMatcher.SelectPool(rule, new[] { plain, Ep("q", "Other", 1, 1) });
        Assert.True(nothing.FellBack);
        Assert.Equal(2, nothing.Items.Count);

        // A rule without program keywords changes the pool not at all.
        var noKeywords = SeasonalOverrideMatcher.SelectPool(new HolidayOverrideRule { Name = "Plain", StartMonth = 1, StartDay = 1, EndMonth = 1, EndDay = 2 }, new[] { plain });
        Assert.Single(noKeywords.Items);
    }

    private static List<LiveTvContentItem> HolidayLibrary(bool withChristmas)
    {
        var list = new List<LiveTvContentItem>();
        for (int i = 1; i <= 20; i++) list.Add(Ep("n" + i, "Regular Show", 1, i));
        if (withChristmas)
        {
            for (int i = 1; i <= 6; i++) list.Add(Tagged("x" + i, "Holiday Hour", i, "Christmas"));
        }
        return list;
    }

    private static SchedulerOptions Christmas() => new SchedulerOptions
    {
        FillerCooldownCount = 0,
        GlobalHolidayOverrides = new List<HolidayOverrideRule> { Rule("Christmas", 12, 15, 12, 26, 10, "christmas") }
    };

    [Fact]
    public void Scheduler_PlaysHolidayMediaWhileTheRuleIsOn_AndNormalProgrammingAfterwards()
    {
        var scheduler = Scheduler(null, Christmas());
        var channel = Channel();
        var items = HolidayLibrary(true);

        // 2026-12-19 00:00 UTC through the next 24 hours is Dec 18-19 local: Christmas week.
        var on = scheduler.BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(24));
        Assert.NotEmpty(on);
        Assert.All(on, p =>
        {
            Assert.Equal("Christmas", p.ActiveHoliday);
            Assert.True(p.IsHoliday);
            Assert.StartsWith("x", p.ProgramItemId);
        });

        // Dec 28 local: the rule is over.
        var off = scheduler.BuildSchedule(channel, items, new DateTime(2026, 12, 28, 6, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc));
        Assert.All(off, p => Assert.Null(p.ActiveHoliday));
        Assert.Contains(off, p => p.ProgramItemId.StartsWith("n"));
    }

    [Fact]
    public void Scheduler_SwitchesAtLocalMidnight_OnTheLastDayOfTheRange()
    {
        var scheduler = Scheduler(null, Christmas());
        var from = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);          // Dec 26, 19:00 local
        var schedule = scheduler.BuildSchedule(Channel(), HolidayLibrary(true), from, from.AddHours(12));
        foreach (var p in schedule)
        {
            var local = scheduler.ToLocal(p.StartUtc);
            bool shouldBeOn = local.Month == 12 && local.Day <= 26;
            Assert.Equal(shouldBeOn, p.IsHoliday);
            if (shouldBeOn) Assert.StartsWith("x", p.ProgramItemId);      // after the range the holiday episodes are ordinary library items again
        }
        Assert.Contains(schedule, p => p.IsHoliday);
        Assert.Contains(schedule, p => !p.IsHoliday);
    }

    [Fact]
    public void Scheduler_FallsBackToTheNormalPool_WhenThereIsNoHolidayMedia()
    {
        var scheduler = Scheduler(null, Christmas());
        var schedule = scheduler.BuildSchedule(Channel(), HolidayLibrary(false), DayStartUtc, DayStartUtc.AddHours(12));
        Assert.True(schedule.Count > 10);
        Assert.All(schedule, p => Assert.StartsWith("n", p.ProgramItemId));
        Assert.All(schedule, p => Assert.Equal("Christmas", p.ActiveHoliday));     // the rule is on; there was just nothing to prioritise
    }

    [Fact]
    public void Scheduler_HolidayWorksInsideADaypartPool_AndFallsBackThere_Too()
    {
        var channel = Channel("dp");
        channel.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "All Day", StartHour = 0, EndHour = 24, IncludeGenres = new List<string> { "Comedy" } } };
        var items = new List<LiveTvContentItem>();
        for (int i = 1; i <= 8; i++) { var e = Ep("c" + i, "Comedy " + i, 1, i); e.Genres = new List<string> { "Comedy" }; items.Add(e); }
        var xmasComedy = Ep("xc", "Xmas Comedy", 1, 1); xmasComedy.Genres = new List<string> { "Comedy" }; xmasComedy.Tags = new List<string> { "Christmas" }; items.Add(xmasComedy);
        var xmasDrama = Ep("xd", "Xmas Drama", 1, 1); xmasDrama.Genres = new List<string> { "Drama" }; xmasDrama.Tags = new List<string> { "Christmas" }; items.Add(xmasDrama);

        var schedule = Scheduler(null, Christmas()).BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(6));
        Assert.All(schedule, p => Assert.Equal("xc", p.ProgramItemId));            // only the Christmas comedy; the drama is not in the block's pool
    }

    [Fact]
    public void Scheduler_PerChannelRules_AndTheChannelSwitchWork()
    {
        var scheduler = Scheduler(null, new SchedulerOptions());                     // no global rules
        var channel = Channel();
        var items = HolidayLibrary(true);
        Assert.False(scheduler.HasHolidayOverrides(channel));
        Assert.All(scheduler.BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(6)), p => Assert.Null(p.ActiveHoliday));

        channel.HolidayOverrides = new List<HolidayOverrideRule> { Rule("Channel Christmas", 12, 15, 12, 26, 0, "christmas") };
        Assert.True(scheduler.HasHolidayOverrides(channel));
        Assert.All(scheduler.BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(6)), p => Assert.Equal("Channel Christmas", p.ActiveHoliday));

        channel.UseHolidayOverrides = false;
        Assert.False(scheduler.HasHolidayOverrides(channel));
        Assert.All(scheduler.BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(6)), p => Assert.Null(p.ActiveHoliday));

        // The global master switch.
        var off = Christmas();
        off.HolidayOverridesEnabled = false;
        Assert.All(Scheduler(null, off).BuildSchedule(Channel(), items, DayStartUtc, DayStartUtc.AddHours(6)), p => Assert.Null(p.ActiveHoliday));
    }

    [Fact]
    public void Scheduler_SeasonalCommercialsPlayWhileTheHolidayIsOn()
    {
        var clips = new List<FillerClip>();
        for (int i = 1; i <= 4; i++) clips.Add(new FillerClip { ItemId = "x" + i, Name = "Christmas Spot " + i, FilePath = "/f/christmas" + i + ".mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 });
        for (int i = 1; i <= 12; i++) clips.Add(new FillerClip { ItemId = "n" + i, Name = "Regular Spot " + i, FilePath = "/f/regular" + i + ".mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 });
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(clips);

        var options = Christmas();
        var items = new[] { Ep("e1", "Show", 1, 1, "Ep", 1320, 440, 880) };
        var channel = Channel();
        var on = Scheduler(VirtualChannelScheduler.FromPlanner(idx), options).BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(6));
        var onSpots = on.SelectMany(p => p.Segments).Where(s => s.Kind == SegmentKind.Filler).ToList();
        Assert.NotEmpty(onSpots);
        Assert.All(onSpots, s => Assert.StartsWith("x", s.ItemId));

        var from = new DateTime(2026, 12, 28, 6, 0, 0, DateTimeKind.Utc);
        var off = Scheduler(VirtualChannelScheduler.FromPlanner(idx), options).BuildSchedule(channel, items, from, from.AddHours(6));
        var offSpots = off.SelectMany(p => p.Segments).Where(s => s.Kind == SegmentKind.Filler).ToList();
        Assert.Contains(offSpots, s => s.ItemId!.StartsWith("n"));
    }

    [Fact]
    public void Scheduler_SeasonalFillerFallsBack_WhenTheLibraryHasNoHolidayClips()
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(Enumerable.Range(1, 8).Select(i => new FillerClip { ItemId = "n" + i, Name = "Regular Spot " + i, FilePath = "/f/r" + i + ".mp4", Type = FillerClipType.Commercial, DurationSeconds = 30 }));
        var items = new[] { Ep("e1", "Show", 1, 1, "Ep", 1320, 660) };
        var on = Scheduler(VirtualChannelScheduler.FromPlanner(idx), Christmas()).BuildSchedule(Channel(), items, DayStartUtc, DayStartUtc.AddHours(3));
        Assert.Contains(on, p => p.Segments.Any(s => s.Kind == SegmentKind.Filler));
    }

    [Fact]
    public void Presets_AreTheFiveClassicBroadcastSeasons()
    {
        var presets = HolidayPresets.Classic();
        Assert.Equal(new[] { "Halloween", "Thanksgiving", "Christmas", "New Year's", "Fourth of July" }, presets.Select(p => p.Name).ToArray());
        Assert.All(presets, p => { Assert.True(p.IsValid); Assert.True(p.Enabled); Assert.True(p.HasKeywords); Assert.True(p.HasFillerKeywords); });
        var byName = presets.ToDictionary(p => p.Name!);
        Assert.Equal((10, 25, 10, 31), (byName["Halloween"].StartMonth, byName["Halloween"].StartDay, byName["Halloween"].EndMonth, byName["Halloween"].EndDay));
        Assert.Equal((11, 20, 11, 30), (byName["Thanksgiving"].StartMonth, byName["Thanksgiving"].StartDay, byName["Thanksgiving"].EndMonth, byName["Thanksgiving"].EndDay));
        Assert.Equal((12, 15, 12, 26), (byName["Christmas"].StartMonth, byName["Christmas"].StartDay, byName["Christmas"].EndMonth, byName["Christmas"].EndDay));
        Assert.Equal((12, 31, 1, 2), (byName["New Year's"].StartMonth, byName["New Year's"].StartDay, byName["New Year's"].EndMonth, byName["New Year's"].EndDay));
        Assert.Equal((7, 1, 7, 4), (byName["Fourth of July"].StartMonth, byName["Fourth of July"].StartDay, byName["Fourth of July"].EndMonth, byName["Fourth of July"].EndDay));
        Assert.True(byName["New Year's"].WrapsYear);
        // New Year's outranks Christmas where they would touch (Dec 31 is only New Year's, and a shared day goes to the higher priority).
        Assert.True(byName["New Year's"].Priority > byName["Christmas"].Priority);
    }

    [Fact]
    public void ApplyDefaults_AddsMissingPresets_KeepsUserEdits_AndOverwriteReplaces()
    {
        var rules = new List<HolidayOverrideRule>();
        Assert.Equal(5, HolidayPresets.ApplyDefaults(rules, false).Count);
        Assert.Equal(5, rules.Count);
        Assert.Empty(HolidayPresets.ApplyDefaults(rules, false));                 // second run adds nothing

        rules.Single(r => r.Name == "Christmas").EndDay = 31;                     // the user stretched Christmas
        rules.Add(Rule("My Birthday", 3, 3, 3, 3));
        Assert.Empty(HolidayPresets.ApplyDefaults(rules, false));
        Assert.Equal(31, rules.Single(r => r.Name == "Christmas").EndDay);

        var replaced = HolidayPresets.ApplyDefaults(rules, true);
        Assert.Equal(5, replaced.Count);
        Assert.Equal(26, rules.Single(r => r.Name == "Christmas").EndDay);
        Assert.Contains(rules, r => r.Name == "My Birthday");                     // custom rules are never touched
        Assert.Equal(6, rules.Count);
        Assert.Empty(HolidayPresets.ApplyDefaults(null!, false));
    }

    [Fact]
    public void RulesRoundTripThroughJson_AndMissingEnabledMeansOn()
    {
        var rules = HolidayPresets.Classic();
        var again = HolidayOverrideStore.Parse(HolidayOverrideStore.ToJson(rules));
        Assert.Equal(rules.Select(r => r.Name), again.Select(r => r.Name));
        Assert.Equal(rules[3].TagKeywords, again[3].TagKeywords);
        Assert.Equal(rules[3].Priority, again[3].Priority);

        var hand = HolidayOverrideStore.Parse("[{\"name\":\"Mine\",\"startMonth\":12,\"startDay\":24,\"endMonth\":1,\"endDay\":2,\"programKeywords\":[\"xmas\"]}]");
        Assert.Single(hand);
        Assert.True(hand[0].Enabled);
        Assert.True(hand[0].WrapsYear);
        Assert.True(SeasonalOverrideMatcher.Matches(hand[0], 12, 30));

        Assert.Empty(HolidayOverrideStore.Parse("not json"));
        Assert.Empty(HolidayOverrideStore.Parse(""));
        Assert.Empty(HolidayOverrideStore.Parse(null!));
        Assert.False(HolidayOverrideStore.Parse("[{\"name\":\"Off\",\"startMonth\":1,\"startDay\":1,\"endMonth\":1,\"endDay\":2,\"enabled\":false}]")[0].Enabled);
    }
}
