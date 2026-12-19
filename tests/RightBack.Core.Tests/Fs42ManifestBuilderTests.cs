using RightBack.Core.Bridge;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Tests;

public class Fs42ManifestBuilderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rb-fs42-" + Guid.NewGuid().ToString("N"));

    public Fs42ManifestBuilderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private FileChapterSnapshotStore StoreWith(string id, double[] marks, bool undone = false)
    {
        var store = new FileChapterSnapshotStore(_dir);
        store.SaveOriginalIfMissing(id, Array.Empty<RightBack.Core.Models.ChapterEntry>());
        var applied = marks.Select(s => new AppliedBreakMark { StartPositionTicks = (long)(s * 10_000_000) }).ToList();
        store.SaveAppliedMarks(id, applied, undone);
        return store;
    }

    private static readonly Dictionary<string, Fs42ItemInfo> Items = new()
    {
        ["1"] = new Fs42ItemInfo { MediaPath = "/media/TV/Show/ep1.mkv", Title = "Ep 1", DurationSeconds = 1320 },
        ["2"] = new Fs42ItemInfo { MediaPath = "/media/Movies/Film.mkv", Title = "Film", DurationSeconds = 5400 },
        ["3"] = new Fs42ItemInfo { MediaPath = "/media/TV/Show/ep3.mkv", Title = "Ep 3", DurationSeconds = 1300 },
        ["4"] = new Fs42ItemInfo { MediaPath = null!, Title = "No path", DurationSeconds = 10 },
    };

    private static Fs42ItemInfo? Lookup(string id) => Items.TryGetValue(id, out var v) ? v : null;

    [Fact]
    public void BuildsManifestWithDefaults()
    {
        var store = StoreWith("1", new[] { 600.5, 300.25 });
        var m = new Fs42ManifestBuilder(store, () => new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc)).Build(Lookup);

        Assert.Equal(1, m.SchemaVersion);
        var e = Assert.Single(m.Entries);
        Assert.Equal("1", e.ItemId);
        Assert.Equal("/media/TV/Show/ep1.mkv", e.MediaPath);
        Assert.Equal("Ep 1", e.Title);
        Assert.Equal(1320, e.DurationSeconds);
        Assert.Equal(new[] { 300.25, 600.5 }, e.BreakPointsSeconds);
        Assert.Equal("standard", e.BreakStrategy);
        Assert.Equal("WBRB", e.Source);
    }

    [Fact]
    public void RemapsPathPrefix()
    {
        var store = StoreWith("1", new[] { 300.0 });
        var m = new Fs42ManifestBuilder(store).Build(Lookup, new[] { new PathPrefixMapping("/media/", "/mnt/Data/Media/") });
        Assert.Equal("/mnt/Data/Media/TV/Show/ep1.mkv", m.Entries[0].MediaPath);
    }

    [Fact]
    public void RemapLeavesUnmatchedPathsAlone()
    {
        Assert.Equal("/other/a.mkv", Fs42ManifestBuilder.RemapPath("/other/a.mkv", new[] { new PathPrefixMapping("/media/", "/x/") }));
        Assert.Equal("/mnt/a.mkv", Fs42ManifestBuilder.RemapPath(@"\media\a.mkv".Replace(@"\media\", "/media/"), new[] { new PathPrefixMapping("/media/", "/mnt/") }));
    }

    [Fact]
    public void SkipsUndoneEmptyAndUnknownPath()
    {
        var store = StoreWith("1", new[] { 300.0 });
        store.SaveOriginalIfMissing("2", Array.Empty<RightBack.Core.Models.ChapterEntry>());
        store.SaveAppliedMarks("2", new[] { new AppliedBreakMark { StartPositionTicks = 100L * 10_000_000 } }, true);
        store.SaveOriginalIfMissing("3", Array.Empty<RightBack.Core.Models.ChapterEntry>());
        store.SaveAppliedMarks("3", Array.Empty<AppliedBreakMark>(), false);
        store.SaveOriginalIfMissing("4", Array.Empty<RightBack.Core.Models.ChapterEntry>());
        store.SaveAppliedMarks("4", new[] { new AppliedBreakMark { StartPositionTicks = 50L * 10_000_000 } }, false);

        var m = new Fs42ManifestBuilder(store).Build(Lookup);
        Assert.Single(m.Entries);
        Assert.Equal("1", m.Entries[0].ItemId);
        Assert.Equal(3, m.Skipped.Count);
        Assert.Contains(m.Skipped, s => s.StartsWith("2") && s.Contains("undone"));
        Assert.Contains(m.Skipped, s => s.StartsWith("4") && s.Contains("path"));
    }

    [Fact]
    public void EmptyStoreGivesEmptyManifest()
    {
        var m = new Fs42ManifestBuilder(new FileChapterSnapshotStore(_dir)).Build(Lookup);
        Assert.Empty(m.Entries);
    }

    [Fact]
    public void LiveSnapshotShapeFor2911IsExported()
    {
        // Exact snapshot JSON shape written on live Emby after "scan 2911 --apply" (3 WBRB Break marks).
        var json = "{\"FormatVersion\":1,\"ItemId\":\"2911\",\"CreatedUtc\":\"\\/Date(1797720557345)\\/\",\"OriginalChapters\":[],"
            + "\"AppliedBreakMarks\":[{\"StartPositionTicks\":3000000000,\"Label\":\"WBRB Break\",\"Confidence\":0.8,\"Source\":0},"
            + "{\"StartPositionTicks\":6000000000,\"Label\":\"WBRB Break\",\"Confidence\":0.8,\"Source\":0},"
            + "{\"StartPositionTicks\":9000000000,\"Label\":\"WBRB Break\",\"Confidence\":0.75,\"Source\":0}],"
            + "\"AppliedUtc\":\"\\/Date(1797720557407)\\/\",\"Undone\":false}";
        File.WriteAllText(Path.Combine(_dir, "2911.json"), json);

        var store = new FileChapterSnapshotStore(_dir);
        var m = new Fs42ManifestBuilder(store).Build(id => id == "2911"
            ? new Fs42ItemInfo { MediaPath = "/media/TV/Show/ep.mkv", Title = "Ep", DurationSeconds = 1320 }
            : null);

        Assert.Equal(1, m.SnapshotFileCount);
        var e = Assert.Single(m.Entries);
        Assert.Equal("2911", e.ItemId);
        Assert.Equal(new[] { 300.0, 600.0, 900.0 }, e.BreakPointsSeconds);
        Assert.Empty(m.Skipped);
    }

    [Fact]
    public void SnapshotFoundEvenWhenFileNameDiffersFromItemId()
    {
        var json = "{\"FormatVersion\":1,\"ItemId\":\"2911\",\"OriginalChapters\":[],"
            + "\"AppliedBreakMarks\":[{\"StartPositionTicks\":1200000000}],\"Undone\":false}";
        File.WriteAllText(Path.Combine(_dir, "renamed-copy.json"), json);
        var m = new Fs42ManifestBuilder(new FileChapterSnapshotStore(_dir)).Build(id => new Fs42ItemInfo { MediaPath = "/m/a.mkv", Title = "A", DurationSeconds = 600 });
        Assert.Single(m.Entries);
        Assert.Equal("2911", m.Entries[0].ItemId);
    }

    [Fact]
    public void FallsBackToBreakChaptersAndExplainsSkips()
    {
        var store = StoreWith("2911", Array.Empty<double>());
        var found = new Fs42ManifestBuilder(store).Build(
            id => new Fs42ItemInfo { MediaPath = "/m/a.mkv", Title = "A", DurationSeconds = 600 },
            null,
            id => new List<double> { 450, 150 },
            "WBRB Break");
        Assert.Equal(new[] { 150.0, 450.0 }, Assert.Single(found.Entries).BreakPointsSeconds);

        var missing = new Fs42ManifestBuilder(store).Build(id => null);
        Assert.Empty(missing.Entries);
        Assert.Contains(missing.Skipped, x => x.StartsWith("2911") && x.Contains("no saved break marks"));

        var store2 = StoreWith("2911", new[] { 100.0 });
        var noPath = new Fs42ManifestBuilder(store2).Build(id => null);
        Assert.Contains(noPath.Skipped, x => x.StartsWith("2911") && x.Contains("item not found"));
    }
}
