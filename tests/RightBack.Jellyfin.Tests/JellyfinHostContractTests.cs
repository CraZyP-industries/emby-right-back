using System.Text.Json;
using System.Text.RegularExpressions;
using RightBack.Core.Models;
using RightBack.Jellyfin;
using RightBack.Jellyfin.Api;
using RightBack.Jellyfin.MediaSegments;

namespace RightBack.Jellyfin.Tests;

public class JellyfinHostContractTests
{
    private static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
            {
                dir = dir.Parent;
            }
            return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));

    [Fact]
    public void PluginId_IsFixed_AndDifferentFromTheEmbyPlugin()
    {
        Assert.Equal("7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15", Plugin.PluginId);
        Assert.NotEqual("b7d484d4-4e2a-45b2-af81-be8376a07cee", Plugin.PluginId);
        var plugin = Read("src", "RightBack.Jellyfin", "Plugin.cs");
        Assert.Contains("7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15", plugin);
        Assert.DoesNotContain("b7d484d4-4e2a-45b2-af81-be8376a07cee", plugin);
        var emby = Read("src", "RightBack.Emby", "Plugin.cs");
        Assert.Contains("b7d484d4-4e2a-45b2-af81-be8376a07cee", emby);
    }

    [Fact]
    public void Project_TargetsNet10_AndReferencesCore()
    {
        var csproj = Read("src", "RightBack.Jellyfin", "RightBack.Jellyfin.csproj");
        Assert.Contains("<TargetFramework>net10.0</TargetFramework>", csproj);
        Assert.Contains("RightBack.Core.csproj", csproj);
        Assert.Contains("Jellyfin.Controller", csproj);
        Assert.Contains("12.0.0", csproj);
        Assert.Contains("<Version>2.3.2</Version>", csproj);
        Assert.Contains("<AssemblyVersion>2.3.2.0</AssemblyVersion>", csproj);
        Assert.Contains("<FileVersion>2.3.2.0</FileVersion>", csproj);
    }

    [Fact]
    public void Controller_DeclaresTheRequiredRoutes()
    {
        var src = Read("src", "RightBack.Jellyfin", "Api", "RightBackController.cs");
        foreach (var route in new[]
        {
            "/RightBack/Capabilities",
            "/RightBack/Lineup",
            "/RightBack/Logos/{key}",
            "/Filler/Break",
            "/Filler/Clips",
            "/RightBack/Client/Lineup",
            "/RightBack/Client/TopShelf",
            "/RightBack/LiveTv/channels.m3u",
            "/RightBack/LiveTv/guide.xml",
            "/RightBack/LiveTv/stream/{channelId}",
            "/RightBack/LiveTv/hls/{channelId}/live.m3u8",
            "/RightBack/LiveTv/hls/{channelId}/release",
            "/RightBack/LiveTv/hls/release",
            "/RightBack/OnDemand/Sessions",
            "/RightBack/OnDemand/{sessionId}/stream",
            "/RightBack/OnDemand/{sessionId}/live.m3u8",
            "/RightBack/OnDemand/{sessionId}/channels.m3u",
            "/RightBack/OnDemand/{sessionId}/Stop"
        })
        {
            Assert.Contains(route, src);
        }
        Assert.Contains("[AllowAnonymous]", src);
        Assert.Contains("Policies.RequiresElevation", src);
        Assert.DoesNotContain("/emby/", src);
        Assert.Contains("BindAsync<GetRightBackLiveTvHardwareAccel>", src);
        Assert.Contains("Response.Headers[header.Key]", src);
    }

    [Fact]
    public void ConfigPage_UsesTheJellyfinPluginId()
    {
        var js = Read("src", "RightBack.Jellyfin", "Configuration", "configPage.js");
        var html = Read("src", "RightBack.Jellyfin", "Configuration", "configPage.html");
        Assert.Contains("7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15", js);
        Assert.DoesNotContain("b7d484d4-4e2a-45b2-af81-be8376a07cee", js);
        Assert.Contains("Media Segments", html);
        Assert.Contains("wbrbUnsupportedFileJobs", html);
        Assert.Contains("data-controller=\"__plugin/rightbackconfig.js\"", html);
        Assert.Contains("?ApiKey=YOUR_KEY", html);
        Assert.DoesNotContain("?api_key=YOUR_KEY", html);
        Assert.Contains("value=\"DirectEmby\"", html);
        Assert.DoesNotContain("DirectJellyfin", html);
        Assert.Contains("Jellyfin Collections", js);
        Assert.DoesNotContain("Emby Collections", js);
        Assert.DoesNotContain("getUrl('')", js);
        Assert.Contains("function jellyfinBaseUrl()", js);
        Assert.Contains("ApiClient.getUrl('RightBack')", js);
        Assert.Contains("id=\"chkProxyLanguageEnglishOnly\"", html);
        Assert.Contains("id=\"chkProxyLanguageIncludeUnknown\"", html);
        Assert.Contains("Commercial skip = None", html);
    }

    [Fact]
    public void PluginConfiguration_LanguageFilterDefaults_KeepUnknownChannelsEnabled()
    {
        var config = new PluginConfiguration();
        Assert.False(config.ProxyLanguageEnglishOnly);
        Assert.Equal(string.Empty, config.ProxyLanguageAllowedLanguages);
        Assert.True(config.ProxyLanguageIncludeUnknown);
        Assert.Equal(string.Empty, config.ProxyChannelOverridesJson);
        Assert.Equal(string.Empty, config.ProxyChannelLanguageTagsJson);
        Assert.True(config.ProxyLanguageAutoTagUntagged);

        config.ProxyLanguageEnglishOnly = true;
        config.ProxyLanguageAllowedLanguages = "en, es";
        config.ProxyLanguageIncludeUnknown = false;
        config.ProxyChannelOverridesJson = "[{\"sourceId\":\"pluto\",\"key\":\"pluto|uni\",\"enabled\":true}]";
        Assert.True(config.ProxyLanguageEnglishOnly);
        Assert.Equal("en, es", config.ProxyLanguageAllowedLanguages);
        Assert.False(config.ProxyLanguageIncludeUnknown);
        Assert.Contains("pluto|uni", config.ProxyChannelOverridesJson);
    }

    [Fact]
    public void Manifest_HasTheJellyfinRepositorySchema()
    {
        var json = Read("meta", "jellyfin-manifest.json");
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        var plugin = doc.RootElement[0];
        Assert.Equal(Plugin.PluginId, plugin.GetProperty("guid").GetString());
        Assert.Equal("We'll Be Right Back", plugin.GetProperty("name").GetString());
        var versions = plugin.GetProperty("versions");
        Assert.True(versions.GetArrayLength() >= 23);
        var version = versions[0];
        Assert.Equal("2.3.2.0", version.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", version.GetProperty("targetAbi").GetString());
        Assert.False(string.IsNullOrWhiteSpace(version.GetProperty("checksum").GetString()));
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.3.2/rightback-jellyfin_2.3.2.zip",
            version.GetProperty("sourceUrl").GetString());
        Assert.False(string.IsNullOrWhiteSpace(version.GetProperty("timestamp").GetString()));
        var previousJellyfin231 = versions[1];
        Assert.Equal("2.3.1.0", previousJellyfin231.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin231.GetProperty("targetAbi").GetString());
        Assert.Equal("ce6b9ecd14c0ef4b3972f2442e6c8682", previousJellyfin231.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.3.1/rightback-jellyfin_2.3.1.zip",
            previousJellyfin231.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-31T23:47:31Z", previousJellyfin231.GetProperty("timestamp").GetString());
        var previousJellyfin230 = versions[2];
        Assert.Equal("2.3.0.0", previousJellyfin230.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin230.GetProperty("targetAbi").GetString());
        Assert.Equal("3b892d2abaac5bc09ca5b0a614b6548c", previousJellyfin230.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.3.0/rightback-jellyfin_2.3.0.zip",
            previousJellyfin230.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-31T20:47:30Z", previousJellyfin230.GetProperty("timestamp").GetString());
        var previousJellyfin2210 = versions[3];
        Assert.Equal("2.2.10.0", previousJellyfin2210.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin2210.GetProperty("targetAbi").GetString());
        Assert.Equal("77d7dcc29538f35ee977807661206e52", previousJellyfin2210.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.10/rightback-jellyfin_2.2.10.zip",
            previousJellyfin2210.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-31T17:15:00Z", previousJellyfin2210.GetProperty("timestamp").GetString());
        var previousJellyfin229 = versions[4];
        Assert.Equal("2.2.9.0", previousJellyfin229.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin229.GetProperty("targetAbi").GetString());
        Assert.Equal("60a3adbed663f9fb89d9ef8767f9b3ab", previousJellyfin229.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.9/rightback-jellyfin_2.2.9.zip",
            previousJellyfin229.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-31T14:45:00Z", previousJellyfin229.GetProperty("timestamp").GetString());
        var previousJellyfin228 = versions[5];
        Assert.Equal("2.2.8.0", previousJellyfin228.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin228.GetProperty("targetAbi").GetString());
        Assert.Equal("fd203b274f71f36bafc17ea7157f64a5", previousJellyfin228.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.8/rightback-jellyfin_2.2.8.zip",
            previousJellyfin228.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-31T09:20:00Z", previousJellyfin228.GetProperty("timestamp").GetString());
        var previousJellyfin227 = versions[6];
        Assert.Equal("2.2.7.0", previousJellyfin227.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin227.GetProperty("targetAbi").GetString());
        Assert.Equal("da9968452b021fa2ea92c859e8936b07", previousJellyfin227.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.7/rightback-jellyfin_2.2.7.zip",
            previousJellyfin227.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-31T02:18:18Z", previousJellyfin227.GetProperty("timestamp").GetString());
        var previousJellyfin226 = versions[7];
        Assert.Equal("2.2.6.0", previousJellyfin226.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin226.GetProperty("targetAbi").GetString());
        Assert.Equal("86f1d2c10d369f33ca5d0663660af2b9", previousJellyfin226.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.6/rightback-jellyfin_2.2.6.zip",
            previousJellyfin226.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-30T20:52:01Z", previousJellyfin226.GetProperty("timestamp").GetString());
        var previousJellyfin225 = versions[8];
        Assert.Equal("2.2.5.0", previousJellyfin225.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin225.GetProperty("targetAbi").GetString());
        Assert.Equal("5baa10a90330bef2b1f1d36b8f1f5cce", previousJellyfin225.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.5/rightback-jellyfin_2.2.5.zip",
            previousJellyfin225.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-27T02:50:12Z", previousJellyfin225.GetProperty("timestamp").GetString());
        var previousJellyfin224 = versions[9];
        Assert.Equal("2.2.4.0", previousJellyfin224.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin224.GetProperty("targetAbi").GetString());
        Assert.Equal("1a82ddffb9129c1f1cb68f4883ff1fae", previousJellyfin224.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.4/rightback-jellyfin_2.2.4.zip",
            previousJellyfin224.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-26T23:57:52Z", previousJellyfin224.GetProperty("timestamp").GetString());
        var previousJellyfin223 = versions[10];
        Assert.Equal("2.2.3.0", previousJellyfin223.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin223.GetProperty("targetAbi").GetString());
        Assert.Equal("3abc946742b8cb6b611e8e2187d3f612", previousJellyfin223.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.3/rightback-jellyfin_2.2.3.zip",
            previousJellyfin223.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-26T21:53:51Z", previousJellyfin223.GetProperty("timestamp").GetString());
        var previousJellyfin222 = versions[11];
        Assert.Equal("2.2.2.0", previousJellyfin222.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin222.GetProperty("targetAbi").GetString());
        Assert.Equal("058125f7680a1ae6840d9940ff9e9dc4", previousJellyfin222.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.2/rightback-jellyfin_2.2.2.zip",
            previousJellyfin222.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-26T16:56:20Z", previousJellyfin222.GetProperty("timestamp").GetString());
        var previousJellyfin221 = versions[12];
        Assert.Equal("2.2.1.0", previousJellyfin221.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previousJellyfin221.GetProperty("targetAbi").GetString());
        Assert.Equal("476fe39fe96966d5ceb443d3e649b98e", previousJellyfin221.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.1/rightback-jellyfin_2.2.1.zip",
            previousJellyfin221.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-26T15:06:20Z", previousJellyfin221.GetProperty("timestamp").GetString());
        var previous = versions[13];
        Assert.Equal("2.2.0.0", previous.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", previous.GetProperty("targetAbi").GetString());
        Assert.Equal("ee76c4a4689ab62268686932ad52aa3f", previous.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.2.0/rightback-jellyfin_2.2.0.zip",
            previous.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-25T16:23:01Z", previous.GetProperty("timestamp").GetString());
        var earlier = versions[14];
        Assert.Equal("2.1.4.0", earlier.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", earlier.GetProperty("targetAbi").GetString());
        Assert.Equal("6e1a6c639937b510f68f685bc9953ebc", earlier.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.1.4/rightback-jellyfin_2.1.4.zip",
            earlier.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-25T09:39:41Z", earlier.GetProperty("timestamp").GetString());
        var older = versions[15];
        Assert.Equal("2.1.3.0", older.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", older.GetProperty("targetAbi").GetString());
        Assert.Equal("27dac2fc692d8323b0c088f9fa4d02ce", older.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.1.3/rightback-jellyfin_2.1.3.zip",
            older.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-25T07:18:47Z", older.GetProperty("timestamp").GetString());
        var oldestJellyfin212 = versions[16];
        Assert.Equal("2.1.2.0", oldestJellyfin212.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", oldestJellyfin212.GetProperty("targetAbi").GetString());
        Assert.Equal("c6ed145071711202ca7d42982f6def75", oldestJellyfin212.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.1.2/rightback-jellyfin_2.1.2.zip",
            oldestJellyfin212.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-25T05:53:40Z", oldestJellyfin212.GetProperty("timestamp").GetString());
        var oldestJellyfin211 = versions[17];
        Assert.Equal("2.1.1.0", oldestJellyfin211.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", oldestJellyfin211.GetProperty("targetAbi").GetString());
        Assert.Equal("51f8b98bff615e1c40e0ae9775ef2342", oldestJellyfin211.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.1.1/rightback-jellyfin_2.1.1.zip",
            oldestJellyfin211.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-25T04:27:37Z", oldestJellyfin211.GetProperty("timestamp").GetString());
        var oldestJellyfin210 = versions[18];
        Assert.Equal("2.1.0.0", oldestJellyfin210.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", oldestJellyfin210.GetProperty("targetAbi").GetString());
        Assert.Equal("9d16a73844209978e9b1a1d85ad9744f", oldestJellyfin210.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.1.0/rightback-jellyfin_2.1.0.zip",
            oldestJellyfin210.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-25T03:06:03Z", oldestJellyfin210.GetProperty("timestamp").GetString());
        var oldestJellyfin203 = versions[19];
        Assert.Equal("2.0.3.0", oldestJellyfin203.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", oldestJellyfin203.GetProperty("targetAbi").GetString());
        Assert.Equal("5544cfe901f36a6a9a5249642c188159", oldestJellyfin203.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.0.3/rightback-jellyfin_2.0.3.zip",
            oldestJellyfin203.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-25T01:15:55Z", oldestJellyfin203.GetProperty("timestamp").GetString());
        var oldestJellyfin202 = versions[20];
        Assert.Equal("2.0.2.0", oldestJellyfin202.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", oldestJellyfin202.GetProperty("targetAbi").GetString());
        Assert.Equal("7070c45ce3086ee1149974a95b05bed9", oldestJellyfin202.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.0.2/rightback-jellyfin_2.0.2.zip",
            oldestJellyfin202.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-24T23:54:00Z", oldestJellyfin202.GetProperty("timestamp").GetString());
        var oldestJellyfin201 = versions[21];
        Assert.Equal("2.0.1.0", oldestJellyfin201.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", oldestJellyfin201.GetProperty("targetAbi").GetString());
        Assert.Equal("1d14e1207c550575ba6c7f5fbfa80d10", oldestJellyfin201.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.0.1/rightback-jellyfin_2.0.1.zip",
            oldestJellyfin201.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-24T18:58:45Z", oldestJellyfin201.GetProperty("timestamp").GetString());
        var original = versions[22];
        Assert.Equal("2.0.0.0", original.GetProperty("version").GetString());
        Assert.Equal("12.0.0.0", original.GetProperty("targetAbi").GetString());
        Assert.Equal("8fd51b4a28e83693ca0fd13963413866", original.GetProperty("checksum").GetString());
        Assert.Equal(
            "https://github.com/CraZyP-industries/emby-right-back/releases/download/jellyfin-v2.0.0/rightback-jellyfin_2.0.0.zip",
            original.GetProperty("sourceUrl").GetString());
        Assert.Equal("2026-12-24T16:16:00Z", original.GetProperty("timestamp").GetString());
    }

    [Fact]
    public void BuildYaml_ListsBothPluginAssemblies()
    {
        var yaml = Read("build.yaml");
        Assert.Contains("7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15", yaml);
        Assert.Contains("12.0.0.0", yaml);
        Assert.Contains("RightBack.Jellyfin.dll", yaml);
        Assert.Contains("RightBack.Core.dll", yaml);
        Assert.Contains("net10.0", yaml);
        Assert.Contains("version: \"2.3.2\"", yaml);
    }

    [Fact]
    public void ApiKeyRewrite_UsesTheNameJellyfin12Accepts()
    {
        var rewritten = JellyfinApiKey.Rewrite("http://host/RightBack/LiveTv/stream/nbc?api_key=abc&x=1");
        Assert.Contains("ApiKey=abc", rewritten);
        Assert.DoesNotContain("api_key=", rewritten);
        Assert.Equal("ApiKey=abc", JellyfinApiKey.Rewrite("ApiKey=abc"));
    }

    [Fact]
    public void BreakSegments_AreNearZeroLengthMarkers_AndStayPositive()
    {
        var chapters = new[]
        {
            new ChapterEntry(0, "Chapter 1"),
            new ChapterEntry(10 * ChapterEntry.TicksPerSecond, "WBRB Break"),
            new ChapterEntry(40 * ChapterEntry.TicksPerSecond, "WBRB Break 2")
        };
        var segments = BreakSegmentPlanner.Plan(chapters, "WBRB Break", 600);
        Assert.Equal(BreakSegmentPlanner.MarkerDurationTicks, TimeSpan.FromMilliseconds(1).Ticks);
        Assert.Equal(2, segments.Count);
        Assert.Equal(10 * ChapterEntry.TicksPerSecond, segments[0].StartTicks);
        Assert.Equal(segments[0].StartTicks + BreakSegmentPlanner.MarkerDurationTicks, segments[0].EndTicks);
        Assert.Equal(40 * ChapterEntry.TicksPerSecond, segments[1].StartTicks);
        Assert.Equal(segments[1].StartTicks + BreakSegmentPlanner.MarkerDurationTicks, segments[1].EndTicks);
        Assert.All(segments, segment =>
        {
            Assert.True(segment.EndTicks > segment.StartTicks);
            Assert.Equal(BreakSegmentPlanner.MarkerDurationTicks, segment.EndTicks - segment.StartTicks);
            Assert.True(segment.EndTicks - segment.StartTicks < ChapterEntry.TicksPerSecond);
        });
    }

    [Fact]
    public void BreakSegments_ClampToRuntime_AndDropAMarkerThatCannotStayPositive()
    {
        var nearEnd = new[]
        {
            new ChapterEntry(599 * ChapterEntry.TicksPerSecond + (ChapterEntry.TicksPerSecond - BreakSegmentPlanner.MarkerDurationTicks / 2), "WBRB Break")
        };
        var clamped = BreakSegmentPlanner.Plan(nearEnd, "WBRB Break", 600);
        Assert.Single(clamped);
        Assert.True(clamped[0].EndTicks > clamped[0].StartTicks);
        Assert.Equal(600 * ChapterEntry.TicksPerSecond, clamped[0].EndTicks);
        Assert.True(clamped[0].EndTicks - clamped[0].StartTicks < BreakSegmentPlanner.MarkerDurationTicks);

        var atRuntime = new[]
        {
            new ChapterEntry(600 * ChapterEntry.TicksPerSecond, "WBRB Break")
        };
        Assert.Empty(BreakSegmentPlanner.Plan(atRuntime, "WBRB Break", 600));
    }

    [Fact]
    public void OriginalFiller_JellyfinHasNoManualScanEndpoint()
    {
        Assert.DoesNotContain("Debug/ScanItem", Read("src", "RightBack.Jellyfin", "Api", "RightBackController.cs"));
        Assert.DoesNotContain("Debug/Repair", Read("src", "RightBack.Jellyfin", "Api", "RightBackController.cs"));
    }

    [Fact]
    public void Docs_CoverRepositoryInstallAndTheJellyfin12Upgrade()
    {
        var doc = Read("docs", "JELLYFIN-V2.md");
        Assert.Contains("Dashboard", doc);
        Assert.Contains("Plugins", doc);
        Assert.Contains("Repositories", doc);
        Assert.Contains("ApiKey", doc);
        Assert.Contains("Media Segments", doc);
        Assert.Contains("1 ms", doc);
        Assert.Contains("Commercial skip = None", doc);
        Assert.Contains("7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15", doc);
        Assert.Contains("/emby", doc);
        Assert.Matches(new Regex("Jellyfin 12"), doc);
    }
}
