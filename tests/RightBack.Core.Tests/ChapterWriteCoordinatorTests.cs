using RightBack.Core.Abstractions;
using RightBack.Core.Chapters;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Tests;

internal sealed class MemoryChapterStore : IChapterStore
{
    private readonly Dictionary<string, List<ChapterEntry>> _items = new Dictionary<string, List<ChapterEntry>>();

    public int SaveCount { get; private set; }

    public void Set(string id, IEnumerable<ChapterEntry> chapters) => _items[id] = chapters.Select(c => c.Clone()).ToList();

    public IReadOnlyList<ChapterEntry> GetChapters(string itemId) =>
        _items.TryGetValue(itemId, out var list) ? list.Select(c => c.Clone()).ToList() : new List<ChapterEntry>();

    public void SaveChapters(string itemId, IReadOnlyList<ChapterEntry> chapters)
    {
        SaveCount++;
        _items[itemId] = chapters.Select(c => c.Clone()).ToList();
    }
}

public class ChapterWriteCoordinatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rightback-coord-" + Guid.NewGuid().ToString("N"));
    private readonly MemoryChapterStore _store = new MemoryChapterStore();
    private readonly FileChapterSnapshotStore _snaps;
    private readonly ChapterWriteCoordinator _coord;

    public ChapterWriteCoordinatorTests()
    {
        _snaps = new FileChapterSnapshotStore(_dir);
        _coord = new ChapterWriteCoordinator(_store, _snaps);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static long S(double seconds) => (long)Math.Round(seconds * ChapterEntry.TicksPerSecond);

    private static BreakMark Mark(double seconds, double confidence = 0.8) =>
        new BreakMark { StartPositionTicks = S(seconds), Confidence = confidence, Source = BreakMarkSource.BlackFrame };

    private static List<ChapterEntry> UniformWithIntro()
    {
        return new List<ChapterEntry>
        {
            new ChapterEntry(S(0), "Chapter 1") { ImageTag = "t0", ChapterIndex = 0 },
            new ChapterEntry(S(30), "Intro", ChapterMarkerKind.IntroStart),
            new ChapterEntry(S(90), "Intro end", ChapterMarkerKind.IntroEnd),
            new ChapterEntry(S(300), "Chapter 2"),
            new ChapterEntry(S(600), "Chapter 3"),
            new ChapterEntry(S(900), "Chapter 4"),
            new ChapterEntry(S(1200), "Chapter 5"),
            new ChapterEntry(S(1350), "Credits", ChapterMarkerKind.CreditsStart)
        };
    }

    private static bool Same(IReadOnlyList<ChapterEntry> a, IReadOnlyList<ChapterEntry> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.SameAs(p.Second));

    [Fact]
    public async Task Apply_SnapshotsOriginalFirst_StripsUniform_KeepsIntroCredits_AddsLabeledBreaks()
    {
        var original = UniformWithIntro();
        _store.Set("1", original);

        var result = await _coord.ApplyAsync("1", new[] { Mark(800), Mark(420) });

        Assert.True(result.SnapshotCreated);
        Assert.True(Same(original, _snaps.Load("1").OriginalChapters));

        var saved = _store.GetChapters("1");
        Assert.DoesNotContain(saved, c => c.Name != null && c.Name.StartsWith("Chapter "));
        Assert.Contains(saved, c => c.MarkerKind == ChapterMarkerKind.IntroStart);
        Assert.Contains(saved, c => c.MarkerKind == ChapterMarkerKind.IntroEnd);
        Assert.Contains(saved, c => c.MarkerKind == ChapterMarkerKind.CreditsStart);

        var breaks = saved.Where(c => c.Name != null && c.Name.StartsWith("WBRB Break")).ToList();
        Assert.Equal(new[] { "WBRB Break 1", "WBRB Break 2" }, breaks.Select(b => b.Name));
        Assert.Equal(new[] { S(420), S(800) }, breaks.Select(b => b.StartPositionTicks));
        Assert.True(saved.Zip(saved.Skip(1)).All(p => p.First.StartPositionTicks <= p.Second.StartPositionTicks));
        Assert.Equal("t0", _snaps.Load("1").OriginalChapters[0].ImageTag);
    }

    [Fact]
    public async Task Apply_KeepsRealChapters_AndSecondApply_DoesNotReplaceOriginalSnapshot()
    {
        var real = new List<ChapterEntry>
        {
            new ChapterEntry(S(0), "Cold open"),
            new ChapterEntry(S(410), "Act two"),
            new ChapterEntry(S(1000), "Act three")
        };
        _store.Set("2", real);

        await _coord.ApplyAsync("2", new[] { Mark(700) });
        var afterFirst = _store.GetChapters("2");
        Assert.Contains(afterFirst, c => c.Name == "Cold open");
        Assert.Contains(afterFirst, c => c.Name == "Act two");
        Assert.Contains(afterFirst, c => c.Name == "Act three");

        var second = await _coord.ApplyAsync("2", new[] { Mark(500), Mark(1100) });
        Assert.False(second.SnapshotCreated);
        Assert.True(Same(real, _snaps.Load("2").OriginalChapters));

        var afterSecond = _store.GetChapters("2");
        Assert.Equal(2, afterSecond.Count(c => c.Name!.StartsWith("WBRB Break")));
        Assert.DoesNotContain(afterSecond, c => c.StartPositionTicks == S(700));
    }

    [Fact]
    public async Task Apply_UsesConfigurablePrefix()
    {
        var coord = new ChapterWriteCoordinator(_store, _snaps, new ChapterMergePlanner(new ChapterWriteOptions { BreakLabelPrefix = "Break" }));
        _store.Set("3", new List<ChapterEntry>());
        await coord.ApplyAsync("3", new[] { Mark(300) });
        Assert.Equal("Break 1", _store.GetChapters("3").Single().Name);
    }

    [Fact]
    public async Task Undo_RestoresExactOriginalList()
    {
        var original = UniformWithIntro();
        _store.Set("4", original);
        await _coord.ApplyAsync("4", new[] { Mark(420), Mark(800) });
        Assert.False(Same(original, _store.GetChapters("4")));

        var undo = await _coord.UndoAsync("4");
        Assert.Equal(ChapterWriteOutcome.Undone, undo.Outcome);
        Assert.True(Same(original, _store.GetChapters("4")));
        Assert.True(_snaps.Load("4").Undone);
    }

    [Fact]
    public async Task Undo_WithoutSnapshot_DoesNothing()
    {
        _store.Set("5", UniformWithIntro());
        var undo = await _coord.UndoAsync("5");
        Assert.Equal(ChapterWriteOutcome.NoSnapshot, undo.Outcome);
        Assert.Equal(0, _store.SaveCount);
    }

    [Fact]
    public async Task Repair_RestoresWipedMarks_AndKeepsNewlyAddedIntroMarkers()
    {
        _store.Set("6", UniformWithIntro());
        await _coord.ApplyAsync("6", new[] { Mark(420), Mark(800) });

        // Simulated metadata refresh: chapters reset to uniform auto chapters, plus a new intro marker.
        var refreshed = new List<ChapterEntry>
        {
            new ChapterEntry(S(0), "Chapter 1"),
            new ChapterEntry(S(50), "Intro", ChapterMarkerKind.IntroStart),
            new ChapterEntry(S(300), "Chapter 2"),
            new ChapterEntry(S(600), "Chapter 3"),
            new ChapterEntry(S(900), "Chapter 4"),
            new ChapterEntry(S(1400), "Credits", ChapterMarkerKind.CreditsStart)
        };
        _store.Set("6", refreshed);

        var repair = await _coord.RepairAsync("6");
        Assert.Equal(ChapterWriteOutcome.Repaired, repair.Outcome);

        var saved = _store.GetChapters("6");
        Assert.Equal(new[] { S(420), S(800) }, saved.Where(c => c.Name!.StartsWith("WBRB Break")).Select(c => c.StartPositionTicks));
        Assert.Contains(saved, c => c.MarkerKind == ChapterMarkerKind.IntroStart && c.StartPositionTicks == S(50));
        Assert.Contains(saved, c => c.MarkerKind == ChapterMarkerKind.CreditsStart && c.StartPositionTicks == S(1400));
        Assert.DoesNotContain(saved, c => c.Name != null && c.Name.StartsWith("Chapter "));

        var again = await _coord.RepairAsync("6");
        Assert.Equal(ChapterWriteOutcome.AlreadyUpToDate, again.Outcome);
    }

    [Fact]
    public async Task Repair_AfterUndo_DoesNotReapplyMarks()
    {
        _store.Set("7", UniformWithIntro());
        await _coord.ApplyAsync("7", new[] { Mark(420) });
        await _coord.UndoAsync("7");

        var repair = await _coord.RepairAsync("7");
        Assert.Equal(ChapterWriteOutcome.NothingToRepair, repair.Outcome);
        Assert.DoesNotContain(_store.GetChapters("7"), c => c.Name!.StartsWith("WBRB Break"));
    }

    [Fact]
    public async Task Repair_WithoutSnapshot_ReportsNoSnapshot()
    {
        var repair = await _coord.RepairAsync("missing");
        Assert.Equal(ChapterWriteOutcome.NoSnapshot, repair.Outcome);
    }

    [Fact]
    public void Planner_DetectsRealChapters()
    {
        var planner = new ChapterMergePlanner();
        Assert.False(planner.HasRealChapters(UniformWithIntro()));
        Assert.True(planner.HasRealChapters(new[] { new ChapterEntry(S(0), "A"), new ChapterEntry(S(200), "B"), new ChapterEntry(S(900), "C") }));
        Assert.False(planner.HasRealChapters(new[] { new ChapterEntry(S(300), "WBRB Break 1") }));
        Assert.False(planner.HasRealChapters(new List<ChapterEntry>()));
    }
}
