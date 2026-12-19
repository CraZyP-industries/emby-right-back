using RightBack.Core.Detection;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class UniformChapterFilterTests
{
    private static List<ChapterEntry> Chapters(params double[] seconds)
    {
        return seconds.Select((s, i) => ChapterEntry.FromSeconds(s, "Chapter " + (i + 1))).ToList();
    }

    [Fact]
    public void UniformFiveMinuteChapters_AreIgnored()
    {
        var filter = new UniformChapterFilter();
        var result = filter.Analyze(Chapters(0, 300, 600, 900, 1200));

        Assert.True(result.IsUniformAutoChapters);
        Assert.Empty(result.UsableChapters);
    }

    [Fact]
    public void UniformFiveMinuteChapters_WithShortLastGap_AreIgnored()
    {
        var filter = new UniformChapterFilter();
        Assert.True(filter.IsUniform(Chapters(0, 300, 600, 900, 1040)));
    }

    [Theory]
    [InlineData(600, new double[] { 0, 600, 1200, 1800 })]
    [InlineData(120, new double[] { 0, 120, 240, 360, 480 })]
    [InlineData(450, new double[] { 0, 450, 900, 1350, 1500 })]
    public void CustomJellyfinInterval_IsIgnored_WhenConfigured(int interval, double[] seconds)
    {
        var filter = new UniformChapterFilter(new UniformChapterFilterOptions { IntervalSeconds = interval });
        Assert.Empty(filter.Filter(Chapters(seconds)));
    }

    [Fact]
    public void CustomInterval_IsKept_WhenFilterExpectsEmbyDefault()
    {
        // 10-minute spacing is not Emby's 5-minute default, so with default options it is kept.
        var filter = new UniformChapterFilter();
        var chapters = Chapters(0, 600, 1200, 1800);
        Assert.Equal(4, filter.Filter(chapters).Count);
    }

    [Fact]
    public void RealIrregularChapters_ArePreserved()
    {
        var filter = new UniformChapterFilter();
        var chapters = Chapters(0, 95, 612, 700, 1410);
        var result = filter.Analyze(chapters);

        Assert.False(result.IsUniformAutoChapters);
        Assert.Equal(5, result.UsableChapters.Count);
    }

    [Fact]
    public void IntroAndCreditsOnly_ArePreserved()
    {
        var filter = new UniformChapterFilter();
        Assert.Equal(3, filter.Filter(Chapters(0, 45, 1380)).Count);
    }

    [Fact]
    public void EmptyList_ReturnsEmpty_AndIsNotUniform()
    {
        var filter = new UniformChapterFilter();
        var result = filter.Analyze(new List<ChapterEntry>());

        Assert.False(result.IsUniformAutoChapters);
        Assert.Empty(result.UsableChapters);
        Assert.Empty(new UniformChapterFilter().Filter(null!));
    }

    [Fact]
    public void ShortFile_WithOneOrTwoChapters_IsPreserved()
    {
        var filter = new UniformChapterFilter();
        Assert.Single(filter.Filter(Chapters(0)));
        Assert.Equal(2, filter.Filter(Chapters(0, 300)).Count);
    }

    [Fact]
    public void SmallJitter_WithinTolerance_IsStillUniform()
    {
        var filter = new UniformChapterFilter();
        Assert.True(filter.IsUniform(Chapters(0, 301.2, 599.9, 901.5, 1200.4)));
    }

    [Fact]
    public void Jitter_BeyondTolerance_IsPreserved()
    {
        var filter = new UniformChapterFilter();
        Assert.False(filter.IsUniform(Chapters(0, 300, 607, 900, 1200)));
    }

    [Fact]
    public void WiderTolerance_CanBeConfigured()
    {
        var filter = new UniformChapterFilter(new UniformChapterFilterOptions { ToleranceSeconds = 8 });
        Assert.True(filter.IsUniform(Chapters(0, 300, 607, 900, 1200)));
    }

    [Fact]
    public void UnsortedInput_IsHandled()
    {
        var filter = new UniformChapterFilter();
        Assert.True(filter.IsUniform(Chapters(900, 0, 1200, 300, 600)));
    }

    [Fact]
    public void FirstChapterFarFromZero_IsNotTreatedAsAuto()
    {
        var filter = new UniformChapterFilter();
        Assert.False(filter.IsUniform(Chapters(120, 420, 720, 1020)));
    }

    [Fact]
    public void IntroMarkers_DoNotBreakUniformDetection()
    {
        var chapters = Chapters(0, 300, 600, 900);
        chapters.Add(ChapterEntry.FromSeconds(50, "Intro", ChapterMarkerKind.IntroStart));
        chapters.Add(ChapterEntry.FromSeconds(110, "Intro end", ChapterMarkerKind.IntroEnd));

        Assert.True(new UniformChapterFilter().IsUniform(chapters));
    }

    [Fact]
    public void InvalidOptions_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new UniformChapterFilter(new UniformChapterFilterOptions { IntervalSeconds = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UniformChapterFilter(new UniformChapterFilterOptions { ToleranceSeconds = -1 }));
    }
}
