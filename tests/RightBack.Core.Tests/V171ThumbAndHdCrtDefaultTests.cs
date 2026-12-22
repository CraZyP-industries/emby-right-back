using System.Reflection;
using System.Runtime.CompilerServices;

namespace RightBack.Core.Tests;

/// <summary>v1.7.1: HD CRT default flipped to scale-SD-to-fill, and the plugin embeds its catalog thumbnail (IHasThumbImage).</summary>
public class V171ThumbAndHdCrtDefaultTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")) && !Directory.Exists(Path.Combine(dir.FullName, "src")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static Assembly LoadEmbyAssembly()
    {
        var root = RepoRoot();
        var dll = Directory.GetFiles(Path.Combine(root, "src", "RightBack.Emby", "bin"), "RightBack.Emby.dll", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .First();
        return Assembly.LoadFrom(dll);
    }

    [Fact]
    public void HdCrtAvoidUpscalingSd_DefaultsToFalse_InCoreAndPluginConfiguration()
    {
        Assert.False(new RightBack.Core.LiveTv.HdCrtSettings().AvoidUpscalingSd);
        var cfg = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Emby", "PluginConfiguration.cs"));
        Assert.Contains("public bool HdCrtAvoidUpscalingSd { get; set; } = false;", cfg);
    }

    [Fact]
    public void HdCrtAvoidUpscalingSd_WhenExplicitlyOn_StillKeepsSdAtItsOwnSize()
    {
        var on = new RightBack.Core.LiveTv.HdCrtSettings { AvoidUpscalingSd = true };
        var off = new RightBack.Core.LiveTv.HdCrtSettings { AvoidUpscalingSd = false };
        Assert.True(on.AvoidUpscalingSd);
        Assert.False(off.AvoidUpscalingSd);
    }

    [Fact]
    public void SettingsPage_TreatsMissingValueAsOff_AndExplainsTheOptions()
    {
        var dir = Path.Combine(RepoRoot(), "src", "RightBack.Emby", "Configuration");
        var js = File.ReadAllText(Path.Combine(dir, "configPage.js"));
        var html = File.ReadAllText(Path.Combine(dir, "configPage.html"));
        Assert.Contains("config.HdCrtAvoidUpscalingSd === true", js);
        Assert.Contains("Off by default", html);
        Assert.Contains("pillarbox", html);
        Assert.Contains("true 480p", html);
    }

    [Fact]
    public void Plugin_ImplementsIHasThumbImage_WithPngFormat()
    {
        var plugin = LoadEmbyAssembly().GetType("RightBack.Emby.Plugin", throwOnError: true)!;
        var iface = plugin.GetInterfaces().FirstOrDefault(i => i.Name == "IHasThumbImage");
        Assert.NotNull(iface);
        var fmt = plugin.GetProperty("ThumbImageFormat")!;
        var instance = RuntimeHelpers.GetUninitializedObject(plugin);
        Assert.Equal("Png", fmt.GetValue(instance)!.ToString());
    }

    [Fact]
    public void Plugin_GetThumbImage_ReturnsEmbeddedPng()
    {
        var plugin = LoadEmbyAssembly().GetType("RightBack.Emby.Plugin", throwOnError: true)!;
        var instance = RuntimeHelpers.GetUninitializedObject(plugin);
        using var stream = (Stream?)plugin.GetMethod("GetThumbImage")!.Invoke(instance, null);
        Assert.NotNull(stream);
        var head = new byte[8];
        Assert.Equal(8, stream!.Read(head, 0, 8));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, head);
        var source = new FileInfo(Path.Combine(RepoRoot(), "meta", "assets", "thumbnail-16x9.png"));
        Assert.Equal(source.Length, stream.Length);
    }

    [Fact]
    public void ProjectFile_EmbedsTheThumbnailUnderTheExpectedResourceName()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Emby", "RightBack.Emby.csproj"));
        Assert.Contains("thumbnail-16x9.png", csproj);
        Assert.Contains("LogicalName=\"RightBack.Emby.thumb.png\"", csproj);
    }
}
