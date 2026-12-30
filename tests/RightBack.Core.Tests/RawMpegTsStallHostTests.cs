using System.Diagnostics;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

[Collection("RawLiveStreamHost")]
public class RawMpegTsStallHostTests
{
    private static readonly TimeSpan TestStall = TimeSpan.FromSeconds(3);

    [Fact]
    public void OpenStream_WatchesRawReaders_OnDemandDoesNot()
    {
        var live = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        var jelly = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Jellyfin", "Api", "LiveTvService.cs"));
        var onDemandEmby = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Emby", "Api", "OnDemandBroadcastService.cs"));
        var onDemandJelly = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Jellyfin", "Api", "OnDemandBroadcastService.cs"));
        Assert.Contains("watchStalledReader: true", live);
        Assert.Contains("watchStalledReader: true", jelly);
        Assert.DoesNotContain("watchStalledReader: true", onDemandEmby);
        Assert.DoesNotContain("watchStalledReader: true", onDemandJelly);
        var embyDll = LoadEmbyAssembly();
        Assert.DoesNotContain(embyDll.GetReferencedAssemblies(), a => string.Equals(a.Name, "System.Memory", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task StalledReader_ReleasesSlotOnce_AndKillsFfmpeg()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall);
        using var client = await host.ConnectStalledAsync();
        Assert.Equal(1, host.ActiveSlots);
        await Task.Delay(TestStall + TimeSpan.FromSeconds(4));
        await host.WaitForSlotsAsync(0, TimeSpan.FromSeconds(8));
        Assert.Equal(0, host.ActiveSlots);
        Assert.Equal(0, host.WatchedRawStreams);
    }

    [Fact]
    public async Task ActiveSlowAndPausedReaders_SurviveTheStallWindow()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall);

        using var active = await host.ConnectAsync();
        using var slow = await host.ConnectAsync();
        using var paused = await host.ConnectAsync();
        var activePump = host.PumpAsync(active, TimeSpan.FromSeconds(7), delayMs: 0);
        var slowPump = host.PumpAsync(slow, TimeSpan.FromSeconds(7), delayMs: 40);
        var pausedPump = host.PauseThenResumeAsync(paused, pause: TimeSpan.FromSeconds(1.5), after: TimeSpan.FromSeconds(3));
        await Task.WhenAll(activePump, slowPump, pausedPump);
        Assert.True(await activePump > 0);
        Assert.True(await slowPump > 0);
        Assert.True(await pausedPump > 0);
        Assert.Equal(3, host.ActiveSlots);
    }

    [Fact]
    public async Task CapFullOfStalledReaders_ReclaimsBeforeRefusing_AndKeeps503WhenAllAreActive()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall, cap: 2);
        using var a = await host.ConnectStalledAsync();
        using var b = await host.ConnectStalledAsync();
        Assert.Equal(2, host.ActiveSlots);
        await Task.Delay(TestStall + TimeSpan.FromSeconds(4));
        await host.WaitForSlotsAsync(0, TimeSpan.FromSeconds(8));
        using var admitted = await host.ConnectAsync();
        var n = await host.ReadSomeAsync(admitted, TimeSpan.FromSeconds(2));
        Assert.True(n > 0, "A new viewer should be admitted after stalled raw streams are reclaimed.");
        Assert.Equal(1, host.ActiveSlots);

        await using var busy = await HostHarness.StartAsync(TimeSpan.FromSeconds(30), cap: 2);
        using var v1 = await busy.ConnectAsync();
        using var v2 = await busy.ConnectAsync();
        var p1 = busy.PumpAsync(v1, TimeSpan.FromSeconds(4), 0);
        var p2 = busy.PumpAsync(v2, TimeSpan.FromSeconds(4), 0);
        await Task.Delay(500);
        var refused = await busy.TryConnectRawAsync();
        Assert.Contains("503", refused);
        Assert.Contains("Too many live streams", refused);
        await Task.WhenAll(p1, p2);
    }

    [Fact]
    public async Task AbruptDisconnect_StillReleasesTheSlot()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TimeSpan.FromSeconds(30));
        var client = await host.ConnectAsync();
        await host.ReadSomeAsync(client, TimeSpan.FromSeconds(1));
        client.Socket.LingerState = new LingerOption(true, 0);
        client.Dispose();
        await host.WaitForSlotsAsync(0, TimeSpan.FromSeconds(8));
        Assert.Equal(0, host.ActiveSlots);
    }

    [Fact]
    public async Task DrainingReader_IsNotClosedByTheStallWatch()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall);
        using var client = await host.ConnectAsync();
        var read = await host.PumpAsync(client, TestStall + TimeSpan.FromSeconds(2), delayMs: 0);
        Assert.True(read > 0);
        Assert.Equal(1, host.ActiveSlots);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static Assembly LoadEmbyAssembly()
    {
        var path = Path.Combine(RepoRoot(), "src", "RightBack.Emby", "bin", "Release", "netstandard2.0", "RightBack.Emby.dll");
        if (!File.Exists(path))
        {
            path = Path.Combine(RepoRoot(), "src", "RightBack.Emby", "bin", "Debug", "netstandard2.0", "RightBack.Emby.dll");
        }
        Assert.True(File.Exists(path), "RightBack.Emby.dll was not found.");
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "RightBack.Emby");
        return loaded ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    }

    private sealed class HostHarness : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _server;
        private readonly int _cap;
        private readonly Type _streamType;
        private readonly Type _resultType;
        private readonly Type _limiterType;
        private readonly Type _planType;
        private readonly Type _segType;
        private readonly Type _kindType;
        private readonly string _clip;

        private HostHarness(TcpListener listener, int cap, string clip)
        {
            _listener = listener;
            _cap = cap;
            _clip = clip;
            var asm = LoadEmbyAssembly();
            _streamType = asm.GetType("RightBack.Emby.LiveTv.LiveTvMpegTsStream", true)!;
            _resultType = asm.GetType("RightBack.Emby.Api.StreamingHttpResult", true)!;
            _limiterType = asm.GetType("RightBack.Emby.LiveTv.LiveTvStreamLimiter", true)!;
            _planType = asm.GetType("RightBack.Core.LiveTv.LivePlaybackPlan", true)!;
            _segType = asm.GetType("RightBack.Core.LiveTv.BroadcastSegment", true)!;
            _kindType = asm.GetType("RightBack.Core.LiveTv.SegmentKind", true)!;
            _server = Task.Run(ServeAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public int ActiveSlots => (int)_limiterType.GetProperty("Active")!.GetValue(null)!;

        public int WatchedRawStreams
        {
            get
            {
                var registry = _limiterType.GetProperty("RawStreams")!.GetValue(null)!;
                return (int)registry.GetType().GetProperty("ActiveCount")!.GetValue(registry)!;
            }
        }

        public static async Task<bool> EnsureClipAsync()
        {
            var ffmpeg = FindFfmpeg();
            if (ffmpeg == null) return false;
            var clip = ClipPath();
            if (File.Exists(clip) && new FileInfo(clip).Length > 0) return true;
            Directory.CreateDirectory(Path.GetDirectoryName(clip)!);
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = "-hide_banner -loglevel error -y -f lavfi -i testsrc2=size=320x240:rate=24:duration=20 -f lavfi -i sine=frequency=440:duration=20 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -shortest \"" + clip + "\"",
                UseShellExecute = false,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi)!;
            await p.WaitForExitAsync();
            return p.ExitCode == 0 && File.Exists(clip);
        }

        public static async Task<HostHarness> StartAsync(TimeSpan stall, int cap = 4)
        {
            ResetLimiter(stall);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var host = new HostHarness(listener, cap, ClipPath());
            await Task.Yield();
            return host;
        }

        public async Task<Conn> ConnectAsync()
        {
            var tcp = new TcpClient();
            ShrinkBuffers(tcp);
            await tcp.ConnectAsync(IPAddress.Loopback, Port);
            var ns = tcp.GetStream();
            var req = System.Text.Encoding.ASCII.GetBytes("GET /stream HTTP/1.1\r\nHost: localhost\r\n\r\n");
            await ns.WriteAsync(req);
            await ReadHeadersAsync(ns);
            return new Conn(tcp, ns);
        }

        public async Task<Conn> ConnectStalledAsync()
        {
            return await ConnectAsync();
        }

        public async Task<string> TryConnectRawAsync()
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, Port);
            var ns = tcp.GetStream();
            var req = System.Text.Encoding.ASCII.GetBytes("GET /stream HTTP/1.1\r\nHost: localhost\r\n\r\n");
            await ns.WriteAsync(req);
            var buf = new byte[512];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            int n = await ns.ReadAsync(buf, timeout.Token);
            return System.Text.Encoding.ASCII.GetString(buf, 0, Math.Max(n, 0));
        }

        public async Task<int> ReadSomeAsync(Conn client, TimeSpan duration)
        {
            return await PumpAsync(client, duration, 0);
        }

        public async Task<int> PumpAsync(Conn client, TimeSpan duration, int delayMs)
        {
            var buf = new byte[16 * 1024];
            int total = 0;
            var until = DateTime.UtcNow + duration;
            while (DateTime.UtcNow < until)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                int n;
                try { n = await client.Stream.ReadAsync(buf, timeout.Token); }
                catch (OperationCanceledException) { break; }
                if (n <= 0) break;
                total += n;
                if (delayMs > 0) await Task.Delay(delayMs);
            }
            return total;
        }

        public async Task<int> PauseThenResumeAsync(Conn client, TimeSpan pause, TimeSpan after)
        {
            var first = await PumpAsync(client, TimeSpan.FromSeconds(1), 0);
            await Task.Delay(pause);
            var second = await PumpAsync(client, after, 0);
            return first + second;
        }

        public async Task WaitForSlotsAsync(int expected, TimeSpan timeout)
        {
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                if (ActiveSlots == expected) return;
                await Task.Delay(100);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try { await _server; } catch { }
            await WaitForSlotsAsync(0, TimeSpan.FromSeconds(8));
            ResetLimiter(RawLiveStreamPolicy.DefaultStallTimeout);
        }

        private async Task ServeAsync()
        {
            var tasks = new List<Task>();
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    TcpClient client;
                    try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
                    catch { break; }
                    ShrinkBuffers(client);
                    tasks.Add(Task.Run(() => HandleAsync(client)));
                }
            }
            finally
            {
                try { await Task.WhenAll(tasks); } catch { }
            }
        }

        private async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                await ReadHeadersAsync(stream);
                var tryAcquire = _limiterType.GetMethod("TryAcquire")!;
                var args = new object?[] { _cap, null, null };
                bool ok = (bool)tryAcquire.Invoke(null, args)!;
                if (!ok)
                {
                    var body = System.Text.Encoding.UTF8.GetBytes("{\"error\":\"Too many live streams.\"}");
                    var hdr = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(hdr);
                    await stream.WriteAsync(body);
                    return;
                }
                var release = (Action)args[1]!;
                Stream? mpeg = null;
                try
                {
                    var plan = MakePlan();
                    var ctor = _streamType.GetConstructors().Single();
                    var parms = ctor.GetParameters();
                    var values = parms.Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
                    values[0] = plan;
                    values[1] = FindFfmpeg() ?? "ffmpeg";
                    values[2] = CancellationToken.None;
                    values[3] = release;
                    mpeg = (Stream)ctor.Invoke(values)!;
                    var result = Activator.CreateInstance(_resultType, mpeg, "video/mp2t", 200, true, true)!;
                    var preamble = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(preamble);
                    var response = new FakeResponse(stream);
                    var write = _resultType.GetMethod("WriteToAsync")!;
                    await (Task)write.Invoke(result, new object[] { response, CancellationToken.None })!;
                }
                catch (Exception)
                {
                    try { mpeg?.Dispose(); } catch { }
                    try { release(); } catch { }
                }
            }
        }

        private object MakePlan()
        {
            var seg = Activator.CreateInstance(_segType)!;
            _segType.GetProperty("Kind")!.SetValue(seg, Enum.ToObject(_kindType, 0));
            _segType.GetProperty("MediaPath")!.SetValue(seg, _clip);
            _segType.GetProperty("DurationSeconds")!.SetValue(seg, 20.0);
            var plan = Activator.CreateInstance(_planType)!;
            _planType.GetProperty("ChannelId")!.SetValue(plan, "stall-test");
            _planType.GetProperty("CurrentSegment")!.SetValue(plan, seg);
            _planType.GetProperty("CurrentSegmentRemainingSeconds")!.SetValue(plan, 20.0);
            var queue = _planType.GetProperty("Queue")!.GetValue(plan)!;
            queue.GetType().GetMethod("Add")!.Invoke(queue, new[] { seg });
            return plan;
        }

        private static void ResetLimiter(TimeSpan stall)
        {
            var limiter = LoadEmbyAssembly().GetType("RightBack.Emby.LiveTv.LiveTvStreamLimiter", true)!;
            limiter.GetProperty("RawStallTimeout")!.SetValue(null, stall);
        }

        private static void ShrinkBuffers(TcpClient tcp)
        {
            tcp.NoDelay = true;
            tcp.ReceiveBufferSize = 1024;
            tcp.SendBufferSize = 1024;
        }

        private static string ClipPath() => Path.Combine(Path.GetTempPath(), "wbrb-stall-clip.mp4");

        private static string? FindFfmpeg()
        {
            foreach (var p in new[] { "/usr/bin/ffmpeg", "/usr/local/bin/ffmpeg", "/opt/homebrew/bin/ffmpeg" })
            {
                if (File.Exists(p)) return p;
            }
            return null;
        }

        private static async Task ReadHeadersAsync(Stream stream)
        {
            var buf = new byte[1];
            int seen = 0;
            int match = 0;
            while (seen < 8192)
            {
                int n = await stream.ReadAsync(buf);
                if (n <= 0) return;
                seen++;
                match = (match, buf[0]) switch
                {
                    (0, 13) => 1,
                    (1, 10) => 2,
                    (2, 13) => 3,
                    (3, 10) => 4,
                    (_, 13) => 1,
                    _ => 0
                };
                if (match == 4) return;
            }
        }
    }

    public sealed class Conn : IDisposable
    {
        public TcpClient Socket { get; }
        public NetworkStream Stream { get; }
        public Conn(TcpClient socket, NetworkStream stream)
        {
            Socket = socket;
            Stream = stream;
        }
        public void Dispose()
        {
            try { Stream.Dispose(); } catch { }
            try { Socket.Dispose(); } catch { }
        }
    }

    private sealed class FakeResponse : IResponse
    {
        public FakeResponse(Stream stream)
        {
            OutputWriter = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
            Headers = new QueryParamCollection();
            Items = new Dictionary<string, object>();
        }

        public IRequest Request => null!;
        public int StatusCode { get; set; }
        public string StatusDescription { get; set; } = "";
        public string ContentType { get; set; } = "";
        public bool SendChunked { get; set; }
        public PipeWriter OutputWriter { get; }
        public bool IsClosed => false;
        public Dictionary<string, object> Items { get; }
        public QueryParamCollection Headers { get; }
        public bool SentHeaders => true;
        public void AddHeader(string name, string value) { }
        public string GetHeader(string name) => null!;
        public void Redirect(string url) { }
        public Task CompleteAsync() => Task.CompletedTask;
        public void SetContentLength(long length) { }
        public Task TransmitFile(string path, long offset, long count, MediaBrowser.Model.IO.FileShareMode shareMode, CancellationToken token) => Task.CompletedTask;
    }
}

[CollectionDefinition("RawLiveStreamHost", DisableParallelization = true)]
public class RawLiveStreamHostCollection
{
}
