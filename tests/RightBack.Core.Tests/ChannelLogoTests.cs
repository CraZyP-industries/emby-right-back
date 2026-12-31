using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;
using RightBack.Core.Onboarding;
using RightBack.Core.Weather;

namespace RightBack.Core.Tests;

[Collection("ChannelLogoCache")]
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
        Assert.Contains("CustomChannelLogoStore.TryRead", logoSvc);
        Assert.Contains("CustomLogoDirectory", logoSvc);
        Assert.Contains("[Unauthenticated]", logoSvc);
        Assert.DoesNotContain("[Authenticated]", logoSvc);
        Assert.Contains("using MediaBrowser.Controller.Net;", logoSvc);

        var combined = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));
        Assert.Contains("ChannelLogoResolver.EffectiveLogoUrl", combined);
        Assert.Contains("ArtworkUrl = !string.IsNullOrWhiteSpace(cur?.IconUrl) ? cur.IconUrl : ch.LogoUrl", combined);

        var live = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        Assert.Contains("HasImage", live);
        Assert.Contains("ImageUrl", live);
        Assert.Contains("ChannelLogoResolver.EffectiveLogoUrl", live);
        Assert.Contains("ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls", live);
        Assert.Contains("GuideXmlForCaller", live);
        Assert.Contains("schedules.GuideXml(BaseUrl())", live);

        var combinedSrc = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));
        Assert.Contains("ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls", combinedSrc);
        Assert.DoesNotContain("api_key=", File.ReadAllText(Path.Combine(root, "src", "RightBack.Core", "LiveTv", "LineupSchedules.cs")));
    }

    [Fact]
    public void EmbySdk_ExposesUnauthenticatedAttribute()
    {
        var attr = typeof(MediaBrowser.Controller.Net.AuthenticatedAttribute).Assembly
            .GetType("MediaBrowser.Controller.Net.UnauthenticatedAttribute");
        Assert.NotNull(attr);
        Assert.True(typeof(Attribute).IsAssignableFrom(attr));
        Assert.Null(typeof(MediaBrowser.Controller.Net.AuthenticatedAttribute).Assembly
            .GetType("MediaBrowser.Controller.Net.AllowAnonymousAttribute"));
    }

    [Fact]
    public void XmltvAndM3u_AppendApiKeyOnlyToPluginHostedLogos()
    {
        var mtv = CableChannelCatalog.ToChannel(CableChannelCatalog.FindById("mtv")!, "33", true);
        var custom = new VirtualChannelDefinition { Id = "custom", Name = "Custom", Number = "50", LogoUrl = "https://logos.example/c.png", Enabled = true };
        var channels = new[] { mtv, custom };
        var xml = XmltvGuideBuilder.Build(channels, new Dictionary<string, List<BroadcastProgram>>
        {
            ["mtv"] = new List<BroadcastProgram>
            {
                new BroadcastProgram
                {
                    Title = "Show",
                    StartUtc = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc),
                    EndUtc = new DateTime(2026, 12, 23, 13, 0, 0, DateTimeKind.Utc),
                    ImagePath = "/Items/12/Images/Primary?maxWidth=400"
                }
            }
        }, new XmltvGuideOptions { BaseUrl = "http://nas:8096/emby" });
        var m3u = M3uPlaylistBuilder.Build(channels, "http://nas:8096/emby");

        Assert.DoesNotContain("api_key=", xml);
        Assert.DoesNotContain("api_key=", m3u);

        const string pluginBase = "http://nas:8096/emby";
        var xmlKeyed = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(xml, "caller-a", pluginBase);
        var m3uKeyed = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(m3u, "caller-a", pluginBase);
        Assert.Contains("<icon src=\"http://nas:8096/emby/RightBack/Logos/mtv.png?api_key=caller-a\" />", xmlKeyed);
        Assert.Contains("<icon src=\"https://logos.example/c.png\" />", xmlKeyed);
        Assert.Contains("<icon src=\"http://nas:8096/emby/Items/12/Images/Primary?maxWidth=400\" />", xmlKeyed);
        Assert.DoesNotContain("https://logos.example/c.png?api_key=", xmlKeyed);
        Assert.DoesNotContain("/Items/12/Images/Primary?maxWidth=400&api_key=", xmlKeyed);
        Assert.Contains("tvg-logo=\"http://nas:8096/emby/RightBack/Logos/mtv.png?api_key=caller-a\"", m3uKeyed);
        Assert.Contains("tvg-logo=\"https://logos.example/c.png\"", m3uKeyed);
        Assert.DoesNotContain("https://logos.example/c.png?api_key=", m3uKeyed);

        var otherCaller = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(xml, "caller-b", pluginBase);
        Assert.Contains("api_key=caller-b", otherCaller);
        Assert.DoesNotContain("caller-a", otherCaller);
        Assert.DoesNotContain("api_key=", xml);

        Assert.Equal(xml, ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(xml, null, pluginBase));
        Assert.Equal(xml, ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(xml, "  ", pluginBase));
        Assert.Equal("https://logos.example/c.png", ChannelLogoUrlAuth.AppendApiKey("https://logos.example/c.png", "secret", pluginBase));
        Assert.Equal("/RightBack/Logos/mtv.png?api_key=a%20b", ChannelLogoUrlAuth.AppendApiKey("/RightBack/Logos/mtv.png", "a b"));
        Assert.Equal(
            "https://cdn.example/RightBack/Logos/mtv.png",
            ChannelLogoUrlAuth.AppendApiKey("https://cdn.example/RightBack/Logos/mtv.png", "secret", pluginBase));
        Assert.DoesNotContain(
            "api_key=",
            ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(
                "<icon src=\"https://cdn.example/RightBack/Logos/mtv.png\" />",
                "secret",
                pluginBase));
        Assert.True(ChannelLogoUrlAuth.IsPluginHostedLogoUrl("http://nas:8096/RightBack/Logos/mtv.png"));
        Assert.True(ChannelLogoUrlAuth.IsPluginHostedLogoUrl("/emby/RightBack/Logos/mtv.png"));
        Assert.True(ChannelLogoUrlAuth.IsPluginLocalLogoUrl("http://nas:8096/emby/RightBack/Logos/mtv.png", pluginBase));
        Assert.False(ChannelLogoUrlAuth.IsPluginLocalLogoUrl("https://cdn.example/RightBack/Logos/mtv.png", pluginBase));
        Assert.False(ChannelLogoUrlAuth.IsPluginHostedLogoUrl("http://nas:8096/emby/Items/12/Images/Primary"));
    }

    [Fact]
    public void CachedGuideXml_StaysTokenFree_WhenCallersHaveDifferentApiKeys()
    {
        var mtv = CableChannelCatalog.ToChannel(CableChannelCatalog.FindById("mtv")!, "33", true);
        var schedules = new LineupSchedules(new[] { mtv }, DateTime.UtcNow, DateTime.UtcNow.AddHours(2));
        schedules.Set(mtv.Id, new List<BroadcastProgram>(), 0);
        var cached = schedules.GuideXml("http://nas:8096/emby");
        var cachedText = System.Text.Encoding.UTF8.GetString(cached);
        Assert.Contains("/RightBack/Logos/mtv.png", cachedText);
        Assert.DoesNotContain("api_key=", cachedText);

        var callerA = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(cachedText, "token-aaa", "http://nas:8096/emby");
        var callerB = ChannelLogoUrlAuth.AppendApiKeyToPluginLogoUrls(cachedText, "token-bbb", "http://nas:8096/emby");
        Assert.Contains("api_key=token-aaa", callerA);
        Assert.DoesNotContain("token-bbb", callerA);
        Assert.Contains("api_key=token-bbb", callerB);
        Assert.DoesNotContain("token-aaa", callerB);

        var cachedAgain = System.Text.Encoding.UTF8.GetString(schedules.GuideXml("http://nas:8096/emby"));
        Assert.Equal(cachedText, cachedAgain);
        Assert.DoesNotContain("token-aaa", cachedAgain);
        Assert.DoesNotContain("token-bbb", cachedAgain);
        Assert.Same(cached, schedules.GuideXml("http://nas:8096/emby"));
    }

    [Fact]
    public void HolidayPrefixedKeys_UseTheHolidayNameAndStayInsideThePill()
    {
        Assert.Equal("CHRISTMAS", ChannelLogoCatalog.ResolveStyle("christmas").Title);
        Assert.Equal("CHRISTMAS", ChannelLogoCatalog.ResolveStyle("holiday-christmas").Title);
        Assert.Equal("HALLOWEEN", ChannelLogoCatalog.ResolveStyle("holiday-halloween").Title);
        Assert.Equal("THANKSGIVING", ChannelLogoCatalog.ResolveStyle("holiday-thanksgiving").Title);
        Assert.Equal("VALENTINES", ChannelLogoCatalog.ResolveStyle("holiday-valentines").Title);
        Assert.Equal("HANUKKAH", ChannelLogoCatalog.ResolveStyle("holiday-hanukkah").Title);

        var keys = new[]
        {
            "holiday-christmas",
            "holiday-halloween",
            "holiday-thanksgiving",
            "holiday-valentines",
            "holiday-new-years",
            "holiday-easter",
            "holiday-dia-de-los-muertos",
            "holiday-hanukkah",
            "holiday-independence-day",
            "holiday-mardi-gras",
            "holiday-mothers-day",
            "holiday-lunar-new-year",
            "custom-super-long-holiday-channel-slug-that-must-wrap-or-shrink"
        };
        foreach (var key in keys)
        {
            AssertLogoTitleFitsPill(key);
        }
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

    private static void AssertLogoTitleFitsPill(string key)
    {
        var png = ChannelLogoRenderer.RenderPng(key);
        AssertValidLogo(png, key);
        var rgba = PngCodec.TryDecodeRgba(png, out var w, out var h);
        Assert.NotNull(rgba);
        Assert.Equal(320, w);
        Assert.Equal(180, h);
        var style = ChannelLogoCatalog.ResolveStyle(key);

        for (int y = 0; y < h; y++)
        {
            Assert.False(IsForegroundText(rgba, w, 319, y, style), key + " text pixel at x=319 y=" + y);
            for (int x = 293; x < w; x++)
            {
                Assert.False(IsForegroundText(rgba, w, x, y, style), key + " title overflow at x=" + x + " y=" + y);
            }
        }

        // Outer pill right edge sits at x=309; title overflow used to cut through this border.
        Assert.False(IsForegroundText(rgba, w, 309, 90, style), key + " right pill border overwritten at x=309");
        int border = ((90 * w) + 309) * 4;
        Assert.Equal(style.BgR, rgba[border]);
        Assert.Equal(style.BgG, rgba[border + 1]);
        Assert.Equal(style.BgB, rgba[border + 2]);
        Assert.Equal(255, rgba[border + 3]);
    }

    private static bool IsForegroundText(byte[] rgba, int width, int x, int y, ChannelLogoStyle style)
    {
        int o = (y * width + x) * 4;
        return rgba[o] == style.FgR && rgba[o + 1] == style.FgG && rgba[o + 2] == style.FgB && rgba[o + 3] == 255;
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
