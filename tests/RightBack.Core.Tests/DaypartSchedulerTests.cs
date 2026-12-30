using System.Globalization;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class DaypartSchedulerTests
{
    private static readonly TimeZoneInfo Est = TimeZoneInfo.CreateCustomTimeZone("TestEST", TimeSpan.FromHours(-5), "Test EST", "Test EST");

    // Saturday 2026-12-19, local midnight in the test zone is 05:00 UTC.
    private static readonly DateTime DayStartUtc = new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static LiveTvContentItem Item(string id, string genre, double seconds = 1320, bool movie = false, params double[] breaks)
    {
        return new LiveTvContentItem
        {
            ItemId = id, Title = id, SeriesName = movie ? null : "Show " + id, EpisodeTitle = movie ? null : "Ep " + id,
            Overview = "About " + id, MediaPath = "/m/" + id + ".mkv", DurationSeconds = seconds, IsMovie = movie,
            Genres = new List<string> { genre }, BreakSeconds = breaks.ToList(),
            Studios = new List<string> { "Syndication" }, SeriesStudios = new List<string> { "Syndication" }
        };
    }

    private static List<LiveTvContentItem> Library()
    {
        var list = new List<LiveTvContentItem>();
        for (int i = 1; i <= 8; i++) list.Add(Item("cartoon" + i, "Animation", 1320));
        for (int i = 1; i <= 8; i++) list.Add(Item("drama" + i, "Drama", 2640));
        for (int i = 1; i <= 8; i++) list.Add(Item("comedy" + i, "Comedy", 1320));
        for (int i = 1; i <= 4; i++) list.Add(Item("movie" + i, "Action", 6000, true));
        return list;
    }

    private static VirtualChannelDefinition Channel()
    {
        return new VirtualChannelDefinition
        {
            Id = "wcbs", Number = "2", Name = "WCBS", ContentType = "Episode", StationAlias = "wcbs", Decade = "1990s",
            Dayparts = new List<DaypartRule>
            {
                new DaypartRule { Name = "Saturday Morning Cartoons", DaysOfWeek = new List<string> { "Saturday" }, StartHour = 7, EndHour = 11, IncludeGenres = new List<string> { "Animation" }, BlockLabel = "Saturday Morning Cartoons" },
                new DaypartRule { Name = "Prime Time", StartHour = 20, EndHour = 23, IncludeGenres = new List<string> { "Drama" } },
                new DaypartRule { Name = "Weekend Movie Matinee", DaysOfWeek = new List<string> { "Saturday", "Sunday" }, StartHour = 13, EndHour = 18, ContentType = "Movie" },
                new DaypartRule { Name = "Late Night Comedy", StartHour = 23, EndHour = 2, IncludeGenres = new List<string> { "Comedy" } }
            }
        };
    }

    private static bool IsCartoon(BroadcastProgram p) => p.ProgramItemId!.StartsWith("cartoon");
    private static bool IsDrama(BroadcastProgram p) => p.ProgramItemId!.StartsWith("drama");
    private static bool IsComedy(BroadcastProgram p) => p.ProgramItemId!.StartsWith("comedy");
    private static bool IsMovie(BroadcastProgram p) => p.ProgramItemId!.StartsWith("movie");

    private static VirtualChannelScheduler Scheduler(FillerBreakProvider? b = null, FillerSlotProvider? s = null) => new VirtualChannelScheduler(b, s, Est);

    private static DateTimeOffset LocalOf(BroadcastProgram p) => TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(p.StartUtc, DateTimeKind.Utc)), Est);

    private static List<BroadcastProgram> TwoDays(VirtualChannelDefinition? ch = null, List<LiveTvContentItem>? items = null)
    {
        return Scheduler().BuildSchedule(ch ?? Channel(), items ?? Library(), DayStartUtc, DayStartUtc.AddHours(48));
    }

    [Fact]
    public void EachProgram_UsesTheDaypartThatMatchesItsLocalStartTime()
    {
        var channel = Channel();
        var schedule = TwoDays(channel);
        int cartoons = 0, drama = 0, movies = 0, comedies = 0;
        foreach (var p in schedule)
        {
            var local = LocalOf(p);
            var rule = DaypartMatcher.Resolve(channel, local);
            Assert.Equal(rule?.Name, p.DaypartName);
            if (rule == null) { continue; }
            switch (rule.Name)
            {
                case "Saturday Morning Cartoons": Assert.True(IsCartoon(p), p.ProgramItemId); cartoons++; break;
                case "Prime Time": Assert.True(IsDrama(p), p.ProgramItemId); drama++; break;
                case "Weekend Movie Matinee": Assert.True(IsMovie(p), p.ProgramItemId); movies++; break;
                case "Late Night Comedy": Assert.True(IsComedy(p), p.ProgramItemId); comedies++; break;
            }
        }
        Assert.True(cartoons >= 3, "cartoons " + cartoons);
        Assert.True(drama >= 3, "drama " + drama);
        Assert.True(movies >= 2, "movies " + movies);
        Assert.True(comedies >= 2, "comedies " + comedies);
    }

    [Fact]
    public void Cartoons_AreOnlyOnSaturdayMorning()
    {
        var schedule = TwoDays();
        foreach (var p in schedule.Where(IsCartoon))
        {
            // outside the cartoon block, cartoons may only come from the channel's normal (unfiltered) pool
            var local = LocalOf(p);
            if (p.DaypartName == "Saturday Morning Cartoons")
            {
                Assert.Equal(DayOfWeek.Saturday, local.DayOfWeek);
                Assert.InRange(local.Hour, 7, 10);
            }
        }
        // Sunday 07:00-11:00 local has no block, so it is the normal pool and not forced to cartoons.
        var sundayMorning = schedule.Where(p => LocalOf(p).DayOfWeek == DayOfWeek.Sunday && LocalOf(p).Hour is >= 7 and < 11).ToList();
        Assert.All(sundayMorning, p => Assert.Null(p.DaypartName));
    }

    [Fact]
    public void OvernightBlock_ControlsProgramsAfterMidnight()
    {
        var schedule = TwoDays();
        var afterMidnight = schedule.Where(p => LocalOf(p).Hour is >= 0 and < 2).ToList();
        Assert.NotEmpty(afterMidnight);
        Assert.All(afterMidnight, p => { Assert.Equal("Late Night Comedy", p.DaypartName); Assert.True(IsComedy(p)); });
        var beforeMidnight = schedule.Where(p => LocalOf(p).Hour == 23).ToList();
        Assert.NotEmpty(beforeMidnight);
        Assert.All(beforeMidnight, p => Assert.Equal("Late Night Comedy", p.DaypartName));
    }

    [Fact]
    public void Schedule_IsDeterministic()
    {
        var a = TwoDays();
        var b = TwoDays();
        Assert.Equal(a.Select(p => p.ProgramItemId + "@" + p.StartUtc.Ticks), b.Select(p => p.ProgramItemId + "@" + p.StartUtc.Ticks));
    }

    [Fact]
    public void Programs_AreBackToBack_WithNoGaps()
    {
        var schedule = TwoDays();
        for (int i = 1; i < schedule.Count; i++)
        {
            Assert.Equal(schedule[i - 1].EndUtc, schedule[i].StartUtc);
        }
    }

    [Fact]
    public void LivePlayback_And_Guide_AgreeOnEverySlot()
    {
        var channel = Channel();
        var items = Library();
        var scheduler = Scheduler();
        var day = scheduler.BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(24));

        for (var t = DayStartUtc.AddMinutes(61); t < DayStartUtc.AddHours(23); t = t.AddMinutes(37))
        {
            var plan = scheduler.GetCurrentPlaybackPlan(channel, items, t);
            var inGuide = day.First(p => p.StartUtc <= t && t < p.EndUtc);
            Assert.NotNull(plan.CurrentProgram);
            Assert.Equal(inGuide.ProgramItemId, plan.CurrentProgram!.ProgramItemId);
            Assert.Equal(inGuide.StartUtc, plan.CurrentProgram.StartUtc);
            Assert.Equal(inGuide.DaypartName, plan.CurrentProgram.DaypartName);
        }
    }

    [Fact]
    public void Xmltv_ShowsTheSameShowAndDaypartForEveryProgram()
    {
        var channel = Channel();
        var schedule = Scheduler().BuildSchedule(channel, Library(), DayStartUtc, DayStartUtc.AddHours(24));
        var xml = XmltvGuideBuilder.Build(new[] { channel }, new Dictionary<string, List<BroadcastProgram>> { { channel.Id!, schedule } });

        foreach (var p in schedule)
        {
            var start = p.StartUtc.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";
            int at = xml.IndexOf("<programme start=\"" + start + "\"", StringComparison.Ordinal);
            Assert.True(at >= 0, "missing programme at " + start);
            int end = xml.IndexOf("</programme>", at, StringComparison.Ordinal);
            var block = xml.Substring(at, end - at);
            var expectedTitle = IsMovie(p) ? p.ProgramItemId : "Show " + p.ProgramItemId;
            Assert.Contains("<title lang=\"en\">" + expectedTitle + "</title>", block);
            if (p.DaypartName != null)
            {
                Assert.Contains("<category lang=\"en\">" + p.DaypartName + "</category>", block);
                Assert.Contains("[" + p.BlockLabel + "]", block);
                Assert.Contains("About " + p.ProgramItemId, block);
            }
            else
            {
                Assert.DoesNotContain("Prime Time", block);
                Assert.DoesNotContain("Saturday Morning Cartoons", block);
                Assert.DoesNotContain("Late Night Comedy", block);
                Assert.DoesNotContain("Weekend Movie Matinee", block);
                Assert.DoesNotContain("[", block);
            }
        }
    }

    [Fact]
    public void Xmltv_LabelIsUsedAsTheOnlyDescription_WhenThereIsNoOverview_AndTitlesAreNotTouched()
    {
        var channel = new VirtualChannelDefinition { Id = "x", Name = "X", Dayparts = new List<DaypartRule> { new DaypartRule { Name = "Prime Time", StartHour = 0, EndHour = 24, BlockLabel = "Prime & Time" } } };
        var item = Item("a1", "Drama");
        item.Overview = null;
        var schedule = Scheduler().BuildSchedule(channel, new[] { item }, DayStartUtc, DayStartUtc.AddHours(2));
        var xml = XmltvGuideBuilder.Build(new[] { channel }, new Dictionary<string, List<BroadcastProgram>> { { "x", schedule } });

        Assert.Contains("<desc lang=\"en\">[Prime &amp; Time]</desc>", xml);
        Assert.Contains("<title lang=\"en\">Show a1</title>", xml);
        Assert.Contains("<sub-title lang=\"en\">Ep a1</sub-title>", xml);
    }

    [Fact]
    public void Xmltv_ForAChannelWithoutDayparts_IsUnchanged()
    {
        var channel = new VirtualChannelDefinition { Id = "plain", Name = "Plain", Number = "101" };
        var schedule = Scheduler().BuildSchedule(channel, Library(), DayStartUtc, DayStartUtc.AddHours(6));
        var xml = XmltvGuideBuilder.Build(new[] { channel }, new Dictionary<string, List<BroadcastProgram>> { { "plain", schedule } });
        var categories = System.Xml.Linq.XDocument.Parse(xml).Descendants("category").Select(c => c.Value).Distinct().OrderBy(c => c);
        Assert.Equal(new[] { "Action", "Animation", "Comedy", "Drama" }.Intersect(categories), categories);
        Assert.DoesNotContain("[", xml);
        Assert.All(schedule, p => { Assert.Null(p.DaypartName); Assert.Null(p.BlockLabel); });
    }

    [Fact]
    public void ZeroMatchesInABlock_FallsBackToTheNormalPool_NoGaps()
    {
        var channel = Channel();
        var onlyDrama = Enumerable.Range(1, 6).Select(i => Item("drama" + i, "Drama", 1800)).ToList();
        var schedule = Scheduler().BuildSchedule(channel, onlyDrama, DayStartUtc, DayStartUtc.AddHours(48));

        Assert.NotEmpty(schedule);
        for (int i = 1; i < schedule.Count; i++)
        {
            Assert.Equal(schedule[i - 1].EndUtc, schedule[i].StartUtc);
        }
        Assert.All(schedule, p => Assert.True(IsDrama(p)));
        Assert.Contains(schedule, p => p.DaypartName == "Saturday Morning Cartoons");
    }

    [Fact]
    public void SmallLibrary_OneItem_StillSchedulesEveryBlock()
    {
        var channel = Channel();
        var schedule = Scheduler().BuildSchedule(channel, new[] { Item("only1", "Documentary", 1500) }, DayStartUtc, DayStartUtc.AddHours(30));
        Assert.NotEmpty(schedule);
        Assert.All(schedule, p => Assert.Equal("only1", p.ProgramItemId));
    }

    [Fact]
    public void StrictChannelFilter_WithAnEmptyNormalPool_LeavesGapsOutsideTheBlocks_AndNeverThrows()
    {
        var channel = Channel();
        channel.IncludeGenres = new List<string> { "Western" };     // nothing matches, strict
        var schedule = Scheduler().BuildSchedule(channel, Library(), DayStartUtc, DayStartUtc.AddHours(48));

        Assert.NotEmpty(schedule);   // the blocks still play
        Assert.All(schedule, p => Assert.NotNull(p.DaypartName));
    }

    [Fact]
    public void MovieDaypart_LoadsMoviesForAnEpisodeChannel()
    {
        var channel = Channel();
        Assert.True(channel.NeedsMovies);
        Assert.False(channel.IncludesMovies);
        var schedule = TwoDays(channel);
        var matinee = schedule.Where(p => p.DaypartName == "Weekend Movie Matinee").ToList();
        Assert.NotEmpty(matinee);
        Assert.All(matinee, p => Assert.True(IsMovie(p)));
        // movies never leak into blocks that do not ask for them
        Assert.All(schedule.Where(p => p.DaypartName != "Weekend Movie Matinee"), p => Assert.False(IsMovie(p)));
    }

    [Fact]
    public void ChannelWithoutDayparts_SchedulesExactlyLikeV12()
    {
        var items = Library().Where(i => !i.IsMovie).ToList();
        var plain = new VirtualChannelDefinition { Id = "classic-tv", Name = "Classic", Number = "101" };
        var emptyList = new VirtualChannelDefinition { Id = "classic-tv", Name = "Classic", Number = "101", Dayparts = new List<DaypartRule>() };
        var invalid = new VirtualChannelDefinition { Id = "classic-tv", Name = "Classic", Number = "101", Dayparts = new List<DaypartRule> { new DaypartRule { Name = "bad", StartHour = 4, EndHour = 4 } } };

        var a = Scheduler().BuildSchedule(plain, items, DayStartUtc, DayStartUtc.AddHours(30));
        var b = Scheduler().BuildSchedule(emptyList, items, DayStartUtc, DayStartUtc.AddHours(30));
        var c = Scheduler().BuildSchedule(invalid, items, DayStartUtc, DayStartUtc.AddHours(30));
        var key = (Func<BroadcastProgram, string>)(p => p.ProgramItemId + "@" + p.StartUtc.Ticks);

        Assert.Equal(a.Select(key), b.Select(key));
        Assert.Equal(a.Select(key), c.Select(key));
        Assert.Equal(a.Select(key), new VirtualChannelScheduler().BuildSchedule(plain, items, DayStartUtc, DayStartUtc.AddHours(30)).Select(key));
    }

    [Fact]
    public void TimeZone_ShiftsWhichBlockIsOn()
    {
        var channel = Channel();
        var items = Library();
        var utc = new VirtualChannelScheduler(null, null, TimeZoneInfo.Utc);
        var est = Scheduler();
        // 13:00 UTC Saturday: 08:00 local in EST (cartoons), 13:00 in UTC (matinee).
        var t = new DateTime(2026, 12, 19, 13, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Saturday Morning Cartoons", est.ResolveDaypart(channel, t)!.Name);
        Assert.Equal("Weekend Movie Matinee", utc.ResolveDaypart(channel, t)!.Name);
        Assert.Equal(8, est.ToLocal(t).Hour);
        Assert.Equal(TimeSpan.FromHours(-5), est.ToLocal(t).Offset);
        Assert.NotEmpty(est.BuildSchedule(channel, items, t, t.AddHours(3)));
    }

    [Fact]
    public void DaylightSavingTime_UsesTheRealOffsetOnEachDate()
    {
        TimeZoneInfo ny;
        try { ny = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
        catch (Exception) { return; }   // no tz database on this machine
        var s = new VirtualChannelScheduler(null, null, ny);
        Assert.Equal(TimeSpan.FromHours(-5), s.ToLocal(new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc)).Offset);
        Assert.Equal(TimeSpan.FromHours(-4), s.ToLocal(new DateTime(2026, 7, 18, 12, 0, 0, DateTimeKind.Utc)).Offset);
    }

    [Fact]
    public void ResolveZone_FallsBackToServerZone()
    {
        Assert.Same(TimeZoneInfo.Local, VirtualChannelScheduler.ResolveZone(null));
        Assert.Same(TimeZoneInfo.Local, VirtualChannelScheduler.ResolveZone("  "));
        Assert.Same(TimeZoneInfo.Local, VirtualChannelScheduler.ResolveZone("Mars/Olympus_Mons"));
        Assert.Equal("UTC", VirtualChannelScheduler.ResolveZone("UTC").Id);
    }

    // ---- bumpers, idents, sign-offs ----

    private static FillerClip F(string id, FillerClipType type, double seconds, string? channel = "wcbs", int? decade = 1990)
        => new FillerClip { ItemId = id, Name = id, FilePath = "/f/" + id + ".mp4", Type = type, DurationSeconds = seconds, Channel = channel, Decade = decade };

    private static InMemoryFillerIndex FillerIndex(bool bumpers = true, bool idents = true, bool signoff = false)
    {
        var clips = new List<FillerClip>();
        for (int i = 0; i < 12; i++) clips.Add(F("spot" + i, FillerClipType.Commercial, 30, null, null));
        if (bumpers)
        {
            clips.Add(F("brb", FillerClipType.PreBump, 5));
            clips.Add(F("back", FillerClipType.PostBump, 5));
        }
        if (idents) clips.Add(F("ident", FillerClipType.StationId, 4));
        if (signoff) clips.Add(F("signoff", FillerClipType.SignOff, 20));
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(clips);
        return idx;
    }

    private static VirtualChannelScheduler Real(InMemoryFillerIndex idx) =>
        new VirtualChannelScheduler(VirtualChannelScheduler.FromPlanner(idx), VirtualChannelScheduler.FromSlotPlanner(idx), Est);

    private static VirtualChannelDefinition BreakChannel(bool bumpers = true, bool idents = true)
    {
        return new VirtualChannelDefinition { Id = "wcbs", Name = "WCBS", Number = "2", StationAlias = "wcbs", Decade = "1990s", BreakTargetSeconds = 60, EnableBumpers = bumpers, EnableIdents = idents };
    }

    private static List<LiveTvContentItem> OneShow() => new List<LiveTvContentItem> { Item("show1", "Comedy", 1800, false, 600, 1200) };

    [Fact]
    public void Break_IsBumperOut_Commercials_BumperIn_WithinTheTarget()
    {
        var program = Real(FillerIndex()).BuildSchedule(BreakChannel(idents: false), OneShow(), DayStartUtc, DayStartUtc.AddHours(1))[0];

        var segs = program.Segments;
        Assert.Equal(SegmentKind.Content, segs[0].Kind);
        var firstBreak = segs.Skip(1).TakeWhile(s => s.Kind == SegmentKind.Filler).ToList();
        Assert.Equal("brb", firstBreak.First().ItemId);
        Assert.Equal("back", firstBreak.Last().ItemId);
        Assert.All(firstBreak.Skip(1).Take(firstBreak.Count - 2), s => Assert.StartsWith("spot", s.ItemId));
        Assert.InRange(firstBreak.Sum(s => s.DurationSeconds), 30, 60 + 15);
    }

    [Fact]
    public void EnableBumpers_False_RemovesOnlyTheBumpers()
    {
        var program = Real(FillerIndex()).BuildSchedule(BreakChannel(bumpers: false, idents: false), OneShow(), DayStartUtc, DayStartUtc.AddHours(1))[0];
        var filler = program.Segments.Where(s => s.Kind == SegmentKind.Filler).ToList();
        Assert.NotEmpty(filler);
        Assert.All(filler, s => Assert.StartsWith("spot", s.ItemId));
    }

    [Fact]
    public void NoBumpersInTheLibrary_BreaksStillPlay()
    {
        var program = Real(FillerIndex(bumpers: false, idents: false)).BuildSchedule(BreakChannel(), OneShow(), DayStartUtc, DayStartUtc.AddHours(1))[0];
        var filler = program.Segments.Where(s => s.Kind == SegmentKind.Filler).ToList();
        Assert.NotEmpty(filler);
        Assert.All(filler, s => Assert.StartsWith("spot", s.ItemId));
        Assert.Equal(SegmentKind.Content, program.Segments[0].Kind);
    }

    [Fact]
    public void EmptyFillerLibrary_PlaysContentWithoutBreaksOrIdents()
    {
        var program = Real(new InMemoryFillerIndex()).BuildSchedule(BreakChannel(), OneShow(), DayStartUtc, DayStartUtc.AddHours(1))[0];
        Assert.All(program.Segments, s => Assert.Equal(SegmentKind.Content, s.Kind));
        Assert.Equal(1800, program.TotalDurationSeconds, 3);
    }

    [Fact]
    public void Ident_PlaysFirstOnEveryProgram_AndCountsTowardsItsLength()
    {
        var schedule = Real(FillerIndex()).BuildSchedule(BreakChannel(), OneShow(), DayStartUtc, DayStartUtc.AddHours(3));
        Assert.True(schedule.Count >= 3);
        foreach (var p in schedule)
        {
            Assert.Equal(SegmentKind.Filler, p.Segments[0].Kind);
            Assert.Equal("ident", p.Segments[0].ItemId);
            Assert.Equal(0, p.Segments[0].ChannelStartOffsetSeconds);
            Assert.Equal(4, p.Segments[1].ChannelStartOffsetSeconds, 3);
            Assert.Equal(SegmentKind.Content, p.Segments[1].Kind);
            Assert.Equal(p.Segments.Sum(s => s.DurationSeconds), p.TotalDurationSeconds, 3);
        }
    }

    [Fact]
    public void EnableIdents_False_SkipsTheIdent()
    {
        var program = Real(FillerIndex()).BuildSchedule(BreakChannel(idents: false), OneShow(), DayStartUtc, DayStartUtc.AddHours(1))[0];
        Assert.Equal(SegmentKind.Content, program.Segments[0].Kind);
        Assert.DoesNotContain(program.Segments, s => s.ItemId == "ident");
    }

    [Fact]
    public void NoIdentsInTheLibrary_NothingIsInserted()
    {
        var program = Real(FillerIndex(idents: false)).BuildSchedule(BreakChannel(), OneShow(), DayStartUtc, DayStartUtc.AddHours(1))[0];
        Assert.Equal(SegmentKind.Content, program.Segments[0].Kind);
    }

    [Fact]
    public void SignOff_PlaysOnceAtTheStartOfTheWindow_ThenIdentsResume()
    {
        var channel = BreakChannel();
        channel.SignOffStartHour = 2;
        channel.SignOffEndHour = 5;
        var schedule = Real(FillerIndex(signoff: true)).BuildSchedule(channel, new List<LiveTvContentItem> { Item("show1", "Comedy", 1800) }, DayStartUtc, DayStartUtc.AddHours(30));

        var inWindow = schedule.Where(p => LocalOf(p).Hour is >= 2 and < 5).ToList();
        Assert.True(inWindow.Count >= 4);
        Assert.Equal("signoff", inWindow[0].Segments[0].ItemId);
        Assert.All(inWindow.Skip(1), p => Assert.Equal("ident", p.Segments[0].ItemId));
        Assert.Equal(1, schedule.Count(p => p.Segments[0].ItemId == "signoff" && LocalOf(p).Day == inWindow[0] .StartUtc.AddHours(-5).Day));
    }

    [Fact]
    public void SignOff_WithoutAClipInTheLibrary_FallsThroughToNothing()
    {
        var channel = BreakChannel(idents: false);
        channel.SignOffStartHour = 2;
        channel.SignOffEndHour = 5;
        var schedule = Real(FillerIndex(signoff: false)).BuildSchedule(channel, new List<LiveTvContentItem> { Item("show1", "Comedy", 1800) }, DayStartUtc, DayStartUtc.AddHours(30));
        Assert.All(schedule, p => Assert.Equal(SegmentKind.Content, p.Segments[0].Kind));
    }

    [Fact]
    public void SlotProvider_ThatThrows_NeverBreaksPlayback()
    {
        var scheduler = new VirtualChannelScheduler(null, (c, k, kind) => throw new InvalidOperationException("boom"), Est);
        var schedule = scheduler.BuildSchedule(BreakChannel(), OneShow(), DayStartUtc, DayStartUtc.AddHours(2));
        Assert.NotEmpty(schedule);
        Assert.All(schedule, p => Assert.Equal(SegmentKind.Content, p.Segments[0].Kind));
    }

    [Fact]
    public void SlotProvider_ReceivesTheDaypartDecadeOverride()
    {
        var seen = new List<int?>();
        var channel = Channel();
        channel.Dayparts![0].Decade = "1980s";
        var scheduler = new VirtualChannelScheduler(
            (c, k, t) => { seen.Add(c.DecadeValue); return new List<FillerClip>(); },
            (c, k, kind) => { seen.Add(c.DecadeValue); return null; },
            Est);
        var items = Library();
        foreach (var i in items) i.BreakSeconds = new List<double> { 500 };
        var schedule = scheduler.BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(24));

        Assert.Contains(1980, seen);
        Assert.Contains(1990, seen);
        Assert.Contains(schedule, p => p.DaypartName == "Saturday Morning Cartoons");
    }

    [Fact]
    public void EndToEnd_DaypartsWithBumpers_LiveAndGuideStayInStep()
    {
        var channel = Channel();
        var idx = FillerIndex();
        var scheduler = Real(idx);
        var items = Library();
        foreach (var i in items) i.BreakSeconds = new List<double> { 600 };
        var day = scheduler.BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(24));

        for (var t = DayStartUtc.AddMinutes(90); t < DayStartUtc.AddHours(22); t = t.AddMinutes(53))
        {
            var plan = scheduler.GetCurrentPlaybackPlan(channel, items, t);
            var guide = day.First(p => p.StartUtc <= t && t < p.EndUtc);
            Assert.Equal(guide.ProgramItemId, plan.CurrentProgram!.ProgramItemId);
            Assert.Equal(guide.EndUtc, plan.CurrentProgram.EndUtc);
            Assert.Equal(guide.Segments.Select(s => s.ItemId), plan.CurrentProgram.Segments.Select(s => s.ItemId));
        }
    }
}
