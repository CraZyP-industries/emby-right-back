using RightBack.Core.Encoding;

namespace RightBack.Core.Tests;

public class FillerCompatTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rightback-compat-" + Guid.NewGuid().ToString("N"));

    public FillerCompatTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private static MediaProbeInfo Good(string path = "/filler/1980s/nbc/commercial/ad.mp4", int w = 640, int h = 480) => new MediaProbeInfo
    {
        Path = path,
        FileExists = true,
        FileSizeBytes = 1000,
        HasStreamMetadata = true,
        HasVideo = true,
        VideoCodec = "h264",
        PixelFormat = "yuv420p",
        Width = w,
        Height = h,
        HasAudio = true,
        AudioCodec = "aac",
        DurationSeconds = 30
    };

    private static FillerAuditStatus Status(MediaProbeInfo p, string profile = "UniversalMp4") =>
        FillerFormatAuditor.Audit(p, FillerCompatProfiles.Resolve(profile)).Status;

    // ---------- classification ----------

    [Fact]
    public void UniversalOk_ForMp4H264Yuv420pProgressiveAac()
    {
        Assert.Equal(FillerAuditStatus.UniversalOk, Status(Good()));
        var silent = Good();
        silent.HasAudio = false;
        silent.AudioCodec = null;
        Assert.Equal(FillerAuditStatus.UniversalOk, Status(silent));
    }

    [Theory]
    [InlineData("/filler/ad.mkv")]
    [InlineData("/filler/ad.mov")]
    [InlineData("/filler/ad.avi")]
    public void NeedsRemux_WhenStreamsFineButContainerIsNotMp4(string path)
    {
        Assert.Equal(FillerAuditStatus.NeedsRemux, Status(Good(path)));
    }

    [Theory]
    [InlineData("av1")]
    [InlineData("theora")]
    [InlineData("mpeg4")]
    [InlineData("vp9")]
    [InlineData("cinepak")]
    [InlineData("mpeg2video")]
    [InlineData("wmv3")]
    public void NeedsReencode_ForNonH264Video(string codec)
    {
        var p = Good();
        p.VideoCodec = codec;
        Assert.Equal(FillerAuditStatus.NeedsReencode, Status(p));
    }

    [Theory]
    [InlineData("rgb24")]
    [InlineData("yuv422p")]
    [InlineData("yuv444p")]
    public void NeedsReencode_ForNonYuv420p(string pix)
    {
        var p = Good();
        p.PixelFormat = pix;
        Assert.Equal(FillerAuditStatus.NeedsReencode, Status(p));
    }

    [Fact]
    public void NeedsReencode_ForInterlaced()
    {
        var p = Good();
        p.IsInterlaced = true;
        var r = FillerFormatAuditor.Audit(p, FillerCompatProfiles.UniversalMp4());
        Assert.Equal(FillerAuditStatus.NeedsReencode, r.Status);
        var args = FillerFormatAuditor.BuildConvertArguments(p, r, FillerCompatProfiles.UniversalMp4(), "/filler/ad.wbrb-tmp.mp4");
        Assert.Contains("yadif", args);
        Assert.Contains("-pix_fmt yuv420p", args);
        Assert.Contains("-threads 1", args);
        Assert.Contains("-movflags +faststart", args);
        Assert.Contains("-ar 48000", args);
    }

    [Theory]
    [InlineData("vorbis")]
    [InlineData("ac3")]
    [InlineData("opus")]
    [InlineData("pcm_s16le")]
    [InlineData("mp3")]
    public void NeedsReencode_ForNonAacAudio(string codec)
    {
        var p = Good("/filler/ad.ogg");
        p.AudioCodec = codec;
        Assert.Equal(FillerAuditStatus.NeedsReencode, Status(p));
    }

    [Fact]
    public void Unprobed_WhenNoStreamMetadataOrUnknownPixelFormat()
    {
        var p = Good();
        p.HasStreamMetadata = false;
        Assert.Equal(FillerAuditStatus.Unprobed, Status(p));

        var q = Good();
        q.PixelFormat = null;
        Assert.Equal(FillerAuditStatus.Unprobed, Status(q));
    }

    [Fact]
    public void Corrupt_ForMissingEmptyFailedNoVideoOrNoDuration()
    {
        var missing = Good();
        missing.FileExists = false;
        Assert.Equal(FillerAuditStatus.Corrupt, Status(missing));

        var empty = Good();
        empty.FileSizeBytes = 0;
        Assert.Equal(FillerAuditStatus.Corrupt, Status(empty));

        var failed = Good();
        failed.ProbeFailed = true;
        Assert.Equal(FillerAuditStatus.Corrupt, Status(failed));

        var noVideo = Good();
        noVideo.HasVideo = false;
        noVideo.VideoCodec = null;
        Assert.Equal(FillerAuditStatus.Corrupt, Status(noVideo));

        var noDuration = Good();
        noDuration.DurationSeconds = 0;
        Assert.Equal(FillerAuditStatus.Corrupt, Status(noDuration));
    }

    [Fact]
    public void FfprobeJson_ParsesStreamsAndInterlace()
    {
        var json = "{\"streams\":[{\"codec_type\":\"video\",\"codec_name\":\"mpeg2video\",\"pix_fmt\":\"yuv420p\",\"field_order\":\"tt\",\"width\":720,\"height\":480,\"sample_aspect_ratio\":\"8:9\"},{\"codec_type\":\"audio\",\"codec_name\":\"ac3\",\"channels\":2,\"sample_rate\":\"48000\"}],\"format\":{\"format_name\":\"mpeg\",\"duration\":\"30.5\",\"size\":\"1234\"}}";
        var p = FfprobeJsonParser.Parse("/filler/ad.mpg", json);
        Assert.True(p.HasVideo);
        Assert.True(p.IsInterlaced);
        Assert.Equal(8, p.SarNum);
        Assert.Equal(30.5, p.DurationSeconds, 3);
        Assert.Equal("ac3", p.AudioCodec);
        Assert.Equal(FillerAuditStatus.NeedsReencode, Status(p));
        Assert.True(FfprobeJsonParser.Parse("/x.mp4", "not json").ProbeFailed);
    }

    // ---------- no-upscale across profiles ----------

    [Theory]
    [InlineData("UniversalMp4", 3840, 2160, false)]
    [InlineData("Fs42CrtSd", 1920, 1080, true)]
    [InlineData("NostalgexHd720", 1920, 1080, true)]
    [InlineData("NostalgexHd1080", 3840, 2160, true)]
    [InlineData("DirectEmby", 3840, 2160, false)]
    [InlineData("Fs42CrtSd", 640, 480, false)]
    [InlineData("NostalgexHd720", 1280, 720, false)]
    public void ProfileCaps_FlagOversizedClips_AndNeverPlanUpscale(string profile, int w, int h, bool exceeds)
    {
        var p = Good("/filler/ad.mp4", w, h);
        var prof = FillerCompatProfiles.Resolve(profile);
        var r = FillerFormatAuditor.Audit(p, prof);
        Assert.Equal(exceeds ? FillerAuditStatus.NeedsReencode : FillerAuditStatus.UniversalOk, r.Status);
        Assert.True(r.TargetWidth <= w && r.TargetHeight <= h, "target larger than source");
        Assert.True(r.TargetWidth <= prof.MaxWidth && r.TargetHeight <= prof.MaxHeight, "target larger than profile cap");
    }

    [Theory]
    [InlineData("UniversalMp4")]
    [InlineData("Fs42CrtSd")]
    [InlineData("NostalgexHd720")]
    [InlineData("NostalgexHd1080")]
    [InlineData("DirectEmby")]
    public void ReencodeArgs_NeverScaleAboveSource(string profile)
    {
        var p = Good("/filler/ad.avi", 320, 240);
        p.VideoCodec = "mpeg4";
        var prof = FillerCompatProfiles.Resolve(profile);
        var r = FillerFormatAuditor.Audit(p, prof);
        Assert.Equal(FillerAuditStatus.NeedsReencode, r.Status);
        var args = FillerFormatAuditor.BuildConvertArguments(p, r, prof, "/filler/ad.wbrb-tmp.mp4");
        Assert.DoesNotContain("scale=", args); // small source is never scaled up to the profile box
        Assert.True(r.TargetWidth <= 320 && r.TargetHeight <= 240);
    }

    [Fact]
    public void OversizedSource_IsScaledDown_WithinCap()
    {
        var p = Good("/filler/ad.mp4", 1920, 1080);
        var prof = FillerCompatProfiles.Resolve("Fs42CrtSd");
        var r = FillerFormatAuditor.Audit(p, prof);
        var args = FillerFormatAuditor.BuildConvertArguments(p, r, prof, "/x.wbrb-tmp.mp4");
        Assert.Contains("scale=720:404", args);
    }

    [Fact]
    public void UnknownProfile_FallsBackToUniversalMp4()
    {
        Assert.Equal("UniversalMp4", FillerCompatProfiles.Resolve("nope").Name);
        Assert.Equal("UniversalMp4", FillerCompatProfiles.Resolve(null).Name);
        Assert.False(FillerCompatProfiles.IsAllowed("nope"));
        Assert.True(FillerCompatProfiles.IsAllowed("fs42crtsd"));
    }

    [Fact]
    public void RemuxArgs_AreStreamCopy()
    {
        var p = Good("/filler/ad.mkv");
        var r = FillerFormatAuditor.Audit(p, FillerCompatProfiles.UniversalMp4());
        var args = FillerFormatAuditor.BuildConvertArguments(p, r, FillerCompatProfiles.UniversalMp4(), "/filler/ad.wbrb-tmp.mp4");
        Assert.Contains("-c copy", args);
        Assert.Contains("+faststart", args);
    }

    // ---------- verifier ----------

    [Fact]
    public void Verifier_AcceptsValidMp4()
    {
        var orig = Good("/filler/ad.avi");
        var temp = Good("/filler/ad.wbrb-tmp.mp4");
        Assert.True(FillerConvertVerifier.Verify(true, 500, temp, orig).Ok);
    }

    [Fact]
    public void Verifier_RejectsBadOutputs()
    {
        var orig = Good("/filler/ad.avi");
        MediaProbeInfo T() => Good("/filler/ad.wbrb-tmp.mp4");

        Assert.False(FillerConvertVerifier.Verify(false, 0, T(), orig).Ok);
        Assert.False(FillerConvertVerifier.Verify(true, 0, T(), orig).Ok);

        var notH264 = T(); notH264.VideoCodec = "mpeg4";
        Assert.False(FillerConvertVerifier.Verify(true, 500, notH264, orig).Ok);

        var pix = T(); pix.PixelFormat = "yuv422p";
        Assert.False(FillerConvertVerifier.Verify(true, 500, pix, orig).Ok);

        var interlaced = T(); interlaced.IsInterlaced = true;
        Assert.False(FillerConvertVerifier.Verify(true, 500, interlaced, orig).Ok);

        var audio = T(); audio.AudioCodec = "ac3";
        Assert.False(FillerConvertVerifier.Verify(true, 500, audio, orig).Ok);

        var upscaled = T(); upscaled.Width = 1280; upscaled.Height = 720;
        Assert.False(FillerConvertVerifier.Verify(true, 500, upscaled, orig).Ok);

        var longOne = T(); longOne.DurationSeconds = 40;
        Assert.False(FillerConvertVerifier.Verify(true, 500, longOne, orig).Ok);

        var zeroDur = T(); zeroDur.DurationSeconds = 0;
        Assert.False(FillerConvertVerifier.Verify(true, 500, zeroDur, orig).Ok);

        var failed = T(); failed.ProbeFailed = true;
        Assert.False(FillerConvertVerifier.Verify(true, 500, failed, orig).Ok);
    }

    [Fact]
    public void Verifier_DurationToleranceIsMaxOf2sOr5Percent()
    {
        Assert.Equal(2.0, FillerConvertVerifier.DurationTolerance(30), 3);
        Assert.Equal(10.0, FillerConvertVerifier.DurationTolerance(200), 3);
        var orig = Good("/filler/ad.avi");
        orig.DurationSeconds = 200;
        var temp = Good("/filler/ad.wbrb-tmp.mp4");
        temp.DurationSeconds = 209;
        Assert.True(FillerConvertVerifier.Verify(true, 500, temp, orig).Ok);
        temp.DurationSeconds = 211;
        Assert.False(FillerConvertVerifier.Verify(true, 500, temp, orig).Ok);
    }

    // ---------- swap planner paths ----------

    [Fact]
    public void SwapPaths_KeepFolderAndStem()
    {
        var p = FillerFileSwapPlanner.Plan("/media/Filler/1980s/nbc/commercial/cola ad.ogg");
        Assert.Equal("/media/Filler/1980s/nbc/commercial/cola ad.wbrb-tmp.mp4", p.TempPath);
        Assert.Equal("/media/Filler/1980s/nbc/commercial/cola ad.mp4", p.FinalPath);
        Assert.Equal("/media/Filler/1980s/nbc/commercial/cola ad.wbrb-old.mp4", p.BackupPath);
        Assert.False(p.OriginalIsMp4);
        Assert.True(FillerFileSwapPlanner.Plan("/x/a.MP4").OriginalIsMp4);
        Assert.True(FillerFileSwapPlanner.IsWorkingFile(p.TempPath));
        Assert.False(FillerFileSwapPlanner.IsWorkingFile(p.FinalPath));

        var win = FillerFileSwapPlanner.Plan(@"C:\media\Filler\1980s\nbc\commercial\cola ad.ogg");
        Assert.Equal(@"C:\media\Filler\1980s\nbc\commercial\cola ad.wbrb-tmp.mp4", win.TempPath);
        Assert.Equal(@"C:\media\Filler\1980s\nbc\commercial\cola ad.mp4", win.FinalPath);
        Assert.Equal(@"C:\media\Filler\1980s\nbc\commercial\cola ad.wbrb-old.mp4", win.BackupPath);
        Assert.False(win.OriginalIsMp4);
    }

    [Fact]
    public void QuarantinePath_KeepsRelativeSubpath_AndAvoidsCollisions()
    {
        var lib = Path.Combine(_dir, "lib");
        var q = Path.Combine(_dir, "quarantine");
        var file = Path.Combine(lib, "1980s", "nbc", "bad.avi");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "x");
        var planned = FillerFileSwapPlanner.PlanQuarantinePath(file, lib, q);
        Assert.Equal(Path.Combine(q, "1980s", "nbc", "bad.avi"), planned);

        Directory.CreateDirectory(Path.GetDirectoryName(planned)!);
        File.WriteAllText(planned, "older");
        var second = FillerFileSwapPlanner.PlanQuarantinePath(file, lib, q);
        Assert.Equal(Path.Combine(q, "1980s", "nbc", "bad.1.avi"), second);

        // Outside the library root: sanitized file name directly under quarantine.
        var outside = FillerFileSwapPlanner.PlanQuarantinePath("/elsewhere/odd.avi", lib, q);
        Assert.Equal(Path.Combine(q, "odd.avi"), outside);
    }

    // ---------- filesystem swaps ----------

    private string Make(string name, string content)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllText(p, content);
        return p;
    }

    [Theory]
    [InlineData("ad.ogg")]
    [InlineData("ad.avi")]
    [InlineData("ad.mkv")]
    public void Swap_DifferentExtension_DeletesOldOnlyAfterMp4Exists(string name)
    {
        var orig = Make(name, "original");
        var plan = FillerFileSwapPlanner.Plan(orig);
        File.WriteAllText(plan.TempPath, "converted");
        var r = FillerFileSwapPlanner.Swap(plan);
        Assert.True(r.Success, r.Message);
        Assert.True(r.OriginalRemoved);
        Assert.False(File.Exists(orig));
        Assert.Equal("converted", File.ReadAllText(plan.FinalPath));
    }

    [Fact]
    public void Swap_DifferentExtension_KeepsOldFile_WhenTempMissingOrFinalExists()
    {
        var orig = Make("keep.avi", "original");
        var plan = FillerFileSwapPlanner.Plan(orig);
        var r = FillerFileSwapPlanner.Swap(plan); // no temp
        Assert.False(r.Success);
        Assert.Equal("original", File.ReadAllText(orig));

        File.WriteAllText(plan.TempPath, "converted");
        File.WriteAllText(plan.FinalPath, "someone else's mp4");
        r = FillerFileSwapPlanner.Swap(plan);
        Assert.False(r.Success);
        Assert.Equal("original", File.ReadAllText(orig));
        Assert.Equal("someone else's mp4", File.ReadAllText(plan.FinalPath));

        // Empty temp is refused too.
        File.Delete(plan.FinalPath);
        File.WriteAllText(plan.TempPath, string.Empty);
        r = FillerFileSwapPlanner.Swap(plan);
        Assert.False(r.Success);
        Assert.True(File.Exists(orig));
        Assert.False(File.Exists(plan.FinalPath));
    }

    [Fact]
    public void Swap_SameExtension_ReplacesMp4_AndRemovesBackup()
    {
        var orig = Make("same.mp4", "original");
        var plan = FillerFileSwapPlanner.Plan(orig);
        File.WriteAllText(plan.TempPath, "converted");
        var r = FillerFileSwapPlanner.Swap(plan);
        Assert.True(r.Success, r.Message);
        Assert.Equal("converted", File.ReadAllText(orig));
        Assert.False(File.Exists(plan.BackupPath));
        Assert.False(File.Exists(plan.TempPath));
    }

    [Fact]
    public void Swap_SameExtension_KeepsOriginalSafe_OnFailure()
    {
        var orig = Make("safe.mp4", "original");
        var plan = FillerFileSwapPlanner.Plan(orig);

        // No temp: nothing changes.
        var r = FillerFileSwapPlanner.Swap(plan);
        Assert.False(r.Success);
        Assert.Equal("original", File.ReadAllText(orig));

        // Stale backup present: refuse, original untouched.
        File.WriteAllText(plan.TempPath, "converted");
        File.WriteAllText(plan.BackupPath, "stale");
        r = FillerFileSwapPlanner.Swap(plan);
        Assert.False(r.Success);
        Assert.Equal("original", File.ReadAllText(orig));
        File.Delete(plan.BackupPath);

        // Simulate a failed second rename by making the temp disappear after planning:
        // original must still be intact.
        File.Delete(plan.TempPath);
        r = FillerFileSwapPlanner.Swap(plan);
        Assert.False(r.Success);
        Assert.Equal("original", File.ReadAllText(orig));
        Assert.False(File.Exists(plan.BackupPath));
    }

    [Fact]
    public void Quarantine_MovesCorruptFile_WithoutDeleting()
    {
        var lib = Path.Combine(_dir, "lib2");
        var file = Path.Combine(lib, "1970s", "broken.avi");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "corrupt bytes");
        var q = Path.Combine(_dir, "q2");

        var r = FillerFileSwapPlanner.Quarantine(file, lib, q);
        Assert.True(r.Success, r.Message);
        Assert.False(File.Exists(file));
        Assert.Equal("corrupt bytes", File.ReadAllText(r.QuarantinePath!));
        Assert.Equal(Path.Combine(q, "1970s", "broken.avi"), r.QuarantinePath);

        // A second corrupt file with the same relative name gets a suffix; the first stays.
        File.WriteAllText(file, "corrupt again");
        var r2 = FillerFileSwapPlanner.Quarantine(file, lib, q);
        Assert.True(r2.Success, r2.Message);
        Assert.Equal(Path.Combine(q, "1970s", "broken.1.avi"), r2.QuarantinePath);
        Assert.Equal("corrupt bytes", File.ReadAllText(r.QuarantinePath!));

        var missing = FillerFileSwapPlanner.Quarantine(Path.Combine(lib, "nope.avi"), lib, q);
        Assert.False(missing.Success);
    }
}
