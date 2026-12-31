using System.Reflection;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using RightBack.Core.LiveTv;
using RightBack.Jellyfin;
using RightBack.Jellyfin.Api;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Tests;

[CollectionDefinition("JellyfinHlsLookup", DisableParallelization = true)]
public class JellyfinHlsLookupCollection
{
}

[Collection("JellyfinHlsLookup")]
public class HlsChannelNumberLookupTests : IDisposable
{
    public HlsChannelNumberLookupTests()
    {
        LiveTvHlsSessionManager.ShutdownShared();
    }

    public void Dispose()
    {
        LiveTvHlsSessionManager.ShutdownShared();
    }

    [Theory]
    [InlineData("101")]
    [InlineData("classic-tv")]
    public void Segment_ByNumberOrSlug_ServesTheCanonicalStream(string key)
    {
        using var planted = PlantClassicTv();
        var result = Assert.IsType<StreamingHttpResult>(planted.Service.Get(new GetRightBackLiveTvHls
        {
            ChannelId = key,
            SegmentFile = "seg_00000.ts"
        }));
        Assert.Equal(200, result.Status);
    }

    [Fact]
    public void Segment_ByDecimalNumber_ServesTheCanonicalStream()
    {
        using var planted = PlantChannel("my9-9a", "9.1");
        var result = Assert.IsType<StreamingHttpResult>(planted.Service.Get(new GetRightBackLiveTvHls
        {
            ChannelId = "9.1",
            SegmentFile = "seg_00000.ts"
        }));
        Assert.Equal(200, result.Status);
    }

    [Fact]
    public void Segment_UnknownId_Returns404()
    {
        using var planted = PlantClassicTv();
        var result = Assert.IsType<StreamingHttpResult>(planted.Service.Get(new GetRightBackLiveTvHls
        {
            ChannelId = "999",
            SegmentFile = "seg_00000.ts"
        }));
        Assert.Equal(404, result.Status);
    }

    [Fact]
    public void Segment_HostItemId_Returns404()
    {
        using var planted = PlantClassicTv();
        var source = new LiveTvScheduleSource(planted.Library, planted.Chapters);
        Assert.Null(source.FindLiveChannel(planted.Plugin.Configuration, "12345"));
        var result = Assert.IsType<StreamingHttpResult>(planted.Service.Get(new GetRightBackLiveTvHls
        {
            ChannelId = "12345",
            SegmentFile = "seg_00000.ts"
        }));
        Assert.Equal(404, result.Status);
    }

    [Fact]
    public void RoleAndRelease_ByNumber_UseTheCanonicalSlug()
    {
        using var planted = PlantClassicTv();
        var role = Assert.IsType<LiveTvHlsRoleResponse>(planted.Service.Post(new PostRightBackLiveTvHlsRole
        {
            ChannelId = "101",
            RbViewer = "viewer-1",
            RbRole = "active"
        }));
        Assert.Equal("classic-tv", role.ChannelId);

        var mark = HlsViewerMark.Parse("viewer-1", "active");
        Assert.NotNull(LiveTvHlsSessionManager.Instance.Find("classic-tv", LiveTvStreamProfile.Default, mark));
        var release = Assert.IsType<LiveTvHlsReleaseResponse>(planted.Service.Post(new PostRightBackLiveTvHlsRelease
        {
            ChannelId = "101",
            RbViewer = "viewer-1"
        }));
        Assert.Equal("classic-tv", release.ChannelId);
        Assert.Null(LiveTvHlsSessionManager.Instance.Find("classic-tv"));
    }

    [Fact]
    public void Role_UnknownId_Returns404()
    {
        using var planted = PlantClassicTv();
        var result = Assert.IsType<StreamingHttpResult>(planted.Service.Post(new PostRightBackLiveTvHlsRole
        {
            ChannelId = "999",
            RbViewer = "viewer-1",
            RbRole = "active"
        }));
        Assert.Equal(404, result.Status);
    }

    private static Planted PlantClassicTv() => PlantChannel("classic-tv", "101");

    private static Planted PlantChannel(string slug, string number)
    {
        var json = VirtualChannelStore.ToJson(new[]
        {
            new VirtualChannelDefinition { Id = slug, Number = number, Name = slug, ContentType = "Episode", Enabled = true }
        });
        var root = Path.Combine(Path.GetTempPath(), "rb-jf-hls-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        JellyfinHost.EnterPluginGate();
        Plugin plugin;
        try
        {
            plugin = new Plugin(new Paths(root), new Xml());
        }
        catch
        {
            JellyfinHost.ExitPluginGate();
            throw;
        }
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        typeof(MediaBrowser.Common.Plugins.BasePlugin).GetProperty("DataFolderPath", flags)!
            .SetValue(plugin, root, flags, null, null, null);
        plugin.Configuration.LiveTvChannelsJson = json;
        plugin.Configuration.LetteredChannelNumbersMigrated = true;
        plugin.Configuration.EnableLiveTvChannels = true;

        var library = DispatchProxy.Create<ILibraryManager, NullProxy>();
        var chapters = DispatchProxy.Create<IChapterManager, NullProxy>();
        var encoder = DispatchProxy.Create<IMediaEncoder, NullProxy>();
        var work = Path.Combine(root, "hls-" + slug);
        Directory.CreateDirectory(work);
        File.WriteAllBytes(Path.Combine(work, "seg_00000.ts"), new byte[] { 0x47, 0x40, 0x00, 0x10 });
        var session = new LiveTvHlsSession(slug, work, "/usr/bin/ffmpeg", new LivePlaybackPlan(), 0, false, null, null);
        InsertSession(session);
        var service = new LiveTvHlsService(library, chapters, encoder);
        return new Planted(root, plugin, library, chapters, service, session);
    }

    private static void InsertSession(LiveTvHlsSession session)
    {
        var manager = LiveTvHlsSessionManager.Instance;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var sessions = (Dictionary<string, LiveTvHlsSession>)typeof(LiveTvHlsSessionManager)
            .GetField("_sessions", flags)!
            .GetValue(manager)!;
        var sync = typeof(LiveTvHlsSessionManager).GetField("_sync", flags)!.GetValue(manager)!;
        lock (sync)
        {
            sessions[LiveTvHlsSessionManager.SessionKey(session.ChannelId, session.Profile)] = session;
        }
    }

    private sealed class Planted : IDisposable
    {
        public string Root { get; }
        public Plugin Plugin { get; }
        public ILibraryManager Library { get; }
        public IChapterManager Chapters { get; }
        public LiveTvHlsService Service { get; }
        private readonly LiveTvHlsSession _session;

        public Planted(string root, Plugin plugin, ILibraryManager library, IChapterManager chapters, LiveTvHlsService service, LiveTvHlsSession session)
        {
            Root = root;
            Plugin = plugin;
            Library = library;
            Chapters = chapters;
            Service = service;
            _session = session;
        }

        public void Dispose()
        {
            try { _session.Dispose(); } catch { }
            try { Directory.Delete(Root, true); } catch { }
            JellyfinHost.ExitPluginGate();
        }
    }

    private sealed class Paths : MediaBrowser.Common.Configuration.IApplicationPaths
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

    private sealed class Xml : MediaBrowser.Model.Serialization.IXmlSerializer
    {
        public object DeserializeFromStream(Type type, Stream stream) => Activator.CreateInstance(type)!;
        public void SerializeToStream(object obj, Stream stream) { }
        public void SerializeToFile(object obj, string file) { }
        public object DeserializeFromFile(Type type, string file) => Activator.CreateInstance(type)!;
        public object DeserializeFromBytes(Type type, byte[] bytes) => Activator.CreateInstance(type)!;
    }

    private class NullProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var type = targetMethod?.ReturnType;
            if (type == null || type == typeof(void))
            {
                return null;
            }
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }
}
