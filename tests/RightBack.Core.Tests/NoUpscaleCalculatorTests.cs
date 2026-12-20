using RightBack.Core.Encoding;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class NoUpscaleCalculatorTests
{
    [Fact]
    public void Sd480p_IsNeverUpscaledTo1080p()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(720, 480), EncodingProfile.FullHd());
        // 720x480 square pixels would be... source is treated as stored; display width 720.
        Assert.Equal(720, result.Width);
        Assert.Equal(480, result.Height);
    }

    [Fact]
    public void SmallSource_IsNeverUpscaledToCrtSize()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(320, 240), EncodingProfile.NtscCrt());
        Assert.Equal(320, result.Width);
        Assert.Equal(240, result.Height);
        Assert.False(result.WasScaled);
    }

    [Fact]
    public void Hd1080p_IsDownscaledForCrt480p()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(1920, 1080), EncodingProfile.NtscCrt());
        Assert.Equal(720, result.Width);
        Assert.Equal(404, result.Height); // 405 rounded down to even
        Assert.True(result.WasScaled);
        Assert.True(result.Width <= 720 && result.Height <= 480);
    }

    [Fact]
    public void Hd1080p_ToHd_IsUnchanged()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(1920, 1080), EncodingProfile.FullHd());
        Assert.Equal(1920, result.Width);
        Assert.Equal(1080, result.Height);
        Assert.False(result.WasScaled);
    }

    [Fact]
    public void FourK_IsDownscaledTo1080p_KeepingAspect()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(3840, 2160), 1920, 1080);
        Assert.Equal(1920, result.Width);
        Assert.Equal(1080, result.Height);
    }

    [Fact]
    public void OutputDimensions_AreAlwaysEven()
    {
        var sources = new[]
        {
            new VideoDimensions(1919, 1079),
            new VideoDimensions(1280, 720),
            new VideoDimensions(1440, 1080),
            new VideoDimensions(853, 481)
        };
        foreach (var s in sources)
        {
            var r = NoUpscaleCalculator.Calculate(s, 720, 480);
            Assert.Equal(0, r.Width % 2);
            Assert.Equal(0, r.Height % 2);
        }
    }

    [Fact]
    public void AspectRatio_IsPreserved_WhenDownscaling()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(1920, 800), 1280, 720); // 2.40:1
        double srcAspect = 1920.0 / 800.0;
        double outAspect = result.Width / (double)result.Height;
        Assert.InRange(outAspect, srcAspect - 0.02, srcAspect + 0.02);
        Assert.True(result.Width <= 1280 && result.Height <= 720);
    }

    [Fact]
    public void PortraitSource_FitsInsideBox()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(1080, 1920), 1920, 1080);
        Assert.True(result.Height <= 1080);
        Assert.True(result.Width <= 1920);
        Assert.InRange(result.Width / (double)result.Height, 1080.0 / 1920.0 - 0.02, 1080.0 / 1920.0 + 0.02);
    }

    [Fact]
    public void AnamorphicNtscDvd_UsesDisplayWidth_8x9()
    {
        // 720x480 with SAR 8:9 displays as 640x480 (4:3).
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(720, 480, 8, 9), EncodingProfile.FullHd());
        Assert.Equal(640, result.Width);
        Assert.Equal(480, result.Height);
    }

    [Fact]
    public void AnamorphicNtscDvd_Widescreen_32x27()
    {
        // 720x480 with SAR 32:27 displays as 853.33x480 (16:9).
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(720, 480, 32, 27), EncodingProfile.FullHd());
        Assert.Equal(852, result.Width);
        Assert.Equal(480, result.Height);
    }

    [Fact]
    public void AnamorphicPalDvd_Widescreen_64x45()
    {
        // 720x576 with SAR 64:45 displays as 1024x576.
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(720, 576, 64, 45), 1920, 1080);
        Assert.Equal(1024, result.Width);
        Assert.Equal(576, result.Height);
    }

    [Fact]
    public void AnamorphicDvd_DownscaledToSmallerBox_KeepsDisplayAspect()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(720, 480, 32, 27), 640, 480);
        Assert.Equal(640, result.Width);
        Assert.Equal(360, result.Height);
    }

    [Fact]
    public void InvalidSar_FallsBackToSquarePixels()
    {
        var result = NoUpscaleCalculator.Calculate(new VideoDimensions(1280, 720, 0, 0), 1920, 1080);
        Assert.Equal(1280, result.Width);
        Assert.Equal(720, result.Height);
    }

    [Fact]
    public void InvalidInputs_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NoUpscaleCalculator.Calculate(new VideoDimensions(0, 480), 720, 480));
        Assert.Throws<ArgumentOutOfRangeException>(() => NoUpscaleCalculator.Calculate(new VideoDimensions(720, 480), 0, 480));
        Assert.Throws<ArgumentNullException>(() => NoUpscaleCalculator.Calculate(null!, 720, 480));
    }
}
