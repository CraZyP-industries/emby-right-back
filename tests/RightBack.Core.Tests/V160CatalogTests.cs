using System.Text.Json;
using System.Text.RegularExpressions;

namespace RightBack.Core.Tests;

public class V160CatalogTests
{
    private static string Root => V160LiveStateTests.FindRepoRoot();

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));

    private static JsonElement Entry() => JsonDocument.Parse(Read("meta", "emby-catalog-entry.json")).RootElement;

    [Fact]
    public void CatalogEntry_IsValidJson_WithTheFieldsTheCatalogFormNeeds()
    {
        var e = Entry();
        foreach (var key in new[] { "name", "guid", "version", "releaseClass", "targetSystem", "packageType", "category", "targetFileName", "owner", "license", "website", "shortDescription", "overview", "requiredServerVersion", "changelog" })
        {
            Assert.False(string.IsNullOrWhiteSpace(e.GetProperty(key).GetString()), key);
        }
        Assert.Equal("Server", e.GetProperty("targetSystem").GetString());
        Assert.Equal("Userinstalled", e.GetProperty("packageType").GetString());
        Assert.Equal("RightBack.Emby.dll", e.GetProperty("targetFileName").GetString());
        Assert.Equal("CraZyP Productions", e.GetProperty("owner").GetString());
        Assert.Equal("MIT", e.GetProperty("license").GetString());
    }

    [Fact]
    public void CatalogEntry_UsesTheUnchangedPluginId_AndName()
    {
        var e = Entry();
        Assert.Equal("b7d484d4-4e2a-45b2-af81-be8376a07cee", e.GetProperty("guid").GetString());
        Assert.Equal("We'll Be Right Back", e.GetProperty("name").GetString());
        var plugin = Read("src", "RightBack.Emby", "Plugin.cs");
        Assert.Contains("new Guid(\"b7d484d4-4e2a-45b2-af81-be8376a07cee\")", plugin);
        Assert.Contains("public override string Name => \"We'll Be Right Back\";", plugin);
        Assert.Contains("CraZyP Productions", plugin);
        Assert.Contains("\"MIT\"", plugin);
        Assert.Contains("public override string Description => CatalogDescription;", plugin);
    }

    [Fact]
    public void Versions_AllMatchTheRelease()
    {
        Assert.Equal("1.15.10.0", Entry().GetProperty("version").GetString());
        foreach (var proj in new[] { new[] { "src", "RightBack.Emby", "RightBack.Emby.csproj" }, new[] { "src", "RightBack.Core", "RightBack.Core.csproj" } })
        {
            var text = Read(proj);
            Assert.Contains("<Version>1.15.10</Version>", text);
            Assert.Contains("<AssemblyVersion>1.15.10.0</AssemblyVersion>", text);
            Assert.Contains("<FileVersion>1.15.10.0</FileVersion>", text);
        }
        var typed = typeof(RightBack.Core.LiveTv.VirtualChannelDefinition).Assembly.GetName().Version!;
        Assert.Equal(new Version(1, 15, 10, 0), typed);
        Assert.StartsWith("## 1.15.10", Regex.Match(Read("CHANGELOG.md"), @"^## \d.*$", RegexOptions.Multiline).Value);
    }

    [Fact]
    public void PackagingMetadata_NamesCraZyPProductionsAndTheMitLicense()
    {
        var csproj = Read("src", "RightBack.Emby", "RightBack.Emby.csproj");
        Assert.Contains("<Authors>CraZyP Productions</Authors>", csproj);
        Assert.Contains("<PackageLicenseExpression>MIT</PackageLicenseExpression>", csproj);
        Assert.Contains("<Description>", csproj);
        Assert.StartsWith("MIT License", Read("LICENSE").TrimStart());
    }

    [Fact]
    public void CatalogGuide_Exists_AndIsHonestAboutEmbyHavingNoManifest()
    {
        var doc = Read("docs", "EMBY-CATALOG.md");
        Assert.Contains("b7d484d4-4e2a-45b2-af81-be8376a07cee", doc);
        Assert.Contains("RightBack.Emby.dll", doc);
        Assert.Contains("plugins.emby.tv", doc);
        Assert.Contains("does **not** read a", doc);
        Assert.Contains("meta/emby-catalog-entry.json", doc);
    }

    [Fact]
    public void CatalogEntry_DownloadUrlPointsAtTheMatchingTag()
    {
        var url = Entry().GetProperty("download").GetProperty("url").GetString()!;
        Assert.Contains("/releases/download/v1.15.10/RightBack.Emby.dll", url);
    }
}
