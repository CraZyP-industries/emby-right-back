using RightBack.Core.Encoding;

namespace RightBack.Core.Tests;

public class FillerEncoderPlannerTests
{
    private static FillerSourceInfo Src(int w, int h, string v = "h264", string a = "aac", int sn = 1, int sd = 1) =>
        new() { Path = "/filler/clip.mp4", Width = w, Height = h, VideoCodec = v, AudioCodec = a, SarNum = sn, SarDen = sd };

    private readonly FillerEncoderPlanner _p = new();

    [Fact]
    public void StreamCopiesWhenClipAlreadyMatches()
    {
        var plan = _p.Plan(Src(640, 480), FillerEncodingProfile.Fs42CrtSd(), "/data", "42");
        Assert.Equal(FillerEncodeAction.StreamCopy, plan.Action);
        Assert.Contains("-c copy", plan.FfmpegArguments);
    }

    [Theory]
    [InlineData("NostalgexHd720", 1280, 720)]
    [InlineData("NostalgexHd1080", 1920, 1080)]
    [InlineData("Fs42CrtSd", 720, 480)]
    public void NeverUpscales320x240(string profile, int maxW, int maxH)
    {
        var plan = _p.Plan(Src(320, 240, "mpeg2video", "mp2"), FillerEncodingProfile.ByName(profile), "/data", "1");
        Assert.Equal(FillerEncodeAction.Transcode, plan.Action);
        Assert.Equal(320, plan.TargetDimensions!.Width);
        Assert.Equal(240, plan.TargetDimensions.Height);
        Assert.Contains("scale=320:240,setsar=1", plan.FfmpegArguments);
        Assert.True(plan.TargetDimensions.Width <= maxW && plan.TargetDimensions.Height <= maxH);
    }

    [Fact]
    public void NeverUpscales480pTo1080p()
    {
        var plan = _p.Plan(Src(720, 480, "mpeg2video", "ac3"), FillerEncodingProfile.NostalgexHd1080(), "/data", "1");
        Assert.Equal(FillerEncodeAction.Transcode, plan.Action);
        Assert.True(plan.TargetDimensions!.Width <= 720);
        Assert.True(plan.TargetDimensions.Height <= 480);
        Assert.DoesNotContain("1920:1080", plan.FfmpegArguments);
    }

    [Fact]
    public void Downscales1080pTo480pCrt()
    {
        var plan = _p.Plan(Src(1920, 1080), FillerEncodingProfile.Fs42CrtSd(), "/data", "1");
        Assert.Equal(FillerEncodeAction.Transcode, plan.Action);
        Assert.True(plan.TargetDimensions!.Width <= 720);
        Assert.True(plan.TargetDimensions.Height <= 480);
        Assert.True(plan.TargetDimensions.Height < 1080);
    }

    [Fact]
    public void HandlesAnamorphicSar()
    {
        // 720x480 stored with SAR 32:27 displays as 853x480 (16:9).
        var plan = _p.Plan(Src(720, 480, "h264", "aac", 32, 27), FillerEncodingProfile.NostalgexHd720(), "/data", "1");
        Assert.Equal(FillerEncodeAction.Transcode, plan.Action);
        Assert.Contains("setsar=1", plan.FfmpegArguments);
        Assert.True(plan.TargetDimensions!.Width > plan.TargetDimensions.Height * 4 / 3);
        Assert.True(plan.TargetDimensions.Width <= 854);
    }

    [Theory]
    [InlineData(320, 240)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public void DirectEmbyNeverReencodes(int w, int h)
    {
        var plan = _p.Plan(Src(w, h, "hevc", "ac3"), FillerEncodingProfile.DirectEmby(), "/data", "9");
        Assert.Equal(FillerEncodeAction.StreamCopy, plan.Action);
        Assert.Contains("-c copy", plan.FfmpegArguments);
    }

    [Fact]
    public void CachePathIsDeterministicAndSafe()
    {
        var a = FillerEncoderPlanner.CachePath("/data", "NostalgexHd720", "12/3");
        var b = FillerEncoderPlanner.CachePath("/data", "NostalgexHd720", "12/3");
        Assert.Equal(a, b);
        Assert.EndsWith(Path.Combine("filler-cache", "NostalgexHd720", "12_3.mp4"), a);
    }
}
