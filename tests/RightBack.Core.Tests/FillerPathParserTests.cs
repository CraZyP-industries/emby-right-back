using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class FillerPathParserTests
{
    [Theory]
    [InlineData("/media/Filler/catalog/_shared/commercials/nbc/1980s/coke.mp4", FillerClipType.Commercial, "nbc", 1980)]
    [InlineData("/media/Filler/catalog/_shared/commercials/CBS/spot.mp4", FillerClipType.Commercial, "cbs", null)]
    [InlineData("/media/Filler/commercials/abc/ad.mp4", FillerClipType.Commercial, "abc", null)]
    [InlineData("/media/Filler/catalog/_shared/bumps/mtv/bump.mp4", FillerClipType.Bump, "mtv", null)]
    [InlineData("/media/Filler/bumps/fox/generic_bump.mp4", FillerClipType.Bump, "fox", null)]
    [InlineData("/media/Filler/catalog/_shared/bumps/nbc/pre/intro.mp4", FillerClipType.PreBump, "nbc", null)]
    [InlineData("/media/Filler/bumps/nbc/post/outro.mp4", FillerClipType.PostBump, "nbc", null)]
    [InlineData("/media/Filler/catalog/_shared/signoff/night.mp4", FillerClipType.SignOff, null, null)]
    [InlineData("/media/Filler/catalog/_shared/off_air/bars.mp4", FillerClipType.OffAir, null, null)]
    [InlineData("/media/Filler/catalog/_shared/station_id/nbc_id.mp4", FillerClipType.StationId, null, null)]
    public void Classifies_Type_Channel_Decade(string path, FillerClipType type, string? channel, int? decade)
    {
        var info = FillerPathParser.Parse(path);
        Assert.Equal(type, info.Type);
        Assert.Equal(channel, info.Channel);
        Assert.Equal(decade, info.Decade);
    }

    [Fact]
    public void SharedCommercials_HaveNoChannel()
    {
        Assert.Null(FillerPathParser.Parse("/media/Filler/catalog/_shared/commercials/spot.mp4").Channel);
        Assert.Null(FillerPathParser.Parse("/media/Filler/commercials/spot.mp4").Channel);
        Assert.Null(FillerPathParser.Parse("/media/Filler/_review/commercials/nbc/spot.mp4").Channel);
        Assert.Null(FillerPathParser.Parse("/media/Filler/_inbox/commercials/nbc/spot.mp4").Channel);
        Assert.Null(FillerPathParser.Parse("/media/Filler/bumps/pre/x.mp4").Channel);
        Assert.Equal(FillerClipType.PreBump, FillerPathParser.Parse("/media/Filler/bumps/pre/x.mp4").Type);
    }

    [Fact]
    public void WindowsPaths_Work()
    {
        var info = FillerPathParser.Parse(@"D:\Media\Filler\catalog\_shared\Bumps\NBC\Pre\We'll be right back.mp4");
        Assert.Equal(FillerClipType.PreBump, info.Type);
        Assert.Equal("nbc", info.Channel);

        var win2 = FillerPathParser.Parse(@"D:\Media\Filler\catalog\_shared\commercials\cbs\90s\ad.avi");
        Assert.Equal(FillerClipType.Commercial, win2.Type);
        Assert.Equal("cbs", win2.Channel);
        Assert.Equal(1990, win2.Decade);
    }

    [Theory]
    [InlineData("/f/commercials/nbc/70s/a.mp4", 1970)]
    [InlineData("/f/commercials/nbc/80s/a.mp4", 1980)]
    [InlineData("/f/commercials/nbc/1980s/a.mp4", 1980)]
    [InlineData("/f/commercials/nbc/1990s/a.mp4", 1990)]
    [InlineData("/f/commercials/nbc/2000s/a.mp4", 2000)]
    [InlineData("/f/commercials/nbc/00s/a.mp4", 2000)]
    [InlineData("/f/commercials/nbc/a_1984.mp4", 1980)]
    [InlineData("/f/commercials/nbc/Pepsi 1995 spot.mp4", 1990)]
    [InlineData("/f/commercials/nbc/ad-80s-final.mp4", 1980)]
    public void Extracts_Decades(string path, int decade)
    {
        Assert.Equal(decade, FillerPathParser.Parse(path).Decade);
    }

    [Theory]
    [InlineData("/f/commercials/nbc/ad_1080p.mp4")]
    [InlineData("/f/commercials/nbc/ad 720p.mkv")]
    [InlineData("/f/commercials/nbc/480p/ad.mp4")]
    [InlineData("/f/commercials/nbc/ad_2160p_x265.mp4")]
    [InlineData("/f/commercials/nbc/spot01.mp4")]
    public void DoesNot_Mistake_Resolutions_ForDecades(string path)
    {
        Assert.Null(FillerPathParser.Parse(path).Decade);
    }

    [Fact]
    public void DecadeLabel_IsFormatted()
    {
        Assert.Equal("1980s", FillerPathParser.Parse("/f/commercials/nbc/1984/a.mp4").DecadeLabel);
    }

    [Theory]
    [InlineData("1980", 1980)]
    [InlineData("1980s", 1980)]
    [InlineData("80s", 1980)]
    [InlineData("1985", 1980)]
    [InlineData("90s", 1990)]
    public void Parses_DecadeQuery(string text, int decade)
    {
        Assert.Equal(decade, FillerPathParser.ParseDecadeQuery(text));
    }

    [Fact]
    public void Extracts_Market()
    {
        Assert.Equal("nyc", FillerPathParser.Parse("/f/commercials/nbc/markets/nyc/ad.mp4").Market);
        Assert.Equal("chicago", FillerPathParser.Parse("/f/commercials/market-chicago/ad.mp4").Market);
        Assert.Equal("la", FillerPathParser.Parse("/f/commercials/nbc/la/ad.mp4").Market);
        Assert.Equal("boston", FillerPathParser.Parse("/f/commercials/dma_boston/ad.mp4").Market);
        Assert.Null(FillerPathParser.Parse("/f/commercials/nbc/ad.mp4").Market);
        // market folder is not mistaken for a channel
        Assert.Equal("nbc", FillerPathParser.Parse("/f/commercials/nbc/markets/nyc/ad.mp4").Channel);
        Assert.Null(FillerPathParser.Parse("/f/commercials/markets/nyc/ad.mp4").Channel);
    }

    [Fact]
    public void UnknownPaths_AreUnknown()
    {
        Assert.Equal(FillerClipType.Unknown, FillerPathParser.Parse("/movies/Film (1999).mkv").Type);
        Assert.Equal(FillerClipType.Unknown, FillerPathParser.Parse(null!).Type);
        Assert.Equal(FillerClipType.Unknown, FillerPathParser.Parse("").Type);
    }
}
