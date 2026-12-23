using RightBack.Core.Abstractions;
using RightBack.Core.Chapters;
using RightBack.Core.Diagnostics;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Tests;

public class DiscChapterBreakTests
{
    private static long S(double seconds) => (long)(seconds * ChapterEntry.TicksPerSecond);

    private static List<ChapterEntry> Disc() => new()
    {
        new ChapterEntry(S(0), "Chapter 1") { ImageTag = "a" },
        new ChapterEntry(S(412), "Chapter 2") { ImageTag = "b" },
        new ChapterEntry(S(900), "Chapter 3") { ImageTag = "c" },
        new ChapterEntry(S(1333), "Chapter 4")
    };

    private static List<AppliedBreakMark> Breaks(params double[] at) => at.Select(s => new AppliedBreakMark { StartPositionTicks = S(s) }).ToList();

    [Fact]
    public void Merge_AddsBreaksBetweenDiscChapters_AndKeepsEveryOne()
    {
        var planner = new ChapterMergePlanner();
        Assert.True(planner.HasRealChapters(Disc()));
        var merged = planner.Merge(Disc(), Breaks(600, 1200));
        Assert.Equal(new[] { "Chapter 1", "Chapter 2", "WBRB Break 1", "Chapter 3", "WBRB Break 2", "Chapter 4" }, merged.Select(c => c.Name));
        Assert.Equal(new[] { "a", "b", "c" }, merged.Where(c => c.ImageTag != null).Select(c => c.ImageTag));
    }

    [Fact]
    public void Merge_StillDropsUniformFiveMinuteChapters()
    {
        var auto = Enumerable.Range(0, 5).Select(i => new ChapterEntry(S(300 * i), "Chapter " + (i + 1))).ToList();
        Assert.Equal(new[] { "WBRB Break 1" }, new ChapterMergePlanner().Merge(auto, Breaks(700)).Select(c => c.Name));
    }

    /// <summary>Returns chapters that share a time in the opposite order from how they were saved.</summary>
    private sealed class ReversingStore : IChapterStore
    {
        private List<ChapterEntry> _chapters = Disc();
        public int Saves;
        public IReadOnlyList<ChapterEntry> GetChapters(string itemId) => _chapters.AsEnumerable().Reverse().OrderBy(c => c.StartPositionTicks).ToList();
        public void SaveChapters(string itemId, IReadOnlyList<ChapterEntry> chapters) { Saves++; _chapters = chapters.ToList(); }
    }

    [Fact]
    public void Repair_BreakAtTheSameTimeAsADiscChapter_IsNotRewrittenEveryNight()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-disc-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReversingStore();
            var coordinator = new ChapterWriteCoordinator(store, new FileChapterSnapshotStore(dir));
            coordinator.Apply("1", new[] { new BreakMark { StartPositionTicks = S(900) } });
            Assert.Equal(ChapterWriteOutcome.AlreadyUpToDate, coordinator.Repair("1").Outcome);
            Assert.Equal(1, store.Saves);

            coordinator.Undo("1");
            Assert.Equal(Disc().Select(c => c.Name), store.GetChapters("1").Select(c => c.Name));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Scanner_NoLongerSkipsItemsWithDiscChapters_EvenWhenTheOldSettingWasSaved()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(TestRepo.Root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("SkipItemsWithRealChapters", File.ReadAllText(file));
        }
    }

    [Theory]
    [InlineData(0, null, true)]
    [InlineData(0, 10, false)]  // the channel's own interval is enough
    [InlineData(10, null, false)]
    [InlineData(10, 0, true)]   // the channel turned the global fallback off
    public void BreakAudit_UsesTheChannelsOwnFallbackInterval(int global, int? own, bool flagged)
    {
        var channel = new VirtualChannelDefinition { Id = "a", UnscannedFallbackBreakIntervalMinutes = own };
        var options = new SchedulerOptions { UnscannedFallbackBreakIntervalMinutes = global };
        var report = BreakPacingAuditor.Audit(new[]
        {
            new BreakAuditChannelInput { ChannelId = "a", ProgramCount = 5, LongUnbrokenCount = 2, LongestUnbrokenMinutes = 50, HasFallbackBreaks = options.ResolveFallbackIntervalMinutes(channel) > 0 }
        });
        Assert.Equal(flagged ? 1 : 0, report.LongUnbrokenCount);

        var service = File.ReadAllText(Path.Combine(TestRepo.Root, "src", "RightBack.Emby", "Api", "DiagnosticsSelfTestService.cs"));
        Assert.Contains("HasFallbackBreaks = schedulerOptions.ResolveFallbackIntervalMinutes(c) > 0", service);
    }
}
