using RightBack.Core.LiveTv;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class V150MultiPartTests
{
    [Theory]
    [InlineData("The Trial, Part 1", 1, "The Trial")]
    [InlineData("The Trial - Part 2", 2, "The Trial")]
    [InlineData("The Trial: Part 3", 3, "The Trial")]
    [InlineData("The Trial (Part 2)", 2, "The Trial")]
    [InlineData("Pt. 1", 1, "")]
    [InlineData("Pt 2", 2, "")]
    [InlineData("Heroes Pt. 3: The Return", 3, "Heroes : The Return")]
    [InlineData("Two Of A Kind (1)", 1, "Two Of A Kind")]
    [InlineData("Two Of A Kind (2)", 2, "Two Of A Kind")]
    [InlineData("The Finale Part I", 1, "The Finale")]
    [InlineData("The Finale Part II", 2, "The Finale")]
    [InlineData("The Finale Part III", 3, "The Finale")]
    [InlineData("The Finale, Part IV", 4, "The Finale")]
    [InlineData("The Finale Part Two", 2, "The Finale")]
    [InlineData("PART ONE", 1, "")]
    public void TitleParser_FindsPartMarkers(string title, int part, string baseTitle)
    {
        Assert.True(MultiPartEpisodeDetector.TryParseTitle(title, out var info));
        Assert.Equal(part, info.PartNumber);
        Assert.Equal(baseTitle, info.BaseTitle);
    }

    [Theory]
    [InlineData("Part Time Lover")]
    [InlineData("Part I Love You")]
    [InlineData("Apartment 2")]
    [InlineData("The Year Was (2019)")]
    [InlineData("Departed")]
    [InlineData("A Normal Episode")]
    [InlineData("")]
    public void TitleParser_IgnoresLookAlikes(string title)
    {
        Assert.False(MultiPartEpisodeDetector.TryParseTitle(title, out _));
    }

    [Fact]
    public void TitleParser_ReadsTheOfCount()
    {
        Assert.True(MultiPartEpisodeDetector.TryParseTitle("Heist, Part 1 of 3", out var info));
        Assert.Equal(1, info.PartNumber);
        Assert.Equal(3, info.TotalParts);
        Assert.Equal("Heist", info.BaseTitle);
    }

    [Fact]
    public void IndexNumberEnd_FlagsMultiEpisodeFiles()
    {
        var two = Ep("a", "Show", 1, 1, "Pilot");
        two.EpisodeNumberEnd = 2;
        Assert.True(MultiPartEpisodeDetector.IsMultiEpisodeFile(two));
        Assert.False(MultiPartEpisodeDetector.IsMultiEpisodeFile(Ep("b", "Show", 1, 3)));
        var same = Ep("c", "Show", 1, 4);
        same.EpisodeNumberEnd = 4;
        Assert.False(MultiPartEpisodeDetector.IsMultiEpisodeFile(same));
    }

    [Fact]
    public void Grouper_LinksPartsOfTheSameSeriesAndSeason_InPartOrder()
    {
        var p2 = Ep("p2", "Show", 1, 6, "The Trial, Part 2");
        var other = Ep("x", "Show", 1, 5, "Something Else");
        var p1 = Ep("p1", "Show", 1, 5, "The Trial, Part 1");
        var units = MultiPartGrouper.Group(new[] { p2, other, p1 });
        Assert.Equal(2, units.Count);
        var pair = units.Single(u => u.IsMultiPart);
        Assert.Equal(new[] { "p1", "p2" }, pair.Items.Select(i => i.ItemId).ToArray());
        Assert.Equal(new[] { 1, 2 }, pair.PartNumbers.ToArray());
        Assert.Single(units.Single(u => !u.IsMultiPart).Items);
    }

    [Fact]
    public void Grouper_LinksRomanAndParenthesisAndPtMarkers()
    {
        var roman = new[] { Ep("r3", "Show", 2, 3, "Finale Part III"), Ep("r1", "Show", 2, 1, "Finale Part I"), Ep("r2", "Show", 2, 2, "Finale Part II") };
        var paren = new[] { Ep("q2", "Show", 2, 8, "Twins (2)"), Ep("q1", "Show", 2, 7, "Twins (1)") };
        var pt = new[] { Ep("t1", "Show", 2, 10, "Duel Pt. 1"), Ep("t2", "Show", 2, 11, "Duel Pt. 2") };
        var units = MultiPartGrouper.Group(roman.Concat(paren).Concat(pt).ToList());
        Assert.Equal(3, units.Count);
        Assert.Contains(units, u => u.Items.Select(i => i.ItemId).SequenceEqual(new[] { "r1", "r2", "r3" }));
        Assert.Contains(units, u => u.Items.Select(i => i.ItemId).SequenceEqual(new[] { "q1", "q2" }));
        Assert.Contains(units, u => u.Items.Select(i => i.ItemId).SequenceEqual(new[] { "t1", "t2" }));
    }

    [Fact]
    public void Grouper_NeverLinksAcrossSeriesOrSeasons()
    {
        var items = new[]
        {
            Ep("a1", "Show A", 1, 1, "Story, Part 1"),
            Ep("b2", "Show B", 1, 2, "Story, Part 2"),
            Ep("c1", "Show C", 1, 1, "Tale, Part 1"),
            Ep("c2", "Show C", 2, 2, "Tale, Part 2")
        };
        Assert.All(MultiPartGrouper.Group(items), u => Assert.False(u.IsMultiPart));
    }

    [Fact]
    public void Grouper_NeedsMoreThanAStrayPart_AndConsecutiveParts()
    {
        // Part 2 alone, and Part 1 + Part 3 (no Part 2) are not linked.
        var items = new[]
        {
            Ep("lone", "Show", 1, 4, "Solo, Part 2"),
            Ep("g1", "Show", 1, 5, "Gap, Part 1"),
            Ep("g3", "Show", 1, 6, "Gap, Part 3")
        };
        Assert.All(MultiPartGrouper.Group(items), u => Assert.False(u.IsMultiPart));
    }

    [Fact]
    public void Grouper_LinksDifferentTitlesOnlyWhenEpisodeNumbersAreNeighbours()
    {
        var near = new[] { Ep("n1", "Show", 1, 9, "Genesis Part 1"), Ep("n2", "Show", 1, 10, "Exodus Part 2") };
        var far = new[] { Ep("f1", "Show", 1, 9, "Genesis Part 1"), Ep("f2", "Show", 1, 14, "Exodus Part 2") };
        Assert.Single(MultiPartGrouper.Group(near));
        Assert.Equal(2, MultiPartGrouper.Group(far).Count);
    }

    [Fact]
    public void Grouper_LinksSameTitleOnConsecutiveEpisodeNumbers()
    {
        var items = new[] { Ep("s1", "Show", 3, 4, "The Gift"), Ep("s2", "Show", 3, 5, "The Gift"), Ep("s3", "Show", 3, 6, "Other") };
        var units = MultiPartGrouper.Group(items);
        Assert.Equal(2, units.Count);
        Assert.Equal(new[] { "s1", "s2" }, units.Single(u => u.IsMultiPart).Items.Select(i => i.ItemId).ToArray());
    }

    [Fact]
    public void Grouper_MultiEpisodeFileIsAlreadyOneUnit()
    {
        var file = Ep("big", "Show", 1, 1, "Pilot");
        file.EpisodeNumberEnd = 2;
        var units = MultiPartGrouper.Group(new[] { file, Ep("e3", "Show", 1, 3) });
        Assert.Equal(2, units.Count);
        Assert.All(units, u => Assert.False(u.IsMultiPart));
    }

    [Fact]
    public void Grouper_KeepTogetherOff_GivesSingles()
    {
        var items = new[] { Ep("p1", "Show", 1, 1, "X, Part 1"), Ep("p2", "Show", 1, 2, "X, Part 2") };
        Assert.Equal(2, MultiPartGrouper.Group(items, false).Count);
    }

    [Fact]
    public void Grouper_UsesSeriesIdWhenKnown()
    {
        var a = Ep("a", "Show", 1, 1, "Y, Part 1"); a.SeriesId = "77";
        var b = Ep("b", "Show", 1, 2, "Y, Part 2"); b.SeriesId = "88";
        Assert.Equal(2, MultiPartGrouper.Group(new[] { a, b }).Count);
        b.SeriesId = "77";
        Assert.Single(MultiPartGrouper.Group(new[] { a, b }));
    }

    private static List<LiveTvContentItem> Library()
    {
        var list = new List<LiveTvContentItem>();
        for (int i = 1; i <= 9; i++) list.Add(Ep("n" + i, "Normal", 1, i));
        list.Add(Ep("big1", "Saga", 1, 1, "The Big One, Part 1"));
        list.Add(Ep("big2", "Saga", 1, 2, "The Big One, Part 2"));
        list.Add(Ep("tri1", "Saga", 1, 3, "Trilogy Pt. 1"));
        list.Add(Ep("tri2", "Saga", 1, 4, "Trilogy Pt. 2"));
        list.Add(Ep("tri3", "Saga", 1, 5, "Trilogy Pt. 3"));
        return list;
    }

    [Fact]
    public void Scheduler_KeepsPartsContiguousAndInOrder_AcrossManyDays()
    {
        var scheduler = Scheduler(Commercials(30));
        var schedule = scheduler.BuildSchedule(Channel(), Library(), DayStartUtc, DayStartUtc.AddDays(40));
        int pairs = 0, triples = 0;
        for (int i = 0; i < schedule.Count; i++)
        {
            var id = schedule[i].ProgramItemId;
            if (id == "big1")
            {
                pairs++;
                Assert.True(i + 1 < schedule.Count || schedule[i].EndUtc >= DayStartUtc.AddDays(40) - TimeSpan.FromHours(1));
                if (i + 1 < schedule.Count) Assert.Equal("big2", schedule[i + 1].ProgramItemId);
                Assert.Equal(1, schedule[i].PartNumber);
                Assert.Equal(2, schedule[i].PartCount);
                Assert.Equal("Part 1 of 2", schedule[i].MultiPartLabel);
            }
            if (id == "big2")
            {
                Assert.True(i > 0 && schedule[i - 1].ProgramItemId == "big1" || i == 0);
            }
            if (id == "tri1" && i + 2 < schedule.Count)
            {
                triples++;
                Assert.Equal("tri2", schedule[i + 1].ProgramItemId);
                Assert.Equal("tri3", schedule[i + 2].ProgramItemId);
                Assert.Equal("Part 3 of 3", schedule[i + 2].MultiPartLabel);
            }
            if (id == "tri2") Assert.True(i == 0 || schedule[i - 1].ProgramItemId == "tri1");
            if (id == "tri3") Assert.True(i == 0 || schedule[i - 1].ProgramItemId == "tri2");
        }
        Assert.True(pairs > 3);
        Assert.True(triples > 3);
    }

    [Fact]
    public void Scheduler_NoBreakIdentOrGapBetweenParts()
    {
        var scheduler = Scheduler(Commercials(30));
        var item1 = Ep("big1", "Saga", 1, 1, "Epic, Part 1", 1320, 660);
        var item2 = Ep("big2", "Saga", 1, 2, "Epic, Part 2", 1320, 660);
        var schedule = scheduler.BuildSchedule(Channel(), new[] { item1, item2 }, DayStartUtc, DayStartUtc.AddHours(3));
        int part1 = schedule.FindIndex(p => p.ProgramItemId == "big1" && p.StartUtc >= DayStartUtc);
        Assert.True(part1 >= 0 && part1 + 1 < schedule.Count);
        Assert.Equal("big2", schedule[part1 + 1].ProgramItemId);
        // Part 2 starts the moment part 1 ends, and is not led by filler (no ident) or part 1 trailed by filler (no pad).
        Assert.Equal(schedule[part1].EndUtc, schedule[part1 + 1].StartUtc);
        Assert.Equal(Core.LiveTv.SegmentKind.Content, schedule[part1 + 1].Segments[0].Kind);
        Assert.Equal(Core.LiveTv.SegmentKind.Content, schedule[part1].Segments[^1].Kind);
    }

    [Fact]
    public void Scheduler_PartsStayTogetherAcrossADaypartChange()
    {
        // Drama block 00:00-12:00 local, comedy block 12:00-24:00 local. A two-parter whose part 1 airs just before noon
        // must still be followed by part 2 even though the pool changes at noon.
        var channel = Channel("dp");
        channel.Dayparts = new List<DaypartRule>
        {
            new DaypartRule { Name = "Morning Drama", StartHour = 0, EndHour = 12, IncludeGenres = new List<string> { "Drama" } },
            new DaypartRule { Name = "Afternoon Comedy", StartHour = 12, EndHour = 24, IncludeGenres = new List<string> { "Comedy" } }
        };
        var items = new List<LiveTvContentItem>();
        for (int i = 1; i <= 7; i++) { var d = Ep("d" + i, "Drama Show", 1, i); d.Genres = new List<string> { "Drama" }; items.Add(d); }
        var p1 = Ep("dp1", "Drama Saga", 1, 1, "Long Night, Part 1"); p1.Genres = new List<string> { "Drama" };
        var p2 = Ep("dp2", "Drama Saga", 1, 2, "Long Night, Part 2"); p2.Genres = new List<string> { "Drama" };
        items.Add(p1); items.Add(p2);
        for (int i = 1; i <= 7; i++) { var c = Ep("c" + i, "Comedy Show", 1, i); c.Genres = new List<string> { "Comedy" }; items.Add(c); }

        var scheduler = Scheduler(null);
        var schedule = scheduler.BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddDays(150));
        int crossings = 0;
        for (int i = 0; i < schedule.Count - 1; i++)
        {
            if (schedule[i].ProgramItemId == "dp1")
            {
                Assert.Equal("dp2", schedule[i + 1].ProgramItemId);
                var l1 = scheduler.ToLocal(schedule[i].StartUtc);
                var l2 = scheduler.ToLocal(schedule[i + 1].StartUtc);
                if (l1.Hour < 12 && l2.Hour >= 12) crossings++;
            }
        }
        Assert.True(crossings > 0, "expected at least one day where part 1 aired before noon and part 2 after");
    }

    [Fact]
    public void Scheduler_KeepMultiPartOff_StillSchedulesEveryItem_WithoutLinks()
    {
        var options = new SchedulerOptions { KeepMultiPartEpisodesTogether = false };
        var schedule = Scheduler(null, options).BuildSchedule(Channel(), Library(), DayStartUtc, DayStartUtc.AddDays(2));
        Assert.All(schedule, p => Assert.False(p.IsMultiPart));
    }

    [Fact]
    public void Scheduler_WithoutMultiPartEpisodes_KeepsTheV12Order()
    {
        // Replays the v1.2 day order (Fisher-Yates over the sorted items, seeded by channel id and date) and compares.
        var items = Enumerable.Range(1, 12).Select(i => Ep("e" + i.ToString("00"), "Show " + i, 1, 1)).ToList();
        var channel = Channel("legacy");
        var schedule = Scheduler(null).BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(6));

        var sorted = items.OrderBy(i => i.ItemId, StringComparer.Ordinal).ToList();
        var rng = new Random(VirtualChannelScheduler.StableHash("legacy@2026-12-19") & 0x7fffffff);
        for (int i = sorted.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (sorted[i], sorted[j]) = (sorted[j], sorted[i]);
        }
        for (int i = 0; i < schedule.Count; i++)
        {
            Assert.Equal(sorted[i % sorted.Count].ItemId, schedule[i].ProgramItemId);
        }
    }
}
