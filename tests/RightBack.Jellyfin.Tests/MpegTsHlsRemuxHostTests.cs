using RightBack.Core.LiveTv;
using RightBack.Jellyfin;
using RightBack.Jellyfin.Api;

namespace RightBack.Jellyfin.Tests;

public class MpegTsHlsRemuxHostTests
{
    [Fact]
    public void MpegTsHlsRemux_IsOffByDefault()
    {
        Assert.False(new PluginConfiguration().EnableMpegTsHlsRemux);
    }

    [Fact]
    public void ProxyM3u_RewritesRemuxUrlsWithBaseUrlAndCallerApiKey()
    {
        var proxy = Read("src", "RightBack.Jellyfin", "Api", "M3uProxyService.cs");
        Assert.Contains("RewritePlaylist(content, source.Id, BaseUrl(), true, token, !string.IsNullOrWhiteSpace(token))", proxy);
        Assert.Contains("IncomingApiKey()", proxy);
        Assert.DoesNotContain("RewritePlaylist(content, source.Id, string.Empty, true)", proxy);

        var controller = Read("src", "RightBack.Jellyfin", "Api", "RightBackController.cs");
        Assert.Contains("new M3uProxyService { Call = call }", controller);
        Assert.Contains("[Authorize]", controller);

        var combined = Read("src", "RightBack.Jellyfin", "Api", "CombinedLiveTvService.cs");
        Assert.Contains("ApplyToCombinedChannels(lineup.Channels, BaseUrl(), config.EnableMpegTsHlsRemux, remuxToken, !string.IsNullOrWhiteSpace(remuxToken))", combined);
        Assert.Contains("ApplyToCombinedChannels(lineup.Channels, lineupBaseUrl, config.EnableMpegTsHlsRemux);", combined);
        Assert.DoesNotContain("ApplyDirectHlsToClientChannels", combined);
        Assert.DoesNotContain("AdvertiseRemuxDirectHls", combined);
    }

    [Fact]
    public void RemuxRoutes_StayAuthorized_AndRewriteApiKeyForJellyfin()
    {
        var remux = Read("src", "RightBack.Jellyfin", "Api", "ProxyHlsRemuxService.cs");
        Assert.Contains("[Authenticated]", remux);
        Assert.Contains("LiveTvHls.PreparePlaylist(text, apiKey)", remux);
        Assert.Contains("IncomingApiKey()", remux);
        Assert.Contains("DecideServedPlaylist(text, session.WorkDirectory, DateTime.UtcNow - started, session.IsAlive)", remux);
        Assert.DoesNotContain("session.IsAlive || !session.UsedTranscode", remux);
        Assert.Contains("ClassifyPackagerFailure", remux);
        Assert.Contains("The stream is still starting. Try again.", remux);
        Assert.Equal(6, HlsPlaylistReadiness.DefaultMinInitialSegments);
        Assert.Equal(20, HlsPlaylistReadiness.DefaultColdStartTimeoutSeconds);

        string rewritten = MpegTsHlsRemux.BuildPlaylistUrl("http://media.example.test", "pluto", "5001", "fake-tuner-key", true);
        Assert.Contains("api_key=fake-tuner-key", rewritten);
        Assert.Contains("ApiKey=fake-tuner-key", JellyfinApiKey.Rewrite(rewritten));
        Assert.DoesNotContain("api_key=", JellyfinApiKey.Rewrite(rewritten));

        string off = MpegTsHlsRemux.RewritePlaylist(
            "#EXTM3U\n#EXTINF:-1 tvg-chno=\"5001\",News\nhttps://streams.example.test/news.ts\n",
            "pluto",
            "http://media.example.test",
            false,
            "fake-tuner-key",
            true);
        Assert.DoesNotContain("/RightBack/LiveTv/Proxy/hls/", off);
    }

    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    }
}
