using RightBack.Core.LiveTv;

namespace RightBack.Emby.Tests;

public class HlsColdStartHostTests
{
    [Fact]
    public void EmbyLiveHls_WaitsForSixReadableSegments_AndWarmJoinsUseTheSameGate()
    {
        var live = Read("src", "RightBack.Emby", "Api", "LiveTvHlsService.cs");
        var onDemand = Read("src", "RightBack.Emby", "Api", "OnDemandBroadcastService.cs");
        Assert.Contains("DecideServedPlaylist", live);
        Assert.Contains("DecideServedPlaylist", onDemand);
        Assert.Contains("session.WorkDirectory", live);
        Assert.Contains("The stream is still starting. Try again.", live);
        Assert.Equal(6, HlsPlaylistReadiness.DefaultMinInitialSegments);
        Assert.Equal(20, HlsPlaylistReadiness.DefaultColdStartTimeoutSeconds);

        var offAir = live.Substring(live.IndexOf("private object OffAirPlaylist", StringComparison.Ordinal));
        Assert.DoesNotContain("DecideServedPlaylist", offAir);
        Assert.Contains("OffAirMediaCache.BuildHlsPlaylist", offAir);
    }

    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "RightBack.Emby")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    }
}
