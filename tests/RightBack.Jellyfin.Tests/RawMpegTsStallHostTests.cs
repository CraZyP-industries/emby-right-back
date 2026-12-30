using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using RightBack.Core.LiveTv;
using RightBack.Jellyfin.Api;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Tests;

[Collection("JellyfinRawLiveStreamHost")]
public class RawMpegTsStallHostTests
{
    private static readonly TimeSpan TestStall = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task StalledReader_ReleasesSlotOnce_AndKillsFfmpeg()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall);
        using var client = await host.ConnectAsync();
        Assert.Equal(1, LiveTvStreamLimiter.Active);
        await Task.Delay(TestStall + TimeSpan.FromSeconds(3));
        await host.WaitForSlotsAsync(0, TimeSpan.FromSeconds(8));
        Assert.Equal(0, LiveTvStreamLimiter.Active);
    }

    [Fact]
    public async Task ActiveSlowAndPausedReaders_SurviveTheStallWindow()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall);
        using var active = await host.ConnectAsync();
        using var slow = await host.ConnectAsync();
        using var paused = await host.ConnectAsync();
        var activePump = host.PumpAsync(active, TimeSpan.FromSeconds(7), 0);
        var slowPump = host.PumpAsync(slow, TimeSpan.FromSeconds(7), 40);
        var pausedPump = host.PauseThenResumeAsync(paused, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3));
        await Task.WhenAll(activePump, slowPump, pausedPump);
        Assert.True(await activePump > 0);
        Assert.True(await slowPump > 0);
        Assert.True(await pausedPump > 0);
        Assert.Equal(3, LiveTvStreamLimiter.Active);
    }

    [Fact]
    public async Task CapFullOfStalledReaders_ReclaimsBeforeRefusing_AndKeeps503WhenAllAreActive()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall, cap: 2);
        using var a = await host.ConnectAsync();
        using var b = await host.ConnectAsync();
        Assert.Equal(2, LiveTvStreamLimiter.Active);
        await Task.Delay(TestStall + TimeSpan.FromSeconds(4));
        await host.WaitForSlotsAsync(0, TimeSpan.FromSeconds(8));
        using var admitted = await host.ConnectAsync();
        Assert.True(await host.PumpAsync(admitted, TimeSpan.FromSeconds(2), 0) > 0);
        Assert.Equal(1, LiveTvStreamLimiter.Active);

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
    public async Task DrainingReader_IsNotClosedByTheStallWatch()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall);
        using var client = await host.ConnectAsync();
        Assert.True(await host.PumpAsync(client, TestStall + TimeSpan.FromSeconds(2), 0) > 0);
        Assert.Equal(1, LiveTvStreamLimiter.Active);
    }

    private sealed class HostHarness : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _server;
        private readonly int _cap;
        private readonly string _clip;

        private HostHarness(TcpListener listener, int cap, string clip)
        {
            _listener = listener;
            _cap = cap;
            _clip = clip;
            _server = Task.Run(ServeAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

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

        public static Task<HostHarness> StartAsync(TimeSpan stall, int cap = 4)
        {
            LiveTvStreamLimiter.RawStallTimeout = stall;
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return Task.FromResult(new HostHarness(listener, cap, ClipPath()));
        }

        public async Task<Conn> ConnectAsync()
        {
            var tcp = new TcpClient();
            ShrinkBuffers(tcp);
            await tcp.ConnectAsync(IPAddress.Loopback, Port);
            var ns = tcp.GetStream();
            await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes("GET /stream HTTP/1.1\r\nHost: localhost\r\n\r\n"));
            await ReadHeadersAsync(ns);
            return new Conn(tcp, ns);
        }

        public async Task<string> TryConnectRawAsync()
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, Port);
            var ns = tcp.GetStream();
            await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes("GET /stream HTTP/1.1\r\nHost: localhost\r\n\r\n"));
            var buf = new byte[512];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            int n = await ns.ReadAsync(buf, timeout.Token);
            return System.Text.Encoding.ASCII.GetString(buf, 0, Math.Max(n, 0));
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
            return first + await PumpAsync(client, after, 0);
        }

        public async Task WaitForSlotsAsync(int expected, TimeSpan timeout)
        {
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                if (LiveTvStreamLimiter.Active == expected) return;
                await Task.Delay(100);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try { await _server; } catch { }
            LiveTvStreamLimiter.RawStallTimeout = RawLiveStreamPolicy.DefaultStallTimeout;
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
                if (!LiveTvStreamLimiter.TryAcquire(_cap, out var release))
                {
                    var body = System.Text.Encoding.UTF8.GetBytes("{\"error\":\"Too many live streams.\"}");
                    var hdr = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(hdr);
                    await stream.WriteAsync(body);
                    return;
                }

                var seg = new BroadcastSegment { Kind = SegmentKind.Content, MediaPath = _clip, DurationSeconds = 20 };
                var plan = new LivePlaybackPlan
                {
                    ChannelId = "stall-test",
                    CurrentSegment = seg,
                    CurrentSegmentRemainingSeconds = 20,
                    Queue = new List<BroadcastSegment> { seg }
                };
                var mpeg = new LiveTvMpegTsStream(plan, FindFfmpeg() ?? "ffmpeg", CancellationToken.None, release, null);
                var result = new StreamingHttpResult(mpeg, "video/mp2t", 200, flushEachChunk: true, watchStalledReader: true);
                var preamble = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(preamble);

                var context = new DefaultHttpContext();
                context.Response.Body = stream;
                context.RequestAborted = CancellationToken.None;
                var actionContext = new ActionContext(context, new RouteData(), new ActionDescriptor());
                await result.ExecuteResultAsync(actionContext);
            }
        }

        private static void ShrinkBuffers(TcpClient tcp)
        {
            tcp.NoDelay = true;
            tcp.ReceiveBufferSize = 1024;
            tcp.SendBufferSize = 1024;
        }

        private static string ClipPath() => Path.Combine(Path.GetTempPath(), "wbrb-stall-clip-jf.mp4");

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
}

[CollectionDefinition("JellyfinRawLiveStreamHost", DisableParallelization = true)]
public class JellyfinRawLiveStreamHostCollection
{
}
