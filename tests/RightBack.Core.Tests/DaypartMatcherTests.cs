using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class DaypartMatcherTests
{
    // 2026-12-19 is a Saturday.
    private static DateTimeOffset Local(int day, int hour, int minute = 0)
    {
        return new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(-5));
    }

    private static DateTimeOffset Sat(int h, int m = 0) => Local(19, h, m);
    private static DateTimeOffset Sun(int h, int m = 0) => Local(20, h, m);
    private static DateTimeOffset Mon(int h, int m = 0) => Local(21, h, m);
    private static DateTimeOffset Fri(int h, int m = 0) => Local(18, h, m);

    private static DaypartRule Rule(string name, int start, int end, params string[] days)
    {
        return new DaypartRule { Name = name, StartHour = start, EndHour = end, DaysOfWeek = days.Length == 0 ? null : days.ToList() };
    }

    [Fact]
    public void CalendarAssumption_2026_12_19_IsSaturday()
    {
        Assert.Equal(DayOfWeek.Saturday, Sat(0).DayOfWeek);
    }

    [Fact]
    public void EmptyDays_MeansEveryDay()
    {
        var r = Rule("Prime Time", 20, 23);
        foreach (var d in new[] { Fri(21), Sat(21), Sun(21), Mon(21) })
        {
            Assert.True(DaypartMatcher.Matches(r, d));
        }
        r.DaysOfWeek = new List<string>();
        Assert.True(DaypartMatcher.Matches(r, Mon(21)));
    }

    [Fact]
    public void Weekend_Versus_Weekday()
    {
        var weekend = Rule("Matinee", 13, 18, "Saturday", "Sunday");
        Assert.True(DaypartMatcher.Matches(weekend, Sat(14)));
        Assert.True(DaypartMatcher.Matches(weekend, Sun(14)));
        Assert.False(DaypartMatcher.Matches(weekend, Mon(14)));
        Assert.False(DaypartMatcher.Matches(weekend, Fri(14)));

        var weekdays = Rule("Afternoon Sitcoms", 15, 18, "Weekdays");
        Assert.True(DaypartMatcher.Matches(weekdays, Mon(16)));
        Assert.True(DaypartMatcher.Matches(weekdays, Fri(16)));
        Assert.False(DaypartMatcher.Matches(weekdays, Sat(16)));
    }

    [Fact]
    public void DayNames_AcceptAbbreviationsAndAnyCase()
    {
        var r = Rule("x", 7, 11, "sat", "SUN");
        Assert.True(DaypartMatcher.Matches(r, Sat(8)));
        Assert.True(DaypartMatcher.Matches(r, Sun(8)));
        Assert.False(DaypartMatcher.Matches(r, Mon(8)));
        Assert.True(DaypartMatcher.Matches(Rule("w", 7, 11, "weekend"), Sat(8)));
    }

    [Fact]
    public void UnknownDayNames_NeverMatch()
    {
        var r = Rule("x", 7, 11, "Funday");
        Assert.False(DaypartMatcher.Matches(r, Sat(8)));
        Assert.False(DaypartMatcher.Matches(r, Mon(8)));
    }

    [Fact]
    public void Boundaries_StartInclusive_EndExclusive()
    {
        var r = Rule("Saturday Morning Cartoons", 7, 11, "Saturday");
        Assert.False(DaypartMatcher.Matches(r, Sat(6, 59)));
        Assert.True(DaypartMatcher.Matches(r, Sat(7, 0)));
        Assert.True(DaypartMatcher.Matches(r, Sat(10, 59)));
        Assert.False(DaypartMatcher.Matches(r, Sat(11, 0)));
    }

    [Fact]
    public void OvernightWrap_22_to_4_MatchesBothSidesOfMidnight()
    {
        var r = Rule("Late Night Sci-Fi", 22, 4);
        Assert.True(r.WrapsMidnight);
        Assert.True(DaypartMatcher.Matches(r, Sat(23, 30)));
        Assert.True(DaypartMatcher.Matches(r, Sun(1, 30)));
        Assert.True(DaypartMatcher.Matches(r, Sat(22, 0)));
        Assert.True(DaypartMatcher.Matches(r, Sun(3, 59)));
        Assert.False(DaypartMatcher.Matches(r, Sun(4, 0)));
        Assert.False(DaypartMatcher.Matches(r, Sat(21, 59)));
        Assert.False(DaypartMatcher.Matches(r, Sat(12, 0)));
    }

    [Fact]
    public void OvernightWrap_WithDays_BelongsToTheDayItStartsOn()
    {
        var r = Rule("Saturday Night", 22, 4, "Saturday");
        Assert.True(DaypartMatcher.Matches(r, Sat(23, 0)));
        Assert.True(DaypartMatcher.Matches(r, Sun(1, 30)));   // still Saturday's block
        Assert.False(DaypartMatcher.Matches(r, Sat(1, 30)));  // that is Friday night's block
        Assert.False(DaypartMatcher.Matches(r, Fri(23, 0)));
        Assert.False(DaypartMatcher.Matches(r, Sun(23, 0)));
        Assert.False(DaypartMatcher.Matches(r, Mon(1, 30)));
    }

    [Fact]
    public void WrapIntoNextDay_FromSundayNightToMondayMorning()
    {
        var r = Rule("Sunday Night", 22, 4, "Sunday");
        Assert.True(DaypartMatcher.Matches(r, Mon(2, 0)));
        Assert.False(DaypartMatcher.Matches(r, Sun(2, 0)));
    }

    [Fact]
    public void EndHour24_MeansMidnight()
    {
        var r = Rule("Evening", 20, 24);
        Assert.False(r.WrapsMidnight);
        Assert.True(DaypartMatcher.Matches(r, Sat(23, 59)));
        Assert.False(DaypartMatcher.Matches(r, Sun(0, 0)));
        Assert.True(DaypartMatcher.Matches(Rule("All Day", 0, 24), Sat(0, 0)));
        Assert.True(DaypartMatcher.Matches(Rule("All Day", 0, 24), Sat(23, 59)));
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(-1, 4)]
    [InlineData(24, 4)]
    [InlineData(5, 0)]
    [InlineData(5, 25)]
    public void InvalidHours_NeverMatch(int start, int end)
    {
        var r = Rule("bad", start, end);
        Assert.False(r.IsValid);
        for (int h = 0; h < 24; h++)
        {
            Assert.False(DaypartMatcher.Matches(r, Sat(h)));
        }
    }

    [Fact]
    public void NullRule_NeverMatches()
    {
        Assert.False(DaypartMatcher.Matches(null, Sat(8)));
        Assert.Equal(-1, DaypartMatcher.ResolveIndex(null, Sat(8)));
        Assert.Null(DaypartMatcher.Resolve((IList<DaypartRule>?)null, Sat(8)));
        Assert.Null(DaypartMatcher.Resolve((VirtualChannelDefinition?)null, Sat(8)));
    }

    [Fact]
    public void FirstMatchingRule_Wins()
    {
        var rules = new List<DaypartRule> { Rule("Cartoons", 7, 11, "Saturday"), Rule("Morning", 6, 12) };
        Assert.Equal("Cartoons", DaypartMatcher.Resolve(rules, Sat(8))!.Name);
        Assert.Equal("Morning", DaypartMatcher.Resolve(rules, Sun(8))!.Name);
        Assert.Equal(1, DaypartMatcher.ResolveIndex(rules, Sun(8)));
        Assert.Null(DaypartMatcher.Resolve(rules, Sat(15)));
    }

    [Fact]
    public void MatchingUsesTheWallClockOfTheGivenOffset()
    {
        var r = Rule("Prime Time", 20, 23);
        var east = new DateTimeOffset(2026, 12, 19, 21, 0, 0, TimeSpan.FromHours(-5));
        var sameInstantUtc = east.ToUniversalTime();   // 02:00 UTC
        Assert.True(DaypartMatcher.Matches(r, east));
        Assert.False(DaypartMatcher.Matches(r, sameInstantUtc));
    }

    // ---- pool filtering ----

    private static LiveTvContentItem Item(string id, string[]? genres = null, string[]? tags = null, string[]? studios = null, bool movie = false, string? series = null)
    {
        return new LiveTvContentItem
        {
            ItemId = id, Title = id, MediaPath = "/m/" + id + ".mkv", DurationSeconds = 1320, IsMovie = movie,
            Genres = (genres ?? new string[0]).ToList(), Tags = (tags ?? new string[0]).ToList(), Studios = (studios ?? new string[0]).ToList(),
            SeriesGenres = new List<string>(), SeriesTags = new List<string>(), SeriesStudios = new List<string>(), SeriesName = series
        };
    }

    private static VirtualChannelDefinition Channel(string type = "Episode") => new VirtualChannelDefinition { Id = "ch", Name = "Ch", Number = "101", ContentType = type };

    [Fact]
    public void FilterPool_GenreMatch_UsesTheSupersetNotTheChannelFilter()
    {
        var cartoons = Item("c1", new[] { "Animation" });
        var drama = Item("d1", new[] { "Drama" });
        var channel = Channel();
        channel.IncludeGenres = new List<string> { "Drama" };
        var superset = new List<LiveTvContentItem> { cartoons, drama };
        var basePool = new List<LiveTvContentItem> { drama };

        var res = DaypartMatcher.FilterPool(channel, new DaypartRule { Name = "Cartoons", StartHour = 7, EndHour = 11, IncludeGenres = new List<string> { "animation" } }, superset, basePool);

        Assert.Equal(new[] { "c1" }, res.Items.Select(i => i.ItemId));
        Assert.False(res.FellBack);
        Assert.Equal(1, res.MatchedCount);
    }

    [Fact]
    public void FilterPool_TagAndStudio_AreAnded()
    {
        var a = Item("a", tags: new[] { "classic" }, studios: new[] { "NBC" });
        var b = Item("b", tags: new[] { "classic" }, studios: new[] { "CBS" });
        var c = Item("c", tags: new[] { "modern" }, studios: new[] { "NBC" });
        var rule = new DaypartRule { Name = "x", StartHour = 1, EndHour = 2, IncludeTags = new List<string> { "Classic" }, IncludeStudios = new List<string> { "nbc" } };

        var res = DaypartMatcher.FilterPool(Channel(), rule, new[] { a, b, c }, new[] { a, b, c });

        Assert.Equal(new[] { "a" }, res.Items.Select(i => i.ItemId));
    }

    [Fact]
    public void FilterPool_ZeroMatches_FallsBackToTheChannelsNormalPool()
    {
        var drama = Item("d1", new[] { "Drama" });
        var comedy = Item("c1", new[] { "Comedy" });
        var rule = new DaypartRule { Name = "Cartoons", StartHour = 7, EndHour = 11, IncludeGenres = new List<string> { "Animation" } };

        var res = DaypartMatcher.FilterPool(Channel(), rule, new[] { drama, comedy }, new[] { drama });

        Assert.True(res.FellBack);
        Assert.Equal(0, res.MatchedCount);
        Assert.Equal(new[] { "d1" }, res.Items.Select(i => i.ItemId));
        Assert.Contains("Cartoons", res.Note);
    }

    [Fact]
    public void FilterPool_RuleWithoutFilters_KeepsTheChannelPool()
    {
        var a = Item("a");
        var b = Item("b");
        var res = DaypartMatcher.FilterPool(Channel(), new DaypartRule { Name = "Prime", StartHour = 20, EndHour = 23 }, new[] { a, b }, new[] { a });

        Assert.Equal(new[] { "a" }, res.Items.Select(i => i.ItemId));
        Assert.False(res.FellBack);
    }

    [Fact]
    public void FilterPool_NullRule_ReturnsTheChannelPool()
    {
        var a = Item("a");
        var res = DaypartMatcher.FilterPool(Channel(), null, new[] { a, Item("b") }, new[] { a });
        Assert.Equal(new[] { "a" }, res.Items.Select(i => i.ItemId));
    }

    [Fact]
    public void FilterPool_MovieOverride_PicksMoviesOnly()
    {
        var ep = Item("e1");
        var m1 = Item("m1", movie: true);
        var m2 = Item("m2", movie: true);
        var rule = new DaypartRule { Name = "Matinee", StartHour = 13, EndHour = 18, ContentType = "Movie" };

        var res = DaypartMatcher.FilterPool(Channel("Episode"), rule, new[] { ep, m1, m2 }, new[] { ep });

        Assert.Equal(new[] { "m1", "m2" }, res.Items.Select(i => i.ItemId));
    }

    [Fact]
    public void FilterPool_MovieOverrideWithGenre()
    {
        var m1 = Item("m1", new[] { "Action" }, movie: true);
        var m2 = Item("m2", new[] { "Comedy" }, movie: true);
        var e1 = Item("e1", new[] { "Action" });
        var rule = new DaypartRule { Name = "Action Matinee", StartHour = 13, EndHour = 18, ContentType = "Movie", IncludeGenres = new List<string> { "Action" } };

        var res = DaypartMatcher.FilterPool(Channel(), rule, new[] { m1, m2, e1 }, new[] { e1 });

        Assert.Equal(new[] { "m1" }, res.Items.Select(i => i.ItemId));
    }

    [Fact]
    public void FilterPool_MovieOverride_WithNoMoviesInLibrary_FallsBack()
    {
        var e1 = Item("e1");
        var res = DaypartMatcher.FilterPool(Channel(), new DaypartRule { Name = "Matinee", StartHour = 13, EndHour = 18, ContentType = "Movie" }, new[] { e1 }, new[] { e1 });
        Assert.True(res.FellBack);
        Assert.Equal(new[] { "e1" }, res.Items.Select(i => i.ItemId));
    }

    [Fact]
    public void FilterPool_MixedOverride_TakesBothTypes()
    {
        var e1 = Item("e1");
        var m1 = Item("m1", movie: true);
        var res = DaypartMatcher.FilterPool(Channel("Episode"), new DaypartRule { Name = "Mixed", StartHour = 20, EndHour = 23, ContentType = "Mixed" }, new[] { e1, m1 }, new[] { e1 });
        Assert.Equal(2, res.Items.Count);
    }

    [Fact]
    public void FilterPool_MovieOverride_RespectsTheChannelFilter_WhenItAllowsFallback()
    {
        var action = Item("m1", new[] { "Action" }, movie: true);
        var romance = Item("m2", new[] { "Romance" }, movie: true);
        var ch = Channel();
        ch.IncludeGenres = new List<string> { "Action" };
        var rule = new DaypartRule { Name = "Matinee", StartHour = 13, EndHour = 18, ContentType = "Movie" };

        var res = DaypartMatcher.FilterPool(ch, rule, new[] { action, romance }, new List<LiveTvContentItem>());

        Assert.Equal(new[] { "m1" }, res.Items.Select(i => i.ItemId));
    }

    [Theory]
    [InlineData("Movie", true, true)]
    [InlineData("Movie", false, false)]
    [InlineData("Episode", true, false)]
    [InlineData("Episode", false, true)]
    [InlineData("Mixed", true, true)]
    [InlineData("Mixed", false, true)]
    [InlineData("", false, true)]
    [InlineData(null, true, true)]
    public void TypeMatches_Rules(string? type, bool isMovie, bool expected)
    {
        Assert.Equal(expected, DaypartMatcher.TypeMatches(new LiveTvContentItem { IsMovie = isMovie }, type));
    }

    [Fact]
    public void DecadeOverride_IsAppliedToACopyOfTheChannel_OnlyWhenSet()
    {
        var ch = Channel();
        ch.Decade = "1980s";
        ch.StationAlias = "wcbs";
        ch.EnableBumpers = false;

        Assert.Same(ch, DaypartMatcher.WithOverrides(ch, new DaypartRule { Name = "x", StartHour = 1, EndHour = 2 }));
        Assert.Same(ch, DaypartMatcher.WithOverrides(ch, null));

        var copy = DaypartMatcher.WithOverrides(ch, new DaypartRule { Name = "x", StartHour = 1, EndHour = 2, Decade = "1990s" });
        Assert.NotSame(ch, copy);
        Assert.Equal(1990, copy.DecadeValue);
        Assert.Equal(1980, ch.DecadeValue);
        Assert.Equal("wcbs", copy.StationAlias);
        Assert.False(copy.EnableBumpers);
        Assert.Equal(ch.Id, copy.Id);
    }

    [Fact]
    public void SignOffWindow_HandlesWrapAround()
    {
        var ch = Channel();
        ch.SignOffStartHour = 2;
        ch.SignOffEndHour = 5;
        Assert.True(DaypartMatcher.InSignOffWindow(ch, Sun(2)));
        Assert.True(DaypartMatcher.InSignOffWindow(ch, Sun(4, 59)));
        Assert.False(DaypartMatcher.InSignOffWindow(ch, Sun(5)));
        Assert.False(DaypartMatcher.InSignOffWindow(ch, Sun(1, 59)));

        ch.SignOffStartHour = 23;
        ch.SignOffEndHour = 5;
        Assert.True(DaypartMatcher.InSignOffWindow(ch, Sat(23, 30)));
        Assert.True(DaypartMatcher.InSignOffWindow(ch, Sun(3)));
        Assert.False(DaypartMatcher.InSignOffWindow(ch, Sun(12)));

        ch.SignOffStartHour = null;
        Assert.False(DaypartMatcher.InSignOffWindow(ch, Sun(3)));
        Assert.False(DaypartMatcher.InSignOffWindow(null, Sun(3)));
    }

    [Fact]
    public void SignOffWindow_WithMissingOrBadHours_IsOff()
    {
        var ch = Channel();
        ch.SignOffStartHour = 2;
        Assert.False(ch.HasSignOffWindow);
        ch.SignOffEndHour = 2;
        Assert.False(ch.HasSignOffWindow);
        ch.SignOffEndHour = 30;
        Assert.False(ch.HasSignOffWindow);
        ch.SignOffEndHour = 5;
        Assert.True(ch.HasSignOffWindow);
    }

    [Fact]
    public void Signature_ChangesWithDaypartFilters_AndIsEmptyWithout()
    {
        var plain = Channel();
        Assert.Equal(string.Empty, DaypartMatcher.Signature(plain));

        var a = Channel();
        a.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "x", StartHour = 1, EndHour = 2, IncludeGenres = new List<string> { "Comedy" } } };
        var b = Channel();
        b.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "x", StartHour = 1, EndHour = 2, IncludeGenres = new List<string> { "Drama" } } };
        Assert.NotEqual(DaypartMatcher.Signature(a), DaypartMatcher.Signature(b));
        Assert.NotEqual(string.Empty, DaypartMatcher.Signature(a));
    }

    [Fact]
    public void ChannelNeeds_MoviesAndFilters_FromDayparts()
    {
        var ch = Channel("Episode");
        Assert.False(ch.NeedsMovies);
        Assert.True(ch.NeedsEpisodes);
        Assert.False(ch.AnyContentFilter);

        ch.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "Matinee", StartHour = 13, EndHour = 18, ContentType = "Movie", IncludeGenres = new List<string> { "Action" } } };
        Assert.True(ch.NeedsMovies);
        Assert.True(ch.NeedsEpisodes);
        Assert.True(ch.AnyContentFilter);

        var movieOnly = Channel("Movie");
        movieOnly.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "Eps", StartHour = 13, EndHour = 18, ContentType = "Mixed" } };
        Assert.True(movieOnly.NeedsEpisodes);

        var invalid = Channel("Episode");
        invalid.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "bad", StartHour = 3, EndHour = 3, ContentType = "Movie" } };
        Assert.False(invalid.HasDayparts);
        Assert.False(invalid.NeedsMovies);
    }

    [Fact]
    public void Describe_And_Label()
    {
        var r = Rule("Nick at Nite", 21, 5);
        Assert.Equal("Every day 21:00-05:00", r.Describe());
        Assert.Equal("Sat/Sun 13:00-18:00", Rule("m", 13, 18, "Saturday", "Sunday").Describe());
        Assert.Equal("Every day 20:00-00:00", Rule("e", 20, 24).Describe());
        Assert.Equal("Nick at Nite", r.EffectiveLabel);
        r.BlockLabel = "  Nick at Nite Classics ";
        Assert.Equal("Nick at Nite Classics", r.EffectiveLabel);
        Assert.Null(new DaypartRule { StartHour = 1, EndHour = 2 }.EffectiveLabel);
    }
}
