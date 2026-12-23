using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;
using RightBack.Core.Onboarding;
using RightBack.Core.Weather;

namespace RightBack.Core.Tests;

public class ChannelLogoTests
{
    [Fact]
    public void EveryBuiltInMarketAffiliate_RendersADistinctPng()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int count = 0;
        foreach (var kv in LineupResolver.AllBuiltInStations())
        {
            Assert.NotEmpty(kv.Value);
            foreach (var station in kv.Value)
            {
                var channel = LocalChannel(station);
                var key = ChannelLogoResolver.ResolveKey(channel);
                Assert.Equal(ChannelLogoCatalog.LocalKey(station.CallSign, station.ChannelNumber), key);
                Assert.True(seen.Add(key), "duplicate logo key " + key);
                AssertValidLogo(ChannelLogoCache.GetPng(key), key);
                Assert.Equal("/RightBack/Logos/" + key + ".png", ChannelLogoResolver.EffectiveLogoUrl(channel));
                count++;
            }
        }
        Assert.True(count >= 70, "expected every built-in market affiliate, got " + count);
        Assert.Equal(12, LineupResolver.BuiltInDmaCodes.Count);
    }

    [Fact]
    public void EveryCablePresetAndDefaultChannel_RendersAValidPng()
    {
        foreach (var preset in CableChannelCatalog.All)
        {
            var channel = CableChannelCatalog.ToChannel(preset, "33", true);
            var key = ChannelLogoResolver.ResolveKey(channel);
            Assert.Equal(preset.Id, key);
            AssertValidLogo(ChannelLogoCache.GetPng(key), preset.Id);
            Assert.Contains("/RightBack/Logos/" + preset.Id + ".png", ChannelLogoResolver.EffectiveLogoUrl(channel));
        }

        foreach (var channel in VirtualChannelStore.DefaultChannels())
        {
            AssertValidLogo(ChannelLogoCache.GetPng(ChannelLogoResolver.ResolveKey(channel)), channel.Id);
        }

        AssertValidLogo(ChannelLogoCache.GetPng(TvGuideChannelBuilder.ChannelId), "tv-guide");
        AssertValidLogo(ChannelLogoCache.GetPng(WeatherSlideRenderer.WeatherChannelId), "weather-local");

        foreach (var extra in new[] { "hbo", "showtime", "espn", "fx", "amc", "bravo", "history", "ae", "food-network", "hgtv", "tlc", "cnn", "adult-swim", "weather-channel", "metv", "ion" })
        {
            AssertValidLogo(ChannelLogoCache.GetPng(extra), extra);
        }
    }

    [Fact]
    public void CustomLogoUrl_TakesPrecedenceOverBuiltInLogo()
    {
        var channel = new VirtualChannelDefinition
        {
            Id = "mtv",
            Name = "MTV",
            Number = "33",
            Tier = "cable",
            LogoUrl = "https://cdn.example/custom-mtv.png"
        };
        Assert.Equal("https://cdn.example/custom-mtv.png", ChannelLogoResolver.EffectiveLogoUrl(channel));

        channel.LogoUrl = "/Items/99/Images/Primary";
        Assert.Equal("/Items/99/Images/Primary", ChannelLogoResolver.EffectiveLogoUrl(channel));

        channel.LogoUrl = "  ";
        Assert.Equal("/RightBack/Logos/mtv.png", ChannelLogoResolver.EffectiveLogoUrl(channel));
    }

    [Fact]
    public void XmltvAndM3u_EmitResolvedBuiltInLogoUrls_AndKeepCustomOverrides()
    {
        var mtv = CableChannelCatalog.ToChannel(CableChannelCatalog.FindById("mtv")!, "33", true);
        var wcbs = LocalChannel(new LocalStation("2", "WCBS", "CBS"));
        var custom = new VirtualChannelDefinition { Id = "custom", Name = "Custom", Number = "50", LogoUrl = "https://logos.example/c.png", Enabled = true };
        var channels = new[] { mtv, wcbs, custom };
        var options = new XmltvGuideOptions { BaseUrl = "http://nas:8096/emby" };
        var xml = XmltvGuideBuilder.Build(channels, new Dictionary<string, List<BroadcastProgram>>(), options);
        Assert.Contains("<icon src=\"http://nas:8096/emby/RightBack/Logos/mtv.png\" />", xml);
        Assert.Contains("<icon src=\"http://nas:8096/emby/RightBack/Logos/local-wcbs-2.png\" />", xml);
        Assert.Contains("<icon src=\"https://logos.example/c.png\" />", xml);

        var m3u = M3uPlaylistBuilder.Build(channels, "http://nas:8096/emby");
        Assert.Contains("tvg-logo=\"http://nas:8096/emby/RightBack/Logos/mtv.png\"", m3u);
        Assert.Contains("tvg-logo=\"http://nas:8096/emby/RightBack/Logos/local-wcbs-2.png\"", m3u);
        Assert.Contains("tvg-logo=\"https://logos.example/c.png\"", m3u);
    }

    [Fact]
    public void ClientLineupLogoResolution_UsesGuideOptionsResolveUrl()
    {
        var options = new XmltvGuideOptions { BaseUrl = "http://192.168.1.10:8096/emby" };
        var nick = CableChannelCatalog.ToChannel(CableChannelCatalog.FindById("nickelodeon")!, "25", true);
        var resolved = options.ResolveUrl(ChannelLogoResolver.EffectiveLogoUrl(nick));
        Assert.Equal("http://192.168.1.10:8096/emby/RightBack/Logos/nickelodeon.png", resolved);

        nick.LogoUrl = "https://example.org/nick.png";
        Assert.Equal("https://example.org/nick.png", options.ResolveUrl(ChannelLogoResolver.EffectiveLogoUrl(nick)));
    }

    [Fact]
    public void SetupWizardLocalChannels_ResolveToMarketAffiliateLogos()
    {
        var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
        {
            ZipCode = "10001",
            IncludeLocalStations = true,
            IncludeClassicCablePresets = true
        }, ZipToDmaTable.CreateStarter());
        Assert.Contains(rec.RecommendedChannels, c => c.Id == "wcbs");
        foreach (var channel in rec.RecommendedChannels)
        {
            var url = ChannelLogoResolver.EffectiveLogoUrl(channel);
            Assert.StartsWith("/RightBack/Logos/", url);
            Assert.EndsWith(".png", url);
            var key = url.Substring("/RightBack/Logos/".Length).Replace(".png", "");
            AssertValidLogo(ChannelLogoCache.GetPng(key), channel.Id);
        }
    }

    [Fact]
    public void LogoEndpointAndClientSurfaces_AreWiredInPluginSources()
    {
        var root = FindRoot();
        var logoSvc = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "ChannelLogoService.cs"));
        Assert.Contains("/RightBack/Logos/{Key}", logoSvc);
        Assert.Contains("image/png", logoSvc);
        Assert.Contains("Cache-Control", logoSvc);
        Assert.DoesNotContain("[Authenticated]", logoSvc);

        var combined = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));
        Assert.Contains("ChannelLogoResolver.EffectiveLogoUrl", combined);
        Assert.Contains("ArtworkUrl = !string.IsNullOrWhiteSpace(cur?.IconUrl) ? cur.IconUrl : ch.LogoUrl", combined);

        var live = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        Assert.Contains("HasImage", live);
        Assert.Contains("ImageUrl", live);
        Assert.Contains("ChannelLogoResolver.EffectiveLogoUrl", live);
    }

    [Fact]
    public void CachedLogo_IsReturnedQuicklyOnTheSecondHit()
    {
        ChannelLogoCache.Clear();
        var first = ChannelLogoCache.GetPng("mtv");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var second = ChannelLogoCache.GetPng("mtv");
        sw.Stop();
        Assert.Same(first, second);
        Assert.True(sw.ElapsedMilliseconds < 5, "cached logo lookup took " + sw.ElapsedMilliseconds + " ms");
    }

    private static VirtualChannelDefinition LocalChannel(LocalStation station)
    {
        return new VirtualChannelDefinition
        {
            Id = VirtualChannelStore.Slug(station.CallSign),
            Number = station.ChannelNumber,
            Name = station.CallSign + " (" + station.Network + ")",
            StationAlias = station.FillerChannelKey,
            Tier = "local",
            Enabled = true
        };
    }

    private static void AssertValidLogo(byte[] png, string label)
    {
        Assert.NotNull(png);
        Assert.True(png.Length > 200, label + " PNG too small");
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);
        Assert.Equal((byte)'N', png[2]);
        Assert.Equal((byte)'G', png[3]);
        Assert.True(PngCodec.TryReadIhdr(png, out var w, out var h), label + " IHDR");
        Assert.Equal(ChannelLogoCatalog.LogoWidth, w);
        Assert.Equal(ChannelLogoCatalog.LogoHeight, h);
        var rgba = PngCodec.TryDecodeRgba(png, out w, out h);
        Assert.NotNull(rgba);
        Assert.True(PngCodec.PixelVariance(rgba) > 50, label + " pixel variance too low");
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
        throw new InvalidOperationException("repo root not found");
    }
}
