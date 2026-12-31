using System.Reflection;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Persistence;
using RightBack.Core.LiveTv;
using RightBack.Emby.Api;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Tests;

[Collection("EmbyLiveTvScheduleSource")]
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
        var source = new LiveTvScheduleSource(planted.Library, planted.Repo);
        Assert.Null(source.FindLiveChannel(planted.Host.Plugin.Configuration, "12345"));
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
        var host = new EmbyHost(json);
        host.Plugin.Configuration.LetteredChannelNumbersMigrated = true;
        var library = FakeLibrary.Create();
        var repo = DispatchProxy.Create<IItemRepository, NullProxy>();
        var encoder = DispatchProxy.Create<IMediaEncoder, NullProxy>();
        var work = Path.Combine(host.Root, "hls-" + slug);
        Directory.CreateDirectory(work);
        File.WriteAllBytes(Path.Combine(work, "seg_00000.ts"), new byte[] { 0x47, 0x40, 0x00, 0x10 });
        var session = new LiveTvHlsSession(slug, work, "/usr/bin/ffmpeg", new LivePlaybackPlan(), 0, false, null, null);
        InsertSession(session);
        var service = new LiveTvHlsService(library.Manager, repo, encoder);
        return new Planted(host, library.Manager, repo, service, session);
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
        public EmbyHost Host { get; }
        public MediaBrowser.Controller.Library.ILibraryManager Library { get; }
        public IItemRepository Repo { get; }
        public LiveTvHlsService Service { get; }
        private readonly LiveTvHlsSession _session;

        public Planted(EmbyHost host, MediaBrowser.Controller.Library.ILibraryManager library, IItemRepository repo, LiveTvHlsService service, LiveTvHlsSession session)
        {
            Host = host;
            Library = library;
            Repo = repo;
            Service = service;
            _session = session;
        }

        public void Dispose()
        {
            try { _session.Dispose(); } catch { }
            Host.Dispose();
        }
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
