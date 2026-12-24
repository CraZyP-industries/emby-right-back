using System.Diagnostics;
using System.Text.RegularExpressions;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Weather;

namespace RightBack.Core.Tests;

/// <summary>Low-power Live TV stream profile for small clients.</summary>
public class LowPowerProfileTests
{
    private const string Media = "/media/show.mkv";

    private static string Args(HardwareAccelResolution? hw = null, ChannelBugConfig? bug = null, double seek = 0, double dur = 600, double offset = 0)
        => LiveTvFfmpegArgs.BuildSegmentArguments(Media, seek, dur, offset, LiveTvStreamProfile.LowPower, hw, bug);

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

    [Theory]
    [InlineData("low-power")]
    [InlineData("LOW-POWER")]
    [InlineData(" low-power ")]
    [InlineData("lowpower")]
    [InlineData("low_power")]
    [InlineData("lp")]
    public void ParseProfile_AcceptsLowPowerAndItsAliases(string value)
    {
        Assert.Equal(LiveTvStreamProfile.LowPower, LiveTvFfmpegArgs.ParseProfile(value));
    }

    [Theory]
    [InlineData("crt", LiveTvStreamProfile.CrtNtsc)]
    [InlineData("hd-crt", LiveTvStreamProfile.HdCrt)]
    [InlineData("crt-hd", LiveTvStreamProfile.HdCrt)]
    [InlineData("", LiveTvStreamProfile.Default)]
    [InlineData(null, LiveTvStreamProfile.Default)]
    [InlineData("default", LiveTvStreamProfile.Default)]
    [InlineData("nonsense", LiveTvStreamProfile.Default)]
    public void ParseProfile_KeepsTheExistingValues(string? value, LiveTvStreamProfile expected)
    {
        Assert.Equal(expected, LiveTvFfmpegArgs.ParseProfile(value!));
    }

    [Fact]
    public void BuildStreamPath_AndHlsPath_AddTheLowPowerQuery()
    {
        Assert.Equal("/RightBack/LiveTv/stream/mtv?profile=low-power", LiveTvFfmpegArgs.BuildStreamPath("mtv", LiveTvStreamProfile.LowPower));
        Assert.Equal("/RightBack/LiveTv/hls/mtv/live.m3u8?profile=low-power", LiveTvFfmpegArgs.BuildHlsPlaylistPath("mtv", LiveTvStreamProfile.LowPower));
        Assert.Equal("/RightBack/LiveTv/stream/mtv?profile=crt", LiveTvFfmpegArgs.BuildStreamPath("mtv", LiveTvStreamProfile.CrtNtsc));
        Assert.Equal("/RightBack/LiveTv/stream/mtv", LiveTvFfmpegArgs.BuildStreamPath("mtv"));
        Assert.Equal("low-power", LiveTvFfmpegArgs.ProfileQueryValue(LiveTvStreamProfile.LowPower));
        Assert.Equal(" [low-power]", LiveTvFfmpegArgs.ProfileLogTag(LiveTvStreamProfile.LowPower));
        Assert.Equal("/RightBack/LiveTv/stream/mtv?api_key=k&profile=low-power",
            LiveTvFfmpegArgs.AppendProfileQuery("/RightBack/LiveTv/stream/mtv?api_key=k", LiveTvStreamProfile.LowPower));
    }

    [Fact]
    public void VideoFilter_Is720x480_Letterboxed_Sar8over9_NeverCrops_NeverUpscales()
    {
        var a = Args();
        Assert.Contains("-vf \"" + LowPowerProfile.VideoFilter + "\"", a);
        var f = LowPowerProfile.VideoFilter;
        Assert.Contains("min(1,min(640/iw,480/ih))", f);
        Assert.Contains("pad=720:480:(ow-iw)/2:(oh-ih)/2:black", f);
        Assert.Contains("setsar=8/9", f);
        Assert.Contains("fps=30000/1001", f);
        Assert.DoesNotContain("crop", f);
        Assert.DoesNotContain("force_original_aspect_ratio=increase", f);
        Assert.True(f.IndexOf("min(1,", StringComparison.Ordinal) < f.IndexOf("pad=", StringComparison.Ordinal));
        Assert.True(f.IndexOf("pad=", StringComparison.Ordinal) < f.IndexOf("setsar=8/9", StringComparison.Ordinal));
        // Same 4:3 canvas as CRT, but CRT always fills the 640x480 box.
        Assert.DoesNotContain("min(1,", LiveTvFfmpegArgs.CrtVideoFilter);
        Assert.Contains("force_original_aspect_ratio=decrease", LiveTvFfmpegArgs.CrtVideoFilter);
    }

    [Fact]
    public void Codecs_ConstrainedBaseline_Level31_BitrateCap_AndAac48k()
    {
        var a = Args();
        Assert.Contains("-c:v libx264 -profile:v baseline -level 3.1 -preset ultrafast -tune fastdecode", a);
        Assert.Contains("-bf 0 -refs 1 -coder 0 -g 30 -sc_threshold 0", a);
        Assert.Contains("-force_key_frames \"expr:gte(t,n_forced*1)\"", a);
        Assert.Contains("-b:v 1500k -maxrate 1500k -bufsize 3000k -pix_fmt yuv420p", a);
        Assert.Contains("-c:a aac -b:a 128k -ac 2 -ar 48000", a);
        Assert.DoesNotContain("-crf", a);
        Assert.DoesNotContain("2500k", a);
        Assert.DoesNotContain("160k", a);
        Assert.DoesNotContain("-profile:v main", a);
        Assert.InRange(LowPowerProfile.AudioKbps, 96, 128);
        Assert.Equal(1500, LowPowerProfile.VideoKbps);
        Assert.Equal(720, LowPowerProfile.Width);
        Assert.Equal(480, LowPowerProfile.Height);
    }

    [Fact]
    public void MpegTsMuxerFlags_SeekDurationOffset_AreKept()
    {
        var a = Args(seek: 12.5, dur: 90, offset: 30);
        Assert.Contains("-mpegts_flags +resend_headers", a);
        Assert.Contains("-pat_period 0.5", a);
        Assert.EndsWith("-f mpegts pipe:1", a);
        Assert.Contains("-ss 12.5", a);
        Assert.Contains("-t 90", a);
        Assert.Contains("-output_ts_offset 30", a);
        Assert.DoesNotContain(" -re ", a + " ");
    }

    [Fact]
    public void ExistingProfiles_AreUnchanged()
    {
        var crt = LiveTvFfmpegArgs.BuildSegmentArguments(Media, 0, 600, 0, LiveTvStreamProfile.CrtNtsc);
        Assert.Contains(LiveTvFfmpegArgs.CrtVideoFilter, crt);
        Assert.Contains("-profile:v main -level 3.1", crt);
        Assert.Contains("-b:v 2500k", crt);
        Assert.DoesNotContain("fastdecode", crt);
        Assert.DoesNotContain("low-power", crt);

        var def = LiveTvFfmpegArgs.BuildSegmentArguments(Media, 0, 600, 0, LiveTvStreamProfile.Default);
        Assert.Contains("-crf 23", def);
        Assert.Contains("-b:a 160k", def);
        Assert.DoesNotContain("pad=", def);

        var hd = LiveTvFfmpegArgs.BuildSegmentArguments(Media, 0, 600, 0, LiveTvStreamProfile.HdCrt, null);
        Assert.Contains("pad=1920:1080:", hd);
        Assert.DoesNotContain("fastdecode", hd);
    }

    [Theory]
    [InlineData(HardwareAccelMode.Nvenc, "-c:v h264_nvenc -profile:v baseline -level 3.1")]
    [InlineData(HardwareAccelMode.Qsv, "-c:v h264_qsv -profile:v baseline -level 3.1")]
    [InlineData(HardwareAccelMode.Vaapi, "-c:v h264_vaapi -profile:v constrained_baseline -level 31")]
    public void HardwareEncoders_UseBaseline_AndKeepTheBitrateCap(HardwareAccelMode mode, string expected)
    {
        var hw = new HardwareAccelResolution { ConfiguredMode = mode, EffectiveMode = mode };
        var a = Args(hw);
        Assert.Contains(expected, a);
        Assert.Contains("-b:v 1500k -maxrate 1500k", a);
        Assert.Contains("-bf 0", a);
        Assert.Contains(LowPowerProfile.VideoFilter, a);
    }

    [Fact]
    public void ChannelBug_UsesTheLowPowerFilter_OnThe720x480Frame()
    {
        var bug = new ChannelBugConfig { Enabled = true, ImagePath = "/bugs/logo.png", WidthPercent = 10 };
        var a = Args(bug: bug);
        Assert.Contains("-filter_complex", a);
        var fc = Regex.Match(a, "-filter_complex \"(?<f>[^\"]+)\"").Groups["f"].Value;
        Assert.StartsWith("[0:v]" + LowPowerProfile.VideoFilter, fc);
        Assert.Contains("scale=w=72:h=-2", fc); // 10% of 720
        Assert.Contains("[vout]", fc);
        Assert.DoesNotContain(LiveTvFfmpegArgs.CrtVideoFilter, fc);
    }

    [Fact]
    public void HardwareDecode_WorksOnLowPower_AndWithTheChannelBug()
    {
        var hw = new HardwareAccelResolution { ConfiguredMode = HardwareAccelMode.Nvenc, EffectiveMode = HardwareAccelMode.Nvenc }.WithHardwareDecode(true);
        var bug = new ChannelBugConfig { Enabled = true, ImagePath = "/bugs/logo.png" };
        var a = Args(hw, bug);
        Assert.Contains("-hwaccel cuda -i \"" + Media + "\" -i \"/bugs/logo.png\"", a);
        Assert.Contains("-profile:v baseline", a);
    }

    [Fact]
    public void HlsPlaylist_AddsLowPowerToEverySegmentLine()
    {
        const string pl = "#EXTM3U\n#EXT-X-VERSION:3\n#EXTINF:2.0,\nseg_00001.ts\n#EXTINF:2.0,\nseg_00002.ts\n";
        var withKey = LiveTvHls.PreparePlaylist(pl, "k1", "low-power");
        Assert.Contains("seg_00001.ts?api_key=k1&profile=low-power", withKey);
        Assert.Contains("seg_00002.ts?api_key=k1&profile=low-power", withKey);
        var noKey = LiveTvHls.PreparePlaylist(pl, null!, "low-power");
        Assert.Contains("seg_00001.ts?profile=low-power", noKey);
    }

    [Fact]
    public void M3u_AddsProfileToEveryStreamUrl_AndKeepsTheToken()
    {
        var channels = VirtualChannelStore.DefaultChannels();
        var plain = M3uPlaylistBuilder.Build(channels, "http://emby.local:8096");
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/stream/classic-tv\n", plain);
        Assert.DoesNotContain("profile=", plain);

        var lp = M3uPlaylistBuilder.Build(channels, "http://emby.local:8096", null, false, LiveTvStreamProfile.LowPower);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/stream/classic-tv?profile=low-power\n", lp);
        Assert.Contains("stream/movie-night?profile=low-power\n", lp);

        var withToken = M3uPlaylistBuilder.Build(channels, "http://emby.local:8096", "SECRET", true, LiveTvStreamProfile.LowPower);
        Assert.Contains("stream/classic-tv?api_key=SECRET&profile=low-power\n", withToken);

        var crt = M3uPlaylistBuilder.Build(channels, "http://emby.local:8096", null, false, LiveTvStreamProfile.CrtNtsc);
        Assert.Contains("?profile=crt\n", crt);
    }

    [Fact]
    public void CombinedM3u_AddsProfileOnlyToWbrbVirtualChannels()
    {
        var channels = new[]
        {
            new CombinedChannel { Name = "Classic", TvgId = "rightback.classic-tv", StreamUrl = "http://emby/RightBack/LiveTv/stream/classic-tv", IsWbrbVirtual = true },
            new CombinedChannel { Name = "Pluto News", TvgId = "pluto.news", StreamUrl = "http://emby/RightBack/LiveTv/Proxy/stream?source=pluto", IsWbrbVirtual = false }
        };
        var m3u = CombinedLineupBuilder.BuildM3u(channels, LiveTvStreamProfile.LowPower);
        Assert.Contains("http://emby/RightBack/LiveTv/stream/classic-tv?profile=low-power\n", m3u);
        Assert.Contains("http://emby/RightBack/LiveTv/Proxy/stream?source=pluto\n", m3u);
        Assert.DoesNotContain("Proxy/stream?source=pluto?profile", m3u);
        Assert.DoesNotContain("profile=", CombinedLineupBuilder.BuildM3u(channels));
    }

    [Fact]
    public void CombinedLineup_FillsLowPowerStreamPath_ForWbrbChannels()
    {
        var result = CombinedLineupBuilder.Build(
            new[] { new CombinedChannel { ChannelId = "mtv", Number = "33", Name = "MTV", TvgId = "rightback.mtv", StreamUrl = "http://x/stream/mtv" } },
            Array.Empty<CombinedSourceInput>());
        Assert.Equal("/RightBack/LiveTv/stream/mtv?profile=low-power", result.Channels[0].LowPowerStreamPath);
        Assert.Equal("/RightBack/LiveTv/stream/mtv?profile=crt", result.Channels[0].CrtStreamPath);
    }

    [Fact]
    public void Capabilities_ListsLowPower()
    {
        var c = CapabilitiesBuilder.Build("1.13.0.0", false, 0);
        Assert.Contains("low-power", c.StreamProfiles);
        Assert.Contains("crt", c.StreamProfiles);
        Assert.Contains("hd-crt", c.StreamProfiles);
        Assert.True(c.Features.LiveTvStreamProfiles);
    }

    [Fact]
    public void TvGuideAndWeather_UseTheLowPowerEncoder()
    {
        var rows = new[] { new TvGuideListingRow { ChannelNumber = "4", ChannelName = "WNBC", NowPlaying = "News", NextUp = "Tonight" } };
        var guide = TvGuideChannelBuilder.BuildFfmpegArguments(rows, new DateTime(2026, 12, 24, 20, 0, 0), 10, 0, LiveTvStreamProfile.LowPower);
        Assert.Contains("s=640x480", guide);
        Assert.Contains("scale=720:480,setsar=8/9,fps=30000/1001", guide);
        Assert.Contains("-profile:v baseline -level 3.1", guide);
        Assert.Contains("-b:v 1500k", guide);
        Assert.Contains("-b:a 128k", guide);
        Assert.DoesNotContain("2500k", guide);

        var weather = WeatherSlideRenderer.BuildWeatherStreamArguments(null, new DateTime(2026, 12, 24, 20, 0, 0), 10, 0, LiveTvStreamProfile.LowPower);
        Assert.Contains("s=640x480", weather);
        Assert.Contains("-profile:v baseline -level 3.1", weather);
        Assert.Contains("-tune fastdecode", weather);
    }

    [Fact]
    public void Fs42StreamingUrl_HonoursLowPower()
    {
        var url = RightBack.Core.Bridge.Fs42StationExporter.BuildStreamingHlsUrl("http://emby:8096", "mtv", "low-power");
        Assert.Equal("http://emby:8096/RightBack/LiveTv/hls/mtv/live.m3u8?profile=low-power", url);
    }

    [Fact]
    public void HostAndSettings_WireTheProfile()
    {
        var ts = Repo("src", "RightBack.Emby", "Api", "LiveTvService.cs");
        Assert.Contains("LowPowerStreamPath", ts);
        Assert.Contains("ParseProfile(request.Profile)", ts);
        Assert.Contains("low-power", ts);
        var hls = Repo("src", "RightBack.Emby", "Api", "LiveTvHlsService.cs");
        Assert.Contains("low-power", hls);
        var html = Repo("src", "RightBack.Emby", "Configuration", "configPage.html");
        Assert.Contains("?profile=low-power", html);
        Assert.Contains("channels.m3u?profile=low-power", html);
        var readme = Repo("README.md");
        Assert.Contains("?profile=low-power", readme);
        Assert.Contains("low-power", readme);
    }

    [Theory]
    [InlineData("1280x720", "1/1", "720:360:0:60")]   // 16:9 -> letterbox
    [InlineData("640x480", "1/1", "720:480:0:0")]     // 4:3 fills the frame
    [InlineData("320x240", "1/1", "360:240:180:120")] // never upscaled: centered with black borders
    public void RealFfmpeg_Output_Is720x480_Dar43_ConstrainedBaseline_NoCrop_NoUpscale(string size, string sar, string expectedCrop)
    {
        if (!ToolsAvailable())
        {
            return;
        }
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-lp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var src = Path.Combine(dir, "src.mp4");
            var gen = Run("ffmpeg", "-hide_banner -loglevel error -y -f lavfi -i \"testsrc2=size=" + size + ":rate=24:duration=3,setsar=" + sar + "\" -f lavfi -i sine=frequency=440:duration=3 -c:v libx264 -c:a aac -shortest \"" + src + "\"");
            Assert.Equal(0, gen.Exit);

            var args = LiveTvFfmpegArgs.BuildSegmentArguments(src, 0, 2.5, 0, LiveTvStreamProfile.LowPower);
            var ts = Path.Combine(dir, "out.ts");
            var enc = Run("ffmpeg", args, ts);
            Assert.True(enc.Exit == 0, enc.Err);

            var v = Probe(ts);
            Assert.Equal("h264", v["codec_name"]);
            Assert.Equal("720", v["width"]);
            Assert.Equal("480", v["height"]);
            Assert.Equal("8:9", v["sample_aspect_ratio"]);
            Assert.Equal("4:3", v["display_aspect_ratio"]);
            Assert.Equal("30000/1001", v["avg_frame_rate"]);
            Assert.Equal("31", v["level"]);
            Assert.Equal("Constrained Baseline", v["profile"]);
            Assert.Equal("0", v["has_b_frames"]);

            var au = ProbeAudio(ts);
            Assert.Equal("aac", au["codec_name"]);
            Assert.Equal("48000", au["sample_rate"]);
            Assert.Equal("2", au["channels"]);

            Assert.Equal(expectedCrop, CropOf(ts));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static bool ToolsAvailable()
    {
        try
        {
            return Run("ffmpeg", "-hide_banner -version").Exit == 0 && Run("ffprobe", "-hide_banner -version").Exit == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static (int Exit, string Out, string Err) Run(string exe, string args, string? stdoutFile = null)
    {
        var psi = new ProcessStartInfo { FileName = exe, Arguments = args, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        string stdout = string.Empty;
        var errTask = p.StandardError.ReadToEndAsync();
        if (stdoutFile != null)
        {
            using var fs = File.Create(stdoutFile);
            p.StandardOutput.BaseStream.CopyTo(fs);
        }
        else
        {
            stdout = p.StandardOutput.ReadToEnd();
        }
        p.WaitForExit(60000);
        return (p.ExitCode, stdout, errTask.GetAwaiter().GetResult());
    }

    private static Dictionary<string, string> Probe(string path)
    {
        var r = Run("ffprobe", "-hide_banner -v error -select_streams v:0 -show_entries stream=codec_name,profile,level,width,height,sample_aspect_ratio,display_aspect_ratio,avg_frame_rate,has_b_frames -of default=nw=1 \"" + path + "\"");
        Assert.Equal(0, r.Exit);
        return Parse(r.Out);
    }

    private static Dictionary<string, string> ProbeAudio(string path)
    {
        var r = Run("ffprobe", "-hide_banner -v error -select_streams a:0 -show_entries stream=codec_name,sample_rate,channels -of default=nw=1 \"" + path + "\"");
        Assert.Equal(0, r.Exit);
        return Parse(r.Out);
    }

    private static Dictionary<string, string> Parse(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq > 0) d[line.Substring(0, eq)] = line.Substring(eq + 1);
        }
        return d;
    }

    private static string CropOf(string path)
    {
        var r = Run("ffmpeg", "-hide_banner -i \"" + path + "\" -vf cropdetect=24:2:0 -frames:v 20 -f null -");
        var matches = Regex.Matches(r.Err, @"crop=(\d+:\d+:\d+:\d+)");
        Assert.True(matches.Count > 0, r.Err);
        return matches[matches.Count - 1].Groups[1].Value;
    }
}
