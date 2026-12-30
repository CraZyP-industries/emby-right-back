using RightBack.Core.Chapters;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Tests;

public class OriginalFillerScanRunnerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rb-scan-" + Guid.NewGuid().ToString("N"));
    private readonly MemoryChapterStore _store = new MemoryChapterStore();
    private readonly FileChapterSnapshotStore _snaps;
    private readonly ChapterWriteCoordinator _coord;

    public OriginalFillerScanRunnerTests()
    {
        Directory.CreateDirectory(_dir);
        _snaps = new FileChapterSnapshotStore(_dir);
        _coord = new ChapterWriteCoordinator(_store, _snaps);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static ChapterEntry[] Chapters()
    {
        return new[]
        {
            new ChapterEntry(0, "Chapter 1"),
            new ChapterEntry(300 * ChapterEntry.TicksPerSecond, "WBRB Break 1"),
            new ChapterEntry(600 * ChapterEntry.TicksPerSecond, "Chapter 2")
        };
    }

    private static string[] Fingerprint(IEnumerable<ChapterEntry> chapters)
    {
        return chapters.Select(c => c.StartPositionTicks + "|" + c.Name).ToArray();
    }

    private OriginalFillerScanItem Item(string id, string[]? tags = null, string[]? series = null, string[]? season = null)
    {
        _store.Set(id, Chapters());
        return new OriginalFillerScanItem
        {
            ItemId = id,
            Tags = (tags ?? Array.Empty<string>()).ToList(),
            SeriesTags = (series ?? Array.Empty<string>()).ToList(),
            SeasonTags = (season ?? Array.Empty<string>()).ToList()
        };
    }

    [Theory]
    [InlineData("item")]
    [InlineData("series")]
    [InlineData("season")]
    public void OvernightScan_LeavesTaggedChaptersUntouched_AndStillProcessesAnUntaggedItem(string where)
    {
        var tagged = where == "item" ? Item("tagged", tags: new[] { "wbrb-original-filler" })
            : where == "series" ? Item("tagged", series: new[] { " WBRB-Original-Filler " })
            : Item("tagged", season: new[] { "wbrb-original-filler" });
        var plain = Item("plain");
        var before = Fingerprint(_store.GetChapters("tagged"));
        int detections = 0;

        var results = OriginalFillerScanRunner.RunOvernight(new[] { tagged, plain }, _store, item =>
        {
            detections++;
            _store.SaveChapters(item.ItemId, new[] { new ChapterEntry(120 * ChapterEntry.TicksPerSecond, "WBRB Break 1") });
            return true;
        }, null);

        Assert.Equal(OriginalFillerPolicy.SkipReason, results[0].Action);
        Assert.False(results[0].DetectionRan);
        Assert.False(results[0].ChaptersSaved);
        Assert.Equal(before, Fingerprint(_store.GetChapters("tagged")));
        Assert.Equal(1, detections);
        Assert.True(results[1].DetectionRan);
        Assert.True(results[1].ChaptersSaved);
        Assert.Equal(1, _store.SaveCount);
    }

    [Fact]
    public void ManualScanAndRepair_SkipTaggedItems_WithoutSaveOrDetection()
    {
        var tagged = Item("tagged", tags: new[] { "wbrb-original-filler" });
        _snaps.SaveOriginalIfMissing("tagged", Chapters());
        _snaps.SaveAppliedMarks("tagged", new List<AppliedBreakMark> { new AppliedBreakMark { StartPositionTicks = 300 * ChapterEntry.TicksPerSecond } }, false);
        var before = Fingerprint(_store.GetChapters("tagged"));
        int detections = 0;

        var scan = OriginalFillerScanRunner.ScanOne(tagged, _store, _ => { detections++; return true; }, _coord);
        var repair = OriginalFillerScanRunner.RepairOne(tagged, _store, _coord);

        Assert.Equal(OriginalFillerPolicy.SkipReason, scan.Action);
        Assert.Equal(OriginalFillerPolicy.SkipReason, repair.Action);
        Assert.Equal(0, detections);
        Assert.False(scan.DetectionRan);
        Assert.False(scan.ChaptersSaved);
        Assert.False(repair.ChaptersSaved);
        Assert.Equal(0, _store.SaveCount);
        Assert.Equal(before, Fingerprint(_store.GetChapters("tagged")));
    }

    [Fact]
    public void RemovingTheTag_MakesTheItemEligibleAgain()
    {
        var item = Item("ep1", tags: new[] { "wbrb-original-filler" });
        int detections = 0;
        var skipped = OriginalFillerScanRunner.ScanOne(item, _store, _ => { detections++; return false; }, null);
        Assert.Equal(OriginalFillerPolicy.SkipReason, skipped.Action);
        Assert.Equal(0, detections);

        item.Tags = new List<string>();
        var scanned = OriginalFillerScanRunner.ScanOne(item, _store, _ => { detections++; return false; }, null);
        Assert.Equal(1, detections);
        Assert.True(scanned.DetectionRan);
        Assert.NotEqual(OriginalFillerPolicy.SkipReason, scanned.Action);
    }

    [Fact]
    public void Undo_StillWorksOnATaggedItem()
    {
        var tagged = Item("tagged", tags: new[] { "wbrb-original-filler" });
        var original = new[] { new ChapterEntry(0, "Original") };
        _store.Set("tagged", Chapters());
        _snaps.SaveOriginalIfMissing("tagged", original);
        _snaps.SaveAppliedMarks("tagged", new List<AppliedBreakMark> { new AppliedBreakMark { StartPositionTicks = 300 * ChapterEntry.TicksPerSecond } }, false);

        var undone = OriginalFillerScanRunner.UndoOne(tagged, _store, _coord);
        Assert.Equal(ChapterWriteOutcome.Undone.ToString(), undone.Action);
        Assert.True(undone.ChaptersSaved);
        Assert.Equal(Fingerprint(original), Fingerprint(_store.GetChapters("tagged")));
    }

    [Fact]
    public void ItemUpdate_RefreshesTheChannelListWithoutDroppingIt()
    {
        var now = new DateTime(2026, 12, 30, 15, 0, 0, DateTimeKind.Utc);
        var work = new List<Action>();
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now, TimeSpan.FromMinutes(10), work.Add);
        var tags = new List<string>();
        List<LiveTvContentItem> Load() => new()
        {
            new LiveTvContentItem { ItemId = "ep1", MediaPath = "/m/ep1.mkv", DurationSeconds = 1320, Tags = new List<string>(tags) }
        };

        Assert.Empty(cache.GetOrLoad("ch", Load)[0].Tags);
        tags.Add("wbrb-original-filler");
        cache.MarkChanged();
        Assert.Empty(cache.GetOrLoad("ch", Load)[0].Tags);
        Assert.Single(work);
        work[0]();
        Assert.Contains("wbrb-original-filler", cache.GetOrLoad("ch", Load)[0].Tags);
    }
}
