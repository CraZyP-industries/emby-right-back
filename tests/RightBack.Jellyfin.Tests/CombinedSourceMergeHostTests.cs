using RightBack.Jellyfin;
using Xunit;

namespace RightBack.Jellyfin.Tests;

public class CombinedSourceMergeHostTests
{
    [Fact]
    public void CombinedSourceMerge_IsOffByDefault_AndPreferenceOrderIsBlank()
    {
        var config = new PluginConfiguration();
        Assert.False(config.EnableCombinedSourceMerge);
        Assert.Equal(string.Empty, config.CombinedSourcePreferenceOrder);
        Assert.False(config.EnableCombinedChannelDeduplication);
    }
}
