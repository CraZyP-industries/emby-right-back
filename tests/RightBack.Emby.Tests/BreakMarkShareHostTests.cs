using System.Reflection;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using RightBack.Emby.Api;

namespace RightBack.Emby.Tests;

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
        using var host = new EmbyHost();
        var library = FakeLibrary.Create();
        library.Chapters = host.Chapters;
        var repo = Repo(host, library);
        host.BindLibrary(library, repo);
        var media = host.MediaFile("episode.mp4");
        library.Items[1] = host.Episode(1, media);
        var share = Path.Combine(host.Root, "share");
        Directory.CreateDirectory(share);

        var service = new BreakMarkShareService(library.Manager, repo);
        var preview = (BreakMarkShareReport)service.Get(new GetRightBackBreakSharePreview());
        var export = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareExport { DryRun = false });
        var import = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareImport { DryRun = false, ForceWrite = true });

        Assert.False(preview.Enabled);
        Assert.False(preview.Wrote);
        Assert.Contains("off", preview.Message);
        Assert.False(export.Wrote);
        Assert.False(import.Wrote);
        Assert.Empty(Directory.GetFiles(share));
        Assert.Equal(0, host.ChapterSaves);
    }

    [Fact]
    public void DryRunExport_WritesNoSidecar_AndChangedFileIsRejectedOnImportPreview()
    {
        using var host = new EmbyHost();
        var library = FakeLibrary.Create();
        library.Chapters = host.Chapters;
        var repo = Repo(host, library);
        host.BindLibrary(library, repo);
        var media = host.MediaFile("episode.mp4");
        library.Items[1] = host.Episode(1, media);
        var share = Path.Combine(host.Root, "share");
        host.Plugin.Configuration.EnableBreakMarkSharing = true;
        host.Plugin.Configuration.BreakMarkShareDirectory = share;
        host.Plugin.Configuration.BreakMarkLibraryRoot = host.Root;

        var service = new BreakMarkShareService(library.Manager, repo);
        var dry = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareExport { DryRun = true });
        Assert.False(dry.Wrote);
        Assert.Equal(1, dry.ExportCount);
        Assert.False(Directory.Exists(share) && Directory.GetFiles(share, "*.json").Length > 0);

        var exported = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareExport { DryRun = false });
        Assert.True(exported.Wrote);
        Assert.Single(Directory.GetFiles(share, "*.json"));
        Assert.Equal(0, host.ChapterSaves);

        host.Chapters.Set(1, new List<MediaBrowser.Model.Entities.ChapterInfo>
        {
            new MediaBrowser.Model.Entities.ChapterInfo { Name = "Chapter 1", StartPositionTicks = 0 }
        });
        File.WriteAllBytes(media, new byte[] { 9, 9, 9, 9, 9 });
        var preview = (BreakMarkShareReport)service.Get(new GetRightBackBreakSharePreview());
        Assert.Equal(1, preview.RejectCount);
        Assert.Contains(preview.Import, row => row.Action == "Reject");

        var blocked = (BreakMarkShareReport)service.Post(new PostRightBackBreakShareImport { DryRun = false });
        Assert.True(blocked.DryRun);
        Assert.False(blocked.Wrote);
        Assert.Equal(0, host.ChapterSaves);
    }

    private static IItemRepository Repo(EmbyHost host, FakeLibrary library)
    {
        var repo = DispatchProxy.Create<IItemRepository, FakeRepo>();
        var fake = (FakeRepo)(object)repo;
        fake.Chapters = host.Chapters;
        fake.Library = library;
        return repo;
    }
}
