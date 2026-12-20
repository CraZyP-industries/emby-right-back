using RightBack.Core.Encoding;

namespace RightBack.Core.Tests;

[Collection("faststart-cache")]
public class FastStartSpeedupTests
{
    private static byte[] Box(string type, int payload)
    {
        var b = new byte[8 + payload];
        int size = b.Length;
        b[0] = (byte)(size >> 24);
        b[1] = (byte)(size >> 16);
        b[2] = (byte)(size >> 8);
        b[3] = (byte)size;
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(b, 4);
        return b;
    }

    private static byte[] Join(params byte[][] boxes)
    {
        var ms = new MemoryStream();
        foreach (var b in boxes) ms.Write(b);
        return ms.ToArray();
    }

    private static readonly byte[] OkMp4 = Join(Box("ftyp", 16), Box("moov", 50), Box("mdat", 4000));
    private static readonly byte[] BadMp4 = Join(Box("ftyp", 16), Box("mdat", 4000), Box("moov", 50));

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wbrb-fsc-" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public string File(string name, byte[] data)
        {
            var p = System.IO.Path.Combine(Path, name);
            System.IO.File.WriteAllBytes(p, data);
            return p;
        }
        public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
    }

    private static (long len, long ticks) Stat(string p)
    {
        var fi = new FileInfo(p);
        return (fi.Length, fi.LastWriteTimeUtc.Ticks);
    }

    [Fact]
    public void Overload_WithKnownLengthAndTicks_HitsAndInvalidates()
    {
        using var d = new TempDir();
        Mp4FastStartCache.Clear();
        var p = d.File("a.mp4", OkMp4);
        var (len, ticks) = Stat(p);

        Assert.Equal(true, Mp4FastStartCache.GetOrCheckFile(p, len, ticks).HasFastStart);
        Assert.Equal(1, Mp4FastStartCache.Misses);
        Assert.Equal(true, Mp4FastStartCache.GetOrCheckFile(p, len, ticks).HasFastStart);
        Assert.Equal(1, Mp4FastStartCache.Hits);

        // Size change invalidates.
        var mtime = System.IO.File.GetLastWriteTimeUtc(p);
        System.IO.File.WriteAllBytes(p, Join(Box("ftyp", 16), Box("mdat", 9000), Box("moov", 50)));
        System.IO.File.SetLastWriteTimeUtc(p, mtime);
        var s2 = Stat(p);
        Assert.NotEqual(len, s2.len);
        Assert.Equal(false, Mp4FastStartCache.GetOrCheckFile(p, s2.len, s2.ticks).HasFastStart);

        // Mtime change with same size invalidates.
        System.IO.File.WriteAllBytes(p, Join(Box("ftyp", 16), Box("moov", 50), Box("mdat", 9000)));
        System.IO.File.SetLastWriteTimeUtc(p, mtime.AddHours(1));
        var s3 = Stat(p);
        Assert.Equal(s2.len, s3.len);
        Assert.Equal(true, Mp4FastStartCache.GetOrCheckFile(p, s3.len, s3.ticks).HasFastStart);
        Assert.Equal(3, Mp4FastStartCache.Misses);
    }

    [Fact]
    public void SmallBufferCheck_WorksForOkNeedsAndMissing()
    {
        using var d = new TempDir();
        Assert.Equal(FastStartStatus.FastStartOk, Mp4FastStartChecker.CheckFileSmallBuffer(d.File("ok.mp4", OkMp4)).Status);
        Assert.Equal(FastStartStatus.NeedsFastStart, Mp4FastStartChecker.CheckFileSmallBuffer(d.File("bad.mp4", BadMp4)).Status);
        Assert.Equal(FastStartStatus.Unreadable, Mp4FastStartChecker.CheckFileSmallBuffer(System.IO.Path.Combine(d.Path, "missing.mp4")).Status);
    }

    [Fact]
    public void SaveClearLoad_RoundTrips()
    {
        using var d = new TempDir();
        Mp4FastStartCache.Clear();
        var a = d.File("a b.mp4", OkMp4);
        var b = d.File("c\ttab.mp4".Replace("\t", "_"), BadMp4);
        var sa = Stat(a);
        var sb = Stat(b);
        Mp4FastStartCache.GetOrCheckFile(a, sa.len, sa.ticks);
        Mp4FastStartCache.GetOrCheckFile(b, sb.len, sb.ticks);
        Assert.Equal(2, Mp4FastStartCache.UnsavedMisses);

        var cacheFile = System.IO.Path.Combine(d.Path, "data", "faststart-cache.json");
        Assert.True(Mp4FastStartCache.SaveToFile(cacheFile));
        Assert.True(System.IO.File.Exists(cacheFile));
        Assert.Empty(Directory.GetFiles(System.IO.Path.GetDirectoryName(cacheFile)!, "*.tmp"));
        Assert.Equal(0, Mp4FastStartCache.UnsavedMisses);

        Mp4FastStartCache.Clear();
        Assert.Equal(0, Mp4FastStartCache.Count);
        Assert.True(Mp4FastStartCache.LoadFromFile(cacheFile));
        Assert.Equal(2, Mp4FastStartCache.Count);

        // Delete the media files: hits prove the results came from the loaded cache.
        System.IO.File.Delete(a);
        System.IO.File.Delete(b);
        Assert.Equal(true, Mp4FastStartCache.GetOrCheckFile(a, sa.len, sa.ticks).HasFastStart);
        Assert.Equal(false, Mp4FastStartCache.GetOrCheckFile(b, sb.len, sb.ticks).HasFastStart);
        Assert.Equal(2, Mp4FastStartCache.Hits);
        Assert.Equal(0, Mp4FastStartCache.Misses);
    }

    [Fact]
    public void Load_MissingOrCorruptFile_StartsEmptyAndDoesNotThrow()
    {
        using var d = new TempDir();
        Mp4FastStartCache.Clear();
        Assert.False(Mp4FastStartCache.LoadFromFile(System.IO.Path.Combine(d.Path, "nope.json")));
        Assert.False(Mp4FastStartCache.LoadFromFile(null!));

        var corrupt = d.File("corrupt.json", System.Text.Encoding.UTF8.GetBytes("\u0000garbage\nnot a cache\t1\tx"));
        Assert.False(Mp4FastStartCache.LoadFromFile(corrupt));

        var partial = d.File("partial.json", System.Text.Encoding.UTF8.GetBytes("#rightback-faststart-cache\t1\n/x/a.mp4\tabc\t1\t0\tr\nbroken line\n/x/b.mp4\t10\t20\t1\tm\n"));
        Assert.True(Mp4FastStartCache.LoadFromFile(partial));
        Assert.Equal(1, Mp4FastStartCache.Count); // bad lines skipped, good line kept
        Assert.Equal(0, Mp4FastStartCache.Count > 1 ? 1 : 0);
        Mp4FastStartCache.Clear();
    }

    [Fact]
    public void Cache_IsBounded_AtMaxEntries()
    {
        Assert.Equal(50000, Mp4FastStartCache.MaxEntries);
    }

    [Fact]
    public void Parallel_ConcurrentAccess_IsSafeAndConsistent()
    {
        using var d = new TempDir();
        Mp4FastStartCache.Clear();
        var files = new List<(string p, long len, long ticks, bool ok)>();
        for (int i = 0; i < 200; i++)
        {
            bool ok = i % 2 == 0;
            var p = d.File("f" + i + ".mp4", ok ? OkMp4 : BadMp4);
            var s = Stat(p);
            files.Add((p, s.len, s.ticks, ok));
        }
        var errors = 0;
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, round =>
        {
            foreach (var f in files)
            {
                var r = Mp4FastStartCache.GetOrCheckFile(f.p, f.len, f.ticks);
                if (r.HasFastStart != f.ok) Interlocked.Increment(ref errors);
            }
        });
        Assert.Equal(0, errors);
        Assert.Equal(200, Mp4FastStartCache.Count);
        Assert.InRange(Mp4FastStartCache.Misses, 200, 1600); // concurrent first lookups of the same file may both miss
        Assert.Equal(1600, Mp4FastStartCache.Hits + Mp4FastStartCache.Misses);
    }

    [Fact]
    public void Audit_FastStartOnlyMatters_ForUniversalOkAndNeedsRemux()
    {
        // NeedsReencode stays NeedsReencode even when faststart is missing.
        var reencode = new MediaProbeInfo
        {
            Path = "x.mp4", FileExists = true, FileSizeBytes = 1000, HasStreamMetadata = true, HasVideo = true,
            VideoCodec = "mpeg4", PixelFormat = "yuv420p", Width = 640, Height = 480, DurationSeconds = 30,
            HasAudio = true, AudioCodec = "mp3", HasFastStart = false
        };
        var profile = FillerCompatProfiles.Resolve(null);
        Assert.Equal(FillerAuditStatus.NeedsReencode, FillerFormatAuditor.Audit(reencode, profile, "1").Status);

        var okMp4 = new MediaProbeInfo
        {
            Path = "y.mp4", FileExists = true, FileSizeBytes = 1000, HasStreamMetadata = true, HasVideo = true,
            VideoCodec = "h264", PixelFormat = "yuv420p", Width = 640, Height = 480, DurationSeconds = 30,
            HasAudio = true, AudioCodec = "aac", HasFastStart = null
        };
        Assert.Equal(FillerAuditStatus.UniversalOk, FillerFormatAuditor.Audit(okMp4, profile, "2").Status);
        okMp4.HasFastStart = false;
        Assert.Equal(FillerAuditStatus.NeedsRemux, FillerFormatAuditor.Audit(okMp4, profile, "2").Status);
    }

    [Fact]
    public void EmbyAuditLibrary_ReadsEachClipOnce_AndChecksFastStartInParallel()
    {
        var file = FindRepoFile(System.IO.Path.Combine("src", "RightBack.Emby", "Encoding", "EmbyFillerConverter.cs"));
        Assert.NotNull(file);
        var src = System.IO.File.ReadAllText(file!);
        int start = src.IndexOf("public async Task<FillerAuditResponse> AuditLibraryAsync(", StringComparison.Ordinal);
        int end = src.IndexOf("private static FillerAuditItemDto ToDto(", StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        var body = src.Substring(start, end - start);
        Assert.Equal(1, Count(body, "FromEmby(clip)"));
        Assert.DoesNotContain("AuditAsync(", body);
        Assert.Contains("MaxDegreeOfParallelism = 8", body);
        Assert.Contains("NeedsFastStartCheck(w.Audit.Status)", body);
        Assert.Contains("SaveFastStartCacheIfChanged()", body);
    }

    private static int Count(string s, string sub)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(sub, i, StringComparison.Ordinal)) >= 0) { n++; i += sub.Length; }
        return n;
    }

    private static string? FindRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = System.IO.Path.Combine(dir.FullName, relative);
            if (System.IO.File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
