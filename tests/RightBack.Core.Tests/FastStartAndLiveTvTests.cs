using RightBack.Core.Models;
using System.Text;
using System.Xml.Linq;
using RightBack.Core.Encoding;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class FastStartAndLiveTvTests
{
    // ---------- MP4 helpers ----------

    private static byte[] Box(string type, int payload, bool extended = false)
    {
        var ms = new MemoryStream();
        int size = payload + (extended ? 16 : 8);
        if (extended)
        {
            ms.Write(new byte[] { 0, 0, 0, 1 });
        }
        else
        {
            WriteU32(ms, (uint)size);
        }
        ms.Write(System.Text.Encoding.ASCII.GetBytes(type));
        if (extended)
        {
            ms.Write(new byte[4]);
            WriteU32(ms, (uint)size);
        }
        ms.Write(new byte[payload]);
        return ms.ToArray();
    }

    private static void WriteU32(Stream s, uint v)
    {
        s.WriteByte((byte)(v >> 24));
        s.WriteByte((byte)(v >> 16));
        s.WriteByte((byte)(v >> 8));
        s.WriteByte((byte)v);
    }

    private static MemoryStream Mp4(params byte[][] boxes)
    {
        var ms = new MemoryStream();
        foreach (var b in boxes) ms.Write(b);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void FastStart_MoovBeforeMdat_IsOk()
    {
        var r = Mp4FastStartChecker.Check(Mp4(Box("ftyp", 16), Box("moov", 100), Box("mdat", 500)));
        Assert.Equal(FastStartStatus.FastStartOk, r.Status);
        Assert.True(r.HasFastStart);
    }

    [Fact]
    public void FastStart_MdatBeforeMoov_NeedsFastStart()
    {
        var r = Mp4FastStartChecker.Check(Mp4(Box("ftyp", 16), Box("free", 8), Box("mdat", 500), Box("moov", 100)));
        Assert.Equal(FastStartStatus.NeedsFastStart, r.Status);
        Assert.False(r.HasFastStart);
    }

    [Fact]
    public void FastStart_Extended64BitBoxSize_IsHandled()
    {
        var ok = Mp4FastStartChecker.Check(Mp4(Box("ftyp", 16), Box("free", 40, extended: true), Box("moov", 50), Box("mdat", 10)));
        Assert.Equal(FastStartStatus.FastStartOk, ok.Status);
        var needs = Mp4FastStartChecker.Check(Mp4(Box("ftyp", 16), Box("mdat", 40, extended: true), Box("moov", 50)));
        Assert.Equal(FastStartStatus.NeedsFastStart, needs.Status);
    }

    [Fact]
    public void FastStart_ZeroSizeBoxExtendsToEnd()
    {
        // mdat with size 0 means "to end of file", so moov after it cannot be found: needs faststart.
        var mdat = Box("mdat", 100);
        mdat[0] = mdat[1] = mdat[2] = mdat[3] = 0;
        var r = Mp4FastStartChecker.Check(Mp4(Box("ftyp", 16), mdat));
        Assert.Equal(FastStartStatus.NeedsFastStart, r.Status);
    }

    [Fact]
    public void FastStart_NonMp4_IsNotMp4()
    {
        var avi = System.Text.Encoding.ASCII.GetBytes("RIFF\0\0\0\0AVI LIST\0\0\0\0");
        Assert.Equal(FastStartStatus.NotMp4, Mp4FastStartChecker.Check(new MemoryStream(avi)).Status);
        Assert.Equal(FastStartStatus.NotMp4, Mp4FastStartChecker.Check(Mp4(Box("xxxx", 10), Box("moov", 10))).Status);
    }

    [Fact]
    public void FastStart_EmptyTruncatedOrMalformed_IsUnreadable_AndNeverLoops()
    {
        Assert.Equal(FastStartStatus.Unreadable, Mp4FastStartChecker.Check(new MemoryStream()).Status);
        Assert.Equal(FastStartStatus.Unreadable, Mp4FastStartChecker.CheckFile(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid() + ".mp4")).Status);

        // Box claims to be bigger than the file.
        var truncated = Box("ftyp", 16);
        truncated[3] = 200;
        Assert.Equal(FastStartStatus.Unreadable, Mp4FastStartChecker.Check(new MemoryStream(truncated)).Status);

        // Invalid small size (3) must not loop forever.
        var bad = Mp4(Box("ftyp", 16), new byte[] { 0, 0, 0, 3, (byte)'f', (byte)'r', (byte)'e', (byte)'e' }, new byte[16]);
        Assert.Equal(FastStartStatus.Unreadable, Mp4FastStartChecker.Check(bad).Status);

        // Valid boxes but no moov/mdat.
        Assert.Equal(FastStartStatus.Unreadable, Mp4FastStartChecker.Check(Mp4(Box("ftyp", 16), Box("free", 8))).Status);
    }

    [Fact]
    public void FastStart_RealFiles_FromFfmpeg()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-fs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var fast = Path.Combine(dir, "fast.mp4");
            var slow = Path.Combine(dir, "slow.mp4");
            Run("ffmpeg", "-v error -f lavfi -i testsrc=size=160x120:rate=10 -t 2 -c:v libx264 -movflags +faststart -y \"" + fast + "\"");
            Run("ffmpeg", "-v error -f lavfi -i testsrc=size=160x120:rate=10 -t 2 -c:v libx264 -y \"" + slow + "\"");
            if (File.Exists(fast) && File.Exists(slow))
            {
                Assert.Equal(FastStartStatus.FastStartOk, Mp4FastStartChecker.CheckFile(fast).Status);
                Assert.Equal(FastStartStatus.NeedsFastStart, Mp4FastStartChecker.CheckFile(slow).Status);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Run(string exe, string args)
    {
        try
        {
            var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { RedirectStandardError = true, RedirectStandardOutput = true });
            p!.StandardError.ReadToEnd();
            p.WaitForExit(30000);
        }
        catch (Exception)
        {
        }
    }

    // ---------- auditor / verifier ----------

    private static MediaProbeInfo Mp4Probe(bool? fast) => new MediaProbeInfo
    {
        Path = "/filler/ad.mp4",
        FileExists = true,
        FileSizeBytes = 1000,
        HasStreamMetadata = true,
        HasVideo = true,
        VideoCodec = "h264",
        PixelFormat = "yuv420p",
        Width = 640,
        Height = 480,
        HasAudio = true,
        AudioCodec = "aac",
        DurationSeconds = 30,
        HasFastStart = fast
    };

    [Fact]
    public void Auditor_FlagsMp4WithoutFastStart_AsNeedsRemux()
    {
        var missing = FillerFormatAuditor.Audit(Mp4Probe(false), FillerCompatProfiles.UniversalMp4());
        Assert.Equal(FillerAuditStatus.NeedsRemux, missing.Status);
        Assert.Contains(missing.Reasons, r => r.Contains("missing_faststart"));
        var args = FillerFormatAuditor.BuildConvertArguments(Mp4Probe(false), missing, FillerCompatProfiles.UniversalMp4(), "/filler/ad.wbrb-tmp.mp4");
        Assert.Contains("-c copy", args);
        Assert.Contains("+faststart", args);

        Assert.Equal(FillerAuditStatus.UniversalOk, FillerFormatAuditor.Audit(Mp4Probe(true), FillerCompatProfiles.UniversalMp4()).Status);
        Assert.Equal(FillerAuditStatus.UniversalOk, FillerFormatAuditor.Audit(Mp4Probe(null), FillerCompatProfiles.UniversalMp4()).Status);
    }

    [Fact]
    public void Verifier_RejectsTempMp4WithoutFastStart()
    {
        var orig = Mp4Probe(false);
        var temp = Mp4Probe(true);
        temp.Path = "/filler/ad.wbrb-tmp.mp4";
        Assert.True(FillerConvertVerifier.Verify(true, 500, temp, orig).Ok);
        temp.HasFastStart = false;
        var v = FillerConvertVerifier.Verify(true, 500, temp, orig);
        Assert.False(v.Ok);
        Assert.Contains("faststart", v.Reason);
    }

    // ---------- channels ----------

    [Fact]
    public void Channels_DefaultsAndJsonRoundTrip()
    {
        var d = VirtualChannelStore.Parse(null);
        Assert.Equal(2, d.Count);
        Assert.Equal("101", d[0].Number);
        Assert.Equal("classic-tv", d[0].Id);
        Assert.True(d[0].Enabled);
        Assert.Equal("102", d[1].Number);
        Assert.True(d[0].IncludesEpisodes && !d[0].IncludesMovies);
        Assert.True(d[1].IncludesMovies && !d[1].IncludesEpisodes);

        var custom = VirtualChannelStore.Parse("[{\"id\":\"WNBC 80s\",\"name\":\"WNBC 80s\",\"contentType\":\"Mixed\",\"decade\":\"1980s\",\"breakTargetSeconds\":9999,\"enabled\":false}]");
        Assert.Single(custom);
        Assert.Equal("wnbc-80s", custom[0].Id);
        Assert.Equal(300, custom[0].BreakTargetSeconds);
        Assert.False(custom[0].Enabled);
        Assert.Equal(1980, custom[0].DecadeValue);

        var round = VirtualChannelStore.Parse(VirtualChannelStore.ToJson(d));
        Assert.Equal(2, round.Count);
        Assert.Equal(2, VirtualChannelStore.Parse("not json").Count);
    }

    // ---------- scheduler ----------

    private static List<LiveTvContentItem> Shows()
    {
        var list = new List<LiveTvContentItem>();
        for (int i = 1; i <= 6; i++)
        {
            list.Add(new LiveTvContentItem
            {
                ItemId = i.ToString(),
                Title = "Show " + i,
                MediaPath = "/tv/show" + i + ".mkv",
                DurationSeconds = 1200 + i * 30,
                BreakSeconds = new List<double> { 400, 800 }
            });
        }
        return list;
    }

    private static VirtualChannelDefinition Classic() => VirtualChannelStore.DefaultChannels()[0];

    private static FillerBreakProvider FixedFiller() => (channel, idx, target) => new List<FillerClip>
    {
        new FillerClip { ItemId = "ad" + idx + "a", Name = "Ad A", FilePath = "/filler/a" + idx + ".mp4", DurationSeconds = 30, Type = FillerClipType.Commercial },
        new FillerClip { ItemId = "ad" + idx + "b", Name = "Ad B", FilePath = "/filler/b" + idx + ".mp4", DurationSeconds = 45, Type = FillerClipType.Commercial }
    };

    private static readonly DateTime Noon = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    private static string Signature(List<BroadcastProgram> ps) =>
        string.Join("|", ps.Select(p => p.ProgramItemId + "@" + p.StartUtc.ToString("O") + ":" + string.Join(",", p.Segments.Select(s => s.Kind + "/" + s.ItemId + "/" + s.StartOffsetSeconds.ToString("0.###") + "/" + s.DurationSeconds.ToString("0.###")))));

    [Fact]
    public void Scheduler_IsDeterministic_AcrossRepeatedCalls()
    {
        var s = new VirtualChannelScheduler(FixedFiller());
        var a = s.BuildSchedule(Classic(), Shows(), Noon, Noon.AddHours(24));
        var b = new VirtualChannelScheduler(FixedFiller()).BuildSchedule(Classic(), Shows().AsEnumerable().Reverse().ToList(), Noon, Noon.AddHours(24));
        Assert.NotEmpty(a);
        Assert.Equal(Signature(a), Signature(b));

        // A later window start returns the same programs for the overlapping time.
        var later = Noon.AddMinutes(37);
        var c = s.BuildSchedule(Classic(), Shows(), later, Noon.AddHours(24));
        Assert.Equal(Signature(a.Where(p => p.EndUtc > later).ToList()), Signature(c));

        // Continuous: each program starts when the previous ends.
        for (int i = 1; i < a.Count; i++)
        {
            Assert.Equal(a[i - 1].EndUtc, a[i].StartUtc);
        }
    }

    [Fact]
    public void Scheduler_SplitsActsAtBreakMarks_AndInsertsFillerBetweenActs()
    {
        var s = new VirtualChannelScheduler(FixedFiller());
        var schedule = s.BuildSchedule(Classic(), Shows(), Noon, Noon.AddHours(3));
        var p = schedule[0];
        var content = p.Segments.Where(x => x.Kind == SegmentKind.Content).ToList();
        Assert.Equal(3, content.Count);
        Assert.Equal(0, content[0].StartOffsetSeconds);
        Assert.Equal(400, content[0].DurationSeconds);
        Assert.Equal(400, content[1].StartOffsetSeconds);
        Assert.Equal(400, content[1].DurationSeconds);
        Assert.Equal(800, content[2].StartOffsetSeconds);

        // Pattern: C F F C F F C
        Assert.Equal(SegmentKind.Content, p.Segments[0].Kind);
        Assert.Equal(SegmentKind.Filler, p.Segments[1].Kind);
        Assert.Equal(SegmentKind.Filler, p.Segments[2].Kind);
        Assert.Equal(SegmentKind.Content, p.Segments[3].Kind);
        double sum = p.Segments.Sum(x => x.DurationSeconds);
        Assert.Equal(sum, p.TotalDurationSeconds, 3);
        double item = Shows().First(x => x.ItemId == p.ProgramItemId).DurationSeconds;
        Assert.Equal(item + 2 * 75, p.TotalDurationSeconds, 3);
        for (int i = 1; i < p.Segments.Count; i++)
        {
            Assert.Equal(p.Segments[i - 1].ChannelStartOffsetSeconds + p.Segments[i - 1].DurationSeconds, p.Segments[i].ChannelStartOffsetSeconds, 3);
        }
    }

    [Fact]
    public void Scheduler_NoBreakMarks_PlaysProgramWhole()
    {
        var items = Shows();
        foreach (var i in items) i.BreakSeconds.Clear();
        var p = new VirtualChannelScheduler(FixedFiller()).BuildSchedule(Classic(), items, Noon, Noon.AddHours(1))[0];
        Assert.Single(p.Segments);
        Assert.Equal(SegmentKind.Content, p.Segments[0].Kind);
    }

    [Fact]
    public void PlaybackPlan_MidEpisode_SeeksExactly()
    {
        var s = new VirtualChannelScheduler(FixedFiller());
        var schedule = s.BuildSchedule(Classic(), Shows(), Noon, Noon.AddHours(3));
        var p = schedule[1];
        var tune = p.StartUtc.AddSeconds(123.5); // inside first act
        var plan = s.GetCurrentPlaybackPlan(Classic(), Shows(), tune);
        Assert.Equal(p.ProgramItemId, plan.CurrentProgram.ProgramItemId);
        Assert.Equal(SegmentKind.Content, plan.CurrentSegment.Kind);
        Assert.Equal(123.5, plan.SeekSeconds, 3);
        Assert.Equal(400 - 123.5, plan.CurrentSegmentRemainingSeconds, 3);
        Assert.Same(plan.CurrentSegment, plan.Queue[0]);
        Assert.True(plan.Queue.Count > p.Segments.Count - 1);
    }

    [Fact]
    public void PlaybackPlan_MidCommercial_SeeksIntoFillerClip()
    {
        var s = new VirtualChannelScheduler(FixedFiller());
        var schedule = s.BuildSchedule(Classic(), Shows(), Noon, Noon.AddHours(3));
        var p = schedule[1];
        // First act ends at 400; first filler clip is 30 s, second starts at 430.
        var tune = p.StartUtc.AddSeconds(437);
        var plan = s.GetCurrentPlaybackPlan(Classic(), Shows(), tune);
        Assert.Equal(SegmentKind.Filler, plan.CurrentSegment.Kind);
        Assert.Equal(7, plan.SeekSeconds, 3);
        Assert.Equal(38, plan.CurrentSegmentRemainingSeconds, 3);

        // Second act starts after 400 + 75 = 475. Tune 10 s into it: file offset 410.
        var plan2 = s.GetCurrentPlaybackPlan(Classic(), Shows(), p.StartUtc.AddSeconds(485));
        Assert.Equal(SegmentKind.Content, plan2.CurrentSegment.Kind);
        Assert.Equal(410, plan2.SeekSeconds, 3);
    }

    [Fact]
    public void PlaybackPlan_IsStable_WhenCalledTwice()
    {
        var s = new VirtualChannelScheduler(FixedFiller());
        var t = Noon.AddMinutes(95);
        var a = s.GetCurrentPlaybackPlan(Classic(), Shows(), t);
        var b = s.GetCurrentPlaybackPlan(Classic(), Shows(), t);
        Assert.Equal(a.CurrentSegment.ItemId, b.CurrentSegment.ItemId);
        Assert.Equal(a.SeekSeconds, b.SeekSeconds, 6);
    }

    [Fact]
    public void Scheduler_UsesBreakPlanner_WithRealIndex()
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(Enumerable.Range(1, 10).Select(i => new FillerClip { ItemId = "c" + i, Name = "c" + i, FilePath = "/filler/c" + i + ".mp4", DurationSeconds = 30, Type = FillerClipType.Commercial }));
        var s = new VirtualChannelScheduler(VirtualChannelScheduler.FromPlanner(idx));
        var a = s.BuildSchedule(Classic(), Shows(), Noon, Noon.AddHours(4));
        var b = s.BuildSchedule(Classic(), Shows(), Noon, Noon.AddHours(4));
        Assert.Equal(Signature(a), Signature(b));
        Assert.Contains(a[0].Segments, x => x.Kind == SegmentKind.Filler);
    }

    // ---------- M3U / XMLTV ----------

    [Fact]
    public void M3u_IsValid_AndOmitsTokenUnlessRequested()
    {
        var channels = VirtualChannelStore.DefaultChannels();
        var m3u = M3uPlaylistBuilder.Build(channels, "http://emby.local:8096/", "SECRET", false);
        Assert.StartsWith("#EXTM3U\n", m3u);
        Assert.Contains("#EXTINF:-1 tvg-id=\"wbrb.classic-tv\" tvg-name=\"WBRB Classic TV\" tvg-chno=\"101\" tvg-logo=\"http://emby.local:8096/RightBack/Logos/classic-tv.png\" group-title=\"We'll Be Right Back\",WBRB Classic TV", m3u);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/stream/classic-tv\n", m3u);
        Assert.DoesNotContain("SECRET", m3u);
        Assert.Contains("stream/movie-night", m3u);

        var withToken = M3uPlaylistBuilder.Build(channels, "http://emby.local:8096", "SECRET", true);
        Assert.Contains("stream/classic-tv?api_key=SECRET", withToken);

        channels[1].Enabled = false;
        Assert.DoesNotContain("movie-night", M3uPlaylistBuilder.Build(channels, "http://x", null, false));
    }

    [Fact]
    public void Xmltv_IsWellFormed_AndEscapesText()
    {
        var channels = VirtualChannelStore.DefaultChannels();
        var start = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var programs = new List<BroadcastProgram>
        {
            new BroadcastProgram { Title = "Tom & Jerry <\"quoted\">", SeriesName = "Tom & Jerry", EpisodeTitle = "Puss <Gets> the Boot", Overview = "A & B > C", StartUtc = start, EndUtc = start.AddMinutes(30) },
            new BroadcastProgram { Title = "Movie 'X'", StartUtc = start.AddMinutes(30), EndUtc = start.AddHours(2) }
        };
        var xml = XmltvGuideBuilder.Build(channels, new Dictionary<string, List<BroadcastProgram>> { ["classic-tv"] = programs });
        var doc = XDocument.Parse(xml);
        Assert.Equal("tv", doc.Root!.Name.LocalName);
        Assert.Equal(2, doc.Root.Elements("channel").Count());
        var ps = doc.Root.Elements("programme").ToList();
        Assert.Equal(2, ps.Count);
        Assert.Equal("20261219120000 +0000", ps[0].Attribute("start")!.Value);
        Assert.Equal("20261219123000 +0000", ps[0].Attribute("stop")!.Value);
        Assert.Equal("wbrb.classic-tv", ps[0].Attribute("channel")!.Value);
        Assert.Equal("Tom & Jerry", ps[0].Element("title")!.Value);
        Assert.Equal("Puss <Gets> the Boot", ps[0].Element("sub-title")!.Value);
        Assert.Equal("A & B > C", ps[0].Element("desc")!.Value);
        Assert.Equal("Movie 'X'", ps[1].Element("title")!.Value);
        Assert.Contains("&amp;", xml);
        Assert.Contains("&lt;", xml);
    }
}
