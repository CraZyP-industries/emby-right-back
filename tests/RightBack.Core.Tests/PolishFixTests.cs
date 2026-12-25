using RightBack.Core.Abstractions;
using RightBack.Core.Bridge;
using RightBack.Core.Chapters;
using RightBack.Core.Detection;
using RightBack.Core.Diagnostics;
using RightBack.Core.Filler;
using RightBack.Core.Lineup;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Tests;

public class PolishFixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rightback-polish-" + Guid.NewGuid().ToString("N"));

    public PolishFixTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static long S(double seconds) => (long)Math.Round(seconds * ChapterEntry.TicksPerSecond);

    private static BreakMark Mark(double seconds, double confidence = 0.8, BreakMarkSource source = BreakMarkSource.BlackFrame) =>
        new BreakMark { StartPositionTicks = S(seconds), Confidence = confidence, Source = source };

    // ---------- #13 Repair idempotency ----------

    [Fact]
    public void Repair_ReturnsAlreadyUpToDate_WhenEmbyFilledIndexAndImageFields()
    {
        var store = new MemoryChapterStore();
        var snaps = new FileChapterSnapshotStore(Path.Combine(_dir, "snap"));
        var coord = new ChapterWriteCoordinator(store, snaps);
        store.Set("1", new[] { new ChapterEntry(S(0), "Chapter 1") });
        coord.Apply("1", new[] { Mark(600), Mark(1200) });

        // Simulate live Emby: stored chapters come back with ChapterIndex, ImageTag and ImageDateModified filled in.
        var stored = store.GetChapters("1").Select((c, i) =>
        {
            var e = c.Clone();
            e.ChapterIndex = i;
            e.ImageTag = "tag" + i;
            e.ImagePath = "/cache/" + i + ".jpg";
            e.ImageDateModified = new DateTimeOffset(2026, 12, 19, 1, 2, 3, TimeSpan.Zero);
            return e;
        }).ToList();
        store.Set("1", stored);
        int savesBefore = store.SaveCount;

        var first = coord.Repair("1");
        var second = coord.Repair("1");

        Assert.Equal(ChapterWriteOutcome.AlreadyUpToDate, first.Outcome);
        Assert.Equal(ChapterWriteOutcome.AlreadyUpToDate, second.Outcome);
        Assert.Equal(savesBefore, store.SaveCount);
    }

    [Fact]
    public void Repair_StillRepairs_WhenBreakMarksWereLost()
    {
        var store = new MemoryChapterStore();
        var snaps = new FileChapterSnapshotStore(Path.Combine(_dir, "snap2"));
        var coord = new ChapterWriteCoordinator(store, snaps);
        store.Set("1", new[] { new ChapterEntry(S(0), "Chapter 1") });
        coord.Apply("1", new[] { Mark(600) });
        store.Set("1", new[] { new ChapterEntry(S(0), "Chapter 1") { ChapterIndex = 0, ImageTag = "x" } });
        Assert.Equal(ChapterWriteOutcome.Repaired, coord.Repair("1").Outcome);
        Assert.Equal(ChapterWriteOutcome.AlreadyUpToDate, coord.Repair("1").Outcome);
    }

    [Fact]
    public void SameMeaningAs_IgnoresImageAndIndexFields_ButNotNameOrTime()
    {
        var a = new ChapterEntry(S(10), "WBRB Break 1");
        var b = new ChapterEntry(S(10), "WBRB Break 1") { ChapterIndex = 3, ImageTag = "abc", ImageDateModified = DateTimeOffset.UtcNow };
        Assert.True(a.SameMeaningAs(b));
        Assert.False(a.SameAs(b));
        Assert.False(a.SameMeaningAs(new ChapterEntry(S(11), "WBRB Break 1")));
        Assert.False(a.SameMeaningAs(new ChapterEntry(S(10), "Other")));
    }

    // ---------- #8 DryRunPreviewOnly on Debug/ScanItem ----------

    [Theory]
    [InlineData(null, null, true, true)]
    [InlineData(false, null, true, true)]    // preview setting wins
    [InlineData(false, false, true, true)]
    [InlineData(false, true, true, false)]   // explicit force writes
    [InlineData(true, true, true, true)]     // explicit dry run stays dry
    [InlineData(false, null, false, false)]  // preview off: old behavior
    [InlineData(null, null, false, true)]
    public void DebugScan_WritePolicy(bool? dryRun, bool? forceWrite, bool previewOnly, bool expectDry)
    {
        Assert.Equal(expectDry, DebugScanWritePolicy.IsDryRun(dryRun, forceWrite, previewOnly));
    }

    // ---------- #9 atomic cooldown ----------

    [Fact]
    public void TryReserve_IsAtomic_OnlyOneConcurrentCallerWins()
    {
        var tracker = new InMemoryRecentClipTracker(60);
        int wins = 0;
        Parallel.For(0, 64, _ =>
        {
            if (tracker.TryReserve("clip"))
            {
                Interlocked.Increment(ref wins);
            }
        });
        Assert.Equal(1, wins);
        Assert.True(tracker.IsOnCooldown("clip"));
    }

    [Fact]
    public void TryReserve_SucceedsAgainAfterCooldownExpires()
    {
        var now = new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);
        var tracker = new InMemoryRecentClipTracker(TimeSpan.FromMinutes(60), () => now);
        Assert.True(tracker.TryReserve("a"));
        Assert.False(tracker.TryReserve("a"));
        now = now.AddMinutes(61);
        Assert.True(tracker.TryReserve("a"));
    }

    [Fact]
    public void SetCooldownIfChanged_OnlyChangesWhenDifferent()
    {
        var tracker = new InMemoryRecentClipTracker(60);
        Assert.False(tracker.SetCooldownIfChanged(TimeSpan.FromMinutes(60)));
        Assert.True(tracker.SetCooldownIfChanged(TimeSpan.FromMinutes(30)));
        Assert.Equal(TimeSpan.FromMinutes(30), tracker.Cooldown);
        Assert.True(tracker.SetCooldownIfChanged(TimeSpan.FromMinutes(-5)));
        Assert.Equal(TimeSpan.Zero, tracker.Cooldown);
    }

    [Fact]
    public void BreakPlanner_ConcurrentBreaks_DoNotShareFreshCommercials()
    {
        var clips = Enumerable.Range(1, 8).Select(i => new FillerClip { ItemId = "c" + i, Name = "c" + i, Type = FillerClipType.Commercial, DurationSeconds = 30 }).ToArray();
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(clips);
        var tracker = new InMemoryRecentClipTracker(60);
        var results = new System.Collections.Concurrent.ConcurrentBag<List<string>>();
        Parallel.For(0, 2, i =>
        {
            var plan = new BreakPlanner(idx, new Random(i + 1), 180, tracker).Build(new BreakRequest { Seconds = 60, Bumps = false });
            results.Add(plan.Clips.Select(c => c.ItemId).ToList());
        });
        var lists = results.ToList();
        Assert.Empty(lists[0].Intersect(lists[1]));
    }

    // ---------- #10 zero-length commercials ----------

    [Fact]
    public void BreakPlanner_NeverUsesZeroOrNegativeLengthClips()
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(new[]
        {
            new FillerClip { ItemId = "zero", Name = "zero", Type = FillerClipType.Commercial, DurationSeconds = 0 },
            new FillerClip { ItemId = "neg", Name = "neg", Type = FillerClipType.Commercial, DurationSeconds = -5 },
            new FillerClip { ItemId = "ok", Name = "ok", Type = FillerClipType.Commercial, DurationSeconds = 30 },
        });
        var plan = new BreakPlanner(idx, new Random(3), 180).Build(new BreakRequest { Seconds = 120, Bumps = false, AllowOvershootSeconds = 30 });
        Assert.DoesNotContain(plan.Clips, c => c.DurationSeconds <= 0);
        Assert.All(plan.Clips, c => Assert.Equal("ok", c.ItemId));

        var onlyZero = new InMemoryFillerIndex();
        onlyZero.ReplaceAll(new[] { new FillerClip { ItemId = "zero", Name = "zero", Type = FillerClipType.Commercial, DurationSeconds = 0 } });
        var empty = new BreakPlanner(onlyZero, new Random(3), 180).Build(new BreakRequest { Seconds = 60, Bumps = false });
        Assert.Empty(empty.Clips);
    }

    // ---------- #14 snapshot identity ----------

    [Fact]
    public void Snapshot_StoresMediaPathAndDuration_AndOldJsonStillLoads()
    {
        var dir = Path.Combine(_dir, "snapid");
        var snaps = new FileChapterSnapshotStore(dir);
        snaps.SaveOriginalIfMissing("7", new[] { new ChapterEntry(S(0), "Chapter 1") });
        snaps.SaveItemIdentity("7", "/media/show.mkv", 1234.5);
        var loaded = snaps.Load("7");
        Assert.Equal("/media/show.mkv", loaded!.MediaPath);
        Assert.Equal(1234.5, loaded.DurationSeconds);

        // Old snapshot JSON without the new fields.
        var oldDir = Path.Combine(_dir, "snapold");
        var old = new FileChapterSnapshotStore(oldDir);
        old.SaveOriginalIfMissing("8", new[] { new ChapterEntry(S(0), "Chapter 1") });
        var file = Directory.GetFiles(oldDir, "*.json").Single();
        var json = File.ReadAllText(file);
        Assert.DoesNotContain("MediaPath", json);
        var oldLoaded = old.Load("8");
        Assert.Null(oldLoaded!.MediaPath);
        Assert.Null(oldLoaded.DurationSeconds);
    }

    [Fact]
    public void UndoAndRepair_SkipWhenItemIdentityChanged_UnlessForced()
    {
        var store = new MemoryChapterStore();
        var snaps = new FileChapterSnapshotStore(Path.Combine(_dir, "snapguard"));
        var live = new ChapterItemIdentity { MediaPath = "/media/a.mkv", DurationSeconds = 1400 };
        var coord = new ChapterWriteCoordinator(store, snaps) { IdentityProvider = _ => live };
        var warnings = new List<string>();
        coord.Warn = (_, msg, _) => warnings.Add(msg);

        store.Set("5", new[] { new ChapterEntry(S(0), "Chapter 1") });
        coord.Apply("5", new[] { Mark(600) });
        Assert.Equal("/media/a.mkv", snaps.Load("5")!.MediaPath);

        // Library rebuild: same ID now points at a different file.
        live = new ChapterItemIdentity { MediaPath = "/media/other.mkv", DurationSeconds = 1400 };
        Assert.Equal(ChapterWriteOutcome.IdentityMismatch, coord.Repair("5").Outcome);
        Assert.Equal(ChapterWriteOutcome.IdentityMismatch, coord.Undo("5").Outcome);
        Assert.Equal(2, warnings.Count);

        // Duration change alone is also a mismatch.
        live = new ChapterItemIdentity { MediaPath = "/media/a.mkv", DurationSeconds = 900 };
        Assert.Equal(ChapterWriteOutcome.IdentityMismatch, coord.Undo("5").Outcome);

        coord.ForceIdentityMismatch = true;
        Assert.Equal(ChapterWriteOutcome.Undone, coord.Undo("5").Outcome);
    }

    [Fact]
    public void Repair_WorksNormally_WhenIdentityMatches()
    {
        var store = new MemoryChapterStore();
        var snaps = new FileChapterSnapshotStore(Path.Combine(_dir, "snapmatch"));
        var coord = new ChapterWriteCoordinator(store, snaps)
        {
            IdentityProvider = _ => new ChapterItemIdentity { MediaPath = @"\media\a.mkv", DurationSeconds = 1400.5 }
        };
        store.Set("5", new[] { new ChapterEntry(S(0), "Chapter 1") });
        coord.Apply("5", new[] { Mark(600) });
        coord.IdentityProvider = _ => new ChapterItemIdentity { MediaPath = "/media/a.mkv", DurationSeconds = 1401 };
        Assert.Equal(ChapterWriteOutcome.AlreadyUpToDate, coord.Repair("5").Outcome);
    }

    // ---------- #16 movie scene-cut priority and close-break fallback ----------

    [Fact]
    public void Movie_SceneCut_OutranksWeakSilenceOnlyCue()
    {
        var weak = new BreakMark { StartPositionTicks = S(1120), Confidence = 0.30 };
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { weak }, new[] { new SceneChangeHit(1085, 20) });
        var first = breaks.First(b => b.TargetSeconds == 1080);
        Assert.Equal(1085, first.StartSeconds, 3);
        Assert.Equal(MovieBreak.SceneCutReason, first.Reason);
    }

    [Fact]
    public void Movie_WeakCue_StillUsed_WhenNoSceneCutInWindow()
    {
        var weak = new BreakMark { StartPositionTicks = S(1120), Confidence = 0.30 };
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { weak }, Array.Empty<SceneChangeHit>());
        Assert.Equal(1120, breaks.First(b => b.TargetSeconds == 1080).StartSeconds, 3);
    }

    [Fact]
    public void Movie_StrongCue_StillBeatsSceneCut()
    {
        var strong = new BreakMark { StartPositionTicks = S(1120), Confidence = 0.8 };
        var breaks = new MovieBreakPlanner().Plan(3600, new List<BreakMark> { strong }, new[] { new SceneChangeHit(1085, 20) });
        Assert.Equal(1120, breaks.First(b => b.TargetSeconds == 1080).StartSeconds, 3);
    }

    [Fact]
    public void Movie_CloseSnappedBreak_FallsBackToTargetInsteadOfDropping()
    {
        // Targets 900, 1800. A cue at 1070 snaps the 900 target forward; a cue at 1700 snaps 1800 back.
        // Distance 630 >= 180, fine. Construct a case where the snap lands too close.
        var planner = new MovieBreakPlanner(new MovieBreakOptions
        {
            MovieFirstActSeconds = 900,
            MovieBreakIntervalSeconds = 900,
            MovieSnapWindowSeconds = 800,
            MinSpacingSeconds = 180,
            MovieLateActIntervalSeconds = 0,
            MovieLateActWindowSeconds = 0
        });
        var cues = new List<BreakMark>
        {
            new BreakMark { StartPositionTicks = S(1000), Confidence = 0.9 },
            new BreakMark { StartPositionTicks = S(1100), Confidence = 0.9 },
        };
        var breaks = planner.Plan(3600, cues);
        // 900 -> 1000, 1800 -> 1100 would be only 100 s apart; fallback to 1800 keeps the slot.
        Assert.Contains(breaks, b => Math.Abs(b.StartSeconds - 1000) < 0.01);
        Assert.Contains(breaks, b => Math.Abs(b.StartSeconds - 1800) < 0.01);
        for (int i = 1; i < breaks.Count; i++)
        {
            Assert.True(breaks[i].StartSeconds - breaks[i - 1].StartSeconds >= 180);
        }
    }

    // ---------- #18 ffmpeg quoting ----------

    [Fact]
    public void FfmpegQuote_DoublesTrailingBackslashes()
    {
        Assert.Equal("\"C:\\dir\\\\\"", BreakPointScorer.Quote(@"C:\dir\"));
        Assert.Equal("\"C:\\dir\"", BreakPointScorer.Quote(@"C:\dir"));
        Assert.Equal("\"a b\"", BreakPointScorer.Quote("a b"));
        Assert.Equal("\"say \\\"hi\\\"\"", BreakPointScorer.Quote("say \"hi\""));
        Assert.Contains("-i \"\\\\share\\tv\\\\\" ", BreakPointScorer.BuildFfmpegArguments(@"\\share\tv\", null));
    }

    // ---------- #20 FS42 path boundary ----------

    [Fact]
    public void Fs42Remap_RespectsPathSeparatorBoundary()
    {
        var map = new[] { new PathPrefixMapping("/media", "/srv/video") };
        Assert.Equal("/srv/video/show.mkv", Fs42ManifestBuilder.RemapPath("/media/show.mkv", map));
        Assert.Equal("/srv/video", Fs42ManifestBuilder.RemapPath("/media", map));
        Assert.Equal("/media2/show.mkv", Fs42ManifestBuilder.RemapPath("/media2/show.mkv", map));
        var slash = new[] { new PathPrefixMapping("/media/", "/srv/video/") };
        Assert.Equal("/srv/video/show.mkv", Fs42ManifestBuilder.RemapPath("/media/show.mkv", slash));
        Assert.Equal("/media20/x.mkv", Fs42ManifestBuilder.RemapPath("/media20/x.mkv", slash));
    }

    // ---------- #21 rolling log ----------

    [Fact]
    public void RollingDebugLog_WritesFile_AndSurvivesBadPath()
    {
        var file = Path.Combine(_dir, "logs", "debug.log");
        var log = new RollingDebugLog(50, file);
        log.Info("test", "hello");
        Assert.Contains("hello", File.ReadAllText(file));
        Assert.Single(log.GetRecent(10));

        // A path that cannot be a directory must not throw or lose the in-memory entry.
        var blocker = Path.Combine(_dir, "blocker");
        File.WriteAllText(blocker, "x");
        var bad = new RollingDebugLog(50, Path.Combine(blocker, "sub", "debug.log"));
        bad.Warn("test", "still kept");
        Assert.Single(bad.GetRecent(10));
    }

    // ---------- #22 report pruning ----------

    [Fact]
    public void ReportPruner_KeepsNewest30Files()
    {
        var folder = Path.Combine(_dir, "reports");
        Directory.CreateDirectory(folder);
        for (int i = 0; i < 20; i++)
        {
            var stamp = "preview-20261201-" + i.ToString("D6");
            File.WriteAllText(Path.Combine(folder, stamp + ".json"), "{}");
            File.WriteAllText(Path.Combine(folder, stamp + ".txt"), "x");
        }
        File.WriteAllText(Path.Combine(folder, "notes.md"), "keep");
        int deleted = ScanReportPruner.Prune(folder);
        Assert.Equal(10, deleted);
        var left = Directory.GetFiles(folder, "preview-*");
        Assert.Equal(30, left.Length);
        Assert.DoesNotContain(left, f => Path.GetFileName(f).StartsWith("preview-20261201-000000"));
        Assert.Contains(left, f => Path.GetFileName(f).StartsWith("preview-20261201-000019"));
        Assert.True(File.Exists(Path.Combine(folder, "notes.md")));
        Assert.Equal(0, ScanReportPruner.Prune(folder));
        Assert.Equal(0, ScanReportPruner.Prune(Path.Combine(_dir, "missing")));
    }

    // ---------- #24 ZIP table ----------

    [Fact]
    public void ZipTable_RejectsShortZips_AndKeepsFirstDuplicate()
    {
        var t = new ZipToDmaTable();
        Assert.Null(ZipToDmaTable.NormalizeZip("1234"));
        Assert.Null(ZipToDmaTable.NormalizeZip("2138"));
        Assert.Equal("02138", ZipToDmaTable.NormalizeZip("02138"));
        Assert.Equal("02138", ZipToDmaTable.NormalizeZip("02138-1234"));
        t.LoadText("zip_code,dma_code,dma_description\n1234,501,Short\n10001,501,New York\n10001,803,Los Angeles\n");
        Assert.Null(t.FindByZip("01234"));
        Assert.Equal(501, t.FindByZip("10001")!.DmaCode);
    }

    [Fact]
    public void ZipCache_ReusesTable_UntilFileChanges()
    {
        var path = Path.Combine(_dir, "zip.tsv");
        File.WriteAllText(path, "10001\t501\tNew York\n");
        var cache = new ZipToDmaTableCache();
        var a = cache.Get(path, out bool reloaded1, out _, out _);
        var b = cache.Get(path, out bool reloaded2, out _, out _);
        Assert.True(reloaded1);
        Assert.False(reloaded2);
        Assert.Same(a, b);
        Assert.Equal(1, cache.LoadCount);

        File.WriteAllText(path, "10001\t501\tNew York\n60601\t602\tChicago\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
        var c = cache.Get(path, out bool reloaded3, out _, out _);
        Assert.True(reloaded3);
        Assert.NotSame(a, c);
        Assert.Equal(602, c.FindByZip("60601")!.DmaCode);

        var missing = cache.Get(Path.Combine(_dir, "nope.tsv"), out _, out bool fileMissing, out _);
        Assert.True(fileMissing);
        Assert.NotNull(missing.FindByZip("90001"));
    }
}
