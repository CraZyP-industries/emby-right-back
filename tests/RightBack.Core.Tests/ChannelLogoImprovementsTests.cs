using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

[Collection("ChannelLogoCache")]
public class ChannelLogoImprovementsTests
{
    [Fact]
    public void Wnbc4NamedWithNetwork_ResolvesToNbc_NotIndependent()
    {
        ChannelLogoCatalog.ClearRememberedLocalStyles();
        ChannelLogoCache.Clear();

        var channel = new VirtualChannelDefinition
        {
            Id = "wnbc-4",
            Name = "WNBC 4 (NBC)",
            Number = "4",
            Tier = "local",
            Enabled = true
        };

        var key = ChannelLogoResolver.ResolveKey(channel);
        Assert.Equal("local-wnbc-4", key);

        var fromChannel = ChannelLogoResolver.StyleForChannel(channel);
        Assert.Equal("WNBC", fromChannel.CallSign);
        Assert.Equal("NBC", fromChannel.Network);
        Assert.Equal("NBC", fromChannel.Mark);
        Assert.Equal("NBC", fromChannel.Subtitle);
        Assert.NotEqual("IND", fromChannel.Mark);
        Assert.NotEqual("INDEPENDENT", fromChannel.Subtitle);

        AssertNbcBadge(ChannelLogoCatalog.ResolveStyle("local-wnbc-4-4"));
        AssertNbcBadge(ChannelLogoCatalog.ResolveStyle("local-wnbc-4"));
        AssertNbcBadge(ChannelLogoCatalog.ResolveStyle(key));
        Assert.NotEqual("IND", ChannelLogoCatalog.ResolveStyle("local-wnbc-4-4").Mark);
        Assert.DoesNotContain("INDEPENDENT", ChannelLogoCatalog.ResolveStyle("local-wnbc-4-4").Subtitle);
        Assert.DoesNotContain("WNBC-4", ChannelLogoCatalog.ResolveStyle("local-wnbc-4-4").CallSign);
    }

    [Theory]
    [InlineData("WCBS", "2", "CBS")]
    [InlineData("WNBC", "4", "NBC")]
    [InlineData("WNYW", "5", "FOX")]
    [InlineData("WABC", "7", "ABC")]
    [InlineData("WWOR", "9", "IND")]
    [InlineData("WPIX", "11", "IND")]
    [InlineData("WNET", "13", "PBS")]
    public void NycAffiliates_ResolveToCatalogNetwork(string callSign, string number, string network)
    {
        AssertAffiliateNetwork(callSign, number, network);

        var named = new VirtualChannelDefinition
        {
            Id = VirtualChannelStore.Slug(callSign + " " + number),
            Name = callSign + " " + number + " (" + network + ")",
            Number = number,
            Tier = "local",
            Enabled = true
        };
        var style = ChannelLogoResolver.StyleForChannel(named);
        Assert.Equal(callSign, style.CallSign);
        Assert.Equal(network, ChannelLogoCatalog.NormalizeNetwork(style.Network));
        if (network != "IND")
        {
            Assert.NotEqual("IND", style.Mark);
            Assert.NotEqual("INDEPENDENT", style.Subtitle);
        }

        var staleKey = "local-" + callSign.ToLowerInvariant() + "-" + number + "-" + number;
        var stale = ChannelLogoCatalog.ResolveStyle(staleKey);
        Assert.Equal(callSign, stale.CallSign);
        Assert.Equal(network, ChannelLogoCatalog.NormalizeNetwork(stale.Network));
    }

    [Fact]
    public void EveryBuiltInMarketAffiliate_KeepsItsCatalogNetwork()
    {
        int count = 0;
        foreach (var kv in LineupResolver.AllBuiltInStations())
        {
            foreach (var station in kv.Value)
            {
                AssertAffiliateNetwork(station.CallSign, station.ChannelNumber, station.Network);

                var numberedName = new VirtualChannelDefinition
                {
                    Id = "ch-" + station.CallSign.ToLowerInvariant(),
                    Name = station.CallSign + " " + station.ChannelNumber + " (" + station.Network + ")",
                    Number = station.ChannelNumber,
                    Enabled = true
                };
                var style = ChannelLogoResolver.StyleForChannel(numberedName);
                Assert.Equal(station.CallSign, style.CallSign);
                Assert.Equal(
                    ChannelLogoCatalog.NormalizeNetwork(station.Network),
                    ChannelLogoCatalog.NormalizeNetwork(style.Network));
                if (!string.Equals(station.Network, "IND", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.NotEqual("IND", ChannelLogoCatalog.NetworkMark(style.Network));
                    Assert.NotEqual("INDEPENDENT", style.Subtitle);
                }
                count++;
            }
        }
        Assert.Equal(12, LineupResolver.BuiltInDmaCodes.Count);
        Assert.True(count >= 70, "expected every built-in market affiliate, got " + count);
    }

    [Theory]
    [InlineData("KXYZ 8 (NBC)", "NBC")]
    [InlineData("KABC-7 (ABC)", "ABC")]
    [InlineData("WZZM 13 (CBS)", "CBS")]
    [InlineData("KTTV 11 (FOX)", "FOX")]
    [InlineData("KQED 9 (PBS)", "PBS")]
    [InlineData("KCWX 11 (CW)", "CW")]
    [InlineData("KRON 4 (MyNet)", "MNT")]
    public void CustomMarketChannel_UsesNetworkFromName(string name, string network)
    {
        ChannelLogoCatalog.ClearRememberedLocalStyles();
        var channel = new VirtualChannelDefinition
        {
            Id = "custom-local",
            Name = name,
            Number = "22",
            Tier = "local",
            StationAlias = network,
            Enabled = true
        };
        var key = ChannelLogoResolver.ResolveKey(channel);
        var style = ChannelLogoResolver.StyleForChannel(channel);
        Assert.Equal(network, ChannelLogoCatalog.NormalizeNetwork(style.Network));
        Assert.Equal(ChannelLogoCatalog.NetworkMark(network), style.Mark);
        Assert.NotEqual("INDEPENDENT", style.Subtitle);

        var rendered = ChannelLogoCatalog.ResolveStyle(key);
        Assert.Equal(network, ChannelLogoCatalog.NormalizeNetwork(rendered.Network));
        Assert.NotEqual("IND", rendered.Mark);
    }

    [Fact]
    public void CustomLogoDirectory_MatchesSlugCallSignAndChannelNumber_PrefersPng()
    {
        var dir = NewTempDir();
        try
        {
            var png = ChannelLogoCache.GetPng("mtv");
            File.WriteAllBytes(Path.Combine(dir, "local-wnbc-4-4.png"), png);
            File.WriteAllBytes(Path.Combine(dir, "wnbc.webp"), new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(Path.Combine(dir, "4.jpg"), new byte[] { 5, 6, 7, 8 });

            Assert.True(CustomChannelLogoStore.TryRead(dir, "local-wnbc-4-4.png", out var exact));
            Assert.Equal("image/png", exact.ContentType);
            Assert.Equal(png, exact.Bytes);

            File.Delete(Path.Combine(dir, "local-wnbc-4-4.png"));
            Assert.True(CustomChannelLogoStore.TryRead(dir, "local-wnbc-4", out var byCall));
            Assert.Equal("image/webp", byCall.ContentType);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, byCall.Bytes);

            File.Delete(Path.Combine(dir, "wnbc.webp"));
            Assert.True(CustomChannelLogoStore.TryRead(dir, "local-wnbc-4.png", out var byNumber));
            Assert.Equal("image/jpeg", byNumber.ContentType);

            File.WriteAllBytes(Path.Combine(dir, "cbs.png"), png);
            Assert.True(CustomChannelLogoStore.TryRead(dir, "cbs", out var cbs));
            Assert.Equal("cbs.png", cbs.FileName);

            File.WriteAllBytes(Path.Combine(dir, "mtv.png"), png);
            File.WriteAllBytes(Path.Combine(dir, "mtv.jpg"), new byte[] { 9 });
            Assert.True(CustomChannelLogoStore.TryRead(dir, "mtv.png", out var mtv));
            Assert.Equal("image/png", mtv.ContentType);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CustomLogoDirectory_MissingFileOrBlankPath_FallsBack()
    {
        Assert.False(CustomChannelLogoStore.TryRead("", "mtv", out _));
        Assert.False(CustomChannelLogoStore.TryRead(null, "mtv", out _));
        Assert.False(CustomChannelLogoStore.TryRead(Path.Combine(Path.GetTempPath(), "wbrb-missing-logos-" + Guid.NewGuid().ToString("N")), "mtv", out _));

        var dir = NewTempDir();
        try
        {
            Assert.False(CustomChannelLogoStore.TryRead(dir, "mtv", out _));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("../wnbc")]
    [InlineData("..\\wnbc")]
    [InlineData("foo/../../etc/passwd")]
    [InlineData("foo/bar")]
    [InlineData("foo\\bar")]
    [InlineData("wnbc\0.png")]
    public void CustomLogoDirectory_RejectsPathTraversal(string key)
    {
        Assert.False(CustomChannelLogoStore.IsSafeRequestKey(key));
        var dir = NewTempDir();
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "wnbc.png"), ChannelLogoCache.GetPng("mtv"));
            Assert.False(CustomChannelLogoStore.TryRead(dir, key, out _));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CustomLogoDirectory_RejectsSymlinkEscapingTheFolder()
    {
        var dir = NewTempDir();
        var outside = Path.Combine(Path.GetTempPath(), "wbrb-outside-logo-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            File.WriteAllBytes(outside, ChannelLogoCache.GetPng("mtv"));
            var link = Path.Combine(dir, "wnbc.png");
            File.CreateSymbolicLink(link, outside);
            Assert.False(CustomChannelLogoStore.TryRead(dir, "wnbc", out _));
            Assert.False(CustomChannelLogoStore.TryRead(dir, "local-wnbc-4", out _));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
            try { File.Delete(outside); } catch { }
        }
    }

    [Fact]
    public void CustomLogoDirectory_AllowsSymlinkThatStaysInsideTheFolder()
    {
        var dir = NewTempDir();
        try
        {
            var png = ChannelLogoCache.GetPng("mtv");
            var real = Path.Combine(dir, "real-wnbc.png");
            File.WriteAllBytes(real, png);
            File.CreateSymbolicLink(Path.Combine(dir, "wnbc.png"), real);
            Assert.True(CustomChannelLogoStore.TryRead(dir, "wnbc", out var logo));
            Assert.Equal(png, logo.Bytes);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void PublicRequestUrl_UpgradesHttpsFromForwardedProto()
    {
        const string uri = "http://emby.doylerules.org/emby/RightBack/LiveTv/guide.xmltv";
        Assert.Equal(
            "https://emby.doylerules.org/emby",
            PublicRequestUrl.FromAbsoluteUri(uri, "https", null));
        Assert.Equal(
            "https://emby.doylerules.org/emby",
            PublicRequestUrl.FromAbsoluteUri(uri, "HTTPS", null));
        Assert.Equal(
            "https://emby.doylerules.org/emby",
            PublicRequestUrl.FromAbsoluteUri(uri, "https, http", null));
        Assert.Equal(
            "http://emby.doylerules.org/emby",
            PublicRequestUrl.FromAbsoluteUri(uri, null, null));
        Assert.Equal(
            "http://emby.doylerules.org/emby",
            PublicRequestUrl.FromAbsoluteUri(uri, "http", null));
        Assert.Equal(
            "https://tv.example:8443/emby",
            PublicRequestUrl.FromAbsoluteUri(uri, "https", "tv.example:8443"));
        Assert.Equal(
            "https://cdn.example/emby",
            PublicRequestUrl.FromAbsoluteUri(uri, "https,http", "cdn.example, internal"));
        Assert.Equal(
            "http://emby.doylerules.org/emby",
            PublicRequestUrl.FromAbsoluteUri(uri, null, "evil.example/steal"));
        Assert.Equal(
            "https://emby.doylerules.org/emby",
            PublicRequestUrl.Apply("http", "emby.doylerules.org", "/emby", "https", "not a host"));
    }

    [Fact]
    public void XmltvAndM3u_UseHttpsLogoUrls_WhenForwardedProtoIsHttps()
    {
        var mtv = CableChannelCatalog.ToChannel(CableChannelCatalog.FindById("mtv")!, "33", true);
        var baseUrl = PublicRequestUrl.FromAbsoluteUri(
            "http://emby.doylerules.org/emby/RightBack/LiveTv/channels.m3u",
            "https",
            "emby.doylerules.org");
        var xml = XmltvGuideBuilder.Build(new[] { mtv }, new Dictionary<string, List<BroadcastProgram>>(), new XmltvGuideOptions { BaseUrl = baseUrl });
        var m3u = M3uPlaylistBuilder.Build(new[] { mtv }, baseUrl);
        Assert.Contains("<icon src=\"https://emby.doylerules.org/emby/RightBack/Logos/mtv.png\" />", xml);
        Assert.Contains("tvg-logo=\"https://emby.doylerules.org/emby/RightBack/Logos/mtv.png\"", m3u);
        Assert.DoesNotContain("http://emby.doylerules.org/emby/RightBack/Logos/", xml);
        Assert.DoesNotContain("http://emby.doylerules.org/emby/RightBack/Logos/", m3u);
    }

    [Fact]
    public void PluginConfigUi_ExposesCustomLogoDirectory()
    {
        var root = FindRoot();
        var html = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Configuration", "configPage.html"));
        var js = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Configuration", "configPage.js"));
        var config = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "PluginConfiguration.cs"));
        Assert.Contains("id=\"txtCustomLogoDirectory\"", html);
        Assert.Contains("CustomLogoDirectory", html);
        Assert.Contains(".png", html);
        Assert.Contains("#txtCustomLogoDirectory", js);
        Assert.Contains("config.CustomLogoDirectory", js);
        Assert.Contains("public string CustomLogoDirectory", config);

        var live = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        var combined = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));
        Assert.Contains("X-Forwarded-Proto", live);
        Assert.Contains("X-Forwarded-Host", live);
        Assert.Contains("PublicRequestUrl.FromAbsoluteUri", live);
        Assert.Contains("X-Forwarded-Proto", combined);
        Assert.Contains("PublicRequestUrl.FromAbsoluteUri", combined);
    }

    private static void AssertAffiliateNetwork(string callSign, string number, string network)
    {
        var channel = new VirtualChannelDefinition
        {
            Id = VirtualChannelStore.Slug(callSign),
            Number = number,
            Name = callSign + " (" + network + ")",
            Tier = "local",
            Enabled = true
        };
        var style = ChannelLogoResolver.StyleForChannel(channel);
        Assert.Equal(callSign, style.CallSign);
        Assert.Equal(ChannelLogoCatalog.NormalizeNetwork(network), ChannelLogoCatalog.NormalizeNetwork(style.Network));

        var keyStyle = ChannelLogoCatalog.ResolveStyle(ChannelLogoCatalog.LocalKey(callSign, number));
        Assert.Equal(ChannelLogoCatalog.NormalizeNetwork(network), ChannelLogoCatalog.NormalizeNetwork(keyStyle.Network));
    }

    private static void AssertNbcBadge(ChannelLogoStyle style)
    {
        Assert.Equal("WNBC", style.CallSign);
        Assert.Equal("NBC", style.Network);
        Assert.Equal("NBC", style.Mark);
        Assert.Equal("NBC", style.Subtitle);
        Assert.Equal("4", style.ChannelNumber);
        Assert.True(style.IsLocal);
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-logos-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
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
