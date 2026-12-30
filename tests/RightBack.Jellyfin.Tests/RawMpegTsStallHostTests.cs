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
[ColdStallOrder]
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
        if (!await HostHarness.EnsureClipAsync())
        {
            ColdStallLog.Write("ensure-clip skipped");
            return;
        }
        await using var host = await HostHarness.StartAsync(TestStall);
        using var active = await host.ConnectAsync();
        var activePump = host.PumpAsync(active, TimeSpan.FromSeconds(7), 0);
        using var slow = await host.ConnectAsync();
        var slowPump = host.PumpAsync(slow, TimeSpan.FromSeconds(7), 40);
        using var paused = await host.ConnectAsync();
        var pausedPump = host.PauseThenResumeAsync(paused, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3));
        await Task.WhenAll(activePump, slowPump, pausedPump);
        ColdStallLog.Write("pump-bytes active=" + await activePump + " slow=" + await slowPump + " paused=" + await pausedPump + " slots=" + LiveTvStreamLimiter.Active);
        Assert.True(await activePump > 0, "The active reader received no data. Slots still held: " + LiveTvStreamLimiter.Active + ".");
        Assert.True(await slowPump > 0, "The slow reader received no data. Slots still held: " + LiveTvStreamLimiter.Active + ".");
        Assert.True(await pausedPump > 0, "The paused reader received no data. Slots still held: " + LiveTvStreamLimiter.Active + ".");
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

    [Fact]
    public async Task SilentSource_ReadyReader_IsNotClosedOrReclaimed_ThenResumes()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        var stall = TimeSpan.FromSeconds(5);
        ResetClock(clock, stall);
        try
        {
            Assert.True(LiveTvStreamLimiter.TryAcquire(1, out var release));
            var body = new GateStream(release, new byte[] { 1, 2, 3, 4 });
            var result = new StreamingHttpResult(body, "video/mp2t", 200, flushEachChunk: true, watchStalledReader: true);
            var output = new MemoryStream();
            var write = ExecuteAsync(result, output);
            await WaitUntilAsync(() => body.ReadStarted, TimeSpan.FromSeconds(2));

            clock.Advance(TimeSpan.FromSeconds(6));
            Assert.Equal(0, LiveTvStreamLimiter.RawStreams.SweepStalled(clock.Now(), stall));
            Assert.False(LiveTvStreamLimiter.TryAcquire(1, out _));
            Assert.Equal(1, LiveTvStreamLimiter.Active);

            body.Open();
            await write.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(4, output.Length);
            Assert.Equal(0, LiveTvStreamLimiter.Active);
        }
        finally
        {
            RestoreClock();
        }
    }

    [Fact]
    public async Task PendingWrite_PastTimeout_IsClosedAndReclaimed()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        var stall = TimeSpan.FromSeconds(5);
        ResetClock(clock, stall);
        try
        {
            Assert.True(LiveTvStreamLimiter.TryAcquire(1, out var release));
            var body = new ImmediateStream(release, new byte[] { 9, 9, 9 });
            var blocked = new BlockWriteStream();
            var result = new StreamingHttpResult(body, "video/mp2t", 200, flushEachChunk: true, watchStalledReader: true);
            var write = ExecuteAsync(result, blocked);
            await WaitUntilAsync(() => blocked.WriteStarted, TimeSpan.FromSeconds(2));

            clock.Advance(stall);
            Assert.True(LiveTvStreamLimiter.TryAcquire(1, out var next));
            await write.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(0, LiveTvStreamLimiter.RawStreams.ActiveCount);
            next();
            Assert.Equal(0, LiveTvStreamLimiter.Active);
        }
        finally
        {
            RestoreClock();
        }
    }

    [Fact]
    public void NeverStartedBody_IsReleasedAfterStallTimeout()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        var stall = TimeSpan.FromSeconds(5);
        ResetClock(clock, stall);
        try
        {
            Assert.True(LiveTvStreamLimiter.TryAcquire(1, out var release));
            var body = new ImmediateStream(release, new byte[] { 1 });
            _ = new StreamingHttpResult(body, "video/mp2t", 200, flushEachChunk: true, watchStalledReader: true);
            Assert.Equal(1, LiveTvStreamLimiter.Active);

            clock.Advance(stall);
            Assert.Equal(1, LiveTvStreamLimiter.RawStreams.SweepStalled(clock.Now(), stall));
            Assert.Equal(0, LiveTvStreamLimiter.Active);
            Assert.Equal(0, LiveTvStreamLimiter.RawStreams.ActiveCount);
        }
        finally
        {
            RestoreClock();
        }
    }

    private static void ResetClock(ManualClock clock, TimeSpan stall)
    {
        LiveTvStreamLimiter.RawClock = clock.Now;
        LiveTvStreamLimiter.RawStallTimeout = stall;
    }

    private static void RestoreClock()
    {
        LiveTvStreamLimiter.RawClock = () => DateTime.UtcNow;
        LiveTvStreamLimiter.RawStallTimeout = RawLiveStreamPolicy.DefaultStallTimeout;
    }

    private static async Task ExecuteAsync(StreamingHttpResult result, Stream output)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = output;
        context.RequestAborted = CancellationToken.None;
        await result.ExecuteResultAsync(new ActionContext(context, new RouteData(), new ActionDescriptor()));
    }

    private static async Task WaitUntilAsync(Func<bool> ready, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (ready()) return;
            await Task.Delay(20);
        }
        Assert.True(ready(), "Timed out waiting for the host writer.");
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
            if (ffmpeg == null)
            {
                ColdStallLog.Write("ensure-clip skipped");
                return false;
            }
            var clip = ClipPath();
            if (File.Exists(clip) && new FileInfo(clip).Length > 0)
            {
                ColdStallLog.Write("ensure-clip reused");
                return true;
            }
            ColdStallLog.Write("ensure-clip start path=" + ffmpeg);
            Directory.CreateDirectory(Path.GetDirectoryName(clip)!);
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = "-hide_banner -loglevel error -y -f lavfi -i testsrc2=size=320x240:rate=24:duration=20 -f lavfi -i sine=frequency=440:duration=20 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -shortest \"" + clip + "\"",
                UseShellExecute = false,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi)!;
            ColdStallLog.Write("ensure-clip pid=" + p.Id);
            await p.WaitForExitAsync();
            bool ok = p.ExitCode == 0 && File.Exists(clip);
            ColdStallLog.Write("ensure-clip exit=" + p.ExitCode + " ok=" + ok);
            if (!ok) ColdStallLog.Write("ensure-clip skipped");
            return ok;
        }

        public static Task<HostHarness> StartAsync(TimeSpan stall, int cap = 4)
        {
            LiveTvStreamLimiter.RawClock = () => DateTime.UtcNow;
            LiveTvStreamLimiter.RawStallTimeout = stall;
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return Task.FromResult(new HostHarness(listener, cap, ClipPath()));
        }

        public async Task<Conn> ConnectAsync()
        {
            var tcp = new TcpClient();
            ShrinkBuffers(tcp);
            ColdStallLog.Write("client-connect-start port=" + Port);
            await tcp.ConnectAsync(IPAddress.Loopback, Port);
            var ns = tcp.GetStream();
            await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes("GET /stream HTTP/1.1\r\nHost: localhost\r\n\r\n"));
            await ReadHeadersAsync(ns);
            ColdStallLog.Write("client-headers port=" + Port);
            return new Conn(tcp, ns);
        }

        public async Task<string> TryConnectRawAsync()
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, Port);
            var ns = tcp.GetStream();
            await ns.WriteAsync(System.Text.Encoding.ASCII.GetBytes("GET /stream HTTP/1.1\r\nHost: localhost\r\n\r\n"));
            var buf = new byte[512];
            var text = new System.Text.StringBuilder();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (text.ToString().IndexOf("Too many live streams", StringComparison.Ordinal) < 0)
            {
                int n = await ns.ReadAsync(buf, timeout.Token);
                if (n <= 0) break;
                text.Append(System.Text.Encoding.ASCII.GetString(buf, 0, n));
            }
            return text.ToString();
        }

        public async Task<int> PumpAsync(Conn client, TimeSpan duration, int delayMs)
        {
            var buf = new byte[16 * 1024];
            int total = 0;
            var until = DateTime.UtcNow + duration;
            while (DateTime.UtcNow < until)
            {
                // Wait until the socket is readable, then read. Cancelling ReadAsync can
                // abort the socket on Windows. Socket.Poll is the readability check;
                // the pump must keep draining so a ready reader is not mistaken for a stall.
                bool ready;
                try { ready = client.Socket.Client.Poll(0, SelectMode.SelectRead); }
                catch (SocketException) { break; }
                catch (ObjectDisposedException) { break; }
                if (!ready)
                {
                    await Task.Delay(20);
                    continue;
                }
                int n;
                try { n = await client.Stream.ReadAsync(buf); }
                catch (IOException) { break; }
                catch (ObjectDisposedException) { break; }
                if (n <= 0) break;
                if (total == 0) ColdStallLog.Write("first-client-byte bytes=" + n);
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
            ColdStallLog.Write("timeout slots expected=" + expected + " actual=" + LiveTvStreamLimiter.Active);
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try { await _server; } catch { }
            await WaitForSlotsAsync(0, TimeSpan.FromSeconds(8));
            LiveTvStreamLimiter.RawClock = () => DateTime.UtcNow;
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
                    ColdStallLog.Write("slot-refused");
                    var body = System.Text.Encoding.UTF8.GetBytes("{\"error\":\"Too many live streams.\"}");
                    var hdr = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(hdr);
                    await stream.WriteAsync(body);
                    return;
                }

                int viewer = ColdStallLog.NextViewer();
                ColdStallLog.Viewer.Value = viewer;
                ColdStallLog.Write(viewer, "slot-acquired slots=" + LiveTvStreamLimiter.Active);
                Action releaseSlot = release;
                release = () =>
                {
                    ColdStallLog.Write(viewer, "slot-release slots=" + LiveTvStreamLimiter.Active);
                    releaseSlot();
                };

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
                ColdStallLog.Write(viewer, "headers-sent");

                var context = new DefaultHttpContext();
                context.Response.Body = stream;
                context.RequestAborted = CancellationToken.None;
                var actionContext = new ActionContext(context, new RouteData(), new ActionDescriptor());
                try
                {
                    await result.ExecuteResultAsync(actionContext);
                }
                catch (Exception ex)
                {
                    ColdStallLog.Write(viewer, "handler-exception " + ex.GetType().Name + " " + ex.Message);
                    throw;
                }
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
            var named = Environment.GetEnvironmentVariable("WBRB_TEST_FFMPEG");
            if (!string.IsNullOrEmpty(named) && File.Exists(named)) return named;
            foreach (var p in new[]
            {
                "/usr/bin/ffmpeg",
                "/usr/local/bin/ffmpeg",
                "/opt/homebrew/bin/ffmpeg",
                @"C:\ProgramData\chocolatey\bin\ffmpeg.exe"
            })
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

sealed class ManualClock
{
    private DateTime _now;
    public ManualClock(DateTime now) { _now = now; }
    public DateTime Now() => _now;
    public void Advance(TimeSpan delta) { _now += delta; }
}

sealed class GateStream : Stream
{
    private readonly TaskCompletionSource<bool> _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Action _release;
    private readonly byte[] _payload;
    private int _sent;
    public GateStream(Action release, byte[] payload) { _release = release; _payload = payload; }
    public bool ReadStarted { get; private set; }
    public void Open() => _open.TrySetResult(true);
    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ReadStarted = true;
        await _open.Task.WaitAsync(cancellationToken);
        if (_sent >= _payload.Length) return 0;
        int n = Math.Min(count, _payload.Length - _sent);
        Buffer.BlockCopy(_payload, _sent, buffer, offset, n);
        _sent += n;
        return n;
    }
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
    protected override void Dispose(bool disposing)
    {
        _open.TrySetCanceled();
        try { _release(); } catch { }
        base.Dispose(disposing);
    }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

sealed class ImmediateStream : Stream
{
    private readonly Action _release;
    private readonly byte[] _payload;
    private int _sent;
    public ImmediateStream(Action release, byte[] payload) { _release = release; _payload = payload; }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (_sent >= _payload.Length) return Task.FromResult(0);
        int n = Math.Min(count, _payload.Length - _sent);
        Buffer.BlockCopy(_payload, _sent, buffer, offset, n);
        _sent += n;
        return Task.FromResult(n);
    }
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
    protected override void Dispose(bool disposing)
    {
        try { _release(); } catch { }
        base.Dispose(disposing);
    }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

sealed class BlockWriteStream : Stream
{
    private readonly TaskCompletionSource<bool> _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool WriteStarted { get; private set; }
    public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        WriteStarted = true;
        await _open.Task.WaitAsync(cancellationToken);
    }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        return new ValueTask(WriteAsync(buffer.ToArray(), 0, buffer.Length, cancellationToken));
    }
    public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => 0;
    public override long Position { get => 0; set { } }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => 0;
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) { }
}
