using System.Text.RegularExpressions;

namespace RightBack.Core.Tests;

public class V160SettingsPageTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { V160LiveStateTests.FindRepoRoot() }.Concat(parts).ToArray()));

    private static readonly string Html = Read("src", "RightBack.Emby", "Configuration", "configPage.html");
    private static readonly string Js = Read("src", "RightBack.Emby", "Configuration", "configPage.js");
    private static readonly string Config = Read("src", "RightBack.Emby", "PluginConfiguration.cs");
    private static readonly string Service = Read("src", "RightBack.Emby", "Api", "Fs42Service.cs");

    [Theory]
    [InlineData("txtFs42ConfDirectory", "Fs42ConfDirectory")]
    [InlineData("txtFs42ContentRoot", "Fs42ContentRoot")]
    [InlineData("txtFs42CommercialDir", "Fs42CommercialDir")]
    [InlineData("txtFs42BumpDir", "Fs42BumpDir")]
    [InlineData("txtFs42SignOffVideo", "Fs42SignOffVideo")]
    [InlineData("txtFs42OffAirVideo", "Fs42OffAirVideo")]
    [InlineData("selFs42ScheduleIncrement", "Fs42ScheduleIncrement")]
    public void EveryFs42Setting_IsOnThePage_InTheScript_AndInTheConfiguration(string elementId, string property)
    {
        Assert.Contains("id=\"" + elementId + "\"", Html);
        Assert.Contains("#" + elementId, Js);
        Assert.Contains("config." + property, Js);
        Assert.Contains("public " , Config);
        Assert.Matches("public \\w+ " + property + "\\b", Config);
    }

    [Theory]
    [InlineData("btnFs42Preview")]
    [InlineData("btnFs42DryRun")]
    [InlineData("btnFs42Write")]
    [InlineData("txtFs42Preview")]
    [InlineData("fs42Status")]
    [InlineData("lblFs42Export")]
    public void Fs42Controls_ExistInHtmlAndAreUsedByTheScript(string id)
    {
        Assert.Contains("id=\"" + id + "\"", Html);
        Assert.Contains("#" + id, Js);
    }

    [Fact]
    public void EveryScriptSelector_HasAnElementInTheHtml_OrIsBuiltByTheScript()
    {
        var ids = Regex.Matches(Js, "querySelector\\('#([A-Za-z0-9_]+)'\\)").Select(m => m.Groups[1].Value).Distinct();
        var missing = ids.Where(id => !Html.Contains("id=\"" + id + "\"") && !Js.Contains("id = '" + id + "'")).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void PerChannelEditor_HandlesSourcesLogoAndSignOffSequence()
    {
        foreach (var cls in new[] { "wbrbChCollections", "wbrbChPlaylists", "wbrbChSourceIds", "wbrbChLogoUrl", "wbrbChSignOffSeq" })
        {
            Assert.Contains("'" + cls + "'", Js);
            Assert.Contains("." + cls, Js);
        }
        foreach (var field in new[] { "collectionNames", "playlistNames", "sourceCollectionIds", "signOffSequence", "logoUrl" })
        {
            Assert.Contains("c." + field, Js);
        }
    }

    [Fact]
    public void FsPreview_SavesTheEditedChannelsJsonFirst_SoNothingTypedIsLost()
    {
        int at = Js.IndexOf("function saveForFs42", StringComparison.Ordinal);
        Assert.True(at > 0);
        var body = Js.Substring(at, 700);
        Assert.Contains("syncDaypartEditor(page, true)", body);
        Assert.Contains("saveEditedChannelsJson(page)", body);
    }

    [Fact]
    public void Fs42Routes_Exist_SyncIsAdminOnly_AndDryRunDefaultsToTrue()
    {
        Assert.Contains("[Route(\"/RightBack/LiveTv/FieldStation42/Export\", \"GET\"", Service);
        Assert.Contains("[Route(\"/RightBack/LiveTv/FieldStation42/Sync\", \"POST\"", Service);
        Assert.Matches("\\[Authenticated\\(Roles = \"Admin\"\\)\\]\\s+public class PostRightBackFs42StationSync", Service);
        Assert.Contains("bool dryRun = request.DryRun != false;", Service);
    }

    [Fact]
    public void Fs42Defaults_AreSafe()
    {
        var cfg = new Regex("Fs42ConfDirectory \\{ get; set; \\} = string.Empty;").IsMatch(Config);
        Assert.True(cfg, "the confs folder must default to blank (preview only)");
    }
}
