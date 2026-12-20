using RightBack.Core.Abstractions;
using RightBack.Core.Chapters;
using RightBack.Core.Filler;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Tests;

public class ReviewFixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rb-review-" + Guid.NewGuid().ToString("N"));

    public ReviewFixTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class MemoryChapters : IChapterStore
    {
        public List<ChapterEntry> Chapters = new();
        public IReadOnlyList<ChapterEntry> GetChapters(string itemId) => Chapters.Select(c => c.Clone()).ToList();
        public void SaveChapters(string itemId, IReadOnlyList<ChapterEntry> chapters) => Chapters = chapters.Select(c => c.Clone()).ToList();
    }

    private static ChapterEntry Ch(double s, string name) => new ChapterEntry((long)(s * ChapterEntry.TicksPerSecond), name, ChapterMarkerKind.Chapter);

    [Fact]
    public void ReApplyAfterUndo_RefreshesOriginalChapters_AndClearsUndone()
    {
        var chapters = new MemoryChapters();
        chapters.Chapters = new List<ChapterEntry> { Ch(0, "Chapter 1") };
        var store = new FileChapterSnapshotStore(_dir);
        var coordinator = new ChapterWriteCoordinator(chapters, store, new ChapterMergePlanner());
        var marks = new[] { new BreakMark { StartPositionTicks = 600L * ChapterEntry.TicksPerSecond, Confidence = 0.8 } };

        coordinator.Apply("2911", marks);
        coordinator.Undo("2911");
        Assert.True(store.Load("2911")!.Undone);

        // User edits chapters after the undo.
        chapters.Chapters = new List<ChapterEntry> { Ch(0, "Chapter 1"), Ch(1200, "Edited chapter") };
        coordinator.Apply("2911", marks);

        var snap = store.Load("2911")!;
        Assert.False(snap.Undone);
        Assert.Contains(snap.OriginalChapters, c => c.Name == "Edited chapter");

        coordinator.Undo("2911");
        Assert.Contains(chapters.Chapters, c => c.Name == "Edited chapter");
    }

    [Theory]
    [InlineData("30s", 1930)]
    [InlineData("40s", 1940)]
    [InlineData("1930", 1930)]
    [InlineData("1940", 1940)]
    [InlineData("1930s", 1930)]
    [InlineData("50s", 1950)]
    [InlineData("80s", 1980)]
    [InlineData("00s", 2000)]
    public void DecadeParsing_Handles1930sAnd1940s(string text, int expected)
    {
        Assert.Equal(expected, FillerPathParser.ParseDecadeText(text));
    }

    [Fact]
    public void SingleChapterAtZero_DoesNotBlockScanning()
    {
        var planner = new ChapterMergePlanner();
        Assert.False(planner.HasRealChapters(new[] { Ch(0, "Chapter 1") }));
        Assert.True(planner.HasRealChapters(new[] { Ch(0, "Chapter 1"), Ch(700, "Middle"), Ch(1500, "End") }));
    }
}
