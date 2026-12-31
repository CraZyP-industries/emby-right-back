using System.Text.RegularExpressions;
using RightBack.Core.Encoding;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

/// <summary>v1.7.0: HD CRT stream profile, GPU decode for Live TV and the GPU Filler converter.</summary>
public class V170HdCrtAndGpuTests
{
    private const string Media = "/data/tv/Show/ep1.mkv";

    private static HardwareAccelResolution Hw(HardwareAccelMode mode, bool decode = false, string? device = null)
    {
        var r = new HardwareAccelResolution
        {
            ConfiguredMode = mode,
            EffectiveMode = mode,
            VaapiDevicePath = device ?? HardwareAccelPlanner.DefaultVaapiDevicePath
        };
        return decode ? r.WithHardwareDecode(true) : r;
    }

    private static string Args(LiveTvStreamProfile profile, HardwareAccelResolution? hw = null, HdCrtResolutionMode mode = HdCrtResolutionMode.P1080i, bool avoid = true, ChannelBugConfig? bug = null, double seek = 0)
    {
        return LiveTvFfmpegArgs.BuildSegmentArguments(Media, seek, 60, 0, profile, hw, bug, SegmentKind.Content, null,
            new HdCrtSettings { Mode = mode, AvoidUpscalingSd = avoid });
    }

    private static string Repo(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    }

    // ---------------------------------------------------------------- Feature A: hd-crt profile

    [Theory]
    [InlineData("hd-crt")]
    [InlineData("HD-CRT")]
    [InlineData(" crt-hd ")]
    [InlineData("hdcrt")]
    [InlineData("hd_crt")]
    public void ParseProfile_AcceptsHdCrtAndItsAlias(string value)
    {
        Assert.Equal(LiveTvStreamProfile.HdCrt, LiveTvFfmpegArgs.ParseProfile(value));
    }

    [Theory]
    [InlineData("crt", LiveTvStreamProfile.CrtNtsc)]
    [InlineData("ntsc", LiveTvStreamProfile.CrtNtsc)]
    [InlineData("", LiveTvStreamProfile.Default)]
    [InlineData(null, LiveTvStreamProfile.Default)]
    [InlineData("default", LiveTvStreamProfile.Default)]
    [InlineData("nonsense", LiveTvStreamProfile.Default)]
    public void ParseProfile_KeepsTheExistingValues(string? value, LiveTvStreamProfile expected)
    {
        Assert.Equal(expected, LiveTvFfmpegArgs.ParseProfile(value!));
    }

    [Fact]
    public void BuildStreamPath_AddsTheHdCrtQuery_AndKeepsCrt()
    {
        Assert.Equal("/RightBack/LiveTv/stream/mtv?profile=hd-crt", LiveTvFfmpegArgs.BuildStreamPath("mtv", LiveTvStreamProfile.HdCrt));
        Assert.Equal("/RightBack/LiveTv/stream/mtv?profile=crt", LiveTvFfmpegArgs.BuildStreamPath("mtv", LiveTvStreamProfile.CrtNtsc));
        Assert.Equal("/RightBack/LiveTv/stream/mtv", LiveTvFfmpegArgs.BuildStreamPath("mtv"));
        Assert.Equal("hd-crt", LiveTvFfmpegArgs.ProfileQueryValue(LiveTvStreamProfile.HdCrt));
        Assert.Equal("crt", LiveTvFfmpegArgs.ProfileQueryValue(LiveTvStreamProfile.CrtNtsc));
        Assert.Null(LiveTvFfmpegArgs.ProfileQueryValue(LiveTvStreamProfile.Default));
    }

    [Theory]
    [InlineData("1080i", HdCrtResolutionMode.P1080i)]
    [InlineData("720p", HdCrtResolutionMode.P720p)]
    [InlineData("720P", HdCrtResolutionMode.P720p)]
    [InlineData("480p", HdCrtResolutionMode.P480p)]
    [InlineData("", HdCrtResolutionMode.P1080i)]
    [InlineData(null, HdCrtResolutionMode.P1080i)]
    [InlineData("4k", HdCrtResolutionMode.P1080i)]
    public void ResolutionMode_ParsesAndDefaultsTo1080i(string? value, HdCrtResolutionMode expected)
    {
        Assert.Equal(expected, HdCrtProfile.ParseMode(value!));
        Assert.Equal("1080i", HdCrtProfile.FormatMode(HdCrtResolutionMode.P1080i));
        Assert.Equal("720p", HdCrtProfile.FormatMode(HdCrtResolutionMode.P720p));
        Assert.Equal("480p", HdCrtProfile.FormatMode(HdCrtResolutionMode.P480p));
    }

    [Fact]
    public void DefaultSettings_Are1080i_AndScaleSdToFill()
    {
        var s = new HdCrtSettings();
        Assert.Equal(HdCrtResolutionMode.P1080i, s.Mode);
        Assert.False(s.AvoidUpscalingSd);
        // No settings given: same as the defaults.
        var a = LiveTvFfmpegArgs.BuildSegmentArguments(Media, 0, 60, 0, LiveTvStreamProfile.HdCrt, null);
        Assert.Contains("pad=1920:1080:", a);
    }

    [Fact]
    public void Mode1080i_Software_IsInterlaced1920x1080_At2997_MainL40()
    {
        var a = Args(LiveTvStreamProfile.HdCrt);
        Assert.Contains("pad=1920:1080:(ow-iw)/2:(oh-ih)/2:black", a);
        Assert.Contains("setsar=1", a);
        Assert.Contains("fps=60000/1001,tinterlace=mode=interleave_top", a); // 59.94 progressive -> 29.97 interlaced frames
        Assert.Contains("-c:v libx264 -profile:v main -level 4.0", a);
        Assert.Contains("-flags +ilme+ildct -top 1", a);
        Assert.Contains("-b:v 7000k -maxrate 8000k", a);
        Assert.Contains("-g 30", a);
        Assert.Contains("-c:a aac -b:a 192k -ac 2 -ar 48000", a);
        Assert.Contains("-f mpegts pipe:1", a);
    }

    [Fact]
    public void Mode720p_IsProgressive1280x720_At5994_MainL32()
    {
        var a = Args(LiveTvStreamProfile.HdCrt, null, HdCrtResolutionMode.P720p);
        Assert.Contains("pad=1280:720:(ow-iw)/2:(oh-ih)/2:black", a);
        Assert.Contains("fps=60000/1001", a);
        Assert.DoesNotContain("tinterlace", a);
        Assert.DoesNotContain("+ilme", a);
        Assert.Contains("-profile:v main -level 3.2", a);
        Assert.Contains("-b:v 5000k -maxrate 6000k", a);
        Assert.Contains("-g 60", a);
        Assert.Contains("-b:a 192k", a);
    }

    [Fact]
    public void Mode480p_IsProgressive720x480_16x9Anamorphic_At2997_MainL31()
    {
        var a = Args(LiveTvStreamProfile.HdCrt, null, HdCrtResolutionMode.P480p);
        // Fit in an 854x480 square-pixel 16:9 canvas, then squeeze to 720x480 and tag SAR 32:27 (DAR 16:9).
        Assert.Contains("pad=854:480:(ow-iw)/2:(oh-ih)/2:black,scale=720:480,setsar=32/27,fps=30000/1001", a);
        Assert.DoesNotContain("tinterlace", a);
        Assert.Contains("-profile:v main -level 3.1", a);
        Assert.Contains("-b:v 3500k -maxrate 4000k", a);
        Assert.Contains("-b:a 192k", a);
    }

    [Theory]
    [InlineData(HdCrtResolutionMode.P1080i, 1920, 1080)]
    [InlineData(HdCrtResolutionMode.P720p, 1280, 720)]
    [InlineData(HdCrtResolutionMode.P480p, 720, 480)]
    public void FrameSizes(HdCrtResolutionMode mode, int w, int h)
    {
        Assert.Equal(w, HdCrtProfile.Width(mode));
        Assert.Equal(h, HdCrtProfile.Height(mode));
    }

    [Theory]
    [InlineData(HdCrtResolutionMode.P1080i)]
    [InlineData(HdCrtResolutionMode.P720p)]
    [InlineData(HdCrtResolutionMode.P480p)]
    public void FourByThree_IsPillarboxed_NeverCroppedOrStretched(HdCrtResolutionMode mode)
    {
        var a = Args(LiveTvStreamProfile.HdCrt, null, mode);
        // Aspect-preserving fit: one scale factor for both axes, then a centered black pad.
        Assert.Contains("scale=trunc(iw*sar/2)*2:ih,setsar=1", a);
        var m = Regex.Match(a, @"scale=w='trunc\(iw\*(?<f>.+?)/2\)\*2':h='trunc\(ih\*(?<g>.+?)/2\)\*2'");
        Assert.True(m.Success, a);
        Assert.Equal(m.Groups["f"].Value, m.Groups["g"].Value); // same factor on width and height = no stretching
        Assert.DoesNotContain("crop=", a);
        Assert.DoesNotContain("force_original_aspect_ratio=increase", a);
        Assert.Contains(":(ow-iw)/2:(oh-ih)/2:black", a);
    }

    [Fact]
    public void AvoidUpscalingSd_CapsSdSourcesAtOneTimes_ButNotHdSources()
    {
        var on = Args(LiveTvStreamProfile.HdCrt, null, HdCrtResolutionMode.P1080i, avoid: true);
        var off = Args(LiveTvStreamProfile.HdCrt, null, HdCrtResolutionMode.P1080i, avoid: false);
        Assert.Contains("if(lte(ih,576),1,100)", on);   // 576 lines or fewer: factor limited to 1.0
        Assert.DoesNotContain("lte(ih,", off);
        Assert.Contains("min(1920/iw,1080/ih)", off);   // plain fit, SD may be scaled up to fill the frame
    }

    [Fact]
    public void HdCrt_DoesNotChangeTheSdCrtProfile()
    {
        var crt = Args(LiveTvStreamProfile.CrtNtsc);
        Assert.Contains(LiveTvFfmpegArgs.CrtVideoFilter, crt);
        Assert.Contains("-level 3.1", crt);
        Assert.Contains("-b:a 128k", crt);
        Assert.DoesNotContain("1920", crt);
        Assert.DoesNotContain("tinterlace", crt);
        var def = Args(LiveTvStreamProfile.Default);
        Assert.DoesNotContain("pad=", def);
        Assert.Contains("-b:a 160k", def);
    }

    [Fact]
    public void Interlacing_OnlyForSoftware1080i_GpuEncodersSendProgressive1080At2997()
    {
        foreach (var hw in new[] { HardwareAccelMode.Nvenc, HardwareAccelMode.Qsv, HardwareAccelMode.Vaapi })
        {
            var a = Args(LiveTvStreamProfile.HdCrt, Hw(hw));
            Assert.DoesNotContain("tinterlace", a);
            Assert.DoesNotContain("+ilme", a);
            Assert.Contains("pad=1920:1080:", a);
            Assert.Contains("fps=30000/1001", a);
            Assert.Contains("-level " + (hw == HardwareAccelMode.Nvenc ? "4.0" : "40"), a);
        }
        Assert.True(HdCrtProfile.UsesInterlacedEncode(HdCrtResolutionMode.P1080i, HardwareAccelMode.Software));
        Assert.False(HdCrtProfile.UsesInterlacedEncode(HdCrtResolutionMode.P1080i, HardwareAccelMode.Nvenc));
        Assert.False(HdCrtProfile.UsesInterlacedEncode(HdCrtResolutionMode.P720p, HardwareAccelMode.Software));
    }

    [Fact]
    public void HdCrt_WithVaapiAndQsv_UploadsFramesAfterTheHdFilters()
    {
        var v = Args(LiveTvStreamProfile.HdCrt, Hw(HardwareAccelMode.Vaapi), HdCrtResolutionMode.P720p);
        Assert.Contains("fps=60000/1001,format=nv12,hwupload\"", v);
        Assert.Contains("-c:v h264_vaapi -profile:v main -level 32", v);
        var q = Args(LiveTvStreamProfile.HdCrt, Hw(HardwareAccelMode.Qsv), HdCrtResolutionMode.P480p);
        Assert.Contains("fps=30000/1001,format=nv12,hwupload=extra_hw_frames=64\"", q);
        Assert.Contains("-c:v h264_qsv -profile:v main -level 31", q);
        var n = Args(LiveTvStreamProfile.HdCrt, Hw(HardwareAccelMode.Nvenc), HdCrtResolutionMode.P720p);
        Assert.Contains("-c:v h264_nvenc -profile:v main -level 3.2", n);
        Assert.DoesNotContain("hwupload", n);
    }

    [Fact]
    public void HdCrt_ChannelBug_IsOverlaidOnTheProgressiveFrame_BeforeInterlacing()
    {
        var bug = new ChannelBugConfig { Enabled = true, ImagePath = "/bugs/logo.png", WidthPercent = 10 };
        var a = Args(LiveTvStreamProfile.HdCrt, null, HdCrtResolutionMode.P1080i, true, bug);
        Assert.Contains("-filter_complex", a);
        var fc = Regex.Match(a, "-filter_complex \"(?<f>[^\"]+)\"").Groups["f"].Value;
        Assert.StartsWith("[0:v]scale=trunc(iw*sar/2)*2:ih", fc);
        Assert.Contains("fps=60000/1001[base]", fc);
        Assert.True(fc.IndexOf("overlay=", StringComparison.Ordinal) < fc.IndexOf("tinterlace", StringComparison.Ordinal));
        Assert.EndsWith("tinterlace=mode=interleave_top[vout]", fc);
        Assert.Contains("scale=w=192:h='-2'", fc); // 10% of 1920

        var sd = Args(LiveTvStreamProfile.HdCrt, null, HdCrtResolutionMode.P480p, true, bug);
        var fc2 = Regex.Match(sd, "-filter_complex \"(?<f>[^\"]+)\"").Groups["f"].Value;
        Assert.Contains("scale=w=72:h='trunc(72*32/27*ih/iw/2)*2'", fc2); // keeps the logo's shape on 32:27 pixels
        Assert.DoesNotContain("tinterlace", fc2);
    }

    [Fact]
    public void HlsPlaylist_AddsTheProfileToEverySegmentLine()
    {
        const string pl = "#EXTM3U\n#EXT-X-VERSION:3\n#EXTINF:2.0,\nseg_00001.ts\n#EXTINF:2.0,\nseg_00002.ts\n";
        var withKey = LiveTvHls.PreparePlaylist(pl, "k1", "hd-crt");
        Assert.Contains("seg_00001.ts?api_key=k1&profile=hd-crt", withKey);
        Assert.Contains("seg_00002.ts?api_key=k1&profile=hd-crt", withKey);
        Assert.DoesNotContain("#EXTINF:2.0,?profile", withKey);
        var noKey = LiveTvHls.PreparePlaylist(pl, null!, "crt");
        Assert.Contains("seg_00001.ts?profile=crt", noKey);
        // Default profile: identical to the old behaviour.
        Assert.Equal(LiveTvHls.PreparePlaylist(pl, "k1"), LiveTvHls.PreparePlaylist(pl, "k1", null!));
        Assert.DoesNotContain("profile=", LiveTvHls.PreparePlaylist(pl, "k1", null!));
        // Never added twice.
        Assert.Equal(1, Regex.Matches(LiveTvHls.AppendQueryToSegmentLines(withKey, "profile", "hd-crt"), "profile=hd-crt").Count / 2);
    }

    [Fact]
    public void HlsSessions_AreKeyedByChannelAndProfile_InTheSource()
    {
        var mgr = Repo("src", "RightBack.Emby", "LiveTv", "LiveTvHlsSessionManager.cs");
        Assert.Contains("public static string SessionKey(string channelId, LiveTvStreamProfile profile)", mgr);
        var svc = Repo("src", "RightBack.Emby", "Api", "LiveTvHlsService.cs");
        Assert.Contains("public string Profile { get; set; }", svc);
        Assert.Contains("LiveTvFfmpegArgs.ParseProfile(request.Profile)", svc);
        Assert.Contains("Find(channelId, profile, mark)", svc);
        var ts = Repo("src", "RightBack.Emby", "Api", "LiveTvService.cs");
        Assert.Contains("LiveTvFfmpegArgs.ParseProfile(request.Profile)", ts);
        Assert.Contains("HdCrtStreamPath", ts);
    }

    // ---------------------------------------------------------------- Feature B: GPU decode

    [Fact]
    public void HardwareDecode_Nvenc_AddsHwaccelCuda_BeforeTheInput()
    {
        var a = Args(LiveTvStreamProfile.Default, Hw(HardwareAccelMode.Nvenc, decode: true), seek: 90);
        Assert.Contains(" -hwaccel cuda -ss 90 -i \"" + Media + "\"", a);
        Assert.DoesNotContain("-hwaccel_output_format", a); // frames return to system memory: every software filter keeps working
    }

    [Fact]
    public void HardwareDecode_Qsv_AddsHwaccelQsv()
    {
        var a = Args(LiveTvStreamProfile.CrtNtsc, Hw(HardwareAccelMode.Qsv, decode: true));
        Assert.Contains("-filter_hw_device hw -hwaccel qsv -i ", a);
    }

    [Fact]
    public void HardwareDecode_Vaapi_AddsHwaccelVaapiWithTheConfiguredDevice()
    {
        var a = Args(LiveTvStreamProfile.Default, Hw(HardwareAccelMode.Vaapi, decode: true, device: "/dev/dri/renderD129"));
        Assert.Contains("-vaapi_device \"/dev/dri/renderD129\" -hwaccel vaapi -hwaccel_device \"/dev/dri/renderD129\" -i ", a);
        var def = Args(LiveTvStreamProfile.Default, Hw(HardwareAccelMode.Vaapi, decode: true));
        Assert.Contains("-hwaccel vaapi -hwaccel_device \"" + HardwareAccelPlanner.DefaultVaapiDevicePath + "\"", def);
    }

    [Theory]
    [InlineData(LiveTvStreamProfile.Default)]
    [InlineData(LiveTvStreamProfile.CrtNtsc)]
    [InlineData(LiveTvStreamProfile.HdCrt)]
    public void HardwareDecode_WorksOnEveryProfile_AndWithTheChannelBug(LiveTvStreamProfile profile)
    {
        var bug = new ChannelBugConfig { Enabled = true, ImagePath = "/bugs/logo.png" };
        var a = Args(profile, Hw(HardwareAccelMode.Nvenc, decode: true), HdCrtResolutionMode.P720p, true, bug);
        Assert.Contains("-hwaccel cuda -i \"" + Media + "\" -i \"/bugs/logo.png\"", a);
    }

    [Fact]
    public void HardwareDecode_Off_OrSoftware_OrNoGpu_GivesNoHwaccelFlags()
    {
        Assert.DoesNotContain("-hwaccel", Args(LiveTvStreamProfile.Default, Hw(HardwareAccelMode.Nvenc, decode: false)));
        Assert.DoesNotContain("-hwaccel", Args(LiveTvStreamProfile.Default, Hw(HardwareAccelMode.Software, decode: true)));
        Assert.DoesNotContain("-hwaccel", Args(LiveTvStreamProfile.Default, null));
        Assert.DoesNotContain("-hwaccel", Args(LiveTvStreamProfile.HdCrt, HardwareAccelResolution.SoftwareDefault));
        // A hand-set flag on a Software resolution is still ignored.
        var odd = new HardwareAccelResolution { EffectiveMode = HardwareAccelMode.Software, EnableHardwareDecode = true };
        Assert.Equal(string.Empty, LiveTvFfmpegArgs.BuildHardwareDecodeArguments(odd));
        Assert.Equal(string.Empty, LiveTvFfmpegArgs.BuildHardwareDecodeArguments(null));
    }

    [Fact]
    public void HardwareDecode_FallsBackToSoftware_WhenTheGpuIsMissing()
    {
        // A configured NVENC with no NVIDIA device resolves to Software; the decode switch then does nothing.
        var res = HardwareAccelPlanner.Resolve(HardwareAccelMode.Nvenc, new HardwareAccelCapabilities { HasNvencEncoder = true, HasNvidiaDevice = false });
        Assert.Equal(HardwareAccelMode.Software, res.EffectiveMode);
        var withDecode = res.WithHardwareDecode(true);
        Assert.False(withDecode.EnableHardwareDecode);
        var a = Args(LiveTvStreamProfile.HdCrt, withDecode);
        Assert.DoesNotContain("-hwaccel", a);
        Assert.Contains("libx264", a);
    }

    [Fact]
    public void WithHardwareDecode_ReturnsACopy_AndNeverChangesTheSharedInstance()
    {
        var nv = Hw(HardwareAccelMode.Nvenc);
        var copy = nv.WithHardwareDecode(true);
        Assert.False(nv.EnableHardwareDecode);
        Assert.True(copy.EnableHardwareDecode);
        Assert.NotSame(nv, copy);
        Assert.Equal(HardwareAccelMode.Nvenc, copy.EffectiveMode);
        Assert.False(copy.WithHardwareDecode(false).EnableHardwareDecode);
        Assert.False(HardwareAccelResolution.SoftwareDefault.WithHardwareDecode(true).EnableHardwareDecode);
        Assert.False(HardwareAccelResolution.SoftwareDefault.EnableHardwareDecode);
    }

    [Fact]
    public void HardwareDecode_RetryAndFallbackChain_IsInTheStreamer()
    {
        var s = Repo("src", "RightBack.Emby", "LiveTv", "EmbyLiveTvStreamer.cs");
        Assert.Contains("_hwAccel.WithHardwareDecode(false)", s);                  // step 1: software decode, GPU encode
        Assert.Contains("_hwAccel = HardwareAccelResolution.SoftwareDefault;", s); // step 2: full software
        Assert.True(s.IndexOf("WithHardwareDecode(false)", StringComparison.Ordinal) < s.IndexOf("_hwAccel = HardwareAccelResolution.SoftwareDefault;", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- Feature C: GPU Filler converter

    private static MediaProbeInfo Probe(string path = "/filler/1980s/ad.avi", int w = 640, int h = 480, bool interlaced = false) => new MediaProbeInfo
    {
        Path = path,
        FileExists = true,
        FileSizeBytes = 1000,
        HasStreamMetadata = true,
        HasVideo = true,
        VideoCodec = "mpeg4",
        PixelFormat = "yuv420p",
        Width = w,
        Height = h,
        HasAudio = true,
        AudioCodec = "mp3",
        DurationSeconds = 30,
        IsInterlaced = interlaced
    };

    private static string Convert(MediaProbeInfo p, HardwareAccelResolution? hw, string profile = "UniversalMp4")
    {
        var prof = FillerCompatProfiles.Resolve(profile);
        var audit = FillerFormatAuditor.Audit(p, prof);
        Assert.Equal(FillerAuditStatus.NeedsReencode, audit.Status);
        return FillerFormatAuditor.BuildConvertArguments(p, audit, prof, "/filler/ad.wbrb-tmp.mp4", hw);
    }

    [Fact]
    public void FillerConvert_NoGpu_IsTheUnchangedLibx264Command()
    {
        var p = Probe();
        var prof = FillerCompatProfiles.UniversalMp4();
        var audit = FillerFormatAuditor.Audit(p, prof);
        var old = FillerFormatAuditor.BuildConvertArguments(p, audit, prof, "/filler/ad.wbrb-tmp.mp4");
        Assert.Equal(old, FillerFormatAuditor.BuildConvertArguments(p, audit, prof, "/filler/ad.wbrb-tmp.mp4", null));
        Assert.Equal(old, FillerFormatAuditor.BuildConvertArguments(p, audit, prof, "/filler/ad.wbrb-tmp.mp4", HardwareAccelResolution.SoftwareDefault));
        Assert.Equal(old, FillerFormatAuditor.BuildConvertArguments(p, audit, prof, "/filler/ad.wbrb-tmp.mp4", Hw(HardwareAccelMode.Auto)));
        Assert.StartsWith("-hide_banner -nostdin -y -threads 1 -i \"/filler/1980s/ad.avi\" -map 0:v:0 -map 0:a:0?", old);
        Assert.Contains("-c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -threads 1", old);
        Assert.Contains("-c:a aac -b:a 160k -ac 2 -ar 48000 -movflags +faststart", old);
    }

    [Fact]
    public void FillerConvert_Nvenc_UsesH264Nvenc_NoUploadFilter()
    {
        var a = Convert(Probe(), Hw(HardwareAccelMode.Nvenc));
        Assert.Contains("-c:v h264_nvenc -preset p4 -rc vbr -cq 20 -b:v 0 -pix_fmt yuv420p", a);
        Assert.DoesNotContain("libx264", a);
        Assert.DoesNotContain("hwupload", a);
        Assert.Contains("-movflags +faststart", a);
        Assert.EndsWith("\"/filler/ad.wbrb-tmp.mp4\"", a);
    }

    [Fact]
    public void FillerConvert_Qsv_InitsTheDevicesBeforeTheInput_AndUploadsFrames()
    {
        var a = Convert(Probe(), Hw(HardwareAccelMode.Qsv, device: "/dev/dri/renderD129"));
        Assert.Contains("-threads 1 -init_hw_device vaapi=va:\"/dev/dri/renderD129\" -init_hw_device qsv=hw@va -filter_hw_device hw -i \"/filler/1980s/ad.avi\"", a);
        Assert.Contains("-vf \"format=nv12,hwupload=extra_hw_frames=64\"", a);
        Assert.Contains("-c:v h264_qsv -preset medium -global_quality 20", a);
        Assert.DoesNotContain("libx264", a);
    }

    [Fact]
    public void FillerConvert_Vaapi_UsesTheVaapiDevice_AndUploadsFrames()
    {
        var a = Convert(Probe(), Hw(HardwareAccelMode.Vaapi));
        Assert.Contains("-threads 1 -vaapi_device \"" + HardwareAccelPlanner.DefaultVaapiDevicePath + "\" -i ", a);
        Assert.Contains("-vf \"format=nv12,hwupload\"", a);
        Assert.Contains("-c:v h264_vaapi -qp 20", a);
        Assert.DoesNotContain("-pix_fmt", a);
    }

    [Fact]
    public void FillerConvert_Gpu_KeepsTheNoUpscaleRule_AndTheFilterOrder()
    {
        // Small source: never scaled up, whatever the profile or encoder.
        foreach (var hw in new[] { HardwareAccelMode.Nvenc, HardwareAccelMode.Qsv, HardwareAccelMode.Vaapi })
        {
            foreach (var profile in new[] { "UniversalMp4", "Fs42CrtSd", "NostalgexHd720", "NostalgexHd1080", "DirectEmby" })
            {
                var small = Probe("/filler/ad.avi", 320, 240);
                Assert.DoesNotContain("scale=", Convert(small, Hw(hw), profile));
            }
        }
        // Oversized source is scaled down to the cap, interlaced is deinterlaced first, the GPU upload is last.
        var big = Probe("/filler/ad.mp4", 1920, 1080, interlaced: true);
        var a = Convert(big, Hw(HardwareAccelMode.Vaapi), "Fs42CrtSd");
        var vf = Regex.Match(a, "-vf \"(?<f>[^\"]+)\"").Groups["f"].Value;
        Assert.StartsWith("yadif=0,scale=", vf);
        Assert.EndsWith(",setsar=1,format=nv12,hwupload", vf);
        var m = Regex.Match(vf, @"scale=(\d+):(\d+)");
        Assert.True(int.Parse(m.Groups[1].Value) <= 720 && int.Parse(m.Groups[2].Value) <= 480, vf);
    }

    [Fact]
    public void FillerConvert_Remux_NeverUsesTheGpu()
    {
        var p = Probe("/filler/ad.mkv");
        p.VideoCodec = "h264";
        p.AudioCodec = "aac";
        var prof = FillerCompatProfiles.UniversalMp4();
        var audit = FillerFormatAuditor.Audit(p, prof);
        Assert.Equal(FillerAuditStatus.NeedsRemux, audit.Status);
        var a = FillerFormatAuditor.BuildConvertArguments(p, audit, prof, "/filler/ad.wbrb-tmp.mp4", Hw(HardwareAccelMode.Nvenc));
        Assert.Contains("-c copy -movflags +faststart", a);
        Assert.DoesNotContain("nvenc", a);
        Assert.DoesNotContain("hwaccel", a);
        Assert.DoesNotContain("-init_hw_device", a);
        Assert.DoesNotContain("-vaapi_device", FillerFormatAuditor.BuildConvertArguments(p, audit, prof, "/x.mp4", Hw(HardwareAccelMode.Vaapi)));
    }

    [Fact]
    public void FillerConvert_GpuProbeOrder_IsNvencThenQsvThenVaapiThenSoftware()
    {
        HardwareAccelCapabilities Caps(bool nv, bool qsv, bool va) => new HardwareAccelCapabilities
        {
            HasNvencEncoder = true, HasQsvEncoder = true, HasVaapiEncoder = true,
            HasNvidiaDevice = nv, HasVaapiDevice = qsv || va
        };
        Assert.Equal(HardwareAccelMode.Nvenc, HardwareAccelPlanner.Resolve(HardwareAccelMode.Auto, Caps(true, true, true)).EffectiveMode);
        var noNv = HardwareAccelPlanner.Resolve(HardwareAccelMode.Auto, Caps(false, true, true));
        Assert.Equal(HardwareAccelMode.Qsv, noNv.EffectiveMode);
        Assert.Contains("h264_qsv", Convert(Probe(), noNv));
        var onlyVaapi = HardwareAccelPlanner.Resolve(HardwareAccelMode.Auto, new HardwareAccelCapabilities { HasVaapiEncoder = true, HasVaapiDevice = true });
        Assert.Equal(HardwareAccelMode.Vaapi, onlyVaapi.EffectiveMode);
        // Paul's TrueNAS box: only the BMC graphics chip, no GPU.
        var none = HardwareAccelPlanner.Resolve(HardwareAccelMode.Auto, new HardwareAccelCapabilities());
        Assert.Equal(HardwareAccelMode.Software, none.EffectiveMode);
        Assert.Contains("libx264", Convert(Probe(), none));
        Assert.DoesNotContain("h264_", Convert(Probe(), none));
    }

    [Fact]
    public void FillerConverter_ChecksTheSettingAndRetriesWithLibx264_InTheSource()
    {
        var c = Repo("src", "RightBack.Emby", "Encoding", "EmbyFillerConverter.cs");
        Assert.Contains("_config.FillerConvertUseHardwareAccel", c);
        Assert.Contains("HardwareAccelProbe.Shared.Resolve(ffmpeg, _config.LiveTvHardwareAccelMode, _config.LiveTvVaapiDevicePath)", c);
        Assert.Contains("retrying with libx264", c);
        Assert.Contains("BuildConvertArguments(probe, audit, profile, paths.TempPath, null, loudness)", c);
    }

    // ---------------------------------------------------------------- config, UI, version

    [Fact]
    public void PluginConfiguration_HasTheFourNewOptions_WithTheRightDefaults()
    {
        var cfg = Repo("src", "RightBack.Emby", "PluginConfiguration.cs");
        Assert.Contains("public string HdCrtResolutionMode", cfg);
        Assert.Contains("HdCrtProfile.ModeAuto1080i", cfg);
        Assert.Contains("public bool HdCrtAvoidUpscalingSd { get; set; } = false;", cfg);
        Assert.Contains("public bool LiveTvEnableHardwareDecode { get; set; } = true;", cfg);
        Assert.Contains("public bool FillerConvertUseHardwareAccel { get; set; } = true;", cfg);
        Assert.Contains("HdCrtProfile.ParseMode(value)", cfg); // junk values normalise to 1080i
    }

    [Fact]
    public void ConfigPage_ShowsAndSavesTheFourNewOptions()
    {
        var html = Repo("src", "RightBack.Emby", "Configuration", "configPage.html");
        var js = Repo("src", "RightBack.Emby", "Configuration", "configPage.js");
        foreach (var id in new[] { "selHdCrtResolutionMode", "chkHdCrtAvoidUpscalingSd", "chkLiveTvEnableHardwareDecode", "chkFillerConvertUseHardwareAccel" })
        {
            Assert.Contains("id=\"" + id + "\"", html);
            Assert.Contains("#" + id, js);
        }
        foreach (var prop in new[] { "HdCrtResolutionMode", "HdCrtAvoidUpscalingSd", "LiveTvEnableHardwareDecode", "FillerConvertUseHardwareAccel" })
        {
            Assert.Contains("config." + prop + " =", js);
        }
        Assert.Contains("value=\"1080i\"", html);
        Assert.Contains("value=\"720p\"", html);
        Assert.Contains("value=\"480p\"", html);
    }

    [Fact]
    public void VersionAndDocs_MatchTheRelease()
    {
        Assert.Equal(new Version(1, 15, 10, 0), typeof(HdCrtProfile).Assembly.GetName().Version);
        var emby = Repo("src", "RightBack.Emby", "RightBack.Emby.csproj");
        Assert.Contains("<Version>1.15.10</Version>", emby);
        Assert.Contains("<AssemblyVersion>1.15.10.0</AssemblyVersion>", emby);
        var meta = Repo("meta", "emby-catalog-entry.json");
        Assert.Contains("\"version\": \"1.15.10.0\"", meta);
        Assert.Contains("hd-crt", meta);
        var readme = Repo("README.md");
        Assert.Contains("HdCrtResolutionMode", readme);
        Assert.Contains("LiveTvEnableHardwareDecode", readme);
        Assert.Contains("FillerConvertUseHardwareAccel", readme);
        var log = Repo("CHANGELOG.md");
        Assert.Contains("## 1.7.0", log);
        Assert.Contains("HdCrtAvoidUpscalingSd", log);
    }
}
