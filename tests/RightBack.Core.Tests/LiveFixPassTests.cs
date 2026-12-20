using RightBack.Core.Encoding;

namespace RightBack.Core.Tests;

[Collection("faststart-cache")]
public class LiveFixPassTests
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

    private static byte[] Mp4(params byte[][] boxes)
    {
        var ms = new MemoryStream();
        foreach (var b in boxes) ms.Write(b);
        return ms.ToArray();
    }

    private static string TempFile(byte[] data)
    {
        var path = Path.Combine(Path.GetTempPath(), "wbrb-fs-" + Guid.NewGuid().ToString("N") + ".mp4");
        File.WriteAllBytes(path, data);
        return path;
    }

    /// <summary>Stream that records how many bytes were actually read.</summary>
    private sealed class CountingStream : Stream
    {
        private readonly MemoryStream _inner;
        public long BytesRead;
        public readonly List<(long Pos, int Count)> Reads = new();

        public CountingStream(byte[] data) { _inner = new MemoryStream(data); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Reads.Add((_inner.Position, count));
            int n = _inner.Read(buffer, offset, count);
            BytesRead += n;
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void Checker_SeeksPastPayloads_AndReadsOnlyHeaders()
    {
        var data = Mp4(Box("ftyp", 16), Box("free", 200000), Box("mdat", 500000), Box("moov", 1000));
        var s = new CountingStream(data);
        var r = Mp4FastStartChecker.Check(s);
        Assert.Equal(FastStartStatus.NeedsFastStart, r.Status);
        // Three headers at most (ftyp, free, mdat), 8-16 bytes each. mdat payload is never read.
        Assert.True(s.BytesRead <= 3 * 16, "bytes read: " + s.BytesRead);
        foreach (var read in s.Reads)
        {
            Assert.True(read.Count <= 16);
        }
    }

    [Fact]
    public void Checker_StopsAtBoxCap_OnManyTinyBoxes()
    {
        var boxes = new List<byte[]> { Box("ftyp", 0) };
        for (int i = 0; i < 5000; i++) boxes.Add(Box("free", 0));
        boxes.Add(Box("moov", 0));
        var s = new CountingStream(Mp4(boxes.ToArray()));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = Mp4FastStartChecker.Check(s);
        sw.Stop();
        Assert.Equal(FastStartStatus.Unreadable, r.Status);
        Assert.Contains("Too many", r.Reason);
        Assert.True(s.Reads.Count <= 300, "reads: " + s.Reads.Count);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void Cache_Hit_DoesNotRecheck_WhenFileUnchanged()
    {
        Mp4FastStartCache.Clear();
        var path = TempFile(Mp4(Box("ftyp", 16), Box("moov", 50), Box("mdat", 100)));
        try
        {
            var first = Mp4FastStartCache.GetOrCheckFile(path);
            Assert.Equal(true, first.HasFastStart);
            Assert.Equal(1, Mp4FastStartCache.Misses);
            var second = Mp4FastStartCache.GetOrCheckFile(path);
            Assert.Same(first, second);
            Assert.Equal(1, Mp4FastStartCache.Hits);
            Assert.Equal(1, Mp4FastStartCache.Misses);
            Assert.Equal(1, Mp4FastStartCache.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_Invalidates_WhenSizeChanges()
    {
        Mp4FastStartCache.Clear();
        var path = TempFile(Mp4(Box("ftyp", 16), Box("moov", 50), Box("mdat", 100)));
        try
        {
            var mtime = File.GetLastWriteTimeUtc(path);
            Assert.Equal(true, Mp4FastStartCache.GetOrCheckFile(path).HasFastStart);
            File.WriteAllBytes(path, Mp4(Box("ftyp", 16), Box("mdat", 300), Box("moov", 50)));
            File.SetLastWriteTimeUtc(path, mtime); // same mtime, different size
            Assert.Equal(false, Mp4FastStartCache.GetOrCheckFile(path).HasFastStart);
            Assert.Equal(2, Mp4FastStartCache.Misses);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_Invalidates_WhenMtimeChanges()
    {
        Mp4FastStartCache.Clear();
        var ok = Mp4(Box("ftyp", 16), Box("moov", 50), Box("mdat", 100));
        var bad = Mp4(Box("ftyp", 16), Box("mdat", 100), Box("moov", 50));
        Assert.Equal(ok.Length, bad.Length);
        var path = TempFile(ok);
        try
        {
            var mtime = File.GetLastWriteTimeUtc(path);
            Assert.Equal(true, Mp4FastStartCache.GetOrCheckFile(path).HasFastStart);
            File.WriteAllBytes(path, bad);
            File.SetLastWriteTimeUtc(path, mtime.AddMinutes(5)); // same size, newer mtime
            Assert.Equal(false, Mp4FastStartCache.GetOrCheckFile(path).HasFastStart);
            Assert.Equal(2, Mp4FastStartCache.Misses);
            Assert.Equal(0, Mp4FastStartCache.Hits);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Cache_MissingFile_IsUnreadable()
    {
        var r = Mp4FastStartCache.GetOrCheckFile(Path.Combine(Path.GetTempPath(), "wbrb-missing-" + Guid.NewGuid().ToString("N") + ".mp4"));
        Assert.Equal(FastStartStatus.Unreadable, r.Status);
    }

    private static string? FindRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    [Fact]
    public void LiveTvGuide_HasRoutesWithoutStrippedXmlExtension()
    {
        var file = FindRepoFile(Path.Combine("src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        Assert.NotNull(file);
        var src = File.ReadAllText(file!);
        int start = src.IndexOf("[Route(\"/RightBack/LiveTv/guide.xml\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = src.IndexOf("public class GetRightBackLiveTvGuide", StringComparison.Ordinal);
        Assert.True(end > start);
        var block = src.Substring(start, end - start);
        Assert.Contains("[Route(\"/RightBack/LiveTv/guide\", \"GET\"", block);
        Assert.Contains("[Route(\"/RightBack/LiveTv/guide.xmltv\", \"GET\"", block);

        int handler = src.IndexOf("Get(GetRightBackLiveTvGuide", StringComparison.Ordinal);
        Assert.True(handler > 0);
        int next = src.IndexOf("public object Get(", handler + 10, StringComparison.Ordinal);
        var body = next > handler ? src.Substring(handler, next - handler) : src.Substring(handler);
        Assert.Contains("new StreamingHttpResult(", body);
        Assert.Contains("\"application/xml; charset=utf-8\"", body);
    }

    [Fact]
    public void FillerAudit_HasCheckFastStartQueryParameter()
    {
        var file = FindRepoFile(Path.Combine("src", "RightBack.Emby", "Api", "FillerCompatService.cs"));
        Assert.NotNull(file);
        var src = File.ReadAllText(file!);
        Assert.Contains("public bool? CheckFastStart { get; set; }", src);
        Assert.Contains("request.CheckFastStart ?? true", src);
    }
}
