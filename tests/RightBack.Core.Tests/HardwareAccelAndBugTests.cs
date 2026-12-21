using System;
using System.IO;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests
{
    public class HardwareAccelAndBugTests
    {
        private const string TrueNasFfmpegEncodersOutput = @"
Encoders:
 V..... = Video
 A..... = Audio
 V....D libx264              libx264 H.264 / AVC / MPEG-4 AVC / MPEG-4 part 10 (codec h264)
 V....D h264_nvenc           NVIDIA NVENC H.264 encoder (codec h264)
 V..... h264_qsv             H.264 / AVC / MPEG-4 AVC / MPEG-4 part 10 (Intel Quick Sync Video acceleration) (codec h264)
 V....D h264_vaapi           H.264/AVC (VAAPI) (codec h264)
 A....D aac                  AAC (Advanced Audio Coding)
";

        [Theory]
        [InlineData(null, HardwareAccelMode.Auto)]
        [InlineData("", HardwareAccelMode.Auto)]
        [InlineData("auto", HardwareAccelMode.Auto)]
        [InlineData("unknown-xyz", HardwareAccelMode.Auto)]
        [InlineData("Software", HardwareAccelMode.Software)]
        [InlineData("sw", HardwareAccelMode.Software)]
        [InlineData("cpu", HardwareAccelMode.Software)]
        [InlineData("libx264", HardwareAccelMode.Software)]
        [InlineData("vaapi", HardwareAccelMode.Vaapi)]
        [InlineData("NVENC", HardwareAccelMode.Nvenc)]
        [InlineData("cuda", HardwareAccelMode.Nvenc)]
        [InlineData("qsv", HardwareAccelMode.Qsv)]
        [InlineData("quicksync", HardwareAccelMode.Qsv)]
        public void ParseMode_HandlesAliasesAndDefaultsToAuto(string input, HardwareAccelMode expected)
        {
            Assert.Equal(expected, HardwareAccelPlanner.ParseMode(input));
        }

        [Fact]
        public void ParseFfmpegEncoders_DetectsEmbyFfmpeg51HardwareEncoders()
        {
            var found = HardwareAccelPlanner.ParseFfmpegEncoders(TrueNasFfmpegEncodersOutput);
            Assert.Equal(new[] { "h264_nvenc", "h264_qsv", "h264_vaapi" }, found);
            Assert.Empty(HardwareAccelPlanner.ParseFfmpegEncoders(""));
            Assert.Empty(HardwareAccelPlanner.ParseFfmpegEncoders("V....D libx264 H.264"));
        }

        [Fact]
        public void Resolve_Auto_TrueNasMatroxBmcNoRenderNode_FallsBackCleanlyToSoftware()
        {
            // Mirrors Paul's TrueNAS ix-emby-emby-1: ffmpeg has all 3 HW encoders, but no /dev/dri/renderD128 and no NVIDIA GPU.
            var probe = new HardwareAccelProbe(
                fileExists: _ => false,
                runFfmpegEncoders: _ => TrueNasFfmpegEncodersOutput,
                checkNvidiaSmi: () => false);

            var resolved = probe.Resolve("/bin/ffmpeg", "Auto", "/dev/dri/renderD128");
            Assert.Equal(HardwareAccelMode.Auto, resolved.ConfiguredMode);
            Assert.Equal(HardwareAccelMode.Software, resolved.EffectiveMode);
            Assert.False(resolved.FellBackToSoftware);
            Assert.Contains("Software", resolved.Reason);
        }

        [Fact]
        public void Resolve_Auto_PriorityOrder_NvencThenQsvThenVaapiThenSoftware()
        {
            // All present -> NVENC wins
            var allCaps = new HardwareAccelCapabilities
            {
                HasNvencEncoder = true, HasNvidiaDevice = true,
                HasQsvEncoder = true, HasVaapiEncoder = true, HasVaapiDevice = true
            };
            Assert.Equal(HardwareAccelMode.Nvenc, HardwareAccelPlanner.Resolve(HardwareAccelMode.Auto, allCaps).EffectiveMode);

            // No NVIDIA -> QSV wins
            allCaps.HasNvidiaDevice = false;
            Assert.Equal(HardwareAccelMode.Qsv, HardwareAccelPlanner.Resolve(HardwareAccelMode.Auto, allCaps).EffectiveMode);

            // No QSV encoder -> VAAPI wins
            allCaps.HasQsvEncoder = false;
            Assert.Equal(HardwareAccelMode.Vaapi, HardwareAccelPlanner.Resolve(HardwareAccelMode.Auto, allCaps).EffectiveMode);

            // No VAAPI device -> Software wins
            allCaps.HasVaapiDevice = false;
            Assert.Equal(HardwareAccelMode.Software, HardwareAccelPlanner.Resolve(HardwareAccelMode.Auto, allCaps).EffectiveMode);
        }

        [Theory]
        [InlineData(HardwareAccelMode.Vaapi)]
        [InlineData(HardwareAccelMode.Nvenc)]
        [InlineData(HardwareAccelMode.Qsv)]
        public void Resolve_ForcedModeUnavailable_GracefullyFallsBackToSoftware(HardwareAccelMode forced)
        {
            var caps = new HardwareAccelCapabilities
            {
                HasNvencEncoder = true, HasQsvEncoder = true, HasVaapiEncoder = true,
                HasNvidiaDevice = false, HasVaapiDevice = false,
                VaapiDevicePath = "/dev/dri/renderD128"
            };
            var resolved = HardwareAccelPlanner.Resolve(forced, caps);
            Assert.Equal(forced, resolved.ConfiguredMode);
            Assert.Equal(HardwareAccelMode.Software, resolved.EffectiveMode);
            Assert.True(resolved.FellBackToSoftware);
            Assert.Contains("fell back to Software", resolved.Reason, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Resolve_SoftwareMode_AlwaysUsesSoftwareEvenWhenGpuPresent()
        {
            var caps = new HardwareAccelCapabilities
            {
                HasNvencEncoder = true, HasNvidiaDevice = true,
                HasQsvEncoder = true, HasVaapiEncoder = true, HasVaapiDevice = true
            };
            var resolved = HardwareAccelPlanner.Resolve(HardwareAccelMode.Software, caps);
            Assert.Equal(HardwareAccelMode.Software, resolved.EffectiveMode);
            Assert.False(resolved.FellBackToSoftware);
        }

        [Fact]
        public void HardwareAccelProbe_CachesResultUntilForceRefreshOrExpiry()
        {
            int calls = 0;
            var now = new DateTime(2026, 12, 20, 22, 0, 0, DateTimeKind.Utc);
            var probe = new HardwareAccelProbe(
                fileExists: p => p == "/dev/dri/renderD128",
                runFfmpegEncoders: _ => { calls++; return TrueNasFfmpegEncodersOutput; },
                checkNvidiaSmi: () => false,
                clock: () => now,
                cacheTtl: TimeSpan.FromMinutes(5));

            var c1 = probe.Probe("/bin/ffmpeg", "/dev/dri/renderD128");
            var c2 = probe.Probe("/bin/ffmpeg", "/dev/dri/renderD128");
            Assert.Equal(1, calls);
            Assert.True(c1.HasVaapiDevice);
            Assert.Same(c1, c2);

            probe.Probe("/bin/ffmpeg", "/dev/dri/renderD128", forceRefresh: true);
            Assert.Equal(2, calls);

            now = now.AddMinutes(6);
            probe.Probe("/bin/ffmpeg", "/dev/dri/renderD128");
            Assert.Equal(3, calls);
        }

        [Fact]
        public void BuildSegmentArguments_SoftwareWithoutBug_MatchesBackwardsCompatibleOverload()
        {
            var legacy = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 12.5, 600, 120, LiveTvStreamProfile.Default);
            var modern = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 12.5, 600, 120, LiveTvStreamProfile.Default, HardwareAccelResolution.SoftwareDefault);
            Assert.Equal(legacy, modern);

            var legacyCrt = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 600, 0, LiveTvStreamProfile.CrtNtsc);
            var modernCrt = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 600, 0, LiveTvStreamProfile.CrtNtsc, HardwareAccelResolution.SoftwareDefault);
            Assert.Equal(legacyCrt, modernCrt);
        }

        [Fact]
        public void BuildSegmentArguments_VaapiNvencQsv_DefaultAndCrt_PreserveCrtAndHlsFlags()
        {
            var vaapi = new HardwareAccelResolution { EffectiveMode = HardwareAccelMode.Vaapi, VaapiDevicePath = "/dev/dri/renderD129" };
            var vaapiDefault = LiveTvFfmpegArgs.BuildSegmentArguments("/media/a.mkv", 0, 300, 0, LiveTvStreamProfile.Default, vaapi);
            Assert.Contains("-vaapi_device \"/dev/dri/renderD129\"", vaapiDefault);
            Assert.Contains("-vf \"format=nv12,hwupload\"", vaapiDefault);
            Assert.Contains("-c:v h264_vaapi", vaapiDefault);
            Assert.Contains("-force_key_frames \"expr:gte(t,n_forced*1)\"", vaapiDefault);

            var vaapiCrt = LiveTvFfmpegArgs.BuildSegmentArguments("/media/a.mkv", 0, 300, 0, LiveTvStreamProfile.CrtNtsc, vaapi);
            Assert.Contains(LiveTvFfmpegArgs.CrtVideoFilter + ",format=nv12,hwupload", vaapiCrt);
            Assert.Contains("-c:v h264_vaapi -profile:v main -level 31", vaapiCrt);
            Assert.Contains("-b:v 2500k -maxrate 3000k -bufsize 6000k", vaapiCrt);

            var nvenc = new HardwareAccelResolution { EffectiveMode = HardwareAccelMode.Nvenc };
            var nvencDefault = LiveTvFfmpegArgs.BuildSegmentArguments("/media/a.mkv", 0, 300, 0, LiveTvStreamProfile.Default, nvenc);
            Assert.Contains("-c:v h264_nvenc -preset p1 -tune ll", nvencDefault);
            Assert.Contains("-pix_fmt yuv420p", nvencDefault);

            var nvencCrt = LiveTvFfmpegArgs.BuildSegmentArguments("/media/a.mkv", 0, 300, 0, LiveTvStreamProfile.CrtNtsc, nvenc);
            Assert.Contains(LiveTvFfmpegArgs.CrtVideoFilter, nvencCrt);
            Assert.Contains("-c:v h264_nvenc -profile:v main -level 3.1", nvencCrt);

            var qsv = new HardwareAccelResolution { EffectiveMode = HardwareAccelMode.Qsv, VaapiDevicePath = "/dev/dri/renderD128" };
            var qsvCrt = LiveTvFfmpegArgs.BuildSegmentArguments("/media/a.mkv", 0, 300, 0, LiveTvStreamProfile.CrtNtsc, qsv);
            Assert.Contains("-init_hw_device vaapi=va:\"/dev/dri/renderD128\" -init_hw_device qsv=hw@va -filter_hw_device hw", qsvCrt);
            Assert.Contains(LiveTvFfmpegArgs.CrtVideoFilter + ",format=nv12,hwupload=extra_hw_frames=64", qsvCrt);
            Assert.Contains("-c:v h264_qsv -profile:v main -level 3.1", qsvCrt);

            // HLS muxer keeps +program_date_time and +independent_segments
            var hls = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/live.m3u8", "/tmp/seg_%05d.ts");
            Assert.Contains("+program_date_time", hls);
            Assert.Contains("+independent_segments", hls);
        }

        [Fact]
        public void ChannelBugConfig_ClampsValuesAndNormalizesCorner()
        {
            var bug = new ChannelBugConfig
            {
                Enabled = true,
                ImagePath = "/fieldstation42/bugs/mtv.png",
                Corner = "top-left",
                Opacity = 5.0,
                WidthPercent = 99,
                MarginPx = 500,
                HideAfterSeconds = -10
            };
            Assert.Equal("TopLeft", bug.Corner);
            Assert.Equal(1.0, bug.Opacity);
            Assert.Equal(25, bug.WidthPercent);
            Assert.Equal(120, bug.MarginPx);
            Assert.Equal(0, bug.HideAfterSeconds);
            Assert.True(bug.HideDuringBreaks);
            Assert.True(bug.IsActive);

            bug.Opacity = 0.01;
            bug.WidthPercent = 1;
            bug.MarginPx = -5;
            Assert.Equal(0.1, bug.Opacity);
            Assert.Equal(3, bug.WidthPercent);
            Assert.Equal(0, bug.MarginPx);
        }

        [Theory]
        [InlineData("TopLeft", 20, "x=20:y=20")]
        [InlineData("TopRight", 24, "x=W-w-24:y=24")]
        [InlineData("BottomLeft", 16, "x=16:y=H-h-16")]
        [InlineData("BottomRight", 30, "x=W-w-30:y=H-h-30")]
        public void ChannelBugFilterBuilder_AllFourCorners(string corner, int margin, string expected)
        {
            Assert.Equal(expected, ChannelBugFilterBuilder.GetOverlayCoordinates(corner, margin));
        }

        [Fact]
        public void ChannelBugFilterBuilder_ShouldApply_RespectsEnabledPathBreaksAndFileExists()
        {
            var bug = new ChannelBugConfig { Enabled = true, ImagePath = "/bugs/nick.png", HideDuringBreaks = true };
            Assert.True(ChannelBugFilterBuilder.ShouldApply(bug, SegmentKind.Content, _ => true));
            Assert.False(ChannelBugFilterBuilder.ShouldApply(bug, SegmentKind.Filler, _ => true));
            Assert.False(ChannelBugFilterBuilder.ShouldApply(bug, SegmentKind.Content, _ => false)); // missing file safe skip

            bug.HideDuringBreaks = false;
            Assert.True(ChannelBugFilterBuilder.ShouldApply(bug, SegmentKind.Filler, _ => true));

            bug.Enabled = false;
            Assert.False(ChannelBugFilterBuilder.ShouldApply(bug, SegmentKind.Content, _ => true));

            Assert.False(ChannelBugFilterBuilder.ShouldApply(null, SegmentKind.Content, _ => true));
            Assert.False(ChannelBugFilterBuilder.ShouldApply(new ChannelBugConfig { Enabled = true, ImagePath = "  " }, SegmentKind.Content, _ => true));
        }

        [Fact]
        public void ChannelBugFilterBuilder_BuildsDefaultCrtHideAfterAndHwUploadFilters()
        {
            var bug = new ChannelBugConfig
            {
                Enabled = true,
                ImagePath = "/bugs/mtv.png",
                Corner = "TopRight",
                Opacity = 0.65,
                WidthPercent = 12,
                MarginPx = 20,
                HideAfterSeconds = 30
            };

            var hd = ChannelBugFilterBuilder.BuildFilterComplex(bug, LiveTvStreamProfile.Default, HardwareAccelMode.Software);
            Assert.Contains("colorchannelmixer=aa=0.65", hd);
            Assert.Contains("scale2ref=w=trunc(main_w*12/100/2)*2:h=-2", hd);
            Assert.Contains("overlay=x=W-w-20:y=20:format=auto:eof_action=repeat:enable='lt(t,30)'[vout]", hd);

            var crtVaapi = ChannelBugFilterBuilder.BuildFilterComplex(bug, LiveTvStreamProfile.CrtNtsc, HardwareAccelMode.Vaapi);
            Assert.Contains("[0:v]" + LiveTvFfmpegArgs.CrtVideoFilter + "[base];", crtVaapi);
            Assert.Contains("scale=w=86:h=-2[bug];", crtVaapi); // 720 * 12 / 100 = 86.4 -> 86
            Assert.Contains(":enable='lt(t,30)',format=nv12,hwupload[vout]", crtVaapi);

            // HideAfterSeconds = 0 omits enable=
            bug.HideAfterSeconds = 0;
            var alwaysOn = ChannelBugFilterBuilder.BuildFilterComplex(bug, LiveTvStreamProfile.Default, HardwareAccelMode.Software);
            Assert.DoesNotContain("enable=", alwaysOn);
        }

        [Fact]
        public void BuildSegmentArguments_WithBug_AddsSecondInputAndSkipsOnFillerOrMissingFile()
        {
            var bug = new ChannelBugConfig
            {
                Enabled = true,
                ImagePath = "/bugs/mtv.png",
                Corner = "BottomRight",
                Opacity = 0.7,
                HideDuringBreaks = true
            };

            var onShow = LiveTvFfmpegArgs.BuildSegmentArguments(
                "/media/ep1.mkv", 0, 1200, 0, LiveTvStreamProfile.Default,
                HardwareAccelResolution.SoftwareDefault, bug, SegmentKind.Content, p => p == "/bugs/mtv.png");
            Assert.Contains("-i \"/media/ep1.mkv\" -i \"/bugs/mtv.png\"", onShow);
            Assert.Contains("-filter_complex \"", onShow);
            Assert.Contains("-map \"[vout]\" -map 0:a:0?", onShow);

            // Commercial / bumper / ident (SegmentKind.Filler) skips bug
            var onBreak = LiveTvFfmpegArgs.BuildSegmentArguments(
                "/filler/ad.mp4", 0, 30, 1200, LiveTvStreamProfile.Default,
                HardwareAccelResolution.SoftwareDefault, bug, SegmentKind.Filler, p => p == "/bugs/mtv.png");
            Assert.DoesNotContain("/bugs/mtv.png", onBreak);
            Assert.DoesNotContain("-filter_complex", onBreak);

            // Missing bug file skips bug cleanly
            var missingFile = LiveTvFfmpegArgs.BuildSegmentArguments(
                "/media/ep1.mkv", 0, 1200, 0, LiveTvStreamProfile.Default,
                HardwareAccelResolution.SoftwareDefault, bug, SegmentKind.Content, _ => false);
            Assert.DoesNotContain("/bugs/mtv.png", missingFile);
            Assert.DoesNotContain("-filter_complex", missingFile);
        }

        [Fact]
        public void VirtualChannelDefinition_BackwardsCompatibleWithV13JsonAndRoundTripsBug()
        {
            // v1.3.x JSON without "bug"
            const string v13Json = "[{\"id\":\"mtv\",\"number\":\"53\",\"name\":\"MTV\",\"contentType\":\"Episode\",\"enableBumpers\":true,\"enableIdents\":true}]";
            var parsed = VirtualChannelStore.Parse(v13Json);
            Assert.Single(parsed);
            Assert.Null(parsed[0].Bug);
            Assert.False(parsed[0].HasBug);

            // Partial bug JSON gets clean defaults (BottomRight, 0.7, 10%, 24px, hideDuringBreaks=true)
            const string partialBugJson = "[{\"id\":\"mtv\",\"number\":\"53\",\"name\":\"MTV\",\"bug\":{\"enabled\":true,\"imagePath\":\"/bugs/mtv.png\"}}]";
            var withBug = VirtualChannelStore.Parse(partialBugJson);
            Assert.Single(withBug);
            Assert.True(withBug[0].HasBug);
            Assert.Equal("BottomRight", withBug[0].Bug.Corner);
            Assert.Equal(0.7, withBug[0].Bug.Opacity);
            Assert.Equal(10, withBug[0].Bug.WidthPercent);
            Assert.Equal(24, withBug[0].Bug.MarginPx);
            Assert.True(withBug[0].Bug.HideDuringBreaks);

            // Round-trip
            var roundTripped = VirtualChannelStore.Parse(VirtualChannelStore.ToJson(withBug));
            Assert.True(roundTripped[0].HasBug);
            Assert.Equal("/bugs/mtv.png", roundTripped[0].Bug.ImagePath);
        }

        [Fact]
        public void V14_UiAndApiContractsMatch()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
            {
                dir = dir.Parent;
            }
            Assert.NotNull(dir);
            string Read(string rel) => File.ReadAllText(Path.Combine(dir!.FullName, rel.Replace('/', Path.DirectorySeparatorChar)));

            var html = Read("src/RightBack.Emby/Configuration/configPage.html");
            var js = Read("src/RightBack.Emby/Configuration/configPage.js");
            var cfg = Read("src/RightBack.Emby/PluginConfiguration.cs");
            var liveTvSvc = Read("src/RightBack.Emby/Api/LiveTvService.cs");
            var combinedSvc = Read("src/RightBack.Emby/Api/CombinedLiveTvService.cs");

            Assert.Contains("id=\"selLiveTvHardwareAccelMode\"", html);
            Assert.Contains("id=\"txtLiveTvVaapiDevicePath\"", html);
            Assert.Contains("id=\"lblLiveTvHardwareAccelStatus\"", html);
            Assert.Contains("RightBack/LiveTv/HardwareAccel", js);
            Assert.Contains("[Route(\"/RightBack/LiveTv/HardwareAccel\", \"GET\"", liveTvSvc);
            Assert.Contains("public string LiveTvHardwareAccelMode", cfg);
            Assert.Contains("public string LiveTvVaapiDevicePath", cfg);
            Assert.Contains("public bool HasBug { get; set; }", liveTvSvc);
            Assert.Contains("public bool HasBug { get; set; }", combinedSvc);
            Assert.Contains("wbrbChBugEnabled", js);
            Assert.Contains("wbrbChBugImagePath", js);
            Assert.Contains("wbrbChBugCorner", js);
            Assert.Contains("wbrbChBugOpacity", js);
            Assert.Contains("wbrbChBugHideAfter", js);
            Assert.Contains("wbrbChBugHideDuringBreaks", js);
        }
    }
}
