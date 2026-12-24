using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Weather;

namespace RightBack.Core.Tests;

/// <summary>v1.13.0: opt-in broadcast overlays and GPU overlay filter graphs.</summary>
public class GpuLiveTvOverlayTests
{
    private const string FiltersOutput = @"
Filters:
  T.. overlay           VV->V      Overlay a video source on top of the input.
  ... hwupload          V->V       Upload a normal frame to a hardware frame
  ... hwupload_cuda     V->V       Upload a system memory frame to a CUDA device.
  ... overlay_cuda      VV->V      Overlay one video on top of another using CUDA
  ... overlay_qsv       VV->V      Quick Sync Video overlay.
  ... overlay_vaapi     VV->V      Overlay one video on top of another
  ... overlay_vulkan    VV->V      Overlay a source on top of another
";

    private static HardwareAccelCapabilities GpuCaps() => new HardwareAccelCapabilities
    {
        HasNvencEncoder = true,
        HasNvidiaDevice = true,
        HasQsvEncoder = true,
        HasVaapiEncoder = true,
        HasVaapiDevice = true
    };

    private static GpuOverlayCapabilities OverlayCaps() =>
        GpuOverlayPlanner.FromFilterList(GpuOverlayPlanner.ParseFfmpegFilters(FiltersOutput), true);

    private static HardwareAccelResolution Hw(HardwareAccelMode mode) => new HardwareAccelResolution
    {
        ConfiguredMode = mode,
        EffectiveMode = mode,
        VaapiDevicePath = HardwareAccelPlanner.DefaultVaapiDevicePath
    };

    private static LiveTvOverlaySettings On(string backend = "Auto") => new LiveTvOverlaySettings
    {
        Enabled = true,
        EnableNowNextLowerThird = true,
        EnableWeatherTicker = true,
        EnableGpuOverlayCompositing = true,
        GpuBackend = backend
    };

    private static LiveTvOverlayLayer Layer(string role, int x, int y, double hide = 8) => new LiveTvOverlayLayer
    {
        ImagePath = "/tmp/" + role + ".png",
        X = x,
        Y = y,
        Width = 640,
        Height = 80,
        Opacity = 1,
        HideAfterSeconds = hide,
        Role = role
    };

    [Fact]
    public void OverlaySettings_DefaultOff_AndClampDurations()
    {
        var s = new LiveTvOverlaySettings();
        Assert.False(s.Enabled);
        Assert.False(s.EnableNowNextLowerThird);
        Assert.False(s.EnableWeatherTicker);
        Assert.False(s.EnableGpuOverlayCompositing);
        Assert.Equal("Auto", s.GpuBackend);
        Assert.False(s.HasBroadcastOverlays);
        Assert.Equal(8, s.NowNextSeconds);
        Assert.Equal(12, s.WeatherTickerSeconds);

        s.NowNextSeconds = 1;
        s.WeatherTickerSeconds = 99;
        Assert.Equal(3, s.NowNextSeconds);
        Assert.Equal(30, s.WeatherTickerSeconds);
        s.NowNextSeconds = 0;
        Assert.Equal(8, s.NowNextSeconds);
        Assert.Equal("Cuda", LiveTvOverlaySettings.NormalizeBackend("nvenc"));
        Assert.Equal("Vulkan", LiveTvOverlaySettings.NormalizeBackend("vk"));
        Assert.Equal("Auto", LiveTvOverlaySettings.NormalizeBackend("nope"));
    }

    [Fact]
    public void PluginConfiguration_OverlayDefaultsAreOff()
    {
        var cfg = File.ReadAllText(Repo("src", "RightBack.Emby", "PluginConfiguration.cs"));
        Assert.Contains("public bool EnableLiveTvBroadcastOverlays { get; set; } = false;", cfg);
        Assert.Contains("public bool EnableNowNextLowerThird { get; set; } = false;", cfg);
        Assert.Contains("public bool EnableWeatherTickerOverlay { get; set; } = false;", cfg);
        Assert.Contains("public bool EnableGpuOverlayCompositing { get; set; } = false;", cfg);
        Assert.Contains("LiveTvOverlayGpuBackend", cfg);
    }

    [Fact]
    public void ParseFfmpegFilters_FindsGpuOverlayFilters()
    {
        var found = GpuOverlayPlanner.ParseFfmpegFilters(FiltersOutput);
        Assert.Contains("overlay_vaapi", found);
        Assert.Contains("overlay_cuda", found);
        Assert.Contains("overlay_qsv", found);
        Assert.Contains("overlay_vulkan", found);
        Assert.Contains("hwupload_cuda", found);
        Assert.Empty(GpuOverlayPlanner.ParseFfmpegFilters(""));
    }

    [Theory]
    [InlineData(HardwareAccelMode.Vaapi, GpuOverlayBackend.Vaapi)]
    [InlineData(HardwareAccelMode.Nvenc, GpuOverlayBackend.Cuda)]
    [InlineData(HardwareAccelMode.Qsv, GpuOverlayBackend.Qsv)]
    [InlineData(HardwareAccelMode.Software, GpuOverlayBackend.Vulkan)]
    public void Resolve_Auto_PicksBackendForEncoder(HardwareAccelMode encoder, GpuOverlayBackend expected)
    {
        var resolved = GpuOverlayPlanner.Resolve(On(), Hw(encoder), GpuCaps(), OverlayCaps());
        Assert.Equal(expected, resolved.EffectiveBackend);
        Assert.False(resolved.UsedSoftwareFallback);
    }

    [Fact]
    public void Resolve_GpuCompositingOff_StaysOnCpuOverlay()
    {
        var settings = On();
        settings.EnableGpuOverlayCompositing = false;
        var resolved = GpuOverlayPlanner.Resolve(settings, Hw(HardwareAccelMode.Nvenc), GpuCaps(), OverlayCaps());
        Assert.Equal(GpuOverlayBackend.Software, resolved.EffectiveBackend);
        Assert.False(resolved.UsedSoftwareFallback);
    }

    [Fact]
    public void Resolve_MissingCudaFilter_FallsBackToSoftware()
    {
        var caps = OverlayCaps();
        caps.HasOverlayCuda = false;
        var resolved = GpuOverlayPlanner.Resolve(On("Cuda"), Hw(HardwareAccelMode.Nvenc), GpuCaps(), caps);
        Assert.Equal(GpuOverlayBackend.Software, resolved.EffectiveBackend);
        Assert.True(resolved.UsedSoftwareFallback);
        Assert.Contains("overlay_cuda", resolved.Reason);
    }

    [Fact]
    public void Resolve_MissingVulkanDevice_FallsBackToSoftware()
    {
        var caps = OverlayCaps();
        caps.HasVulkanDevice = false;
        var resolved = GpuOverlayPlanner.Resolve(On("Vulkan"), Hw(HardwareAccelMode.Software), GpuCaps(), caps);
        Assert.Equal(GpuOverlayBackend.Software, resolved.EffectiveBackend);
        Assert.True(resolved.UsedSoftwareFallback);
    }

    [Fact]
    public void FilterGraph_Software_UsesCpuOverlay()
    {
        var graph = LiveTvOverlayFilterBuilder.BuildFilterComplex(
            new[] { Layer("l3", 0, 600), Layer("ticker", 0, 0) },
            LiveTvStreamProfile.Default,
            HardwareAccelMode.Software,
            GpuOverlayBackend.Software);
        Assert.Contains("overlay=x=0:y=600", graph);
        Assert.Contains("overlay=x=0:y=0", graph);
        Assert.DoesNotContain("overlay_vaapi", graph);
        Assert.DoesNotContain("overlay_cuda", graph);
        Assert.DoesNotContain("setsar=1", graph);
        Assert.DoesNotContain("scanline", graph, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[mixed]null[vout]", graph);
        Assert.EndsWith("[vout]", graph);
    }

    [Fact]
    public void FilterGraph_Vaapi_UploadsAndUsesOverlayVaapi()
    {
        var graph = LiveTvOverlayFilterBuilder.BuildFilterComplex(
            new[] { Layer("l3", 0, 400, 0) },
            LiveTvStreamProfile.CrtNtsc,
            HardwareAccelMode.Vaapi,
            GpuOverlayBackend.Vaapi);
        Assert.Contains("overlay_vaapi=x=0:y=400", graph);
        Assert.Contains("alpha=1", graph);
        Assert.Contains("yuva420p", graph);
        Assert.Contains("hwupload", graph);
        Assert.Contains(LiveTvFfmpegArgs.CrtVideoFilter, graph);
        Assert.DoesNotContain("hwdownload", graph);
        Assert.DoesNotContain("eof_action", graph);
        Assert.Contains("init_hw_device vaapi", GpuOverlayPlanner.BuildDeviceArguments(GpuOverlayBackend.Vaapi, Hw(HardwareAccelMode.Software)));
    }

    [Fact]
    public void FilterGraph_Cuda_UsesHwuploadCudaAndOverlayCuda()
    {
        var graph = LiveTvOverlayFilterBuilder.BuildFilterComplex(
            new[] { Layer("l3", 24, 560, 0) },
            LiveTvStreamProfile.Default,
            HardwareAccelMode.Nvenc,
            GpuOverlayBackend.Cuda);
        Assert.Contains("hwupload_cuda", graph);
        Assert.Contains("overlay_cuda=x=24:y=560", graph);
        Assert.Contains("yuva420p", graph);
        Assert.DoesNotContain("hwdownload", graph);
        Assert.Contains("init_hw_device cuda=cu:0", GpuOverlayPlanner.BuildDeviceArguments(GpuOverlayBackend.Cuda, Hw(HardwareAccelMode.Nvenc)));
    }

    [Fact]
    public void FilterGraph_Qsv_UsesOverlayQsv()
    {
        var graph = LiveTvOverlayFilterBuilder.BuildFilterComplex(
            new[] { Layer("ticker", 0, 0, 0) },
            LiveTvStreamProfile.HdCrt,
            HardwareAccelMode.Qsv,
            GpuOverlayBackend.Qsv,
            new HdCrtSettings { Mode = HdCrtResolutionMode.P720p });
        Assert.Contains("overlay_qsv=x=0:y=0", graph);
        Assert.Contains("alpha=255", graph);
        Assert.Contains("hwupload=extra_hw_frames=64", graph);
        Assert.Contains("rgb32", graph);
    }

    [Fact]
    public void FilterGraph_Vulkan_DownloadsForTheEncoder()
    {
        var graph = LiveTvOverlayFilterBuilder.BuildFilterComplex(
            new[] { Layer("l3", 0, 600, 0) },
            LiveTvStreamProfile.Default,
            HardwareAccelMode.Software,
            GpuOverlayBackend.Vulkan);
        Assert.Contains("overlay_vulkan=x=0:y=600", graph);
        Assert.Contains("format=rgba,hwupload", graph);
        Assert.Contains("hwdownload", graph);
        Assert.Contains("format=yuv420p", graph);
        Assert.Contains("init_hw_device vulkan=vk", GpuOverlayPlanner.BuildDeviceArguments(GpuOverlayBackend.Vulkan, Hw(HardwareAccelMode.Software)));
    }

    [Fact]
    public void BuildSegmentArguments_DefaultOff_UnchangedWithoutOverlayRequest()
    {
        var plain = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 600, 0);
        var withNull = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 600, 0, LiveTvStreamProfile.Default, null, null, SegmentKind.Content, null, null, null, null, null, null, null);
        Assert.Equal(plain, withNull);
        Assert.DoesNotContain("overlay_cuda", plain);
        Assert.DoesNotContain("-loop 1", plain);
    }

    [Fact]
    public void BuildSegmentArguments_RichOverlays_AddsLoopInputsAndGpuGraph()
    {
        var req = new LiveTvOverlayComposeRequest
        {
            Overlay = new GpuOverlayResolution { EffectiveBackend = GpuOverlayBackend.Cuda },
            Layers = { Layer("l3", 0, 600), Layer("ticker", 0, 0) }
        };
        var args = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 60, 0, LiveTvStreamProfile.Default, Hw(HardwareAccelMode.Nvenc), null, SegmentKind.Content, null, null, null, null, null, null, req);
        Assert.Contains("-loop 1", args);
        Assert.Contains("overlay_cuda", args);
        Assert.Contains("init_hw_device cuda=cu:0", args);
        Assert.Contains("-map \"[vout]\"", args);
        Assert.DoesNotContain("scanline", args, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BroadcastPlanner_ShowsNowNextOnIntroAndReturnFromBreak()
    {
        var settings = On();
        settings.EnableGpuOverlayCompositing = false;
        var show = new BroadcastSegment { Kind = SegmentKind.Content, Title = "Night Court", ItemId = "a", ChannelStartOffsetSeconds = 0, DurationSeconds = 600, StartOffsetSeconds = 0 };
        var ad = new BroadcastSegment { Kind = SegmentKind.Filler, Title = "Ad", ItemId = "ad", DurationSeconds = 30 };
        var back = new BroadcastSegment { Kind = SegmentKind.Content, Title = "Night Court", ItemId = "a", ChannelStartOffsetSeconds = 400, DurationSeconds = 200, StartOffsetSeconds = 400 };
        var next = new BroadcastSegment { Kind = SegmentKind.Content, Title = "Cheers", ItemId = "b", DurationSeconds = 600 };
        var queue = new List<BroadcastSegment> { show, ad, back, next };

        var intro = BroadcastOverlayPlanner.Plan(settings, null, show, queue, 0, 0, 600, null);
        Assert.True(intro.ApplyNowNext);
        Assert.Equal("Night Court", intro.NowTitle);
        Assert.Equal("Cheers", intro.NextTitle);

        var mid = BroadcastOverlayPlanner.Plan(settings, null, show, queue, 0, 120, 480, null);
        Assert.False(mid.ApplyNowNext);

        var ret = BroadcastOverlayPlanner.Plan(settings, null, back, queue, 2, 400, 200, null);
        Assert.True(ret.ApplyNowNext);
    }

    [Fact]
    public void BroadcastPlanner_WeatherTicker_MarksAlerts()
    {
        var settings = On();
        var weather = new LocalWeatherSnapshot
        {
            LocationLabel = "Poughkeepsie, NY",
            CurrentTemperature = 28,
            TemperatureUnit = "F",
            ShortConditions = "Winter Storm Warning"
        };
        var show = new BroadcastSegment { Kind = SegmentKind.Content, Title = "Show", ItemId = "a", DurationSeconds = 100 };
        var plan = BroadcastOverlayPlanner.Plan(settings, null, show, new[] { show }, 0, 0, 100, weather);
        Assert.True(plan.ApplyWeatherTicker);
        Assert.True(plan.WeatherIsAlert);
        Assert.StartsWith("ALERT", plan.WeatherText);
    }

    [Fact]
    public void Renderer_WritesPngWithoutScanlines()
    {
        var png = LiveTvOverlayRenderer.RenderNowNextPng("Night Court", "Cheers", 1280, 720);
        Assert.True(png.Length > 32);
        Assert.Equal(0x89, png[0]);
        int w, h;
        Assert.True(PngCodec.TryReadIhdr(png, out w, out h));
        Assert.Equal(1280, w);
        Assert.Equal(LiveTvOverlayLayout.LowerThirdHeight(720), h);

        var ticker = LiveTvOverlayRenderer.RenderWeatherTickerPng("WEATHER  LOCAL  40 F", false, 720, 480);
        Assert.True(PngCodec.TryReadIhdr(ticker, out w, out h));
        Assert.Equal(720, w);
    }

    private static string Repo(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray());
    }

    [Fact]
    public void SettingsPage_HasOverlayControls()
    {
        var html = File.ReadAllText(Repo("src", "RightBack.Emby", "Configuration", "configPage.html"));
        var js = File.ReadAllText(Repo("src", "RightBack.Emby", "Configuration", "configPage.js"));
        foreach (var id in new[] { "chkEnableLiveTvBroadcastOverlays", "chkEnableNowNextLowerThird", "chkEnableWeatherTickerOverlay", "chkEnableGpuOverlayCompositing", "selLiveTvOverlayGpuBackend" })
        {
            Assert.Contains("id=\"" + id + "\"", html);
            Assert.Contains("#" + id, js);
        }
        Assert.Contains("scanlines", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FilterGraph_SoftwareDefault_ScalesToTheRealFrame()
    {
        var layer = Layer("l3", 0, 600);
        layer.Placement = "bottom";
        layer.MarginPx = 8;
        var graph = LiveTvOverlayFilterBuilder.BuildFilterComplex(
            new[] { layer },
            LiveTvStreamProfile.Default,
            HardwareAccelMode.Software,
            GpuOverlayBackend.Software);
        Assert.Contains("scale2ref=w=main_w:h=-2", graph);
        Assert.Contains("overlay=x=0:y=H-h-8", graph);
        Assert.DoesNotContain("scanline", graph, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Timeline_SplitsVaapiAndVulkan_WhenABannerHidesEarly()
    {
        var layers = new[] { Layer("l3", 0, 600, 8) };
        var vaapi = LiveTvOverlayTimeline.Build(60, layers, GpuOverlayBackend.Vaapi);
        Assert.Equal(2, vaapi.Count);
        Assert.Equal(8, vaapi[0].DurationSeconds);
        Assert.Single(vaapi[0].Layers);
        Assert.Equal(52, vaapi[1].DurationSeconds);
        Assert.Empty(vaapi[1].Layers);

        var vulkan = LiveTvOverlayTimeline.Build(60, layers, GpuOverlayBackend.Vulkan);
        Assert.Equal(2, vulkan.Count);

        var cuda = LiveTvOverlayTimeline.Build(60, layers, GpuOverlayBackend.Cuda);
        Assert.Single(cuda);
        Assert.Equal(8, cuda[0].Layers[0].HideAfterSeconds);

        Assert.False(LiveTvOverlayFilterBuilder.SupportsTimedOverlay(GpuOverlayBackend.Vaapi));
        Assert.False(LiveTvOverlayFilterBuilder.SupportsTimedOverlay(GpuOverlayBackend.Vulkan));
        Assert.True(LiveTvOverlayFilterBuilder.SupportsTimedOverlay(GpuOverlayBackend.Cuda));
    }

    [Fact]
    public void FrameProbe_ParsesCsvSize()
    {
        int w, h;
        Assert.True(LiveTvOverlayFrameProbe.TryParse("1920,1080\n", out w, out h));
        Assert.Equal(1920, w);
        Assert.Equal(1080, h);
        Assert.False(LiveTvOverlayFrameProbe.TryParse("nope", out w, out h));
    }

    [Fact]
    public void Composer_UnknownDefaultSize_FallsBackFromGpuOverlay()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-ovl-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = On();
            settings.EnableWeatherTicker = false;
            var show = new BroadcastSegment { Kind = SegmentKind.Content, Title = "Night Court", ItemId = "a", DurationSeconds = 60 };
            var gpu = new GpuOverlayResolution { RequestedBackend = GpuOverlayBackend.Vulkan, EffectiveBackend = GpuOverlayBackend.Vulkan };
            var req = LiveTvOverlayComposer.Compose(settings, gpu, null, show, new[] { show }, 0, 0, 60, LiveTvStreamProfile.Default, null, null, dir);
            Assert.NotNull(req);
            Assert.Equal(GpuOverlayBackend.Software, req.Backend);
            Assert.True(req.Overlay.UsedSoftwareFallback);

            var sized = LiveTvOverlayComposer.Compose(settings, gpu, null, show, new[] { show }, 0, 0, 60, LiveTvStreamProfile.Default, null, null, dir, null, 1920, 1080);
            Assert.Equal(GpuOverlayBackend.Vulkan, sized.Backend);
            Assert.Equal(1920, sized.Layers[0].Width);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void FilterGraph_HdCrt480p_StretchesBugHeight()
    {
        var bug = Layer("bug", 24, 400, 0);
        bug.Width = 72;
        bug.Height = 0;
        var graph = LiveTvOverlayFilterBuilder.BuildFilterComplex(
            new[] { bug },
            LiveTvStreamProfile.HdCrt,
            HardwareAccelMode.Software,
            GpuOverlayBackend.Software,
            new HdCrtSettings { Mode = HdCrtResolutionMode.P480p });
        Assert.Contains("scale=w=72:h=trunc(72*32/27*ih/iw/2)*2", graph);
    }

    [Fact]
    public void BuildSegmentArguments_RichOverlays_KeepsBurnedInSubtitles()
    {
        var req = new LiveTvOverlayComposeRequest
        {
            Overlay = new GpuOverlayResolution { EffectiveBackend = GpuOverlayBackend.Software },
            Layers = { Layer("l3", 0, 600, 0) }
        };
        var tracks = new LiveTvTrackOptions { BurnInSubtitles = true, SidecarSubtitlePath = "/media/show.srt" };
        var args = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 60, 0, LiveTvStreamProfile.Default, null, null, SegmentKind.Content, _ => true, null, null, tracks, null, null, req);
        Assert.Contains("subtitles=", args);
        Assert.Contains("overlay=", args);
    }

    [Fact]
    public void Composer_ReadsWebpBugSize()
    {
        var webp = new byte[30];
        webp[0] = (byte)'R'; webp[1] = (byte)'I'; webp[2] = (byte)'F'; webp[3] = (byte)'F';
        webp[8] = (byte)'W'; webp[9] = (byte)'E'; webp[10] = (byte)'B'; webp[11] = (byte)'P';
        webp[12] = (byte)'V'; webp[13] = (byte)'P'; webp[14] = (byte)'8'; webp[15] = (byte)'X';
        // 200x100 stored as width-1 / height-1
        webp[24] = 199; webp[27] = 99;
        int w, h;
        Assert.True(LiveTvOverlayComposer.TryReadWebpSize(webp, out w, out h));
        Assert.Equal(200, w);
        Assert.Equal(100, h);
    }

    [Fact]
    public void Composer_HdCrt480p_DrawsBannersOnSquarePixelCanvas()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-ovl-480-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = On();
            settings.EnableWeatherTicker = false;
            settings.EnableGpuOverlayCompositing = false;
            var show = new BroadcastSegment { Kind = SegmentKind.Content, Title = "Night Court", ItemId = "a", DurationSeconds = 60 };
            var req = LiveTvOverlayComposer.Compose(settings, GpuOverlayResolution.SoftwareDefault, null, show, new[] { show }, 0, 0, 60, LiveTvStreamProfile.HdCrt, new HdCrtSettings { Mode = HdCrtResolutionMode.P480p }, null, dir);
            Assert.NotNull(req);
            Assert.Equal(720, req.Layers[0].Width);
            int w, h;
            Assert.True(PngCodec.TryReadIhdr(File.ReadAllBytes(req.Layers[0].ImagePath), out w, out h));
            Assert.Equal(854, w);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
