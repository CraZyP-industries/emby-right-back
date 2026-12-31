using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class HlsCanonicalChannelIdTests
{
    private static List<VirtualChannelDefinition> Lineup()
    {
        return new List<VirtualChannelDefinition>
        {
            new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV", Enabled = true },
            new VirtualChannelDefinition { Id = "my9-9a", Number = "9.1", Name = "My9", Enabled = true },
            new VirtualChannelDefinition { Id = "movie-night", Number = "102", Name = "WBRB Movie Night", Enabled = true }
        };
    }

    [Fact]
    public void ResolveCanonicalChannelId_AcceptsSlugNumberAndDecimal()
    {
        var channels = Lineup();
        Assert.Equal("classic-tv", LiveTvHls.ResolveCanonicalChannelId(channels, "classic-tv"));
        Assert.Equal("classic-tv", LiveTvHls.ResolveCanonicalChannelId(channels, "CLASSIC-TV"));
        Assert.Equal("classic-tv", LiveTvHls.ResolveCanonicalChannelId(channels, "101"));
        Assert.Equal("my9-9a", LiveTvHls.ResolveCanonicalChannelId(channels, "9.1"));
        Assert.Equal("my9-9a", LiveTvHls.ResolveCanonicalChannelId(channels, "9A"));
        Assert.Equal("movie-night", LiveTvHls.ResolveCanonicalChannelId(channels, "102"));
    }

    [Fact]
    public void ResolveCanonicalChannelId_UnknownAndBlank_ReturnNull()
    {
        var channels = Lineup();
        Assert.Null(LiveTvHls.ResolveCanonicalChannelId(channels, "999"));
        Assert.Null(LiveTvHls.ResolveCanonicalChannelId(channels, "not-a-channel"));
        Assert.Null(LiveTvHls.ResolveCanonicalChannelId(channels, " "));
        Assert.Null(LiveTvHls.ResolveCanonicalChannelId(channels, null!));
        Assert.Null(LiveTvHls.ResolveCanonicalChannelId(null!, "101"));
    }

    [Fact]
    public void PlaylistLookup_DoesNotTreatAHostItemIdAsAChannel()
    {
        var channels = Lineup();
        Assert.Null(LiveTvHls.ResolveCanonicalChannelId(channels, "12345"));
        Assert.Null(LiveTvHls.ResolveCanonicalChannelId(channels, "a1b2c3d4e5f64789a0b1c2d3e4f50617"));
    }
}
