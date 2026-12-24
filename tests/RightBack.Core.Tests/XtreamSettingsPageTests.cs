using System.Text.RegularExpressions;

namespace RightBack.Core.Tests;

/// <summary>The Xtream settings and routes live in the Emby project, which the tests check as text.</summary>
public class XtreamSettingsPageTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { TestRepo.Root }.Concat(parts).ToArray()));

    private static readonly string Html = Read("src", "RightBack.Emby", "Configuration", "configPage.html");
    private static readonly string Js = Read("src", "RightBack.Emby", "Configuration", "configPage.js");
    private static readonly string Config = Read("src", "RightBack.Emby", "PluginConfiguration.cs");
    private static readonly string Plugin = Read("src", "RightBack.Emby", "Plugin.cs");
    private static readonly string Service = Read("src", "RightBack.Emby", "Api", "XtreamService.cs");
    private static readonly string Caps = Read("src", "RightBack.Emby", "Api", "CapabilitiesService.cs");
    private static readonly string Hls = Read("src", "RightBack.Emby", "LiveTv", "LiveTvHlsSession.cs");

    [Theory]
    [InlineData("chkEnableXtreamApi")]
    [InlineData("txtXtreamUsername")]
    [InlineData("txtXtreamPassword")]
    [InlineData("btnXtreamGeneratePassword")]
    [InlineData("lblXtreamPasswordState")]
    [InlineData("xtreamConnection")]
    [InlineData("lblXtreamServerUrl")]
    [InlineData("lblXtreamUsername")]
    [InlineData("lblXtreamServerUrlAlt")]
    public void XtreamControls_ExistInHtmlAndAreUsedByTheScript(string id)
    {
        Assert.Contains("id=\"" + id + "\"", Html);
        Assert.Contains("#" + id, Js);
    }

    [Fact]
    public void Settings_AreOffByDefault_AndThePasswordIsWriteOnly()
    {
        Assert.Contains("public bool EnableXtreamApi { get; set; } = false;", Config);
        Assert.Contains("public string XtreamPasswordHash { get; set; }", Config);
        Assert.Contains("[XmlIgnore]", Config);
        Assert.Contains("public string XtreamNewPassword { get; set; }", Config);
        Assert.Contains("XtreamCredentials.Hash(password)", Plugin);
        Assert.Contains("config.XtreamNewPassword = null;", Plugin);
        Assert.Contains("XtreamCredentials.IsValidUsername(config.XtreamUsername)", Plugin);
        Assert.Contains("config.XtreamNewPassword = page.querySelector('#txtXtreamPassword').value || null;", Js);
        Assert.DoesNotContain("config.XtreamPasswordHash =", Js);
        Assert.Contains("never use your Emby password or an API key here", Html);
    }

    [Fact]
    public void ConnectionDetails_ShowTheSavedServerUrlAndUsername_WhenEnabled()
    {
        Assert.Contains("xtreamConnection", Js);
        Assert.Contains("/RightBack/xtream", Js);
        Assert.Contains("lblXtreamServerUrl", Js);
        Assert.Contains("lblXtreamUsername", Js);
        Assert.Contains("config.EnableXtreamApi === true", Js);
        Assert.DoesNotContain("getUrl('')", Js);
        Assert.Contains("RightBack/Capabilities", Js);
    }

    [Fact]
    public void Routes_AreUnauthenticated_AndCoverRootAndPluginPrefixes()
    {
        foreach (var path in new[]
        {
            "/player_api.php", "/RightBack/xtream/player_api.php",
            "/get.php", "/RightBack/xtream/get.php",
            "/xmltv.php", "/RightBack/xtream/xmltv.php",
            "/live/{username}/{password}/{stream_id}", "/RightBack/xtream/live/{username}/{password}/{stream_id}",
            "/live/{username}/{password}/{stream_id}/{segment}", "/RightBack/xtream/live/{username}/{password}/{stream_id}/{segment}"
        })
        {
            Assert.Contains("[Route(\"" + path + "\"", Service);
        }
        Assert.Equal(5, Regex.Matches(Service, @"(?m)^\s*\[Unauthenticated\]\s*$").Count);
        Assert.Contains("Login(request.username, request.password)", Service);
        Assert.Contains("XtreamAccess.Disabled ? 403 : 401", Service);
        Assert.Contains("GuideXml(Urls(\"/xmltv.php\").EmbyBase)", Service);
        Assert.DoesNotContain("NoteGuideServed", Service);
        Assert.Contains("PrefixSegmentLines", Read("src", "RightBack.Emby", "Api", "LiveTvHlsService.cs"));
        Assert.Contains("EnableXtreamApi && config.EnableLiveTvChannels", Service);
    }

    [Fact]
    public void Capabilities_ReportWhetherXtreamIsReady_WithoutThePassword()
    {
        Assert.Contains("XtreamCredentials.IsStoredHash(config.XtreamPasswordHash)", Caps);
        Assert.DoesNotContain("XtreamNewPassword", Caps);
        Assert.DoesNotContain("XtreamPasswordHash,", Caps);
    }

    [Fact]
    public void HlsPackager_DoesNotSetAWorkingDirectory()
    {
        Assert.DoesNotContain("WorkingDirectory = WorkDirectory", Hls);
    }
}
