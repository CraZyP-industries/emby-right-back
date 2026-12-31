using RightBack.Core.LiveTv;

namespace RightBack.Jellyfin.Tests;

public class HlsColdStartHostTests
{
    [Fact]
    public void JellyfinLiveHls_WaitsForSixReadableSegments_AndWarmJoinsUseTheSameGate()
    {
        var live = Read("src", "RightBack.Jellyfin", "Api", "LiveTvHlsService.cs");
        var onDemand = Read("src", "RightBack.Jellyfin", "Api", "OnDemandBroadcastService.cs");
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
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "RightBack.Jellyfin")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    }
}
