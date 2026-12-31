using RightBack.Jellyfin;

namespace RightBack.Jellyfin.Tests;

public class MpegTsHlsRemuxHostTests
{
    [Fact]
    public void MpegTsHlsRemux_IsOffByDefault()
    {
        Assert.False(new PluginConfiguration().EnableMpegTsHlsRemux);
    }
}
