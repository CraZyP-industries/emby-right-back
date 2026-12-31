using System.Collections;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RightBack.Core.LiveTv;
using RightBack.Jellyfin.Api;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Tests;

/// <summary>
/// Stall close on Kestrel, which is the host Jellyfin uses. A client that stops reading cannot
/// notice a close, and a peek at unread bytes does not prove one. Closure is the server TCP state.
/// </summary>
[Collection("JellyfinRawLiveStreamHost")]
public class RawMpegTsKestrelStallTests
{
    private static readonly TimeSpan TestStall = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ColdSourceWait = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task StalledReader_ServerClosesTheTcpConnection_WhileAnActiveReaderContinues()
    {
        if (!await KestrelHarness.EnsureClipAsync()) return;
        await using var host = await KestrelHarness.StartAsync(TestStall);

        using var active = await host.ConnectAsync(stall: false);
        using var stalled = await host.ConnectAsync(stall: true);
        Assert.Equal(2, LiveTvStreamLimiter.Active);

        var activeBytes = new int[1];
        using var stop = new CancellationTokenSource();
        var pump = host.PumpUntilStoppedAsync(active, stop.Token, activeBytes);

        await host.WaitForActiveBytesAsync(activeBytes, ColdSourceWait);
        await host.WaitForStalledBodyAsync(stalled, ColdSourceWait);
        Assert.True(Volatile.Read(ref activeBytes[0]) > 0, "The active reader received no data before the stall.");

        // A stable send queue is not a stall. The live source is paced, so the queue can sit still
        // while the writer is waiting on ffmpeg and each later write still completes. The stall
        // window starts only when this reader's write or flush has actually stayed pending.
        var pending = await host.WaitForStalledWriteAsync(ColdSourceWait);
        Assert.True(pending, "The stalled reader never blocked a write. State: " + host.Describe(stalled));
        Assert.False(await host.WaitUntilServerClosedAsync(stalled, TimeSpan.FromMilliseconds(200)), "The stalled connection closed before the stall window elapsed. State: " + host.Describe(stalled));

        var closed = await host.WaitUntilServerClosedAsync(stalled, TestStall + TimeSpan.FromSeconds(8));
        Assert.True(closed, "The server left the stalled TCP connection open after the stall sweep. State: " + host.Describe(stalled));

        var before = Volatile.Read(ref activeBytes[0]);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.True(Volatile.Read(ref activeBytes[0]) > before, "The active reader stopped receiving after the stalled connection was closed.");
        Assert.Equal(1, LiveTvStreamLimiter.Active);
        Assert.True(host.ResponseEnded(stalled), "The stalled response task did not end.");

        // Draining is only meaningful after the server has closed. A timeout here means the socket is still open.
        var drain = await host.DrainAsync(stalled, TimeSpan.FromSeconds(3));
        Assert.True(drain.Closed, "Draining the stalled client did not observe a closed connection. Bytes drained: " + drain.Bytes + ".");

        stop.Cancel();
        await pump;
    }
}

sealed class KestrelHarness : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly int _port;
    private readonly string _clip;
    private readonly Dictionary<int, Task> _responses = new();
    private readonly object _sync = new();

    private KestrelHarness(WebApplication app, int port, string clip)
    {
        _app = app;
        _port = port;
        _clip = clip;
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
            Arguments = "-hide_banner -loglevel error -y -f lavfi -i testsrc=size=320x240:rate=25 -f lavfi -i sine=frequency=440:sample_rate=48000 -t 60 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -shortest \"" + clip + "\"",
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = Process.Start(psi)!;
        await proc.WaitForExitAsync();
        return proc.ExitCode == 0 && File.Exists(clip) && new FileInfo(clip).Length > 0;
    }

    public static async Task<KestrelHarness> StartAsync(TimeSpan stall)
    {
        LiveTvStreamLimiter.RawClock = () => DateTime.UtcNow;
        LiveTvStreamLimiter.RawStallTimeout = stall;

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.Configure<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>(options =>
        {
            options.Limits.MinResponseDataRate = null;
        });
        var app = builder.Build();
        KestrelHarness? harness = null;
        app.MapGet("/stream", async (HttpContext ctx) =>
        {
            await harness!.HandleAsync(ctx);
        });
        await app.StartAsync();
        var port = new Uri(app.Urls.Single()).Port;
        harness = new KestrelHarness(app, port, ClipPath());
        return harness;
    }

    public async Task<TcpClient> ConnectAsync(bool stall)
    {
        var client = new TcpClient();
        if (stall)
        {
            client.ReceiveBufferSize = 1024;
        }
        client.NoDelay = true;
        await client.ConnectAsync(IPAddress.Loopback, _port);
        var stream = client.GetStream();
        var request = System.Text.Encoding.ASCII.GetBytes("GET /stream HTTP/1.1\r\nHost: localhost\r\n\r\n");
        await stream.WriteAsync(request);
        await ReadHeadersAsync(stream);
        return client;
    }

    public async Task WaitForActiveBytesAsync(int[] activeBytes, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (Volatile.Read(ref activeBytes[0]) > 0) return;
            await Task.Delay(20);
        }
        throw new TimeoutException("The active Kestrel reader received no body bytes.");
    }

    public async Task WaitForStalledBodyAsync(TcpClient client, TimeSpan timeout)
    {
        var remote = (IPEndPoint)client.Client.LocalEndPoint!;
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            // Do not read. A stalled client proves the body started when the server has queued bytes
            // or the client socket already holds unread data.
            if (ServerSendQueue(remote.Port) > 0 || client.Available > 0) return;
            await Task.Delay(20);
        }
        throw new TimeoutException("The stalled Kestrel stream produced no body bytes. " + Describe(client));
    }

    public async Task<bool> WaitForStalledWriteAsync(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        DateTime? seen = null;
        while (DateTime.UtcNow < until)
        {
            if (TryGetStalledWriteStart(out var started))
            {
                // The same pending start on two samples means this write stayed blocked.
                // A reader that is still taking data clears the pending start between writes.
                if (seen == started) return true;
                seen = started;
            }
            else
            {
                seen = null;
            }
            await Task.Delay(50);
        }
        return false;
    }

    public async Task<bool> WaitUntilServerClosedAsync(TcpClient client, TimeSpan timeout)
    {
        var remote = (IPEndPoint)client.Client.LocalEndPoint!;
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (!ServerEstablished(remote.Port)) return true;
            await Task.Delay(100);
        }
        return !ServerEstablished(remote.Port);
    }

    public bool ResponseEnded(TcpClient client)
    {
        var remote = (IPEndPoint)client.Client.LocalEndPoint!;
        lock (_sync)
        {
            return _responses.TryGetValue(remote.Port, out var task) && task.IsCompleted;
        }
    }

    public string Describe(TcpClient client)
    {
        var remote = (IPEndPoint)client.Client.LocalEndPoint!;
        return "clientPort=" + remote.Port + " established=" + ServerEstablished(remote.Port) + " sendQueue=" + ServerSendQueue(remote.Port) + " slots=" + LiveTvStreamLimiter.Active + " " + WatchState();
    }

    private static bool TryGetStalledWriteStart(out DateTime started)
    {
        started = default;
        var pending = new List<DateTime>();
        var recentProgress = 0;
        var now = DateTime.UtcNow;
        foreach (var handle in RawHandles())
        {
            var write = HandleField(handle, "_writeStartedUtc");
            var progress = HandleField(handle, "_lastProgressUtc");
            if (write is DateTime writeStarted)
            {
                pending.Add(writeStarted);
            }
            else if (progress is DateTime last && now - last < TimeSpan.FromSeconds(1))
            {
                recentProgress++;
            }
        }
        // One reader is blocked in a write, and the other reader is still taking data.
        if (pending.Count != 1 || recentProgress < 1) return false;
        started = pending[0];
        return true;
    }

    private static string WatchState()
    {
        var parts = new List<string>();
        foreach (var handle in RawHandles())
        {
            var write = HandleField(handle, "_writeStartedUtc");
            var pending = write is DateTime started ? (DateTime.UtcNow - started).TotalMilliseconds.ToString("0") + "ms" : "none";
            parts.Add("pending=" + pending);
        }
        return "handles=" + parts.Count + " [" + string.Join("; ", parts) + "]";
    }

    private static List<object> RawHandles()
    {
        var registry = LiveTvStreamLimiter.RawStreams;
        var handles = (IEnumerable)registry.GetType().GetField("_handles", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!;
        var list = new List<object>();
        foreach (var handle in handles) list.Add(handle);
        return list;
    }

    private static object? HandleField(object handle, string name)
    {
        return handle.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(handle);
    }

    public async Task<(bool Closed, int Bytes)> DrainAsync(TcpClient client, TimeSpan timeout)
    {
        var buf = new byte[16 * 1024];
        int total = 0;
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            while (!cts.IsCancellationRequested)
            {
                int n = await client.GetStream().ReadAsync(buf, cts.Token);
                if (n <= 0) return (true, total);
                total += n;
            }
        }
        catch (OperationCanceledException)
        {
            return (false, total);
        }
        catch (IOException)
        {
            return (true, total);
        }
        return (false, total);
    }

    public async Task PumpUntilStoppedAsync(TcpClient client, CancellationToken stop, int[] bytes)
    {
        var buf = new byte[16 * 1024];
        while (!stop.IsCancellationRequested)
        {
            try
            {
                int n = await client.GetStream().ReadAsync(buf, stop);
                if (n <= 0) break;
                Interlocked.Add(ref bytes[0], n);
            }
            catch (OperationCanceledException) { break; }
            catch (IOException) { break; }
            catch (ObjectDisposedException) { break; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        LiveTvStreamLimiter.RawClock = () => DateTime.UtcNow;
        LiveTvStreamLimiter.RawStallTimeout = RawLiveStreamPolicy.DefaultStallTimeout;
    }

    private async Task HandleAsync(HttpContext ctx)
    {
        var remotePort = ctx.Connection.RemotePort;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync) { _responses[remotePort] = done.Task; }
        try
        {
            if (!LiveTvStreamLimiter.TryAcquire(4, out var release))
            {
                ctx.Response.StatusCode = 503;
                return;
            }
            var seg = new BroadcastSegment { Kind = SegmentKind.Content, MediaPath = _clip, DurationSeconds = 60 };
            var plan = new LivePlaybackPlan
            {
                ChannelId = "kestrel-stall",
                CurrentSegment = seg,
                CurrentSegmentRemainingSeconds = 60,
                Queue = new List<BroadcastSegment> { seg }
            };
            var mpeg = new LiveTvMpegTsStream(plan, FindFfmpeg() ?? "ffmpeg", CancellationToken.None, release, null);
            var result = new StreamingHttpResult(mpeg, "video/mp2t", 200, flushEachChunk: true, watchStalledReader: true);
            var action = new ActionContext(ctx, new RouteData(), new ActionDescriptor());
            await result.ExecuteResultAsync(action);
        }
        finally
        {
            done.TrySetResult();
        }
    }

    private bool ServerEstablished(int clientPort)
    {
        foreach (var row in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
        {
            if (row.LocalEndPoint.Port == _port && row.RemoteEndPoint.Port == clientPort && row.State == TcpState.Established)
            {
                return true;
            }
        }
        return false;
    }

    private long ServerSendQueue(int clientPort)
    {
        // Linux exposes the server send queue in /proc/net/tcp. Other platforms fall back to a positive
        // value only when the connection is still established, which is enough to wait for the stall.
        if (OperatingSystem.IsLinux())
        {
            foreach (var path in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
            {
                if (!File.Exists(path)) continue;
                foreach (var line in File.ReadLines(path).Skip(1))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 5) continue;
                    if (!TryPort(parts[1], out var local) || !TryPort(parts[2], out var remote)) continue;
                    if (local != _port || remote != clientPort) continue;
                    var tx = parts[4].Split(':')[0];
                    return Convert.ToInt64(tx, 16);
                }
            }
            return 0;
        }
        return ServerEstablished(clientPort) ? 64 * 1024 : 0;
    }

    private static bool TryPort(string hexEndpoint, out int port)
    {
        port = 0;
        var colon = hexEndpoint.LastIndexOf(':');
        if (colon < 0) return false;
        return int.TryParse(hexEndpoint.AsSpan(colon + 1), System.Globalization.NumberStyles.HexNumber, null, out port);
    }

    private static async Task ReadHeadersAsync(Stream stream)
    {
        var buf = new byte[1];
        int match = 0;
        int seen = 0;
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

    private static string ClipPath() => Path.Combine(Path.GetTempPath(), "wbrb-stall-clip-jf-60s.mp4");

    private static string? FindFfmpeg()
    {
        var named = Environment.GetEnvironmentVariable("WBRB_TEST_FFMPEG");
        if (!string.IsNullOrEmpty(named) && File.Exists(named)) return named;
        foreach (var p in new[] { "/usr/bin/ffmpeg", "/usr/local/bin/ffmpeg", "/opt/homebrew/bin/ffmpeg", @"C:\ProgramData\chocolatey\bin\ffmpeg.exe" })
        {
            if (File.Exists(p)) return p;
        }
        var exe = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var candidate = Path.Combine(dir.Trim(), exe);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
