using RightBack.Core.Detection;

namespace RightBack.Core.Tests;

public class FfmpegFilterParserTests
{
    private static readonly string[] Realistic =
    {
        "ffmpeg version 7.1.6-0+deb13u1 Copyright (c) 2000-2026 the FFmpeg developers",
        "  Stream #0:0: Video: h264, yuv420p, 1920x1080",
        "[scdet @ 0x7efe38003580] lavfi.scd.score: 41.699, lavfi.scd.time: 2",
        "[silencedetect @ 0x7efe3c0030c0] silence_start: 2.020136",
        "[silencedetect @ 0x7efe3c0030c0] silence_end: 3.018594 | silence_duration: 0.998458",
        "[blackdetect @ 0x7efe380032c0] black_start:2 black_end:3.1 black_duration:1.1",
        "[scdet @ 0x7efe38003580] lavfi.scd.score: 42.331, lavfi.scd.time: 3.1",
        "[blackdetect @ 0x55d0] black_start:612.345 black_end:613.2 black_duration:0.855",
        "frame= 1234 fps=300 q=-0.0 size=N/A time=00:10:00.00 bitrate=N/A speed= 150x"
    };

    [Fact]
    public void Parses_RealisticOutput()
    {
        var r = FfmpegFilterParser.Parse(Realistic);

        Assert.Equal(2, r.BlackIntervals.Count);
        Assert.Equal(2, r.BlackIntervals[0].Start);
        Assert.Equal(3.1, r.BlackIntervals[0].End);
        Assert.Equal(612.345, r.BlackIntervals[1].Start, 3);

        Assert.Single(r.SilenceIntervals);
        Assert.Equal(2.020136, r.SilenceIntervals[0].Start, 6);
        Assert.Equal(3.018594, r.SilenceIntervals[0].End, 6);

        Assert.Equal(2, r.SceneChanges.Count);
        Assert.Equal(41.699, r.SceneChanges[0].Score, 3);
        Assert.Equal(3.1, r.SceneChanges[1].Time, 3);
    }

    [Fact]
    public void Parses_MetadataPrintSceneFormat()
    {
        var lines = new[]
        {
            "[Parsed_metadata_2 @ 0x7f2f] frame:20   pts:20      pts_time:2",
            "[Parsed_metadata_2 @ 0x7f2f] lavfi.scd.mafd=41.000",
            "[Parsed_metadata_2 @ 0x7f2f] lavfi.scd.score=41.699",
            "[Parsed_metadata_2 @ 0x7f2f] frame:31   pts:31      pts_time:3.1",
            "[Parsed_metadata_2 @ 0x7f2f] lavfi.scd.score=42.331"
        };
        var r = FfmpegFilterParser.Parse(lines);
        Assert.Equal(2, r.SceneChanges.Count);
        Assert.Equal(2, r.SceneChanges[0].Time);
        Assert.Equal(3.1, r.SceneChanges[1].Time);
        Assert.Equal(42.331, r.SceneChanges[1].Score, 3);
    }

    [Fact]
    public void MultipleSilenceIntervals_ArePaired()
    {
        var lines = new[]
        {
            "[silencedetect @ 0x1] silence_start: 10",
            "[silencedetect @ 0x1] silence_end: 11.5 | silence_duration: 1.5",
            "[silencedetect @ 0x1] silence_start: 400.25",
            "[silencedetect @ 0x1] silence_end: 401 | silence_duration: 0.75"
        };
        var r = FfmpegFilterParser.Parse(lines);
        Assert.Equal(2, r.SilenceIntervals.Count);
        Assert.Equal(400.25, r.SilenceIntervals[1].Start);
    }

    [Fact]
    public void SilenceRunningToEndOfFile_IsClosedByFinish()
    {
        var lines = new[] { "[silencedetect @ 0x1] silence_start: 1430.5" };
        var r = FfmpegFilterParser.Parse(lines, 1440);
        Assert.Single(r.SilenceIntervals);
        Assert.Equal(1440, r.SilenceIntervals[0].End);
    }

    [Theory]
    [InlineData("[blackdetect @ 0x1] black_start:")]
    [InlineData("[blackdetect @ 0x1] black_start:abc black_end:3")]
    [InlineData("[blackdetect @ 0x1] black_start:2 black_")]
    [InlineData("[silencedetect @ 0x1] silence_end: 3 | silence_duration: 1")]
    [InlineData("[silencedetect @ 0x1] silence_start:")]
    [InlineData("[scdet @ 0x1] lavfi.scd.score: ")]
    [InlineData("[scdet @ 0x1] lavfi.scd.score: 12.0, lavfi.scd.time:")]
    [InlineData("lavfi.scd.score=oops")]
    [InlineData("")]
    [InlineData("   ")]
    public void MalformedOrPartialLines_AreSkippedSafely(string line)
    {
        var p = new FfmpegFilterParser();
        p.ParseLine(line);
        p.ParseLine(null!);
        Assert.Empty(p.Result.BlackIntervals);
        Assert.Empty(p.Result.SilenceIntervals);
        Assert.Empty(p.Result.SceneChanges);
    }

    [Fact]
    public void MalformedLines_DoNotBreakLaterGoodLines()
    {
        var lines = new[]
        {
            "[blackdetect @ 0x1] black_start:xx black_end:3",
            "[blackdetect @ 0x1] black_start:5 black_end:6 black_duration:1"
        };
        var r = FfmpegFilterParser.Parse(lines);
        Assert.Single(r.BlackIntervals);
        Assert.Equal(5, r.BlackIntervals[0].Start);
    }

    [Fact]
    public void NullInput_ReturnsEmpty()
    {
        var r = FfmpegFilterParser.Parse(null!);
        Assert.Empty(r.BlackIntervals);
    }
}
