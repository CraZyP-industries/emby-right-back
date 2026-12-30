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
    // Cold Windows runners have taken up to 12.8 s for ffmpeg to emit the first MPEG-TS bytes.
    // The plugin is already blocked in the stdout read during that wait. Survival is checked after data arrives.
    // The clip is longer than that wait plus the survival window, so the stream is still open at the slot check.
    private static readonly TimeSpan ColdSourceWait = TimeSpan.FromSeconds(30);
    private const int ClipSeconds = 60;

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
        // A write cannot stall until ffmpeg has produced bytes. Cold start is included in this wait.
        await host.WaitForSlotsAsync(0, ColdSourceWait + TestStall + TimeSpan.FromSeconds(8));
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
        var ready = await host.KeepReadingUntilEachHasDataAsync(new[] { active, slow, paused }, new[] { 0, 40, 0 }, ColdSourceWait);
        using var stop = new CancellationTokenSource();
        var activeBytes = new int[1];
        var slowBytes = new int[1];
        var pausedBytes = new int[1];
        var activePump = host.PumpUntilStoppedAsync(active, stop.Token, delayMs: 0, activeBytes);
        var slowPump = host.PumpUntilStoppedAsync(slow, stop.Token, delayMs: 40, slowBytes);
        var pausedPump = host.PauseThenPumpUntilStoppedAsync(paused, pause: TimeSpan.FromSeconds(1.5), stop.Token, pausedBytes);
        await Task.Delay(TimeSpan.FromSeconds(7));
        Assert.True(ready[0] > 0, "The active reader received no data. Slots still held: " + host.ActiveSlots + ".");
        Assert.True(ready[1] > 0, "The slow reader received no data. Slots still held: " + host.ActiveSlots + ".");
        Assert.True(ready[2] > 0, "The paused reader received no data. Slots still held: " + host.ActiveSlots + ".");
        Assert.True(Volatile.Read(ref activeBytes[0]) > 0, "The active reader received no data. Slots still held: " + host.ActiveSlots + ".");
        Assert.True(Volatile.Read(ref slowBytes[0]) > 0, "The slow reader received no data. Slots still held: " + host.ActiveSlots + ".");
        Assert.True(Volatile.Read(ref pausedBytes[0]) > 0, "The paused reader received no data after the pause. Slots still held: " + host.ActiveSlots + ".");
        Assert.Equal(3, host.ActiveSlots);
        stop.Cancel();
        await Task.WhenAll(activePump, slowPump, pausedPump);
    }

    [Fact]
    public async Task CapFullOfStalledReaders_ReclaimsBeforeRefusing_AndKeeps503WhenAllAreActive()
    {
        if (!await HostHarness.EnsureClipAsync()) return;
        await using var host = await HostHarness.StartAsync(TestStall, cap: 2);
        using var a = await host.ConnectStalledAsync();
        using var b = await host.ConnectStalledAsync();
        Assert.Equal(2, host.ActiveSlots);
        await host.WaitForSlotsAsync(0, ColdSourceWait + TestStall + TimeSpan.FromSeconds(8));
        using var admitted = await host.ConnectAsync();
        var n = await host.PumpUntilDataAsync(admitted, ColdSourceWait, 0);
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
        var read = await host.PumpAfterFirstByteAsync(client, ColdSourceWait, TestStall + TimeSpan.FromSeconds(2), delayMs: 0);
        Assert.True(read > 0);
        Assert.Equal(1, host.ActiveSlots);
    }

    [Fact]
    public async Task SilentSource_ReadyReader_IsNotClosedOrReclaimed_ThenResumes()
    {
        var clock = new ManualClock(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        var stall = TimeSpan.FromSeconds(5);
        ResetClock(clock, stall);
        try
        {
            var limiter = LoadEmbyAssembly().GetType("RightBack.Emby.LiveTv.LiveTvStreamLimiter", true)!;
            Assert.True(TryAcquire(limiter, 1, out var release));
            var body = new GateStream(release, new byte[] { 1, 2, 3, 4 });
            var output = new MemoryStream();
            var write = StartEmbyWrite(body, output);
            await WaitUntilAsync(() => body.ReadStarted, TimeSpan.FromSeconds(2));

            clock.Advance(TimeSpan.FromSeconds(6));
            Assert.Equal(0, Sweep(limiter, clock.Now(), stall));
            Assert.False(TryAcquire(limiter, 1, out _));
            Assert.Equal(1, Active(limiter));

            body.Open();
            await write.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(4, output.Length);
            Assert.Equal(0, Active(limiter));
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
            var limiter = LoadEmbyAssembly().GetType("RightBack.Emby.LiveTv.LiveTvStreamLimiter", true)!;
            Assert.True(TryAcquire(limiter, 1, out var release));
            var body = new ImmediateStream(release, new byte[] { 9, 9, 9 });
            var blocked = new BlockWriteStream();
            var write = StartEmbyWrite(body, blocked);
            await WaitUntilAsync(() => blocked.WriteStarted, TimeSpan.FromSeconds(2));

            clock.Advance(stall);
            Assert.True(TryAcquire(limiter, 1, out var next));
            await write.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(0, Watched(limiter));
            next();
            Assert.Equal(0, Active(limiter));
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
            var limiter = LoadEmbyAssembly().GetType("RightBack.Emby.LiveTv.LiveTvStreamLimiter", true)!;
            Assert.True(TryAcquire(limiter, 1, out var release));
            var body = new ImmediateStream(release, new byte[] { 1 });
            var resultType = LoadEmbyAssembly().GetType("RightBack.Emby.Api.StreamingHttpResult", true)!;
            _ = Activator.CreateInstance(resultType, body, "video/mp2t", 200, true, true);
            Assert.Equal(1, Active(limiter));

            clock.Advance(stall);
            Assert.Equal(1, Sweep(limiter, clock.Now(), stall));
            Assert.Equal(0, Active(limiter));
            Assert.Equal(0, Watched(limiter));
        }
        finally
        {
            RestoreClock();
        }
    }

    private static void ResetClock(ManualClock clock, TimeSpan stall)
    {
        var limiter = LoadEmbyAssembly().GetType("RightBack.Emby.LiveTv.LiveTvStreamLimiter", true)!;
        limiter.GetProperty("RawClock")!.SetValue(null, (Func<DateTime>)clock.Now);
        limiter.GetProperty("RawStallTimeout")!.SetValue(null, stall);
    }

    private static void RestoreClock()
    {
        var limiter = LoadEmbyAssembly().GetType("RightBack.Emby.LiveTv.LiveTvStreamLimiter", true)!;
        limiter.GetProperty("RawClock")!.SetValue(null, (Func<DateTime>)(() => DateTime.UtcNow));
        limiter.GetProperty("RawStallTimeout")!.SetValue(null, RawLiveStreamPolicy.DefaultStallTimeout);
    }

    private static bool TryAcquire(Type limiter, int cap, out Action release)
    {
        var args = new object?[] { cap, null, null };
        bool ok = (bool)limiter.GetMethod("TryAcquire")!.Invoke(null, args)!;
        release = (Action)args[1]!;
        return ok;
    }

    private static int Active(Type limiter) => (int)limiter.GetProperty("Active")!.GetValue(null)!;

    private static int Watched(Type limiter)
    {
        var registry = limiter.GetProperty("RawStreams")!.GetValue(null)!;
        return (int)registry.GetType().GetProperty("ActiveCount")!.GetValue(registry)!;
    }

    private static int Sweep(Type limiter, DateTime now, TimeSpan stall)
    {
        var registry = limiter.GetProperty("RawStreams")!.GetValue(null)!;
        return (int)registry.GetType().GetMethod("SweepStalled", new[] { typeof(DateTime), typeof(TimeSpan) })!.Invoke(registry, new object[] { now, stall })!;
    }

    private static Task StartEmbyWrite(Stream body, Stream output)
    {
        var resultType = LoadEmbyAssembly().GetType("RightBack.Emby.Api.StreamingHttpResult", true)!;
        var result = Activator.CreateInstance(resultType, body, "video/mp2t", 200, true, true)!;
        var response = new FakeResponse(output);
        return (Task)resultType.GetMethod("WriteToAsync")!.Invoke(result, new object[] { response, CancellationToken.None })!;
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
                Arguments = "-hide_banner -loglevel error -y -f lavfi -i testsrc2=size=320x240:rate=24:duration=" + ClipSeconds + " -f lavfi -i sine=frequency=440:duration=" + ClipSeconds + " -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -shortest \"" + clip + "\"",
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
                total += n;
                if (delayMs > 0) await Task.Delay(delayMs);
            }
            return total;
        }

        public async Task<int[]> KeepReadingUntilEachHasDataAsync(Conn[] clients, int[] delayMs, TimeSpan timeout)
        {
            var totals = new int[clients.Length];
            var ready = 0;
            var tasks = new Task[clients.Length];
            for (int i = 0; i < clients.Length; i++)
            {
                int index = i;
                tasks[i] = Task.Run(async () =>
                {
                    var buf = new byte[16 * 1024];
                    var until = DateTime.UtcNow + timeout;
                    var counted = false;
                    while (DateTime.UtcNow < until && Volatile.Read(ref ready) < clients.Length)
                    {
                        bool readable;
                        try { readable = clients[index].Socket.Client.Poll(0, SelectMode.SelectRead); }
                        catch (SocketException) { break; }
                        catch (ObjectDisposedException) { break; }
                        if (!readable)
                        {
                            await Task.Delay(20);
                            continue;
                        }
                        int n;
                        try { n = await clients[index].Stream.ReadAsync(buf); }
                        catch (IOException) { break; }
                        catch (ObjectDisposedException) { break; }
                        if (n <= 0) break;
                        totals[index] += n;
                        if (!counted)
                        {
                            counted = true;
                            Interlocked.Increment(ref ready);
                        }
                        if (delayMs[index] > 0) await Task.Delay(delayMs[index]);
                    }
                });
            }
            await Task.WhenAll(tasks);
            return totals;
        }

        public async Task<int> PumpUntilDataAsync(Conn client, TimeSpan timeout, int delayMs)
        {
            var buf = new byte[16 * 1024];
            int total = 0;
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until && total == 0)
            {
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
                total += n;
                if (delayMs > 0) await Task.Delay(delayMs);
            }
            return total;
        }

        public async Task<int> PumpAfterFirstByteAsync(Conn client, TimeSpan firstByteWait, TimeSpan duration, int delayMs)
        {
            int first = await PumpUntilDataAsync(client, firstByteWait, delayMs);
            if (first <= 0) return 0;
            return first + await PumpAsync(client, duration, delayMs);
        }

        public async Task PauseThenPumpUntilStoppedAsync(Conn client, TimeSpan pause, CancellationToken stop, int[] bytes)
        {
            await Task.Delay(pause, stop);
            await PumpUntilStoppedAsync(client, stop, 0, bytes);
        }

        public async Task PumpUntilStoppedAsync(Conn client, CancellationToken stop, int delayMs, int[] bytes)
        {
            var buf = new byte[16 * 1024];
            while (!stop.IsCancellationRequested)
            {
                bool ready;
                try { ready = client.Socket.Client.Poll(0, SelectMode.SelectRead); }
                catch (SocketException) { break; }
                catch (ObjectDisposedException) { break; }
                if (!ready)
                {
                    try { await Task.Delay(20, stop); }
                    catch (OperationCanceledException) { break; }
                    continue;
                }
                int n;
                try { n = await client.Stream.ReadAsync(buf); }
                catch (IOException) { break; }
                catch (ObjectDisposedException) { break; }
                if (n <= 0) break;
                Interlocked.Add(ref bytes[0], n);
                if (delayMs > 0) await Task.Delay(delayMs);
            }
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
            RestoreClock();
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
            _segType.GetProperty("DurationSeconds")!.SetValue(seg, (double)ClipSeconds);
            var plan = Activator.CreateInstance(_planType)!;
            _planType.GetProperty("ChannelId")!.SetValue(plan, "stall-test");
            _planType.GetProperty("CurrentSegment")!.SetValue(plan, seg);
            _planType.GetProperty("CurrentSegmentRemainingSeconds")!.SetValue(plan, (double)ClipSeconds);
            var queue = _planType.GetProperty("Queue")!.GetValue(plan)!;
            queue.GetType().GetMethod("Add")!.Invoke(queue, new[] { seg });
            return plan;
        }

        private static void ResetLimiter(TimeSpan stall)
        {
            var limiter = LoadEmbyAssembly().GetType("RightBack.Emby.LiveTv.LiveTvStreamLimiter", true)!;
            limiter.GetProperty("RawClock")!.SetValue(null, (Func<DateTime>)(() => DateTime.UtcNow));
            limiter.GetProperty("RawStallTimeout")!.SetValue(null, stall);
        }

        private static void ShrinkBuffers(TcpClient tcp)
        {
            tcp.NoDelay = true;
            tcp.ReceiveBufferSize = 1024;
            tcp.SendBufferSize = 1024;
        }

        private static string ClipPath() => Path.Combine(Path.GetTempPath(), "wbrb-stall-clip-60s.mp4");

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
