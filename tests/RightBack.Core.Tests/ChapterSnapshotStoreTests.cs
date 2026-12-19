using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Tests;

public class ChapterSnapshotStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rightback-snap-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    internal static List<ChapterEntry> OriginalWithMarkers()
    {
        return new List<ChapterEntry>
        {
            new ChapterEntry(0, "Chapter 1") { ImageTag = "abc", ImagePath = "/cache/ch0.jpg", ImageDateModified = new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero), ChapterIndex = 0 },
            new ChapterEntry(45 * ChapterEntry.TicksPerSecond, "Intro", ChapterMarkerKind.IntroStart) { ChapterIndex = 1 },
            new ChapterEntry(110 * ChapterEntry.TicksPerSecond, "Intro end", ChapterMarkerKind.IntroEnd) { ChapterIndex = 2 },
            new ChapterEntry(1300 * ChapterEntry.TicksPerSecond, "Credits", ChapterMarkerKind.CreditsStart) { ChapterIndex = 3 }
        };
    }

    [Fact]
    public void FirstWrite_CreatesSnapshot_SecondWrite_DoesNotOverwriteOriginal()
    {
        var store = new FileChapterSnapshotStore(_dir);
        Assert.True(store.SaveOriginalIfMissing("42", OriginalWithMarkers()));
        Assert.True(store.Exists("42"));

        var changed = new List<ChapterEntry> { new ChapterEntry(5, "Something else") };
        Assert.False(store.SaveOriginalIfMissing("42", changed));

        var loaded = store.Load("42");
        Assert.Equal(4, loaded.OriginalChapters.Count);
        Assert.Equal("Chapter 1", loaded.OriginalChapters[0].Name);
    }

    [Fact]
    public void RoundTrip_PreservesMarkerTypesAndMetadata()
    {
        var store = new FileChapterSnapshotStore(_dir);
        var original = OriginalWithMarkers();
        store.SaveOriginalIfMissing("7", original);

        var loaded = new FileChapterSnapshotStore(_dir).Load("7");
        Assert.Equal("7", loaded.ItemId);
        Assert.Equal(DateTimeKind.Utc, loaded.CreatedUtc.Kind);
        Assert.Equal(original.Count, loaded.OriginalChapters.Count);
        for (int i = 0; i < original.Count; i++)
        {
            Assert.True(original[i].SameAs(loaded.OriginalChapters[i]), "chapter " + i);
        }
        Assert.Equal(ChapterMarkerKind.IntroStart, loaded.OriginalChapters[1].MarkerKind);
        Assert.Equal(ChapterMarkerKind.IntroEnd, loaded.OriginalChapters[2].MarkerKind);
        Assert.Equal(ChapterMarkerKind.CreditsStart, loaded.OriginalChapters[3].MarkerKind);
        Assert.Equal("abc", loaded.OriginalChapters[0].ImageTag);
        Assert.Equal("/cache/ch0.jpg", loaded.OriginalChapters[0].ImagePath);
    }

    [Fact]
    public void SaveAppliedMarks_KeepsOriginalChapters_AndLeavesNoTempFiles()
    {
        var store = new FileChapterSnapshotStore(_dir);
        store.SaveOriginalIfMissing("9", OriginalWithMarkers());
        store.SaveAppliedMarks("9", new[] { new AppliedBreakMark { StartPositionTicks = 600 * ChapterEntry.TicksPerSecond, Label = "WBRB Break", Confidence = 0.9 } }, false);

        var loaded = store.Load("9");
        Assert.Equal(4, loaded.OriginalChapters.Count);
        Assert.Single(loaded.AppliedBreakMarks);
        Assert.Equal(0.9, loaded.AppliedBreakMarks[0].Confidence);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.Equal(new[] { "9" }, store.ListItemIds());
    }

    [Fact]
    public void SaveAppliedMarks_WithoutOriginal_Throws()
    {
        var store = new FileChapterSnapshotStore(_dir);
        Assert.Throws<InvalidOperationException>(() => store.SaveAppliedMarks("none", new List<AppliedBreakMark>(), false));
    }

    [Fact]
    public void OddItemIds_GetSafeDistinctFileNames()
    {
        var store = new FileChapterSnapshotStore(_dir);
        store.SaveOriginalIfMissing("../a/b", new List<ChapterEntry>());
        store.SaveOriginalIfMissing("../a_b", new List<ChapterEntry>());
        var p1 = store.GetFilePath("../a/b");
        Assert.StartsWith(store.DirectoryPath, p1);
        Assert.NotEqual(p1, store.GetFilePath("../a_b"));
        Assert.True(File.Exists(p1));
    }

    [Fact]
    public void DefaultDirectory_IsSnapshotsUnderPluginData()
    {
        Assert.Equal(Path.Combine("/data/plugins/rb", "snapshots"), FileChapterSnapshotStore.DefaultDirectory("/data/plugins/rb"));
    }

    [Fact]
    public void Load_Missing_ReturnsNull()
    {
        Assert.Null(new FileChapterSnapshotStore(_dir).Load("missing"));
    }
}
