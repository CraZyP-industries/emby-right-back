using RightBack.Core.Diagnostics;

namespace RightBack.Core.Tests;

public class RollingDebugLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rightback-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public void DefaultCapacity_Is1000()
    {
        Assert.Equal(1000, new RollingDebugLog().Capacity);
        Assert.Equal(1000, RollingDebugLog.DefaultCapacity);
    }

    [Fact]
    public void RingBuffer_EvictsOldest_WhenFull()
    {
        var log = new RollingDebugLog(5);
        for (int i = 1; i <= 8; i++)
        {
            log.Info("scan", "m" + i);
        }
        Assert.Equal(5, log.Count);
        Assert.Equal(new[] { "m4", "m5", "m6", "m7", "m8" }, log.GetRecent(100).Select(e => e.Message));
    }

    [Fact]
    public void GetRecent_ReturnsLastN_OldestFirst()
    {
        var log = new RollingDebugLog();
        for (int i = 1; i <= 10; i++)
        {
            log.Info("scan", "m" + i);
        }
        Assert.Equal(new[] { "m8", "m9", "m10" }, log.GetRecent(3).Select(e => e.Message));
        Assert.Equal(10, log.GetRecent(200).Count);
    }

    [Fact]
    public void Filters_ByCategory_AndMinimumLevel()
    {
        var log = new RollingDebugLog();
        log.Debug("ffmpeg", "d");
        log.Info("ffmpeg", "i");
        log.Warn("scan", "w");
        log.Error("ffmpeg", "e");
        log.Info("chapters", "c", "42");

        Assert.Equal(new[] { "d", "i", "e" }, log.GetRecent(200, "FFMPEG").Select(e => e.Message));
        Assert.Equal(new[] { "w", "e" }, log.GetRecent(200, null, "warn").Select(e => e.Message));
        Assert.Equal(new[] { "e" }, log.GetRecent(200, "ffmpeg", "error").Select(e => e.Message));
        Assert.Equal("42", log.GetRecent(200, "chapters").Single().ItemId);
        Assert.Equal(5, log.GetRecent(200, null, "nonsense").Count);
    }

    [Fact]
    public void Entries_HaveUtcTimestamp_Level_Category_Message()
    {
        var fixedTime = new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Utc);
        var log = new RollingDebugLog(10, (string?)null, 1024, () => fixedTime);
        log.Log(DebugLogLevel.Warn, "snapshot", "saved", "7");
        var e = log.GetRecent().Single();
        Assert.Equal(fixedTime, e.TimestampUtc);
        Assert.Equal(DebugLogLevel.Warn, e.Level);
        Assert.Equal("snapshot", e.Category);
        Assert.Equal("saved", e.Message);
        Assert.Equal("7", e.ItemId);
    }

    [Fact]
    public void Clear_EmptiesBuffer()
    {
        var log = new RollingDebugLog();
        log.Info("a", "b");
        log.Clear();
        Assert.Equal(0, log.Count);
        Assert.Empty(log.GetRecent());
    }

    [Fact]
    public void ConcurrentWrites_AreThreadSafe_AndCapped()
    {
        var log = new RollingDebugLog(1000);
        Parallel.For(0, 8, t =>
        {
            for (int i = 0; i < 1000; i++)
            {
                log.Info("t" + t, "m" + i);
            }
        });
        Assert.Equal(1000, log.Count);
        Assert.Equal(1000, log.GetRecent(5000).Count);

        var small = new RollingDebugLog(50);
        Parallel.For(0, 4, t =>
        {
            for (int i = 0; i < 500; i++)
            {
                small.Warn("x", "y");
                _ = small.GetRecent(10);
            }
        });
        Assert.Equal(50, small.Count);
    }

    [Fact]
    public void FileLogging_AppendsFormattedLines()
    {
        var file = Path.Combine(_dir, "logs", "rightback-debug.log");
        var log = new RollingDebugLog(100, file);
        log.Info("scan", "hello", "12");
        log.Error("scan", "line1" + (char)10 + "line2");

        var lines = File.ReadAllLines(file);
        Assert.Equal(2, lines.Length);
        Assert.Contains("[INFO] scan (item 12): hello", lines[0]);
        Assert.Contains("[ERROR] scan: line1 line2", lines[1]);
    }

    [Fact]
    public void FileLogging_Rotates_WhenOverLimit_KeepingOneOldFile()
    {
        var file = Path.Combine(_dir, "rightback-debug.log");
        var log = new RollingDebugLog(100, file, 600);
        for (int i = 0; i < 200; i++)
        {
            log.Info("scan", "message number " + i + " with some padding text");
        }
        Assert.True(File.Exists(file));
        Assert.True(File.Exists(log.RotatedFilePath));
        Assert.True(new FileInfo(file).Length < 600 + 200);
        Assert.Equal(2, Directory.GetFiles(_dir).Length);
    }

    [Fact]
    public void FileLogging_Failure_DoesNotThrow()
    {
        // A directory where the file should be makes writes fail; logging must swallow it.
        Directory.CreateDirectory(_dir);
        var log = new RollingDebugLog(10, _dir);
        log.Info("scan", "still fine");
        Assert.Equal(1, log.Count);
    }

    [Fact]
    public void LazyFilePath_IsResolvedOnWrite()
    {
        string? path = null;
        var log = new RollingDebugLog(10, () => path!);
        log.Info("scan", "before path");
        path = Path.Combine(_dir, "lazy.log");
        log.Info("scan", "after path");
        var lines = File.ReadAllLines(path);
        Assert.Single(lines);
        Assert.Contains("after path", lines[0]);
    }

    [Fact]
    public void InvalidCapacity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RollingDebugLog(0));
    }
}
