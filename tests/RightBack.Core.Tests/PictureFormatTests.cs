using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class PictureFormatTests
{
    [Theory]
    [InlineData("4:3", 720, 480, "4:3", 1.333)]
    [InlineData("16:9", 720, 480, "16:9", 1.778)]   // anamorphic DVD: the flag wins over the frame size
    [InlineData("1.33:1", 640, 480, "4:3", 1.333)]
    [InlineData("1.78:1", 1920, 1080, "16:9", 1.778)]
    [InlineData("2.40:1", 1920, 800, "2.40:1", 2.4)]
    [InlineData("1.85:1", 1920, 1038, "1.85:1", 1.85)]
    [InlineData(null, 720, 480, "4:3", 1.333)]
    [InlineData("", 720, 576, "4:3", 1.333)]
    [InlineData("0:1", 1280, 720, "16:9", 1.778)]
    [InlineData("n/a", 1440, 1080, "4:3", 1.333)]
    public void Resolve_ReportsTheDisplayShape(string? aspect, int width, int height, string label, double value)
    {
        var p = PictureFormat.Resolve(aspect, width, height, false);
        Assert.Equal(label, p.AspectRatio);
        Assert.Equal(value, p.AspectRatioValue!.Value, 3);
        Assert.False(p.IsInterlaced);
    }

    [Fact]
    public void Resolve_UnknownStaysUnknown()
    {
        Assert.Null(PictureFormat.Resolve(null, null, null, null));
        Assert.Null(PictureFormat.Resolve("x:y", 0, 0, null));
        var onlyScan = PictureFormat.Resolve(null, 0, 0, true);
        Assert.Null(onlyScan.AspectRatio);
        Assert.Null(onlyScan.AspectRatioValue);
        Assert.True(onlyScan.IsInterlaced);
        Assert.Null(onlyScan.IsHd);
    }

    [Theory]
    [InlineData(640, 480, false)]
    [InlineData(720, 480, false)]
    [InlineData(1280, 720, true)]
    [InlineData(1920, 1080, true)]
    [InlineData(1920, 800, true)]
    [InlineData(720, 720, true)]
    public void Resolve_MarksHdFromTheFrameSize(int width, int height, bool hd)
    {
        var p = PictureFormat.Resolve(null, width, height, false);
        Assert.Equal(hd, p.IsHd);
    }

    [Theory]
    [InlineData("1980", "1980s")]
    [InlineData("1980s", "1980s")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void DecadeLabel_HasOneForm(string? configured, string? expected)
    {
        Assert.Equal(expected, new VirtualChannelDefinition { Id = "a", Decade = configured }.DecadeLabel);
    }

    [Fact]
    public void SegmentAt_FindsTheShowOrTheCommercialOnTheAir()
    {
        var start = V150TestKit.DayStartUtc;
        var p = new BroadcastProgram { StartUtc = start, EndUtc = start.AddSeconds(300) };
        p.Segments.Add(new BroadcastSegment { ItemId = "show", ChannelStartOffsetSeconds = 0, DurationSeconds = 100 });
        p.Segments.Add(new BroadcastSegment { ItemId = "ad", Kind = SegmentKind.Filler, ChannelStartOffsetSeconds = 100, DurationSeconds = 30 });
        p.Segments.Add(new BroadcastSegment { ItemId = "show2", ChannelStartOffsetSeconds = 130, DurationSeconds = 170 });
        Assert.Equal("show", p.SegmentAt(start)!.ItemId);
        Assert.Equal("ad", p.SegmentAt(start.AddSeconds(100))!.ItemId);
        Assert.Equal("show2", p.SegmentAt(start.AddSeconds(299))!.ItemId);
        Assert.Null(p.SegmentAt(start.AddSeconds(-1)));
        Assert.Null(p.SegmentAt(start.AddSeconds(300)));
    }

    [Fact]
    public void CombinedLineup_CarriesTheDecade()
    {
        var result = CombinedLineupBuilder.Build(new[] { new CombinedChannel { Number = "4", Name = "Old", ChannelId = "old", Decade = "1980s" } }, null);
        Assert.Equal("1980s", result.Channels[0].Decade);
    }

    [Fact]
    public void ClientLineup_NewFieldsAreDocumented()
    {
        var readme = File.ReadAllText(Path.Combine(TestRepo.Root, "README.md"));
        var service = File.ReadAllText(Path.Combine(TestRepo.Root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));
        foreach (var field in new[] { "AspectRatio", "AspectRatioValue", "IsInterlaced", "Decade" })
        {
            Assert.Contains("`" + field + "`", readme);
            Assert.Contains(field + (field == "Decade" ? " = ch.Decade" : " = nn?.OnAirPicture?." + field), service);
        }
    }
}
