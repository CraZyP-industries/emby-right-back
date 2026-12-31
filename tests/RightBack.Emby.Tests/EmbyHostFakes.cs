using System.Reflection;
using System.Xml.Serialization;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Serialization;
using RightBack.Emby;

namespace RightBack.Emby.Tests;

internal sealed class EmbyHost : IDisposable
{
    public string Root { get; }
    public Plugin Plugin { get; }
    public FakeLibrary Library { get; } = new FakeLibrary();
    public FakeChapters Chapters { get; } = new FakeChapters();
    public int ChapterSaves => Chapters.Saves;

    public int ConfigurationSaves => _xml.Saves;

    private readonly Xml _xml = new Xml();
    private static readonly SemaphoreSlim PluginGate = new SemaphoreSlim(1, 1);
    private static readonly AsyncLocal<int> PluginGateDepth = new AsyncLocal<int>();
    private bool _holdsPluginGate;

    public EmbyHost(string? initialChannelsJson = null)
    {
        // Plugin.Instance is process-wide. Host tests must not overlap.
        // Reentrant, and releasable from the thread that finishes an async test.
        EnterPluginGate();
        _holdsPluginGate = true;
        Root = Path.Combine(Path.GetTempPath(), "rb-emby-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        var configurations = Path.Combine(Root, "configurations");
        Directory.CreateDirectory(configurations);
        if (initialChannelsJson != null)
        {
            _xml.WriteInitial(Path.Combine(configurations, "RightBack.Emby.xml"),
                new PluginConfiguration { LiveTvChannelsJson = initialChannelsJson });
        }
        Plugin = new Plugin(new Paths(Root), _xml);
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        typeof(MediaBrowser.Common.Plugins.BasePlugin).GetProperty("AssemblyFilePath", flags)!
            .SetValue(Plugin, Path.Combine(Root, "RightBack.Emby.dll"), flags, null, null, null);
        typeof(MediaBrowser.Common.Plugins.BasePlugin).GetProperty("DataFolderPath", flags)!
            .SetValue(Plugin, Root, flags, null, null, null);
        // Emby's ApplicationHost.LoadPlugin initializes this after constructing the plugin.
        Plugin.SetStartupInfo(directory => Directory.CreateDirectory(directory));
        Plugin.Configuration.DryRunPreviewOnly = true;
        Plugin.Configuration.ScanEpisodes = true;
        Plugin.Configuration.ScanMovies = true;
        Plugin.Configuration.EnableDebugEndpoints = true;
        Plugin.Configuration.FfmpegPath = "/usr/bin/ffmpeg";
        Plugin.Configuration.SnapshotDirectory = Path.Combine(Root, "snapshots");
        Library.Chapters = Chapters;
    }

    public void BindLibrary(FakeLibrary library, IItemRepository repo)
    {
        BaseItem.LibraryManager = library.Manager;
        BaseItem.ItemRepository = repo;
    }

    public string MediaFile(string name)
    {
        var path = Path.Combine(Root, name);
        File.WriteAllBytes(path, new byte[] { 0, 1, 2, 3 });
        return path;
    }

    public Episode Episode(long id, string path, string[]? tags = null, Series? series = null, Season? season = null)
    {
        var episode = new Episode
        {
            InternalId = id,
            Name = "Episode " + id,
            Path = path,
            RunTimeTicks = 1320L * 10_000_000L,
            Tags = tags ?? Array.Empty<string>()
        };
        if (series != null)
        {
            episode.SeriesId = series.InternalId;
            Library.Items[series.InternalId] = series;
        }
        if (season != null)
        {
            episode.Parent = season;
            episode.ParentId = season.InternalId;
            Library.Items[season.InternalId] = season;
        }
        Library.Items[id] = episode;
        Library.Tags[id] = tags ?? Array.Empty<string>();
        if (series != null) Library.Tags[series.InternalId] = series.Tags ?? Array.Empty<string>();
        if (season != null) Library.Tags[season.InternalId] = season.Tags ?? Array.Empty<string>();
        Chapters.Set(id, DefaultChapters());
        return episode;
    }

    public static List<ChapterInfo> DefaultChapters()
    {
        return new List<ChapterInfo>
        {
            new ChapterInfo { Name = "Chapter 1", StartPositionTicks = 0 },
            new ChapterInfo { Name = "WBRB Break 1", StartPositionTicks = 300L * 10_000_000L },
            new ChapterInfo { Name = "Chapter 2", StartPositionTicks = 600L * 10_000_000L }
        };
    }

    public string ReportText()
    {
        var dir = Path.Combine(Root, "reports");
        var file = Directory.GetFiles(dir, "*.json").OrderBy(f => f).Last();
        return File.ReadAllText(file);
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch { }
        if (_holdsPluginGate)
        {
            _holdsPluginGate = false;
            ExitPluginGate();
        }
    }

    private static void EnterPluginGate()
    {
        if (PluginGateDepth.Value > 0)
        {
            PluginGateDepth.Value++;
            return;
        }
        PluginGate.Wait();
        PluginGateDepth.Value = 1;
    }

    private static void ExitPluginGate()
    {
        int depth = PluginGateDepth.Value - 1;
        PluginGateDepth.Value = depth < 0 ? 0 : depth;
        if (depth <= 0)
        {
            PluginGate.Release();
        }
    }

    private sealed class Paths : IApplicationPaths
    {
        private readonly string _root;
        public Paths(string root) { _root = root; }
        public string ProgramDataPath => _root;
        public string ProgramSystemPath => _root;
        public string DataPath => _root;
        public string VirtualDataPath => _root;
        public string PluginsPath => _root;
        public string PluginConfigurationsPath => Path.Combine(_root, "configurations");
        public string TempUpdatePath => _root;
        public string LogDirectoryPath => _root;
        public string ConfigurationDirectoryPath => _root;
        public string SystemConfigurationFilePath => Path.Combine(_root, "system.xml");
        public string CachePath => _root;
        public string TempDirectory => _root;
        public ReadOnlySpan<char> GetImageCachePath() => _root;
        public ReadOnlySpan<char> GetCachePath() => _root;
    }

    private sealed class Xml : IXmlSerializer
    {
        private int _saves;
        public int Saves => Volatile.Read(ref _saves);

        public void WriteInitial(string file, PluginConfiguration configuration)
        {
            using var stream = File.Create(file);
            SerializeToStream(configuration, stream);
        }

        public object DeserializeFromStream(Type type, Stream stream) => new XmlSerializer(type).Deserialize(stream)!;

        public void SerializeToStream(object obj, Stream stream) => new XmlSerializer(obj.GetType()).Serialize(stream, obj);

        public void SerializeToFile(object obj, string file)
        {
            using var stream = File.Create(file);
            SerializeToStream(obj, stream);
            Interlocked.Increment(ref _saves);
        }

        public object DeserializeFromFile(Type type, string file)
        {
            using var stream = File.OpenRead(file);
            return DeserializeFromStream(type, stream);
        }

        public object DeserializeFromBytes(Type type, byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            return DeserializeFromStream(type, stream);
        }
    }
}

internal sealed class FakeChapters
{
    private readonly Dictionary<long, List<ChapterInfo>> _items = new Dictionary<long, List<ChapterInfo>>();
    public int Saves { get; private set; }

    public void Set(long id, List<ChapterInfo> chapters) => _items[id] = chapters.Select(Clone).ToList();

    public List<ChapterInfo> Get(long id) => _items.TryGetValue(id, out var list) ? list.Select(Clone).ToList() : new List<ChapterInfo>();

    public void Save(long id, List<ChapterInfo> chapters)
    {
        Saves++;
        _items[id] = chapters.Select(Clone).ToList();
    }

    private static ChapterInfo Clone(ChapterInfo c) => new ChapterInfo { Name = c.Name, StartPositionTicks = c.StartPositionTicks };
}

internal class FakeLibrary : DispatchProxy
{
    public Dictionary<long, BaseItem> Items { get; } = new Dictionary<long, BaseItem>();
    public Dictionary<long, string[]> Tags { get; } = new Dictionary<long, string[]>();
    public FakeChapters Chapters { get; set; } = new FakeChapters();

    public ILibraryManager Manager => (ILibraryManager)(object)this;

    public static FakeLibrary Create()
    {
        var manager = DispatchProxy.Create<ILibraryManager, FakeLibrary>();
        return (FakeLibrary)(object)manager;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod?.Name ?? "";
        if (name == "GetItemList")
        {
            return Items.Values.Where(i => i is Episode).ToArray();
        }
        if (name == "GetItemById" && args != null && args.Length > 0 && args[0] is long id)
        {
            return Items.TryGetValue(id, out var item) ? item : null;
        }
        if (name == "GetVirtualFolders")
        {
            return new List<MediaBrowser.Model.Entities.VirtualFolderInfo>();
        }
        if (name == "GetItemLinks")
        {
            return TagLinks(args);
        }
        return Default(targetMethod?.ReturnType);
    }

    private object TagLinks(object?[]? args)
    {
        var links = new List<(MediaBrowser.Controller.Library.ItemLinkType, string, long)>();
        if (args != null && args.Length > 0 && args[0] is long id && Tags.TryGetValue(id, out var tags))
        {
            foreach (var tag in tags)
            {
                links.Add((MediaBrowser.Controller.Library.ItemLinkType.Tags, tag, 0));
            }
        }
        return links;
    }

    internal static object? Default(Type? type)
    {
        if (type == null || type == typeof(void)) return null;
        if (type == typeof(string)) return "";
        if (type.IsValueType) return Activator.CreateInstance(type);
        if (type.IsArray) return Array.CreateInstance(type.GetElementType()!, 0);
        return null;
    }
}

internal class FakeRepo : DispatchProxy
{
    public FakeChapters Chapters { get; set; } = new FakeChapters();
    public FakeLibrary Library { get; set; } = new FakeLibrary();

    public IItemRepository Repo => (IItemRepository)(object)this;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod?.Name ?? "";
        if (name == "GetChapters" && args != null && args.Length > 0 && args[0] is BaseItem item)
        {
            return Chapters.Get(item.InternalId);
        }
        if (name == "SaveChapters" && args != null && args.Length >= 2 && args[0] is long id && args[1] is List<ChapterInfo> chapters)
        {
            Chapters.Save(id, chapters);
            return null;
        }
        if (name == "GetItemLinks")
        {
            var links = new List<(MediaBrowser.Controller.Library.ItemLinkType, string, long)>();
            if (args != null && args.Length > 0 && args[0] is long itemId && Library.Tags.TryGetValue(itemId, out var tags))
            {
                foreach (var tag in tags)
                {
                    links.Add((MediaBrowser.Controller.Library.ItemLinkType.Tags, tag, 0));
                }
            }
            return links;
        }
        return FakeLibrary.Default(targetMethod?.ReturnType);
    }
}

internal class FakeEncoder : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "get_EncoderPath") return "/usr/bin/ffmpeg";
        return FakeLibrary.Default(targetMethod?.ReturnType);
    }
}

internal class FakeLogManager : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == "GetLogger")
        {
            return DispatchProxy.Create<ILogger, FakeLogger>();
        }
        return FakeLibrary.Default(targetMethod?.ReturnType);
    }
}

internal class FakeLogger : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => FakeLibrary.Default(targetMethod?.ReturnType);
}
