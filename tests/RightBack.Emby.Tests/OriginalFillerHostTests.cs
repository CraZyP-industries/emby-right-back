using System.Reflection;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Logging;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;
using RightBack.Emby.Api;
using RightBack.Emby.Tasks;

namespace RightBack.Emby.Tests;

public class OriginalFillerHostTests
{
    [Theory]
    [InlineData("item")]
    [InlineData("series")]
    [InlineData("season")]
    public async Task OvernightScan_SkipsTaggedItem_AndStillProcessesUntagged(string where)
    {
        using var host = new EmbyHost();
        var library = FakeLibrary.Create();
        library.Chapters = host.Chapters;
        var repo = Repo(host, library);
        host.BindLibrary(library, repo);
        if (where == "series") library.Tags[50] = new[] { " WBRB-Original-Filler " };
        if (where == "season") library.Tags[60] = new[] { "wbrb-original-filler" };
        var series = where == "series" ? new Series { InternalId = 50, Name = "Show" } : null;
        var season = where == "season" ? new Season { InternalId = 60, Name = "Season 1" } : null;
        var tagged = AddEpisode(host, library, 1, "tagged.mp4", where == "item" ? new[] { "wbrb-original-filler" } : Array.Empty<string>(), series, season);
        var plain = AddEpisode(host, library, 2, "plain.mp4", Array.Empty<string>(), null, null);
        var before = Fingerprint(host, 1);

        var task = new OvernightBreakScanTask(library.Manager, repo, Encoder(), Logs());
        await task.Execute(CancellationToken.None, new Progress<double>());

        var report = host.ReportText();
        Assert.Contains(OriginalFillerPolicy.SkipReason, report);
        Assert.Equal(before, Fingerprint(host, 1));
        Assert.Equal(0, host.ChapterSaves);
        Assert.Contains("tagged.mp4", report);
        Assert.Contains("plain.mp4", report);
        Assert.Contains("Failed", report);
        _ = tagged;
        _ = plain;
    }

    [Fact]
    public void ManualScanAndRepair_SkipTaggedItem_AndUndoStillWorks()
    {
        using var host = new EmbyHost();
        var library = FakeLibrary.Create();
        library.Chapters = host.Chapters;
        var repo = Repo(host, library);
        host.BindLibrary(library, repo);
        AddEpisode(host, library, 7, "tagged.mp4", new[] { "wbrb-original-filler" }, null, null);
        var before = Fingerprint(host, 7);
        var debug = new DebugService(library.Manager, repo, Encoder(), Logs());

        var scan = Assert.IsType<DebugScanItemResponse>(debug.Post(new PostRightBackDebugScanItem { ItemId = "7" }));
        Assert.Equal(OriginalFillerPolicy.SkipReason, scan.Message);
        var repair = Assert.IsType<DebugChapterActionResponse>(debug.Post(new PostRightBackDebugRepair { ItemId = "7" }));
        Assert.Equal(OriginalFillerPolicy.SkipReason, repair.Status);
        Assert.Equal(0, host.ChapterSaves);
        Assert.Equal(before, Fingerprint(host, 7));

        host.Plugin.GetSnapshotStore().SaveOriginalIfMissing("7", new[] { new ChapterEntry(0, "Original") });
        host.Plugin.GetSnapshotStore().SaveAppliedMarks("7", new List<AppliedBreakMark>
        {
            new AppliedBreakMark { StartPositionTicks = 300L * 10_000_000L }
        }, false);
        var undo = Assert.IsType<DebugChapterActionResponse>(debug.Post(new PostRightBackDebugUndo { ItemId = "7" }));
        Assert.Equal("Undone", undo.Status);
        Assert.Equal(1, host.ChapterSaves);
        Assert.Equal("Original", Assert.Single(host.Chapters.Get(7)).Name);
    }

    [Fact]
    public async Task RemovingTheTag_MakesTheItemEligibleAgain()
    {
        using var host = new EmbyHost();
        var library = FakeLibrary.Create();
        library.Chapters = host.Chapters;
        var repo = Repo(host, library);
        host.BindLibrary(library, repo);
        var episode = AddEpisode(host, library, 3, "ep.mp4", new[] { "wbrb-original-filler" }, null, null);
        var task = new OvernightBreakScanTask(library.Manager, repo, Encoder(), Logs());
        await task.Execute(CancellationToken.None, new Progress<double>());
        Assert.Contains(OriginalFillerPolicy.SkipReason, host.ReportText());

        episode.Tags = Array.Empty<string>();
        library.Tags[3] = Array.Empty<string>();
        await task.Execute(CancellationToken.None, new Progress<double>());
        Assert.DoesNotContain(OriginalFillerPolicy.SkipReason, host.ReportText());
    }

    private static Episode AddEpisode(EmbyHost host, FakeLibrary library, long id, string file, string[] tags, Series? series, Season? season)
    {
        var episode = host.Episode(id, host.MediaFile(file), tags, series, season);
        library.Items[id] = episode;
        if (series != null)
        {
            library.Items[series.InternalId] = series;
            library.Tags[series.InternalId] = new[] { " WBRB-Original-Filler " };
        }
        if (season != null)
        {
            library.Items[season.InternalId] = season;
            library.Tags[season.InternalId] = new[] { "wbrb-original-filler" };
        }
        library.Tags[id] = tags;
        return episode;
    }

    private static string[] Fingerprint(EmbyHost host, long id) =>
        host.Chapters.Get(id).Select(c => c.StartPositionTicks + "|" + c.Name).ToArray();

    private static IItemRepository Repo(EmbyHost host, FakeLibrary library)
    {
        var repo = DispatchProxy.Create<IItemRepository, FakeRepo>();
        var fake = (FakeRepo)(object)repo;
        fake.Chapters = host.Chapters;
        fake.Library = library;
        return repo;
    }

    private static IMediaEncoder Encoder() => DispatchProxy.Create<IMediaEncoder, FakeEncoder>();

    private static ILogManager Logs() => DispatchProxy.Create<ILogManager, FakeLogManager>();
}
