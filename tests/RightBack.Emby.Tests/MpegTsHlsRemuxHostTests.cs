using RightBack.Emby;
using Xunit;

namespace RightBack.Emby.Tests;

public class MpegTsHlsRemuxHostTests
{
    [Fact]
    public void MpegTsHlsRemux_IsOffByDefault()
    {
        Assert.False(new PluginConfiguration().EnableMpegTsHlsRemux);
    }
}
