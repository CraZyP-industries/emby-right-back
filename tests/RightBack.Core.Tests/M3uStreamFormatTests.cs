using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class M3uStreamFormatTests
{
    private static List<VirtualChannelDefinition> Channels() => VirtualChannelStore.DefaultChannels();

    [Theory]
    [InlineData(null, M3uStreamFormat.MpegTs)]
    [InlineData("", M3uStreamFormat.MpegTs)]
    [InlineData("ts", M3uStreamFormat.MpegTs)]
    [InlineData("TS", M3uStreamFormat.MpegTs)]
    [InlineData("mpegts", M3uStreamFormat.MpegTs)]
    [InlineData("MPEGTS", M3uStreamFormat.MpegTs)]
    [InlineData("mpeg-ts", M3uStreamFormat.MpegTs)]
    [InlineData("hls", M3uStreamFormat.Hls)]
    [InlineData("HLS", M3uStreamFormat.Hls)]
    [InlineData("Hls", M3uStreamFormat.Hls)]
    public void TryParse_AcceptsKnownFormats_CaseInsensitive(string? value, M3uStreamFormat expected)
    {
        if (string.IsNullOrEmpty(value))
        {
            Assert.False(M3uStreamFormats.TryParse(value, out _));
            Assert.Equal(M3uStreamFormat.MpegTs, M3uStreamFormats.Resolve(value, null));
            return;
        }
        Assert.True(M3uStreamFormats.TryParse(value, out var format));
        Assert.Equal(expected, format);
    }

    [Fact]
    public void Resolve_QueryOverridesPluginDefault_AndUnknownFallsBackToMpegTs()
    {
        Assert.Equal(M3uStreamFormat.MpegTs, M3uStreamFormats.Resolve(null, "ts"));
        Assert.Equal(M3uStreamFormat.Hls, M3uStreamFormats.Resolve(null, "hls"));
        Assert.Equal(M3uStreamFormat.Hls, M3uStreamFormats.Resolve("hls", "ts"));
        Assert.Equal(M3uStreamFormat.MpegTs, M3uStreamFormats.Resolve("ts", "hls"));
        Assert.Equal(M3uStreamFormat.MpegTs, M3uStreamFormats.Resolve("mpegts", "hls"));
        Assert.Equal(M3uStreamFormat.Hls, M3uStreamFormats.Resolve("nope", "hls"));
        Assert.Equal(M3uStreamFormat.MpegTs, M3uStreamFormats.Resolve("nope", "nope"));
        Assert.Equal("ts", M3uStreamFormats.ToConfigValue(null));
        Assert.Equal("hls", M3uStreamFormats.ToConfigValue("HLS"));
        Assert.Equal("ts", M3uStreamFormats.ToConfigValue("mpegts"));
    }

    [Fact]
    public void M3u_DefaultsToMpegTs_AndKeepsExistingAttributes()
    {
        var m3u = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096/", "SECRET", false);
        Assert.StartsWith("#EXTM3U\n", m3u);
        Assert.Contains("#EXTINF:-1 tvg-id=\"wbrb.classic-tv\" tvg-name=\"WBRB Classic TV\" tvg-chno=\"101\" tvg-logo=\"http://emby.local:8096/RightBack/Logos/classic-tv.png\" group-title=\"Classic TV\",WBRB Classic TV", m3u);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/stream/classic-tv\n", m3u);
        Assert.DoesNotContain("/RightBack/LiveTv/hls/", m3u);
        Assert.DoesNotContain("SECRET", m3u);
        Assert.DoesNotContain("api_key=", m3u);
    }

    [Fact]
    public void M3u_FormatHls_PointsAtLivePlaylist_AndKeepsAttributes()
    {
        var format = M3uStreamFormats.Resolve("hls", "ts");
        var m3u = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096", null, false, format);
        Assert.Contains("#EXTINF:-1 tvg-id=\"wbrb.classic-tv\" tvg-name=\"WBRB Classic TV\" tvg-chno=\"101\" tvg-logo=\"http://emby.local:8096/RightBack/Logos/classic-tv.png\" group-title=\"Classic TV\",WBRB Classic TV", m3u);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/hls/classic-tv/live.m3u8\n", m3u);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/hls/movie-night/live.m3u8\n", m3u);
        Assert.DoesNotContain("/RightBack/LiveTv/stream/", m3u);
    }

    [Theory]
    [InlineData("ts")]
    [InlineData("TS")]
    [InlineData("mpegts")]
    [InlineData("MPEGTS")]
    public void M3u_FormatTs_KeepsMpegTsUrls(string query)
    {
        var format = M3uStreamFormats.Resolve(query, "hls");
        var m3u = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096", null, false, format);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/stream/classic-tv\n", m3u);
        Assert.DoesNotContain("/RightBack/LiveTv/hls/", m3u);
    }

    [Fact]
    public void M3u_IncludeToken_PreservesApiKey_OnTsAndHls()
    {
        var ts = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096", "SECRET", true);
        Assert.Contains("stream/classic-tv?api_key=SECRET", ts);

        var hls = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096", "SECRET", true, M3uStreamFormat.Hls);
        Assert.Contains("hls/classic-tv/live.m3u8?api_key=SECRET", hls);
        Assert.DoesNotContain("/stream/", hls);

        var omitted = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096", "SECRET", false, M3uStreamFormat.Hls);
        Assert.DoesNotContain("SECRET", omitted);
        Assert.DoesNotContain("api_key=", omitted);
    }

    [Theory]
    [InlineData("crt", "profile=crt")]
    [InlineData("hd-crt", "profile=hd-crt")]
    [InlineData("crt-hd", "profile=hd-crt")]
    public void M3u_Profile_IsCopiedOntoTsAndHlsUrls(string profile, string expectedQuery)
    {
        var ts = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096", "SECRET", true, M3uStreamFormat.MpegTs, profile);
        Assert.Contains("stream/classic-tv?" + expectedQuery + "&api_key=SECRET", ts);

        var hls = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096", "SECRET", true, M3uStreamFormat.Hls, profile);
        Assert.Contains("hls/classic-tv/live.m3u8?" + expectedQuery + "&api_key=SECRET", hls);

        var hlsNoToken = M3uPlaylistBuilder.Build(Channels(), "http://emby.local:8096", null, false, M3uStreamFormat.Hls, profile);
        Assert.Contains("hls/classic-tv/live.m3u8?" + expectedQuery + "\n", hlsNoToken);
        Assert.DoesNotContain("api_key=", hlsNoToken);
    }

    [Fact]
    public void CombinedM3u_HlsRewritesOnlyWbrbChannels_AndKeepsAttributes()
    {
        var channels = new List<CombinedChannel>
        {
            new CombinedChannel
            {
                Number = "101",
                Name = "WBRB Classic TV",
                Group = "We'll Be Right Back",
                TvgId = "rightback.classic-tv",
                LogoUrl = "http://emby/RightBack/Logos/classic-tv.png",
                StreamUrl = "http://emby/RightBack/LiveTv/stream/classic-tv",
                ChannelId = "classic-tv",
                IsWbrbVirtual = true
            },
            new CombinedChannel
            {
                Number = "5001",
                Name = "Pluto One",
                Group = "Pluto TV",
                TvgId = "pluto.one",
                LogoUrl = "https://img/p.png",
                StreamUrl = "https://pluto.example/one.m3u8",
                IsWbrbVirtual = false
            }
        };

        M3uStreamFormats.ApplyToCombinedChannels(channels, "http://emby", M3uStreamFormat.MpegTs);
        Assert.Equal("http://emby/RightBack/LiveTv/stream/classic-tv", channels[0].StreamUrl);
        Assert.Equal("https://pluto.example/one.m3u8", channels[1].StreamUrl);

        M3uStreamFormats.ApplyToCombinedChannels(channels, "http://emby", M3uStreamFormats.Resolve("HLS", "ts"), "crt", "SECRET", true);
        Assert.Equal("http://emby/RightBack/LiveTv/hls/classic-tv/live.m3u8?profile=crt&api_key=SECRET", channels[0].StreamUrl);
        Assert.Equal("https://pluto.example/one.m3u8", channels[1].StreamUrl);

        string m3u = CombinedLineupBuilder.BuildM3u(channels);
        Assert.Contains("tvg-id=\"rightback.classic-tv\"", m3u);
        Assert.Contains("tvg-chno=\"101\"", m3u);
        Assert.Contains("tvg-name=\"WBRB Classic TV\"", m3u);
        Assert.Contains("tvg-logo=\"http://emby/RightBack/Logos/classic-tv.png\"", m3u);
        Assert.Contains("group-title=\"We'll Be Right Back\"", m3u);
        Assert.Contains("http://emby/RightBack/LiveTv/hls/classic-tv/live.m3u8?profile=crt&api_key=SECRET", m3u);
        Assert.Contains("https://pluto.example/one.m3u8", m3u);
        Assert.Contains("tvg-id=\"pluto.one\"", m3u);
        Assert.DoesNotContain("https://pluto.example/one.m3u8?", m3u);
    }

    [Fact]
    public void CombinedM3u_FormatTs_RestoresMpegTs_AndLeavesUpstreamUntouched()
    {
        var channels = new List<CombinedChannel>
        {
            new CombinedChannel
            {
                Name = "WCBS",
                StreamUrl = "http://emby/RightBack/LiveTv/hls/wcbs/live.m3u8",
                ChannelId = "wcbs",
                IsWbrbVirtual = true
            },
            new CombinedChannel
            {
                Name = "PBS East",
                StreamUrl = "https://pbs/east.m3u8",
                IsWbrbVirtual = false
            }
        };

        M3uStreamFormats.ApplyToCombinedChannels(channels, "http://emby", M3uStreamFormats.Resolve("ts", "hls"), null, "SECRET", false);
        Assert.Equal("http://emby/RightBack/LiveTv/stream/wcbs", channels[0].StreamUrl);
        Assert.Equal("https://pbs/east.m3u8", channels[1].StreamUrl);

        string m3u = CombinedLineupBuilder.BuildM3u(channels);
        Assert.Contains("http://emby/RightBack/LiveTv/stream/wcbs\n", m3u);
        Assert.Contains("https://pbs/east.m3u8\n", m3u);
        Assert.DoesNotContain("SECRET", m3u);
    }

    [Fact]
    public void M3u_Hls_AcceptsUnicodeAndLongChannelIds_LikeTheHlsRoute()
    {
        // Xtream Codes fix: HLS accepts the same channel ids as the MPEG-TS streams, including Unicode letters and long ids.
        Assert.Equal("café", VirtualChannelStore.Slug("Café"));
        Assert.True(LiveTvHls.IsValidChannelId("café"));
        var longId = new string('a', 65);
        Assert.True(LiveTvHls.IsValidChannelId(longId));
        Assert.False(LiveTvHls.IsValidChannelId("../etc"));

        var channels = new[]
        {
            new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV", Enabled = true },
            new VirtualChannelDefinition { Id = "café", Number = "103", Name = "Cafe", Enabled = true },
            new VirtualChannelDefinition { Id = longId, Number = "104", Name = "Long Id", Enabled = true }
        };

        var m3u = M3uPlaylistBuilder.Build(channels, "http://emby.local:8096", null, false, M3uStreamFormat.Hls);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/hls/classic-tv/live.m3u8\n", m3u);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/hls/" + Uri.EscapeDataString("café") + "/live.m3u8\n", m3u);
        Assert.Contains("http://emby.local:8096/RightBack/LiveTv/hls/" + longId + "/live.m3u8\n", m3u);
        Assert.DoesNotContain("/RightBack/LiveTv/stream/", m3u);

        var combined = new List<CombinedChannel>
        {
            new CombinedChannel { Name = "Cafe", ChannelId = "café", IsWbrbVirtual = true, StreamUrl = "http://emby/RightBack/LiveTv/stream/café" }
        };
        M3uStreamFormats.ApplyToCombinedChannels(combined, "http://emby", M3uStreamFormat.Hls);
        Assert.Equal("http://emby/RightBack/LiveTv/hls/" + Uri.EscapeDataString("café") + "/live.m3u8", combined[0].StreamUrl);
    }

    [Fact]
    public void PluginConfigUi_AndRoutes_ExposeM3uStreamFormat()
    {
        var root = FindRoot();
        var html = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Configuration", "configPage.html"));
        var js = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Configuration", "configPage.js"));
        var config = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "PluginConfiguration.cs"));
        var live = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        var combined = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));

        Assert.Contains("id=\"selLiveTvM3uStreamFormat\"", html);
        Assert.Contains("value=\"ts\"", html);
        Assert.Contains("value=\"hls\"", html);
        Assert.Contains("#selLiveTvM3uStreamFormat", js);
        Assert.Contains("config.LiveTvM3uStreamFormat", js);
        Assert.Contains("public string LiveTvM3uStreamFormat", config);
        Assert.Contains("M3uStreamFormats.DefaultConfigValue", config);

        Assert.Contains("public string Format { get; set; }", live);
        Assert.Contains("public string Profile { get; set; }", live);
        Assert.Contains("M3uStreamFormats.Resolve(request.Format, config.LiveTvM3uStreamFormat)", live);
        Assert.Contains("[Route(\"/RightBack/LiveTv/channels.m3u\", \"GET\"", live);

        Assert.Contains("public string Format { get; set; }", combined);
        Assert.Contains("public string Profile { get; set; }", combined);
        Assert.Contains("public bool? IncludeToken { get; set; }", combined);
        Assert.Contains("M3uStreamFormats.ApplyToCombinedChannels", combined);
        Assert.Contains("[Route(\"/RightBack/LiveTv/Combined/channels.m3u\", \"GET\"", combined);
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not find RightBack.sln from " + AppContext.BaseDirectory);
    }
}
