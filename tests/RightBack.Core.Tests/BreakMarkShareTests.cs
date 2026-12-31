using RightBack.Core.Chapters;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Tests;

public class BreakMarkShareTests
{
    [Fact]
    public void RelativePath_StaysInsideTheLibraryRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "wbrb-share-root");
        var inside = Path.Combine(root, "Shows", "Episode.mkv");
        Assert.Equal("Shows/Episode.mkv", BreakMarkShareIdentityRules.TryRelativePath(root, inside));
        Assert.Null(BreakMarkShareIdentityRules.TryRelativePath(root, Path.Combine(Path.GetTempPath(), "other", "Episode.mkv")));
        Assert.Null(BreakMarkShareIdentityRules.TryRelativePath("", inside));
    }

    [Fact]
    public void Hash_ChangesWhenTheFileChanges()
    {
        var dir = NewDir();
        try
        {
            var path = Path.Combine(dir, "clip.bin");
            File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
            var first = BreakMarkShareIdentityRules.HashFile(path);
            File.WriteAllBytes(path, new byte[] { 1, 2, 3, 5 });
            var second = BreakMarkShareIdentityRules.HashFile(path);
            Assert.StartsWith("sha256:", first);
            Assert.NotEqual(first, second);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Matcher_RejectsAChangedFile_AndAcceptsTheSameIdentity()
    {
        var record = Record("Shows/Episode.mkv", 4, "sha256:abc", 1320);
        var live = Identity("Shows/Episode.mkv", 4, "sha256:abc", 1320);
        Assert.Null(BreakMarkShareIdentityRules.DescribeRejection(record, live));

        live.FileSize = 5;
        Assert.Equal("file size changed", BreakMarkShareIdentityRules.DescribeRejection(record, live));
        live.FileSize = 4;
        live.ContentHash = "sha256:def";
        Assert.Equal("file content changed", BreakMarkShareIdentityRules.DescribeRejection(record, live));
        live.ContentHash = "sha256:abc";
        live.DurationSeconds = 1400;
        Assert.Equal("duration changed", BreakMarkShareIdentityRules.DescribeRejection(record, live));
    }

    [Fact]
    public void Matcher_RejectsAConflictingProviderId()
    {
        var record = Record("Shows/Episode.mkv", 4, "sha256:abc", 1320);
        record.ProviderIds.Add(new BreakMarkShareProviderId { Name = "Tmdb", Value = "11" });
        var live = Identity("Shows/Episode.mkv", 4, "sha256:abc", 1320);
        live.ProviderIds.Add(new BreakMarkShareProviderId { Name = "Tmdb", Value = "22" });
        Assert.Equal("provider id Tmdb differs", BreakMarkShareIdentityRules.DescribeRejection(record, live));
    }

    [Fact]
    public void Store_RoundTripsASidecar_WithoutTouchingMedia()
    {
        var dir = NewDir();
        try
        {
            var store = new BreakMarkShareStore(dir);
            var record = Record("Shows/Episode.mkv", 4, "sha256:abc", 1320);
            record.SourceHost = "emby";
            store.Save(record);
            var loaded = Assert.Single(store.LoadAll());
            Assert.Equal("Shows/Episode.mkv", loaded.RelativePath);
            Assert.Equal("sha256:abc", loaded.ContentHash);
            Assert.Equal(300L * ChapterEntry.TicksPerSecond, Assert.Single(loaded.BreakMarks).StartPositionTicks);
            Assert.Empty(Directory.GetFiles(dir, "*.mkv"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Planner_ImportsOnlyWhenTheFileStillMatches_AndSkipsItemsThatAlreadyHaveBreaks()
    {
        var ready = Item("1", "Shows/Ready.mkv", hasBreaks: false);
        var scanned = Item("2", "Shows/Scanned.mkv", hasBreaks: true);
        var changed = Item("3", "Shows/Changed.mkv", hasBreaks: false);
        changed.Identity.ContentHash = "sha256:new";

        var records = new List<BreakMarkShareRecord>
        {
            Record("Shows/Ready.mkv", 4, "sha256:abc", 1320),
            Record("Shows/Scanned.mkv", 4, "sha256:abc", 1320),
            Record("Shows/Changed.mkv", 4, "sha256:abc", 1320),
            Record("Shows/Missing.mkv", 4, "sha256:abc", 1320)
        };

        var plan = BreakMarkSharePlanner.Plan(new[] { ready, scanned, changed }, records);
        Assert.Equal("Import", plan.Import.Single(r => r.ItemId == "1").Action);
        Assert.Equal("Skip", plan.Import.Single(r => r.ItemId == "2").Action);
        Assert.Equal("Reject", plan.Import.Single(r => r.ItemId == "3").Action);
        Assert.Contains(plan.Import, r => r.RelativePath == "Shows/Missing.mkv" && r.Action == "Skip");
        Assert.Equal("Export", plan.Export.Single(r => r.ItemId == "2").Action);
        Assert.Equal("Skip", plan.Export.Single(r => r.ItemId == "1").Action);
    }

    [Fact]
    public void ImportWritePolicy_StaysDryWhilePreviewOnlyIsOn()
    {
        Assert.True(DebugScanWritePolicy.IsDryRun(null, null, dryRunPreviewOnly: true));
        Assert.True(DebugScanWritePolicy.IsDryRun(false, null, dryRunPreviewOnly: true));
        Assert.False(DebugScanWritePolicy.IsDryRun(false, true, dryRunPreviewOnly: true));
        Assert.False(DebugScanWritePolicy.IsDryRun(false, null, dryRunPreviewOnly: false));
    }

    private static BreakMarkShareRecord Record(string relative, long size, string hash, double duration)
    {
        return new BreakMarkShareRecord
        {
            RelativePath = relative,
            FileSize = size,
            ContentHash = hash,
            DurationSeconds = duration,
            BreakMarks = new List<AppliedBreakMark>
            {
                new AppliedBreakMark { StartPositionTicks = 300L * ChapterEntry.TicksPerSecond, Label = "WBRB Break 1", Confidence = 1 }
            }
        };
    }

    private static BreakMarkShareIdentity Identity(string relative, long size, string hash, double duration)
    {
        return new BreakMarkShareIdentity
        {
            RelativePath = relative,
            FileSize = size,
            ContentHash = hash,
            DurationSeconds = duration
        };
    }

    private static BreakMarkShareLibraryItem Item(string id, string relative, bool hasBreaks)
    {
        return new BreakMarkShareLibraryItem
        {
            ItemId = id,
            Name = id,
            HasPluginBreaks = hasBreaks,
            BreakMarks = hasBreaks
                ? new List<AppliedBreakMark> { new AppliedBreakMark { StartPositionTicks = 1, Label = "WBRB Break 1" } }
                : new List<AppliedBreakMark>(),
            Identity = Identity(relative, 4, "sha256:abc", 1320)
        };
    }

    private static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-share-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
