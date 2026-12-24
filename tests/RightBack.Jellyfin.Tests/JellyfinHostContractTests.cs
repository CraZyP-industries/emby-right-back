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
        Assert.Contains("<Version>2.0.0</Version>", csproj);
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
        var version = plugin.GetProperty("versions")[0];
        Assert.Equal("12.0.0.0", version.GetProperty("targetAbi").GetString());
        Assert.False(string.IsNullOrWhiteSpace(version.GetProperty("version").GetString()));
        Assert.True(version.TryGetProperty("checksum", out _));
        Assert.True(version.TryGetProperty("sourceUrl", out _));
        Assert.True(version.TryGetProperty("timestamp", out _));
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
    public void BreakSegments_SpanTheConfiguredLength_AndStopAtTheNextBreak()
    {
        var chapters = new[]
        {
            new ChapterEntry(0, "Chapter 1"),
            new ChapterEntry(10 * ChapterEntry.TicksPerSecond, "WBRB Break"),
            new ChapterEntry(40 * ChapterEntry.TicksPerSecond, "WBRB Break 2")
        };
        var segments = BreakSegmentPlanner.Plan(chapters, "WBRB Break", 180, 600);
        Assert.Equal(2, segments.Count);
        Assert.Equal(10 * ChapterEntry.TicksPerSecond, segments[0].StartTicks);
        Assert.Equal(40 * ChapterEntry.TicksPerSecond, segments[0].EndTicks);
        Assert.Equal(40 * ChapterEntry.TicksPerSecond, segments[1].StartTicks);
        Assert.Equal(220 * ChapterEntry.TicksPerSecond, segments[1].EndTicks);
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
        Assert.Contains("7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15", doc);
        Assert.Contains("/emby", doc);
        Assert.Matches(new Regex("Jellyfin 12"), doc);
    }
}
