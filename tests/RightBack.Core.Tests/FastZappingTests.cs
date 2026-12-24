using System;
using System.Collections.Generic;
using System.Linq;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests;

public class LiveTvFfmpegArgsTests
{
    [Fact]
    public void SegmentArgs_UseZeroLatencyEncoding_AndNoUnsupportedFlags()
    {
        var a = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 600, 0);
        Assert.Contains("-preset ultrafast", a);
        Assert.Contains("-tune zerolatency", a);
        Assert.Contains("-bf 0", a);
        Assert.Contains("-g 30", a);
        Assert.Contains("-sc_threshold 0", a);
        Assert.Contains("-force_key_frames \"expr:gte(t,n_forced*1)\"", a);
        Assert.Contains("-c:a aac", a);
        Assert.Contains("-f mpegts pipe:1", a);
        // Emby 4.10.3.0 ships ffmpeg 5.1: no -re (paced in C#) and no -readrate_initial_burst (6.1+).
        Assert.DoesNotContain(" -re ", a + " ");
        Assert.DoesNotContain("readrate", a);
    }

    [Fact]
    public void SegmentArgs_ResendPatPmtAndSdtEveryHalfSecond()
    {
        var a = LiveTvFfmpegArgs.BuildSegmentArguments("/m/x.mp4", 0, 10, 0);
        Assert.Contains("-mpegts_flags +resend_headers", a);
        Assert.Contains("-pat_period 0.5", a);
        Assert.Contains("-sdt_period 0.5", a);
        Assert.Contains("-muxdelay 0 -muxpreload 0", a);
    }

    [Fact]
    public void SegmentArgs_SeekDurationAndOffset_OnlyWhenNeeded()
    {
        var a = LiveTvFfmpegArgs.BuildSegmentArguments("/m/x.mp4", 12.3456, 90.5, 1800.25);
        Assert.Contains("-ss 12.346", a);
        Assert.Contains("-t 90.5", a);
        Assert.Contains("-output_ts_offset 1800.25", a);
        Assert.True(a.IndexOf("-ss ", StringComparison.Ordinal) < a.IndexOf("-i ", StringComparison.Ordinal), "-ss must come before -i for a fast input seek");

        var b = LiveTvFfmpegArgs.BuildSegmentArguments("/m/x.mp4", 0.01, 30, 0);
        Assert.DoesNotContain("-ss ", b);
        Assert.DoesNotContain("-output_ts_offset", b);
    }

    [Fact]
    public void SegmentArgs_QuotePathsWithSpaces_AndUseInvariantCulture()
    {
        var a = LiveTvFfmpegArgs.BuildSegmentArguments("/media/My Show/S01E01.mkv", 1.5, 2.5, 3.5);
        Assert.Contains("\"/media/My Show/S01E01.mkv\"", a);
        Assert.DoesNotContain(",5", a.Replace("n_forced", string.Empty).Replace("t,", string.Empty));
    }

    [Fact]
    public void HlsMuxerArgs_CopyStreams_IntoTwoSecondRollingSegments()
    {
        var a = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/x/live.m3u8", "/tmp/x/seg_%05d.ts");
        Assert.Contains("-f mpegts -i pipe:0", a);
        Assert.Contains("-c copy", a);
        Assert.DoesNotContain("libx264", a);
        Assert.Contains("-f hls", a);
        Assert.Contains("-hls_time 2", a);
        Assert.Contains("-hls_list_size 8", a);
        Assert.Contains("delete_segments", a);
        Assert.Contains("independent_segments", a);
        Assert.Contains("omit_endlist", a);
        Assert.Contains("-start_number 0", a);
        Assert.DoesNotContain("discont_start", a);
        Assert.Contains("-hls_segment_filename \"/tmp/x/seg_%05d.ts\"", a);
        Assert.EndsWith("\"/tmp/x/live.m3u8\"", a);
    }

    [Fact]
    public void HlsMuxerArgs_Restart_ContinuesNumbersAndMarksDiscontinuity()
    {
        var a = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/t/live.m3u8", "/t/seg_%05d.ts", 2, 6, 42, true);
        Assert.Contains("-start_number 42", a);
        Assert.Contains("discont_start", a);
    }

    [Fact]
    public void HlsMuxerArgs_ClampsBadValues()
    {
        var a = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/t/l.m3u8", "/t/s%d.ts", 0, 1, -5);
        Assert.Contains("-hls_time 1", a);
        Assert.Contains("-hls_list_size 3", a);
        Assert.Contains("-start_number 0", a);
    }
}

public class MpegTsPacerTests
{
    private static byte[] Packet(long pcrBase, int pcrExt = 0, bool withPcr = true)
    {
        var p = new byte[MpegTsPacer.PacketSize];
        p[0] = 0x47;
        p[1] = 0x01;
        p[2] = 0x00;
        if (withPcr)
        {
            p[3] = 0x30; // adaptation field + payload
            p[4] = 7;
            p[5] = 0x10; // PCR flag
            p[6] = (byte)(pcrBase >> 25);
            p[7] = (byte)(pcrBase >> 17);
            p[8] = (byte)(pcrBase >> 9);
            p[9] = (byte)(pcrBase >> 1);
            p[10] = (byte)((int)((pcrBase & 1) << 7) | 0x7E | ((pcrExt >> 8) & 1));
            p[11] = (byte)(pcrExt & 0xFF);
        }
        else
        {
            p[3] = 0x10;
        }
        return p;
    }

    private static long Pcr(double seconds) => (long)(seconds * 90000);

    [Fact]
    public void FirstFewSeconds_GoOutAtOnce_ThenAreHeldToRealTime()
    {
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var pacer = new MpegTsPacer(4, () => now);

        Assert.Equal(TimeSpan.Zero, pacer.Observe(Packet(Pcr(100)), 0, 188)); // base
        Assert.Equal(TimeSpan.Zero, pacer.Observe(Packet(Pcr(101)), 0, 188));
        Assert.Equal(TimeSpan.Zero, pacer.Observe(Packet(Pcr(104)), 0, 188)); // exactly 4s ahead: still the burst
        var wait = pacer.Observe(Packet(Pcr(106)), 0, 188); // 6s of stream, 0s elapsed, 4s lead -> wait 2s
        Assert.Equal(2.0, wait.TotalSeconds, 3);

        now = now.AddSeconds(2);
        Assert.Equal(TimeSpan.Zero, pacer.Observe(Packet(Pcr(106)), 0, 188));
        var later = pacer.Observe(Packet(Pcr(110)), 0, 188); // 10s stream at 2s elapsed -> 4s
        Assert.Equal(4.0, later.TotalSeconds, 3);
    }

    [Fact]
    public void PacketsSplitAcrossChunks_AreStillParsed()
    {
        var now = DateTime.UtcNow;
        var pacer = new MpegTsPacer(0, () => now);
        var stream = new List<byte>();
        stream.AddRange(Packet(Pcr(10)));
        stream.AddRange(Packet(Pcr(12), withPcr: false));
        stream.AddRange(Packet(Pcr(15)));
        var all = stream.ToArray();
        var total = TimeSpan.Zero;
        for (int i = 0; i < all.Length; i += 7)
        {
            var w = pacer.Observe(all, i, Math.Min(7, all.Length - i));
            if (w > total) total = w;
        }
        Assert.Equal(2, pacer.PcrCount);
        Assert.Equal(5.0, total.TotalSeconds, 3);
        Assert.Equal(5.0, pacer.PlayoutSeconds, 3);
    }

    [Fact]
    public void PacketsWithoutPcr_AndGarbage_AreIgnored()
    {
        var pacer = new MpegTsPacer(4, () => DateTime.UtcNow);
        var junk = new byte[188 * 3];
        Assert.Equal(TimeSpan.Zero, pacer.Observe(junk, 0, junk.Length));
        Assert.Equal(TimeSpan.Zero, pacer.Observe(Packet(0, withPcr: false), 0, 188));
        Assert.Equal(0, pacer.PcrCount);
    }

    [Fact]
    public void TimestampJump_KeepsPlayoutMovingForward()
    {
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var pacer = new MpegTsPacer(4, () => now);
        pacer.Observe(Packet(Pcr(1000)), 0, 188);
        pacer.Observe(Packet(Pcr(1010)), 0, 188); // 10s in, within allowed jump
        now = now.AddSeconds(10);
        // New ffmpeg process restarts timestamps near zero: treated as a continuation, not 1000s of backlog.
        var w = pacer.Observe(Packet(Pcr(0)), 0, 188);
        Assert.Equal(TimeSpan.Zero, w);
        var w2 = pacer.Observe(Packet(Pcr(8)), 0, 188); // playout 18s, elapsed 10s, lead 4 -> 4s
        Assert.Equal(4.0, w2.TotalSeconds, 3);
    }

    [Fact]
    public void PcrExtension_IsIncluded()
    {
        var now = DateTime.UtcNow;
        var pacer = new MpegTsPacer(0, () => now);
        pacer.Observe(Packet(Pcr(5)), 0, 188);
        pacer.Observe(Packet(Pcr(6), 150), 0, 188);
        Assert.Equal(1.0 + 150 / 27000000.0, pacer.PlayoutSeconds, 6);
    }
}

public class ChannelContentCacheTests
{
    private static LiveTvContentItem Item(string id) => new LiveTvContentItem { ItemId = id, Title = id, MediaPath = "/m/" + id + ".mkv", DurationSeconds = 1200 };

    [Fact]
    public void HitWithinTtl_DoesNotReload()
    {
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now);
        int loads = 0;
        Func<List<LiveTvContentItem>> loader = () => { loads++; return new List<LiveTvContentItem> { Item("a" + loads) }; };

        var first = cache.GetOrLoad("wcbs", loader);
        now = now.AddSeconds(59);
        var second = cache.GetOrLoad("wcbs", loader);
        Assert.Equal(1, loads);
        Assert.Equal("a1", second[0].ItemId);
        Assert.Equal("a1", first[0].ItemId);
    }

    [Fact]
    public void ExpiresAfterTtl()
    {
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => now);
        int loads = 0;
        Func<List<LiveTvContentItem>> loader = () => { loads++; return new List<LiveTvContentItem> { Item("v" + loads) }; };

        cache.GetOrLoad("c", loader);
        now = now.AddSeconds(60);
        var again = cache.GetOrLoad("c", loader);
        Assert.Equal(2, loads);
        Assert.Equal("v2", again[0].ItemId);
    }

    [Fact]
    public void ChannelsAreIsolated_AndKeysAreCaseInsensitive()
    {
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => DateTime.UtcNow);
        int a = 0, b = 0;
        cache.GetOrLoad("wcbs", () => { a++; return new List<LiveTvContentItem> { Item("a") }; });
        cache.GetOrLoad("wnbc", () => { b++; return new List<LiveTvContentItem> { Item("b") }; });
        var again = cache.GetOrLoad("WCBS", () => { a++; return new List<LiveTvContentItem>(); });
        Assert.Equal(1, a);
        Assert.Equal(1, b);
        Assert.Equal("a", again[0].ItemId);
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void Invalidate_AndClear_ForceReload()
    {
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => DateTime.UtcNow);
        int loads = 0;
        Func<List<LiveTvContentItem>> loader = () => { loads++; return new List<LiveTvContentItem> { Item("x") }; };
        cache.GetOrLoad("one", loader);
        cache.GetOrLoad("two", loader);
        Assert.True(cache.Invalidate("one"));
        Assert.False(cache.Invalidate("missing"));
        cache.GetOrLoad("one", loader);
        cache.GetOrLoad("two", loader);
        Assert.Equal(3, loads);
        cache.Clear();
        Assert.Equal(0, cache.Count);
        cache.GetOrLoad("two", loader);
        Assert.Equal(4, loads);
    }

    [Fact]
    public void CallersGetACopy_SoEditingTheListCannotPoisonTheCache()
    {
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => DateTime.UtcNow);
        var first = cache.GetOrLoad("c", () => new List<LiveTvContentItem> { Item("1"), Item("2") });
        first.Clear();
        var second = cache.GetOrLoad("c", () => new List<LiveTvContentItem>());
        Assert.Equal(2, second.Count);
    }

    [Fact]
    public void ZeroTtl_DisablesCaching_AndFailuresAreNotCached()
    {
        var off = new ChannelContentCache(TimeSpan.Zero, () => DateTime.UtcNow);
        int loads = 0;
        off.GetOrLoad("c", () => { loads++; return new List<LiveTvContentItem>(); });
        off.GetOrLoad("c", () => { loads++; return new List<LiveTvContentItem>(); });
        Assert.Equal(2, loads);

        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60), () => DateTime.UtcNow);
        Assert.Throws<InvalidOperationException>(() => cache.GetOrLoad("c", () => throw new InvalidOperationException("db down")));
        var ok = cache.GetOrLoad("c", () => new List<LiveTvContentItem> { Item("ok") });
        Assert.Equal("ok", ok[0].ItemId);
    }

    [Fact]
    public async System.Threading.Tasks.Task ConcurrentTunesOnOneChannel_ShareOneLoad()
    {
        var cache = new ChannelContentCache(TimeSpan.FromSeconds(60));
        int loads = 0;
        var tasks = Enumerable.Range(0, 16).Select(_ => System.Threading.Tasks.Task.Run(() =>
            cache.GetOrLoad("busy", () =>
            {
                System.Threading.Interlocked.Increment(ref loads);
                System.Threading.Thread.Sleep(50);
                return new List<LiveTvContentItem> { Item("z") };
            }))).ToArray();
        var results = await System.Threading.Tasks.Task.WhenAll(tasks);
        Assert.Equal(1, loads);
        Assert.All(results, r => Assert.Single(r));
    }
}

public class LiveTvHlsHelperTests
{
    [Theory]
    [InlineData("seg_00001.ts")]
    [InlineData("seg_123456.ts")]
    [InlineData("a-b_c.1.ts")]
    public void ValidSegmentNames_Accepted(string name)
    {
        Assert.True(LiveTvHls.IsValidSegmentFileName(name));
    }

    [Theory]
    [InlineData("../seg_00001.ts")]
    [InlineData("..\\seg_00001.ts")]
    [InlineData("a/b.ts")]
    [InlineData("a\\b.ts")]
    [InlineData("seg..ts")]
    [InlineData("..ts")]
    [InlineData("seg_00001.m3u8")]
    [InlineData("seg_00001.mp4")]
    [InlineData("seg_00001.ts.exe")]
    [InlineData("seg 1.ts")]
    [InlineData("seg_00001.ts?x=1")]
    [InlineData("seg%2f.ts")]
    [InlineData(".ts")]
    [InlineData("live.m3u8")]
    [InlineData("")]
    [InlineData(null)]
    public void BadSegmentNames_Rejected(string? name)
    {
        Assert.False(LiveTvHls.IsValidSegmentFileName(name!));
    }

    [Fact]
    public void OverlongSegmentName_Rejected()
    {
        Assert.False(LiveTvHls.IsValidSegmentFileName(new string('a', 200) + ".ts"));
    }

    [Fact]
    public void ChannelIdValidation_BlocksPathTricks()
    {
        Assert.True(LiveTvHls.IsValidChannelId("wcbs-2"));
        Assert.True(LiveTvHls.IsValidChannelId("101"));
        Assert.True(LiveTvHls.IsValidChannelId("café-tv"));
        Assert.True(LiveTvHls.IsValidChannelId(new string('a', 80)));
        Assert.True(LiveTvHls.IsValidChannelId(new string('a', 300)));
        Assert.False(LiveTvHls.IsValidChannelId(".."));
        Assert.False(LiveTvHls.IsValidChannelId("a/b"));
        Assert.False(LiveTvHls.IsValidChannelId("a\\b"));
        Assert.False(LiveTvHls.IsValidChannelId(""));
        Assert.False(LiveTvHls.IsValidChannelId(null!));

        var shortFolder = LiveTvHls.WorkFolderName("wcbs-2", "abc");
        Assert.Equal("wcbs-2-abc", shortFolder);
        var longFolder = LiveTvHls.WorkFolderName(new string('a', 300), "abc");
        Assert.True(longFolder.Length < 80);
        Assert.DoesNotContain("/", longFolder);
        Assert.DoesNotContain("\\", longFolder);
        Assert.EndsWith("-abc", longFolder);
    }

    [Fact]
    public void PlaylistFileName_IsMatchedCaseInsensitively()
    {
        Assert.True(LiveTvHls.IsPlaylistFileName("live.m3u8"));
        Assert.True(LiveTvHls.IsPlaylistFileName("LIVE.M3U8"));
        Assert.False(LiveTvHls.IsPlaylistFileName("seg_1.ts"));
    }

    private const string Playlist = "#EXTM3U\r\n#EXT-X-VERSION:6\r\n#EXT-X-TARGETDURATION:2\r\n#EXT-X-MEDIA-SEQUENCE:5\r\n#EXTINF:2.002000,\r\nseg_00005.ts\r\n#EXTINF:2.000000,\r\nseg_00006.ts\r\n";

    [Fact]
    public void RewritePlaylist_AppendsApiKey_ToEverySegmentLineOnly()
    {
        var result = LiveTvHls.RewritePlaylist(Playlist, "abc123");
        var lines = result.Split('\n');
        Assert.Contains("seg_00005.ts?api_key=abc123", lines);
        Assert.Contains("seg_00006.ts?api_key=abc123", lines);
        Assert.Contains("#EXTINF:2.002000,", lines);
        Assert.Contains("#EXT-X-MEDIA-SEQUENCE:5", lines);
        Assert.DoesNotContain("\r", result);
        Assert.Equal(2, result.Split(new[] { "api_key=" }, StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void RewritePlaylist_LeavesPlaylistUntouched_WhenNoKey()
    {
        Assert.Equal(Playlist, LiveTvHls.RewritePlaylist(Playlist, null));
        Assert.Equal(Playlist, LiveTvHls.RewritePlaylist(Playlist, ""));
        Assert.Equal(Playlist, LiveTvHls.RewritePlaylist(Playlist, "   "));
    }

    [Fact]
    public void RewritePlaylist_EncodesKey_AndDoesNotDoubleAdd()
    {
        var once = LiveTvHls.RewritePlaylist("#EXTM3U\nseg_1.ts\n", "a b&c");
        Assert.Contains("seg_1.ts?api_key=a%20b%26c", once);
        var twice = LiveTvHls.RewritePlaylist(once, "a b&c");
        Assert.Equal(once, twice);
        var withQuery = LiveTvHls.RewritePlaylist("seg_2.ts?x=1\n", "k");
        Assert.Contains("seg_2.ts?x=1&api_key=k", withQuery);
    }

    [Fact]
    public void BuildPlaylistPath_UsesTheChannelId()
    {
        Assert.Equal("/RightBack/LiveTv/hls/wcbs/live.m3u8", LiveTvHls.BuildPlaylistPath("wcbs"));
        Assert.Equal("/RightBack/LiveTv/hls/101/live.m3u8", LiveTvHls.BuildPlaylistPath(" 101 "));
    }
}

public class CombinedLineupHlsPathTests
{
    [Fact]
    public void WbrbVirtualChannels_GetHlsPath_ProxyChannelsDoNot()
    {
        var virtuals = new[]
        {
            new CombinedChannel { Number = "2", Name = "WCBS 2", SourceId = "wbrb", TvgId = "rightback.wcbs", ChannelId = "wcbs", StreamUrl = "http://emby/stream/wcbs" },
            new CombinedChannel { Number = "101", Name = "WBRB Classic TV", SourceId = "wbrb", TvgId = "rightback.101", StreamUrl = "http://emby/stream/101" },
            new CombinedChannel { Number = "102", Name = "Custom", SourceId = "wbrb", TvgId = "rightback.102", ChannelId = "102", HlsPath = "/custom/path.m3u8" }
        };
        var src = new M3uProxySource { Id = "xumo", Name = "Xumo", SourceUrl = "https://example.com/x.m3u", Offset = 11000, Enabled = true };
        var inputs = new[]
        {
            new CombinedSourceInput
            {
                Source = src,
                RewrittenM3u = "#EXTM3U\n#EXTINF:-1 tvg-id=\"x.news\" tvg-chno=\"11001\",Xumo News\nhttps://example.com/news.m3u8\n"
            }
        };

        var result = CombinedLineupBuilder.Build(virtuals, inputs);

        var wcbs = result.Channels.Single(c => c.Name == "WCBS 2");
        Assert.True(wcbs.IsWbrbVirtual);
        Assert.Equal("/RightBack/LiveTv/hls/wcbs/live.m3u8", wcbs.HlsPath);

        // Channel id falls back to the tvg-id ("rightback.<id>").
        var classic = result.Channels.Single(c => c.Name == "WBRB Classic TV");
        Assert.Equal("/RightBack/LiveTv/hls/101/live.m3u8", classic.HlsPath);

        // An explicit path is kept.
        Assert.Equal("/custom/path.m3u8", result.Channels.Single(c => c.Name == "Custom").HlsPath);

        Assert.All(result.Channels.Where(c => !c.IsWbrbVirtual), c => Assert.Null(c.HlsPath));
        Assert.Contains(result.Channels, c => !c.IsWbrbVirtual);
    }
}
