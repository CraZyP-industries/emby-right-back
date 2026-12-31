using System.Reflection;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Logging;
using RightBack.Core.LiveTv;
using RightBack.Jellyfin.MediaSegments;
using RightBack.Jellyfin.Tasks;

namespace RightBack.Jellyfin.Tests;

public class OriginalFillerHostTests
{
    [Theory]
    [InlineData("item")]
    [InlineData("series")]
    [InlineData("season")]
    public async Task OvernightScan_SkipsTaggedItem_AndStillProcessesUntagged(string where)
    {
        using var host = new JellyfinHost();
        var tagged = host.AddEpisode(where);
        var plain = host.AddEpisode("none");
        var before = host.Fingerprint(tagged.Id);

        await host.Task.ExecuteAsync(new Progress<double>(), CancellationToken.None);

        var report = host.ReportText();
        Assert.Contains(OriginalFillerPolicy.SkipReason, report);
        Assert.Equal(before, host.Fingerprint(tagged.Id));
        Assert.Equal(0, host.Saves);
        Assert.Contains(plain.Id.ToString(), report);
        Assert.Contains("Failed", report);
    }

    [Fact]
    public async Task RemovingTheTag_MakesTheItemEligibleAgain()
    {
        using var host = new JellyfinHost();
        var episode = host.AddEpisode("item");
        await host.Task.ExecuteAsync(new Progress<double>(), CancellationToken.None);
        Assert.Contains(OriginalFillerPolicy.SkipReason, host.ReportText());

        episode.Tags = Array.Empty<string>();
        host.Tags[episode.Id] = Array.Empty<string>();
        await host.Task.ExecuteAsync(new Progress<double>(), CancellationToken.None);
        Assert.DoesNotContain(OriginalFillerPolicy.SkipReason, host.ReportText());
    }

    [Fact]
    public async Task MediaSegments_ReturnNothingForTaggedItem()
    {
        using var host = new JellyfinHost();
        var tagged = host.AddEpisode("item");
        var plain = host.AddEpisode("none");
        var provider = new RightBackMediaSegmentProvider(host.Chapters, host.Library);

        var taggedSegments = await provider.GetMediaSegments(new MediaSegmentGenerationRequest { ItemId = tagged.Id, ExistingSegments = Array.Empty<MediaBrowser.Model.MediaSegments.MediaSegmentDto>() }, CancellationToken.None);
        var plainSegments = await provider.GetMediaSegments(new MediaSegmentGenerationRequest { ItemId = plain.Id, ExistingSegments = Array.Empty<MediaBrowser.Model.MediaSegments.MediaSegmentDto>() }, CancellationToken.None);

        Assert.Empty(taggedSegments);
        Assert.NotNull(plainSegments);
    }
}

internal sealed class JellyfinHost : IDisposable
{
    public string Root { get; }
    public Plugin Plugin { get; }
    public Dictionary<Guid, BaseItem> Items { get; } = new Dictionary<Guid, BaseItem>();
    public Dictionary<Guid, string[]> Tags { get; } = new Dictionary<Guid, string[]>();
    public Dictionary<Guid, List<ChapterInfo>> ChapterMap { get; } = new Dictionary<Guid, List<ChapterInfo>>();
    public int Saves { get; private set; }
    public ILibraryManager Library { get; }
    public IChapterManager Chapters { get; }
    public OvernightBreakScanTask Task { get; }

    private static readonly SemaphoreSlim PluginGate = new SemaphoreSlim(1, 1);
    private static readonly AsyncLocal<int> PluginGateDepth = new AsyncLocal<int>();
    private bool _holdsPluginGate;

    internal static void EnterPluginGate()
    {
        if (PluginGateDepth.Value > 0)
        {
            PluginGateDepth.Value++;
            return;
        }
        PluginGate.Wait();
        PluginGateDepth.Value = 1;
    }

    internal static void ExitPluginGate()
    {
        int depth = PluginGateDepth.Value - 1;
        PluginGateDepth.Value = depth < 0 ? 0 : depth;
        if (depth <= 0)
        {
            PluginGate.Release();
        }
    }

    public JellyfinHost()
    {
        // Plugin.Instance is process-wide. Host tests must not overlap.
        EnterPluginGate();
        _holdsPluginGate = true;
        Root = Path.Combine(Path.GetTempPath(), "rb-jf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Plugin = new Plugin(new Paths(Root), new Xml());
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        typeof(MediaBrowser.Common.Plugins.BasePlugin).GetProperty("DataFolderPath", flags)!
            .SetValue(Plugin, Root, flags, null, null, null);
        typeof(MediaBrowser.Common.Plugins.BasePlugin).GetProperty("AssemblyFilePath", flags)!
            .SetValue(Plugin, Path.Combine(Root, "RightBack.Jellyfin.dll"), flags, null, null, null);
        Plugin.Configuration.DryRunPreviewOnly = true;
        Plugin.Configuration.ScanEpisodes = true;
        Plugin.Configuration.ScanMovies = true;
        Plugin.Configuration.FfmpegPath = "/usr/bin/ffmpeg";
        Plugin.Configuration.SnapshotDirectory = Path.Combine(Root, "snapshots");

        Library = DispatchProxy.Create<ILibraryManager, LibraryProxy>();
        ((LibraryProxy)(object)Library).Host = this;
        Chapters = DispatchProxy.Create<IChapterManager, ChapterProxy>();
        ((ChapterProxy)(object)Chapters).Host = this;
        var encoder = DispatchProxy.Create<IMediaEncoder, EncoderProxy>();
        var logger = DispatchProxy.Create<ILogger<OvernightBreakScanTask>, LoggerProxy>();
        Task = new OvernightBreakScanTask(Library, Chapters, encoder, logger);
        BaseItem.LibraryManager = Library;
    }

    public Episode AddEpisode(string where)
    {
        var id = Guid.NewGuid();
        var path = Path.Combine(Root, id.ToString("N") + ".mp4");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        var episode = new Episode
        {
            Id = id,
            Name = where,
            Path = path,
            RunTimeTicks = 1320L * 10_000_000L,
            Tags = where == "item" ? new[] { "wbrb-original-filler" } : Array.Empty<string>()
        };
        Tags[id] = episode.Tags ?? Array.Empty<string>();
        if (where == "series")
        {
            var series = new Series { Id = Guid.NewGuid(), Name = "Show", Tags = new[] { " WBRB-Original-Filler " } };
            episode.SeriesId = series.Id;
            Items[series.Id] = series;
            Tags[series.Id] = new[] { " WBRB-Original-Filler " };
        }
        if (where == "season")
        {
            var season = new Season { Id = Guid.NewGuid(), Name = "Season 1", Tags = new[] { "wbrb-original-filler" } };
            episode.SeasonId = season.Id;
            Items[season.Id] = season;
            Tags[season.Id] = new[] { "wbrb-original-filler" };
        }
        Items[id] = episode;
        ChapterMap[id] = new List<ChapterInfo>
        {
            new ChapterInfo { Name = "Chapter 1", StartPositionTicks = 0 },
            new ChapterInfo { Name = "WBRB Break 1", StartPositionTicks = 300L * 10_000_000L }
        };
        return episode;
    }

    public string[] Fingerprint(Guid id) => ChapterMap[id].Select(c => c.StartPositionTicks + "|" + c.Name).ToArray();

    public string ReportText()
    {
        var file = Directory.GetFiles(Path.Combine(Root, "reports"), "*.json").OrderBy(f => f).Last();
        return File.ReadAllText(file);
    }

    public void NoteSave() => Saves++;

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch { }
        if (_holdsPluginGate)
        {
            _holdsPluginGate = false;
            ExitPluginGate();
        }
    }

    private sealed class Paths : IApplicationPaths
    {
        private readonly string _root;
        public Paths(string root) { _root = root; }
        public string ProgramDataPath => _root;
        public string WebPath => _root;
        public string ProgramSystemPath => _root;
        public string DataPath => _root;
        public string ImageCachePath => _root;
        public string PluginsPath => _root;
        public string PluginConfigurationsPath => _root;
        public string LogDirectoryPath => _root;
        public string ConfigurationDirectoryPath => _root;
        public string SystemConfigurationFilePath => Path.Combine(_root, "system.xml");
        public string CachePath => _root;
        public string TempDirectory => _root;
        public string VirtualDataPath => _root;
        public string TrickplayPath => _root;
        public string BackupPath => _root;
        public void MakeSanityCheckOrThrow() { }
        public void CreateAndCheckMarker(string path, string name, bool create) { }
    }

    private sealed class Xml : IXmlSerializer
    {
        public object DeserializeFromStream(Type type, Stream stream) => Activator.CreateInstance(type)!;
        public void SerializeToStream(object obj, Stream stream) { }
        public void SerializeToFile(object obj, string file) { }
        public object DeserializeFromFile(Type type, string file) => Activator.CreateInstance(type)!;
        public object DeserializeFromBytes(Type type, byte[] bytes) => Activator.CreateInstance(type)!;
    }
}

internal class LibraryProxy : DispatchProxy
{
    public JellyfinHost Host { get; set; } = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod?.Name ?? "";
        if (name == "GetItemList")
        {
            return Host.Items.Values.OfType<Episode>().ToList();
        }
        if (name == "GetItemById" && args != null && args.Length > 0 && args[0] is Guid id)
        {
            return Host.Items.TryGetValue(id, out var item) ? item : null;
        }
        if (name == "GetVirtualFolders")
        {
            return new List<MediaBrowser.Model.Entities.VirtualFolderInfo>();
        }
        return Default(targetMethod?.ReturnType);
    }

    internal static object? Default(Type? type)
    {
        if (type == null || type == typeof(void)) return null;
        if (type.IsValueType) return Activator.CreateInstance(type);
        return null;
    }
}

internal class ChapterProxy : DispatchProxy
{
    public JellyfinHost Host { get; set; } = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod?.Name ?? "";
        if (name == "GetChapters" && args != null && args[0] is Guid id)
        {
            return Host.ChapterMap.TryGetValue(id, out var list) ? list : new List<ChapterInfo>();
        }
        if (name == "SaveChapters")
        {
            Host.NoteSave();
            return null;
        }
        return LibraryProxy.Default(targetMethod?.ReturnType);
    }
}

internal class EncoderProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "get_EncoderPath") return "/usr/bin/ffmpeg";
        return LibraryProxy.Default(targetMethod?.ReturnType);
    }
}

internal class LoggerProxy : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.ReturnType == typeof(bool)) return false;
        return LibraryProxy.Default(targetMethod?.ReturnType);
    }
}
