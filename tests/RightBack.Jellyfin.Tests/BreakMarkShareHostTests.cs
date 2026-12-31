using RightBack.Jellyfin.Api;

namespace RightBack.Jellyfin.Tests;

public class BreakMarkShareHostTests
{
    [Fact]
    public void Defaults_LeaveBreakSharingOff()
    {
        var config = new PluginConfiguration();
        Assert.False(config.EnableBreakMarkSharing);
        Assert.Equal(string.Empty, config.BreakMarkShareDirectory);
        Assert.Equal(string.Empty, config.BreakMarkLibraryRoot);
        Assert.True(config.DryRunPreviewOnly);
    }

    [Fact]
    public void PreviewAndImport_WriteNothingWhileSharingIsOff()
    {
        using var host = new JellyfinHost();
        var episode = host.AddEpisode("none");
        var share = Path.Combine(host.Root, "share");
        Directory.CreateDirectory(share);

        var service = new BreakMarkShareService(host.Library, host.Chapters);
        var preview = (BreakMarkShareReport)service.Get(new GetRightBackBreakSharePreview());
        var export = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareExport { DryRun = false });
        var import = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareImport { DryRun = false, ForceWrite = true });

        Assert.False(preview.Enabled);
        Assert.False(preview.Wrote);
        Assert.Contains("off", preview.Message);
        Assert.False(export.Wrote);
        Assert.False(import.Wrote);
        Assert.Empty(Directory.GetFiles(share));
        Assert.Equal(0, host.Saves);
        Assert.Equal("none", episode.Name);
    }

    [Fact]
    public void DryRunExport_WritesNoSidecar_AndPreviewOnlyBlocksImportWrites()
    {
        using var host = new JellyfinHost();
        host.AddEpisode("none");
        var share = Path.Combine(host.Root, "share");
        host.Plugin.Configuration.EnableBreakMarkSharing = true;
        host.Plugin.Configuration.BreakMarkShareDirectory = share;
        host.Plugin.Configuration.BreakMarkLibraryRoot = host.Root;

        var service = new BreakMarkShareService(host.Library, host.Chapters);
        var dry = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareExport { DryRun = true });
        Assert.False(dry.Wrote);
        Assert.True(dry.ExportCount >= 1);
        Assert.False(Directory.Exists(share) && Directory.GetFiles(share, "*.json").Length > 0);

        var exported = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareExport { DryRun = false });
        Assert.True(exported.Wrote);
        Assert.NotEmpty(Directory.GetFiles(share, "*.json"));
        Assert.Equal(0, host.Saves);

        var blocked = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareImport { DryRun = false });
        Assert.True(blocked.DryRun);
        Assert.False(blocked.Wrote);
        Assert.Equal(0, host.Saves);
    }
}
