using System.Diagnostics;
using RightBack.Core.Encoding;

namespace RightBack.Core.Tests;

public class BakedBarsTests
{
    private const string On = "min=2.5", Crop = "min=2.5;codec=auto";
    private static readonly DateTime Now = new(2026, 12, 24, 2, 0, 0, DateTimeKind.Utc);

    /// <summary>Colorful picture that moves with the seed between bars of one gray level. Extra returns a gray level to draw over it.</summary>
    private static RgbFrame Frame(int width, int height, int left, int top, int right, int bottom, int bar, int seed, double exposure = 1, Func<int, int, int?>? extra = null)
    {
        var px = new byte[width * height * 3];
        var random = new Random(seed);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = (y * width + x) * 3;
                bool inside = x >= left && x < width - right && y >= top && y < height - bottom;
                double light = (120 + 90 * Math.Sin((x + seed * 23) / 37.0) * Math.Cos((y - seed * 11) / 29.0)) * exposure;
                int noise = random.Next(-4, 5);
                double r = inside ? light * 1.1 : bar, g = inside ? light * 0.8 : bar, b = inside ? light * 0.9 : bar;
                if (extra?.Invoke(x, y) is int level) r = g = b = level;
                px[at] = (byte)Math.Clamp(r + noise, 0, 255);
                px[at + 1] = (byte)Math.Clamp(g + noise, 0, 255);
                px[at + 2] = (byte)Math.Clamp(b + noise, 0, 255);
            }
        }
        return new RgbFrame(px, width, height);
    }

    private static BakedBarAnalysis Analyze(Func<int, RgbFrame?> frame, double duration = 1000)
        => BakedBarAnalyzer.AnalyzeAsync(duration, BakedBarDetector.DefaultMinBar, 30, t => Task.FromResult(frame((int)t))!).GetAwaiter().GetResult();

    // ---- Finding bars ----

    [Theory]
    [InlineData(640, 480, 0, 64, 0, 72, 42)]
    [InlineData(640, 480, 0, 60, 0, 60, 0)]
    [InlineData(1280, 720, 160, 0, 160, 0, 0)]
    [InlineData(1280, 720, 160, 0, 160, 0, 40)]
    [InlineData(1280, 720, 160, 90, 160, 90, 40)]
    public void ConfirmsBars_AndCropsAllOfThem_WithoutLosingMuchPicture(int w, int h, int left, int top, int right, int bottom, int bar)
    {
        var a = Analyze(t => Frame(w, h, left, top, right, bottom, bar, t));
        Assert.Equal(BakedBarVerdict.Confirmed, a.Verdict);
        var c = a.Bars.Picture.ToPixels(w, h);
        Assert.InRange(c.X, left, left == 0 ? 0 : left + 8);
        Assert.InRange(c.Y, top, top == 0 ? 0 : top + 8);
        Assert.InRange(w - c.X - c.Width, right, right == 0 ? 0 : right + 8);
        Assert.InRange(h - c.Y - c.Height, bottom, bottom == 0 ? 0 : bottom + 8);
        Assert.All(new[] { c.X, c.Y, c.Width, c.Height }, v => Assert.Equal(0, v % 2));
    }

    [Fact]
    public void LeavesVideosWithoutBarsAlone()
    {
        Assert.Equal(BakedBarVerdict.NotConfirmed, Analyze(t => Frame(640, 480, 0, 0, 0, 0, 0, t)).Verdict);
        Assert.Equal(BakedBarVerdict.NotConfirmed, Analyze(t => Frame(640, 480, 8, 4, 8, 6, 0, t)).Verdict);
        Assert.Equal(BakedBarVerdict.NotConfirmed, Analyze(t => Frame(640, 480, 0, 0, 0, 0, 0, t, 0.06)).Verdict);
        Assert.Equal(BakedBarVerdict.NotConfirmed, Analyze(t => Frame(640, 480, 0, 60, 0, 0, 0, t)).Verdict);
        Assert.Equal(BakedBarVerdict.NotConfirmed, Analyze(t => Frame(640, 480, 0, 60, 0, 60, 150, t)).Verdict);
    }

    [Fact]
    public void AStillPicture_IsNotTrusted() => Assert.Contains("never changes", Analyze(t => Frame(640, 480, 0, 60, 0, 60, 0, 5)).Reason);

    [Fact]
    public void OneFrameWithSomethingInTheBars_IsEnoughToLeaveTheVideoAlone()
    {
        int calls = 0;
        var subtitles = Analyze(t => Frame(640, 480, 0, 60, 0, 60, 0, t, 1,
            ++calls == 40 ? (x, y) => y is > 440 and < 460 && x is > 200 and < 440 && x / 6 % 2 == 0 ? 230 : null : null));
        Assert.Equal(BakedBarVerdict.NotConfirmed, subtitles.Verdict);
        Assert.Contains("inside the bars", subtitles.Reason);

        // Some scenes fill the frame.
        Assert.Equal(BakedBarVerdict.NotConfirmed, Analyze(t => t > 700 ? Frame(640, 480, 0, 0, 0, 0, 0, t) : Frame(640, 480, 0, 60, 0, 60, 0, t)).Verdict);
    }

    [Fact]
    public void DarkScenesInABarredVideo_DoNotPreventConfirmation()
        => Assert.Equal(BakedBarVerdict.Confirmed, Analyze(t => Frame(640, 480, 0, 60, 0, 60, 0, t, t % 3 == 0 ? 0.02 : 1)).Verdict);

    [Fact]
    public void UnreadableFrames_AreNotTakenForAnAnswer()
        => Assert.Equal(BakedBarVerdict.Unreadable, Analyze(t => null).Verdict);

    [Fact]
    public void OnlyVisible_SkipsBlackBarsTheTvWouldShowAnyway()
    {
        var letterbox = new PictureRect(0, 0.13, 1, 0.87);
        Assert.False(BakedBarAnalyzer.ChangesA16By9Screen(new BakedBars { Picture = letterbox, Luma = 0 }, 16 / 9.0));
        Assert.True(BakedBarAnalyzer.ChangesA16By9Screen(new BakedBars { Picture = letterbox, Luma = 42 }, 16 / 9.0));
        Assert.True(BakedBarAnalyzer.ChangesA16By9Screen(new BakedBars { Picture = new PictureRect(0, 0.125, 1, 0.875), Luma = 0 }, 4 / 3.0));
    }

    // ---- What happens to a video ----

    private static BakedBarAction Decide(string[] tags, BakedBarOutcome? outcome, string settings = On, int attempts = 0)
        => BakedBarLedger.Decide(tags, outcome == null ? null : new BakedBarRecord { Outcome = outcome.Value, Settings = settings, Attempts = attempts }, On, Crop);

    [Fact]
    public void NothingIsCropped_WithoutTheTag()
    {
        foreach (BakedBarOutcome? o in Enum.GetValues<BakedBarOutcome>().Cast<BakedBarOutcome?>().Append(null))
        {
            foreach (var tags in new[] { new string[0], new[] { "BakedBarsCropped" }, new[] { "BakedBarsOld", "Baked Bars" } })
            {
                Assert.NotEqual(BakedBarAction.Crop, Decide(tags, o));
            }
        }
    }

    [Fact]
    public void Decisions()
    {
        var none = new string[0];
        var tag = new[] { "Comedy", "bakedbars" };
        var cropped = new[] { "BakedBarsCropped" };
        Assert.Equal(BakedBarAction.Scan, Decide(none, null));
        Assert.Equal(BakedBarAction.None, Decide(none, BakedBarOutcome.NoBars));
        Assert.Equal(BakedBarAction.Scan, Decide(none, BakedBarOutcome.NoBars, "min=5"));
        Assert.Equal(BakedBarAction.None, Decide(none, BakedBarOutcome.Tagged));
        Assert.Equal(BakedBarAction.Crop, Decide(tag, BakedBarOutcome.Tagged));
        Assert.Equal(BakedBarAction.Crop, Decide(tag, null));
        Assert.Equal(BakedBarAction.None, Decide(tag, BakedBarOutcome.CropDeclined, Crop));
        Assert.Equal(BakedBarAction.Crop, Decide(tag, BakedBarOutcome.CropFailed, Crop, 2));
        Assert.Equal(BakedBarAction.None, Decide(tag, BakedBarOutcome.CropFailed, Crop, 3));
        // A cropped file is never cropped again, whatever its tags say.
        Assert.Equal(BakedBarAction.MarkCropped, Decide(tag, BakedBarOutcome.CropResult));
        Assert.Equal(BakedBarAction.MarkCropped, Decide(none, BakedBarOutcome.CropResult));
        Assert.Equal(BakedBarAction.None, Decide(cropped, BakedBarOutcome.CropResult));
        // An undone crop is not repeated until someone asks for it with the tag.
        Assert.Equal(BakedBarAction.ClearCropped, Decide(cropped, BakedBarOutcome.OriginalOfCrop));
        Assert.Equal(BakedBarAction.None, Decide(none, BakedBarOutcome.OriginalOfCrop));
        Assert.Equal(BakedBarAction.Crop, Decide(tag, BakedBarOutcome.OriginalOfCrop));
    }

    [Fact]
    public void Tags_KeepEverythingElse()
        => Assert.Equal(new[] { "Comedy", "BakedBarsCropped" }, BakedBarTags.Change(new[] { "BAKEDBARS", "Comedy" }, BakedBarTags.Cropped, BakedBarTags.Confirmed));

    [Fact]
    public void StopTime_IsTheNextStopHour()
    {
        Assert.Equal(new DateTime(2026, 12, 24, 7, 0, 0), BakedBarLedger.StopTime(new DateTime(2026, 12, 24, 2, 0, 0), 7));
        Assert.Equal(new DateTime(2026, 12, 25, 7, 0, 0), BakedBarLedger.StopTime(new DateTime(2026, 12, 24, 22, 0, 0), 7));
        Assert.Equal(new DateTime(2026, 12, 25, 7, 0, 0), BakedBarLedger.StopTime(new DateTime(2026, 12, 24, 7, 0, 0), 7));
    }

    [Fact]
    public void Ledger_SurvivesSaving_AndAChangedFileStartsOver() => InFolder(dir =>
    {
        var path = Path.Combine(dir, "data", "baked-bars.json");
        var ledger = BakedBarLedger.Load(path);
        ledger.Set("/m/a.avi", "1|1", BakedBarOutcome.CropFailed, "x", Crop, Now);
        Assert.Equal(2, ledger.Set("/m/a.avi", "1|1", BakedBarOutcome.CropFailed, "x", Crop, Now).Attempts);
        ledger.Set("/m/a.mkv", "2|2", BakedBarOutcome.CropResult, "x", Crop, Now, new[] { "Comedy" });
        ledger.Save(path);
        ledger.Save(path);
        var loaded = BakedBarLedger.Load(path);
        Assert.Equal(2, loaded.Find("/m/a.avi", "1|1").Attempts);
        Assert.Equal(new[] { "Comedy" }, loaded.Find("/m/a.mkv", "2|2").Tags);
        Assert.Null(loaded.Find("/m/a.avi", "1|2"));
        // Never start over silently: that would crop videos again whose crop was undone.
        File.WriteAllText(path, "{broken");
        Assert.ThrowsAny<Exception>(() => BakedBarLedger.Load(path));
    });

    // ---- Files ----

    private static void InFolder(Action<string> test)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "wbrb-bars-" + Guid.NewGuid().ToString("N"))).FullName;
        try { test(dir); } finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("Movie [1980].mkv", "Movie [1980].mkv")]
    [InlineData("Movie.mp4", "Movie.mp4")]
    [InlineData("Show.S01E01.avi", "Show.S01E01.mkv")]
    [InlineData("Show.ts", "Show.mkv")]
    public void VerifiedSwap_RemovesTheOriginal_AndLeavesNoBackup(string name, string final) => InFolder(dir =>
    {
        var original = Path.Combine(dir, name);
        File.WriteAllText(original, "original");
        var plan = BakedBarCropper.Plan(original, Now);
        Assert.Equal(Path.Combine(dir, final), plan.FinalPath);
        File.WriteAllText(plan.TempPath, "cropped");
        var swap = BakedBarCropper.ReplaceAndRemoveOriginal(plan);
        Assert.True(swap.Success, swap.Message);
        Assert.Equal("cropped", File.ReadAllText(plan.FinalPath));
        Assert.False(File.Exists(plan.BackupPath));
        Assert.False(File.Exists(plan.TempPath));
        if (!string.Equals(original, plan.FinalPath, StringComparison.Ordinal))
        {
            Assert.False(File.Exists(original));
        }
        Assert.Equal(plan.FinalPath, Assert.Single(Directory.GetFiles(dir)));
        Assert.DoesNotContain(Directory.GetFiles(dir), f => f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || f.Contains(BakedBarCropper.OriginalMarker));
    });

    [Theory]
    [InlineData("Movie.mkv")]
    [InlineData("Show.avi")]
    public void FailedSwap_LeavesTheOriginal_AndTheCallerRemovesTheTemp(string name) => InFolder(dir =>
    {
        var original = Path.Combine(dir, name);
        File.WriteAllText(original, "original");
        var plan = BakedBarCropper.Plan(original, Now);

        Assert.False(BakedBarCropper.ReplaceAndRemoveOriginal(plan).Success);
        Assert.Equal("original", File.ReadAllText(original));
        Assert.False(File.Exists(plan.BackupPath));

        File.WriteAllText(plan.TempPath, string.Empty);
        Assert.False(BakedBarCropper.ReplaceAndRemoveOriginal(plan).Success);
        Assert.Equal("original", File.ReadAllText(original));
        File.Delete(plan.TempPath);

        File.WriteAllText(plan.TempPath, "cropped");
        if (!string.Equals(plan.OriginalPath, plan.FinalPath, StringComparison.Ordinal))
        {
            Directory.CreateDirectory(plan.FinalPath);
            var blocked = BakedBarCropper.ReplaceAndRemoveOriginal(plan);
            Assert.False(blocked.Success, blocked.Message);
            Assert.Equal("original", File.ReadAllText(original));
            Assert.False(File.Exists(plan.BackupPath));
            Directory.Delete(plan.FinalPath);
        }
        else
        {
            File.WriteAllText(plan.BackupPath, "in the way");
            Assert.False(BakedBarCropper.ReplaceAndRemoveOriginal(plan).Success);
            Assert.Equal("original", File.ReadAllText(original));
            File.Delete(plan.BackupPath);
        }

        File.Delete(plan.TempPath);
        Assert.Equal("original", File.ReadAllText(Assert.Single(Directory.GetFiles(dir))));
    });

    [Fact]
    public void Restore_StillPutsBackAnOriginalLeftByAnEarlierCrop() => InFolder(dir =>
    {
        var original = Path.Combine(dir, "Movie.mkv");
        File.WriteAllText(original, "original");
        var signature = BakedBarLedger.SignatureOf(original);
        var plan = BakedBarCropper.Plan(original, Now);
        File.WriteAllText(plan.TempPath, "cropped");
        Assert.True(LibraryOptimizerFileSwapper.SwapWithBackup(plan).Success);
        var undo = BakedBarCropper.Restore(plan.FinalPath);
        Assert.True(undo.Success, undo.Message);
        Assert.Equal(signature, BakedBarLedger.SignatureOf(original));
        Assert.Equal("original", File.ReadAllText(Assert.Single(Directory.GetFiles(dir))));
        Assert.Contains("no longer", BakedBarCropper.Restore(Path.Combine(dir, "Gone.mkv")).Message);
    });

    [Theory]
    [InlineData("/m/a.mkv", true)]
    [InlineData("/m/a.AVI", true)]
    [InlineData("/m/a.iso", false)]
    [InlineData("/m/a.strm", false)]
    [InlineData("/m/Film/BDMV/STREAM/0001.m2ts", false)]
    [InlineData("/m/Film", false)]
    public void OnlyPlainVideoFiles(string path, bool expected) => Assert.Equal(expected, BakedBarCropper.IsSupportedPath(path));

    [Fact]
    public void HdrDolbyVisionAndRotatedVideos_AreRecognized()
    {
        MediaProbeInfo Parse(string extra) => FfprobeJsonParser.Parse("a.mkv", "{\"streams\":[{\"codec_type\":\"video\",\"codec_name\":\"hevc\",\"width\":1920,\"height\":1080," + extra + "}],\"format\":{\"duration\":\"60\"}}");
        Assert.NotNull(BakedBarCropper.UnsupportedReason(Parse("\"color_transfer\":\"smpte2084\"")));
        Assert.NotNull(BakedBarCropper.UnsupportedReason(Parse("\"side_data_list\":[{\"side_data_type\":\"DOVI configuration record\"}]")));
        Assert.NotNull(BakedBarCropper.UnsupportedReason(Parse("\"side_data_list\":[{\"side_data_type\":\"Display Matrix\",\"rotation\":-90}]")));
        Assert.Null(BakedBarCropper.UnsupportedReason(Parse("\"color_transfer\":\"bt709\",\"side_data_list\":[{\"side_data_type\":\"Display Matrix\",\"rotation\":0}]")));
    }

    [Theory]
    [InlineData("h264", "yuv420p", "auto", "libx264", "yuv420p")]
    [InlineData("hevc", "yuv420p", "auto", "libx265", "yuv420p")]
    [InlineData("mpeg4", "yuv420p", "auto", "libx264", "yuv420p")]
    [InlineData("h264", "yuv420p", "hevc", "libx265", "yuv420p")]
    [InlineData("hevc", "yuv420p10le", "h264", "libx265", "yuv420p10le")]
    public void CropCommand_KeepsCodecAndBitDepth_AndCopiesTheRest(string codec, string format, string setting, string encoder, string outFormat)
    {
        var probe = new MediaProbeInfo { Path = "/m/a.mkv", VideoCodec = codec, PixelFormat = format, IsInterlaced = true, ColorPrimaries = "bt709" };
        var args = BakedBarCropper.BuildCropArguments(probe, new CropArea { X = 0, Y = 66, Width = 640, Height = 340 }, new BakedBarCropOptions { VideoCodec = setting }, BakedBarCropper.Plan(probe.Path, Now));
        Assert.Contains("-c:v " + encoder + " ", args);
        Assert.Contains("-pix_fmt " + outFormat + " ", args);
        Assert.Contains("yadif=0,crop=640:340:0:66", args);
        Assert.Contains("-c:a copy -c:s copy", args);
        Assert.Contains("-color_primaries bt709", args);
        Assert.EndsWith("a.wbrb-bars-tmp\"", args);
    }

    // ---- Settings page ----

    [Fact]
    public void DryRun_ReturnsBeforeTheOriginalCanBeReplaced()
    {
        var src = File.ReadAllText(Path.Combine(V160LiveStateTests.FindRepoRoot(), "src", "RightBack.Emby", "Encoding", "EmbyBakedBars.cs"));
        int dry = src.IndexOf("if (_config.BakedBarsDryRun)", StringComparison.Ordinal);
        int replace = src.IndexOf("ReplaceAndRemoveOriginal", StringComparison.Ordinal);
        Assert.True(dry >= 0 && replace > dry);
        Assert.Contains("return true;", src.Substring(dry, replace - dry));
        Assert.DoesNotContain("SwapWithBackup", src);
    }

    [Theory]
    [InlineData("chkEnableBakedBarsTask", "EnableBakedBarsTask")]
    [InlineData("txtBakedBarsLibraries", "BakedBarsLibraries")]
    [InlineData("chkBakedBarsEnableCrop", "BakedBarsEnableCrop")]
    [InlineData("chkBakedBarsDryRun", "BakedBarsDryRun")]
    [InlineData("chkBakedBarsOnlyVisible", "BakedBarsOnlyVisible")]
    [InlineData("txtBakedBarsMaxScansPerNight", "BakedBarsMaxScansPerNight")]
    [InlineData("txtBakedBarsMaxCropsPerNight", "BakedBarsMaxCropsPerNight")]
    [InlineData("txtBakedBarsMinBarPercent", "BakedBarsMinBarPercent")]
    [InlineData("selBakedBarsVideoCodec", "BakedBarsVideoCodec")]
    [InlineData("txtBakedBarsCrf", "BakedBarsCrf")]
    [InlineData("txtBakedBarsHour", "BakedBarsHour")]
    [InlineData("txtBakedBarsStopHour", "BakedBarsStopHour")]
    public void EverySetting_IsOnThePage_Loaded_AndSaved(string id, string property)
    {
        string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { V160LiveStateTests.FindRepoRoot(), "src", "RightBack.Emby" }.Concat(parts).ToArray()));
        var js = Read("Configuration", "configPage.js");
        Assert.Contains("id=\"" + id + "\"", Read("Configuration", "configPage.html"));
        Assert.Matches("#" + id + "'\\)\\.(value|checked) = .*config\\." + property, js);
        Assert.Matches("config\\." + property + " = ", js);
        Assert.Matches("public [\\w<>]+ " + property + "\\b", Read("PluginConfiguration.cs"));
    }

    // ---- Real encodes ----

    private static readonly string? Ffmpeg = new[] { Environment.GetEnvironmentVariable("WBRB_TEST_FFMPEG"), "/usr/bin/ffmpeg", "/usr/local/bin/ffmpeg", "/opt/homebrew/bin/ffmpeg" }.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));

    private static string Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, args + "\n" + err.Result);
        return output;
    }

    private static MediaProbeInfo Probe(string path)
    {
        var info = FfprobeJsonParser.Parse(path, Run(Path.Combine(Path.GetDirectoryName(Ffmpeg)!, "ffprobe"), "-v error -print_format json -show_format -show_streams -show_chapters \"" + path + "\""));
        return info;
    }

    private static BakedBarAnalysis AnalyzeFile(MediaProbeInfo probe, string dir)
        => BakedBarAnalyzer.AnalyzeAsync(probe.DurationSeconds, BakedBarDetector.DefaultMinBar, 30, t =>
        {
            var raw = Path.Combine(dir, "frame.rgb");
            Run(Ffmpeg!, BakedBarCropper.BuildFrameArguments(probe.Path, t, raw));
            return Task.FromResult(new RgbFrame(File.ReadAllBytes(raw), probe.Width, probe.Height));
        }).GetAwaiter().GetResult();

    [Theory]
    [InlineData("gray.avi", "640x344", "pad=640:480:0:64:color=0x2a2a2a", "-c:v mpeg4 -q:v 4 -c:a mp3", "h264")]
    [InlineData("pillar.mp4", "960x720", "pad=1280:720:160:0", "-c:v libx264 -preset ultrafast -c:a aac", "h264")]
    [InlineData("box.mkv", "960x540", "pad=1280:720:160:90", "-c:v libx265 -preset ultrafast -pix_fmt yuv420p10le -c:a ac3", "hevc")]
    [InlineData("dvd.mkv", "720x360", "pad=720:480:0:60,setsar=8/9", "-c:v mpeg2video -q:v 3 -c:a ac3", "h264")]
    public void RealFile_IsFoundCroppedVerified_AndHasNoBarsLeft(string name, string size, string pad, string codecs, string expectedCodec)
    {
        if (Ffmpeg == null) return;
        InFolder(dir =>
        {
            var path = Path.Combine(dir, name);
            Run(Ffmpeg, "-v error -y -f lavfi -i testsrc2=s=" + size + ":r=24:d=20 -f lavfi -i sine=d=20 -vf " + pad + " " + codecs + " \"" + path + "\"");
            var probe = Probe(path);
            var found = AnalyzeFile(probe, dir);
            Assert.True(found.Verdict == BakedBarVerdict.Confirmed, found.Reason);

            var area = found.Bars.Picture.ToPixels(probe.Width, probe.Height);
            var options = new BakedBarCropOptions();
            var plan = BakedBarCropper.Plan(path, Now);
            Run(Ffmpeg, BakedBarCropper.BuildCropArguments(probe, area, options, plan));
            var result = Probe(plan.TempPath);
            var verdict = BakedBarCropper.Verify(result, probe, area, options);
            Assert.True(verdict.Ok, verdict.Reason);
            Assert.Equal(expectedCodec, result.VideoCodec);
            Assert.Equal(probe.AudioCodec, result.AudioCodec);
            Assert.Equal((probe.SarNum, probe.SarDen), (result.SarNum, result.SarDen));
            Assert.Equal(BakedBarVerdict.NotConfirmed, AnalyzeFile(result, dir).Verdict);

            var swap = BakedBarCropper.ReplaceAndRemoveOriginal(plan);
            Assert.True(swap.Success, swap.Message);
            Assert.True(File.Exists(plan.FinalPath));
            Assert.False(File.Exists(plan.BackupPath));
            Assert.False(File.Exists(plan.TempPath));
            if (!string.Equals(path, plan.FinalPath, StringComparison.Ordinal))
            {
                Assert.False(File.Exists(path));
            }
            Assert.DoesNotContain(Directory.GetFiles(dir), f => f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));

            result.DurationSeconds -= 5;
            Assert.False(BakedBarCropper.Verify(result, probe, area, options).Ok);
        });
    }
}
