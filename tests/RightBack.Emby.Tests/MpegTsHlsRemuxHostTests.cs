using RightBack.Core.LiveTv;
using RightBack.Emby;

namespace RightBack.Emby.Tests;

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
        var proxy = Read("src", "RightBack.Emby", "Api", "M3uProxyService.cs");
        Assert.Contains("IRequiresRequest", proxy);
        Assert.Contains("RewritePlaylist(content, source.Id, BaseUrl(), true, token, !string.IsNullOrWhiteSpace(token))", proxy);
        Assert.Contains("IncomingApiKey()", proxy);
        Assert.DoesNotContain("RewritePlaylist(content, source.Id, string.Empty, true)", proxy);

        var combined = Read("src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs");
        Assert.Contains("ApplyToCombinedChannels(lineup.Channels, BaseUrl(), config.EnableMpegTsHlsRemux, remuxToken, !string.IsNullOrWhiteSpace(remuxToken))", combined);
        Assert.Contains("ApplyToCombinedChannels(lineup.Channels, lineupBaseUrl, config.EnableMpegTsHlsRemux);", combined);
    }

    [Fact]
    public void RemuxRoutes_StayAuthenticated_AndCopyApiKeyOntoSegments()
    {
        var remux = Read("src", "RightBack.Emby", "Api", "ProxyHlsRemuxService.cs");
        Assert.Contains("[Authenticated]", remux);
        Assert.Contains("LiveTvHls.PreparePlaylist(text, apiKey)", remux);
        Assert.Contains("IncomingApiKey()", remux);
        Assert.Contains("DecideServedPlaylist(text, session.WorkDirectory, DateTime.UtcNow - started, session.IsAlive)", remux);
        Assert.DoesNotContain("session.IsAlive || !session.UsedTranscode", remux);
        Assert.Contains("ClassifyPackagerFailure", remux);
        Assert.Contains("The stream is still starting. Try again.", remux);
        Assert.Equal(6, HlsPlaylistReadiness.DefaultMinInitialSegments);
        Assert.Equal(20, HlsPlaylistReadiness.DefaultColdStartTimeoutSeconds);

        string rewritten = MpegTsHlsRemux.RewritePlaylist(
            "#EXTM3U\n#EXTINF:-1 tvg-chno=\"5001\",News\nhttps://streams.example.test/news.ts\n",
            "pluto",
            "http://media.example.test/emby",
            false,
            "fake-tuner-key",
            true);
        Assert.DoesNotContain("/RightBack/LiveTv/Proxy/hls/", rewritten);
        Assert.Contains("https://streams.example.test/news.ts", rewritten);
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
