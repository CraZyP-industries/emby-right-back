using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class CrtProfileTests
{
    private static string Crt(double seek = 0, double dur = 600, double offset = 0)
        => LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", seek, dur, offset, LiveTvStreamProfile.CrtNtsc);

    [Fact]
    public void Crt_VideoFilter_Is720x480_Letterboxed_Sar8over9_And2997Fps_WithoutCrop()
    {
        var a = Crt();
        Assert.Contains("-vf \"" + LiveTvFfmpegArgs.CrtVideoFilter + "\"", a);
        var f = LiveTvFfmpegArgs.CrtVideoFilter;
        Assert.Contains("pad=720:480:(ow-iw)/2:(oh-ih)/2", f);
        Assert.Contains("setsar=8/9", f);
        Assert.Contains("fps=30000/1001", f);
        Assert.Contains("force_original_aspect_ratio=decrease", f);
        Assert.DoesNotContain("increase", f);
        Assert.DoesNotContain("crop", f);
        // Fit first, pad last, tag SAR, then fps.
        Assert.True(f.IndexOf("scale=640:480", StringComparison.Ordinal) < f.IndexOf("pad=", StringComparison.Ordinal));
        Assert.True(f.IndexOf("pad=", StringComparison.Ordinal) < f.IndexOf("setsar=8/9", StringComparison.Ordinal));
        Assert.True(f.IndexOf("setsar=8/9", StringComparison.Ordinal) < f.IndexOf("fps=30000/1001", StringComparison.Ordinal));
    }

    [Fact]
    public void Crt_Codecs_MainLevel31_Bitrates_AndAac48k()
    {
        var a = Crt();
        Assert.Contains("-c:v libx264 -profile:v main -level 3.1 -preset ultrafast -tune zerolatency", a);
        Assert.Contains("-bf 0 -g 30 -sc_threshold 0", a);
        Assert.Contains("-force_key_frames \"expr:gte(t,n_forced*1)\"", a);
        Assert.Contains("-b:v 2500k -maxrate 3000k -bufsize 6000k -pix_fmt yuv420p", a);
        Assert.Contains("-c:a aac -b:a 128k -ac 2 -ar 48000", a);
        Assert.DoesNotContain("-crf", a);
        Assert.DoesNotContain("160k", a);
    }

    [Fact]
    public void Crt_KeepsMpegTsMuxerFlags_NoRe_AndSeekDurationOffset()
    {
        var a = Crt(seek: 12.5, dur: 90, offset: 30);
        Assert.Contains("-mpegts_flags +resend_headers", a);
        Assert.Contains("-pat_period 0.5", a);
        Assert.Contains("-sdt_period 0.5", a);
        Assert.Contains("-muxdelay 0 -muxpreload 0", a);
        Assert.EndsWith("-f mpegts pipe:1", a);
        Assert.Contains("-ss 12.5", a);
        Assert.Contains("-t 90", a);
        Assert.Contains("-output_ts_offset 30", a);
        Assert.DoesNotContain(" -re ", a + " ");
        Assert.DoesNotContain("readrate", a);
    }

    [Fact]
    public void DefaultProfile_IsUnchanged_NoFilterNoBitrateCap()
    {
        var plain = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 600, 0);
        var explicitDefault = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 600, 0, LiveTvStreamProfile.Default);
        Assert.Equal(plain, explicitDefault);
        Assert.Contains("-crf 23", plain);
        Assert.Contains("-b:a 160k", plain);
        Assert.DoesNotContain("-vf", plain);
        Assert.DoesNotContain("setsar", plain);
        Assert.DoesNotContain("-level", plain);
    }

    [Theory]
    [InlineData(null, LiveTvStreamProfile.Default)]
    [InlineData("", LiveTvStreamProfile.Default)]
    [InlineData("default", LiveTvStreamProfile.Default)]
    [InlineData("nonsense", LiveTvStreamProfile.Default)]
    [InlineData("crt", LiveTvStreamProfile.CrtNtsc)]
    [InlineData("CRT", LiveTvStreamProfile.CrtNtsc)]
    [InlineData(" crt ", LiveTvStreamProfile.CrtNtsc)]
    [InlineData("crt-ntsc", LiveTvStreamProfile.CrtNtsc)]
    public void ParseProfile_MapsQueryValue(string? value, LiveTvStreamProfile expected)
    {
        Assert.Equal(expected, LiveTvFfmpegArgs.ParseProfile(value));
    }

    [Fact]
    public void BuildStreamPath_AddsProfileCrtOnlyForCrt()
    {
        Assert.Equal("/RightBack/LiveTv/stream/wcbs", LiveTvFfmpegArgs.BuildStreamPath("wcbs"));
        Assert.Equal("/RightBack/LiveTv/stream/wcbs?profile=crt", LiveTvFfmpegArgs.BuildStreamPath("wcbs", LiveTvStreamProfile.CrtNtsc));
    }

    // ---- real ffmpeg smoke test (skipped quietly when ffmpeg / ffprobe are not installed) ----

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
        return (p.ExitCode, stdout, errTask.Result);
    }

    private static bool ToolsAvailable()
    {
        try
        {
            return Run("ffmpeg", "-version").Exit == 0 && Run("ffprobe", "-version").Exit == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Dictionary<string, string> Probe(string file)
    {
        var r = Run("ffprobe", "-v error -select_streams v:0 -show_entries stream=codec_name,profile,level,width,height,sample_aspect_ratio,display_aspect_ratio,avg_frame_rate -of default=nw=1 \"" + file + "\"");
        return ParseKv(r.Out);
    }

    private static Dictionary<string, string> ProbeAudio(string file)
    {
        var r = Run("ffprobe", "-v error -select_streams a:0 -show_entries stream=codec_name,sample_rate,channels -of default=nw=1 \"" + file + "\"");
        return ParseKv(r.Out);
    }

    private static Dictionary<string, string> ParseKv(string text)
    {
        var d = new Dictionary<string, string>();
        foreach (var line in text.Split('\n'))
        {
            int i = line.IndexOf('=');
            if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
        }
        return d;
    }

    private static string CropOf(string file)
    {
        var r = Run("ffmpeg", "-hide_banner -i \"" + file + "\" -vf cropdetect=24:2:0 -frames:v 40 -f null -");
        var m = Regex.Matches(r.Err, "crop=(\\d+:\\d+:\\d+:\\d+)");
        return m.Count == 0 ? string.Empty : m[m.Count - 1].Groups[1].Value;
    }

    [Theory]
    [InlineData("1280x720", "1/1", "720:360:0:60")]   // 16:9 -> letterbox, 60 black rows top and bottom
    [InlineData("640x480", "1/1", "720:480:0:0")]     // 4:3 -> fills the frame, nothing cut off
    [InlineData("704x480", "10/11", "720:480:0:0")]   // DVD-style non-square pixels (4:3)
    public void Crt_RealFfmpeg_Output_Is720x480_Dar43_2997fps_MainL31_Aac48k_NoCrop(string size, string sar, string expectedCrop)
    {
        if (!ToolsAvailable())
        {
            return; // ffmpeg / ffprobe not installed on this machine
        }
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-crt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var src = Path.Combine(dir, "src.mp4");
            var gen = Run("ffmpeg", "-hide_banner -loglevel error -y -f lavfi -i \"testsrc2=size=" + size + ":rate=24:duration=3,setsar=" + sar + "\" -f lavfi -i sine=frequency=440:duration=3 -c:v libx264 -c:a aac -shortest \"" + src + "\"");
            Assert.Equal(0, gen.Exit);

            var args = LiveTvFfmpegArgs.BuildSegmentArguments(src, 0, 2.5, 0, LiveTvStreamProfile.CrtNtsc);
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
            // -profile:v main is a ceiling; with ultrafast + zerolatency x264 needs no B-frames or CABAC and labels the stream Constrained Baseline, which is inside Main.
            Assert.Contains(v["profile"], new[] { "Main", "Constrained Baseline" });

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
}
