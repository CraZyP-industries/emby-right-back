using System.Diagnostics;
using RightBack.Core.LiveTv;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Tests;

[Collection("JellyfinRawLiveStreamHost")]
public class StallWindowsDiagTests
{
    [Fact]
    public async Task WindowsStallMatrix_RepeatsWithoutStopping()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("WBRB_STALL_DIAG"), "1", StringComparison.Ordinal))
        {
            return;
        }
        if (!await RawMpegTsStallHostTests.HostHarness.EnsureClipAsync())
        {
            Console.WriteLine("STALLDIAG ffmpeg missing");
            return;
        }

        Console.WriteLine("STALLDIAG begin " + DateTime.UtcNow.ToString("o"));
        Console.WriteLine("STALLDIAG " + StallDiag.Pool());
        Console.WriteLine("STALLDIAG shim=" + (RawMpegTsStallHostTests.HostHarness.FindFfmpegForDiag() ?? ""));
        var real = FindRealFfmpeg();
        Console.WriteLine("STALLDIAG real=" + (real ?? ""));
        foreach (var path in new[] { RawMpegTsStallHostTests.HostHarness.FindFfmpegForDiag(), real })
        {
            if (path != null && File.Exists(path))
            {
                Console.WriteLine("STALLDIAG file " + path + " bytes=" + new FileInfo(path).Length);
            }
        }

        await RunScenario("a-current-3-shim-watch-smallbuf", repeats: 10, viewers: 3, watch: true, smallBuffers: true, ffmpeg: null);
        await RunScenario("b-watch-off-3-shim", repeats: 10, viewers: 3, watch: false, smallBuffers: true, ffmpeg: null);
        await RunScenario("d-one-viewer-shim", repeats: 10, viewers: 1, watch: true, smallBuffers: true, ffmpeg: null);
        await RunScenario("buf-default-3-shim", repeats: 10, viewers: 3, watch: true, smallBuffers: false, ffmpeg: null);
        if (real != null)
        {
            await RunScenario("e-real-ffmpeg-3", repeats: 10, viewers: 3, watch: true, smallBuffers: true, ffmpeg: real);
        }
        else
        {
            Console.WriteLine("STALLDIAG real ffmpeg not found");
        }

        RawMpegTsStallHostTests.HostHarness.WatchReaders = true;
        RawMpegTsStallHostTests.HostHarness.UseSmallBuffers = true;
        RawMpegTsStallHostTests.HostHarness.FfmpegOverride = null;
        Console.WriteLine("STALLDIAG end " + DateTime.UtcNow.ToString("o"));
    }

    private static async Task RunScenario(string name, int repeats, int viewers, bool watch, bool smallBuffers, string? ffmpeg)
    {
        RawMpegTsStallHostTests.HostHarness.WatchReaders = watch;
        RawMpegTsStallHostTests.HostHarness.UseSmallBuffers = smallBuffers;
        RawMpegTsStallHostTests.HostHarness.FfmpegOverride = ffmpeg;
        int failed = 0;
        for (int i = 1; i <= repeats; i++)
        {
            var result = await RunOnce(viewers);
            if (!result.Ok) failed++;
            Console.WriteLine("STALLDIAG " + name + " run=" + i + " ok=" + result.Ok + " " + result.Summary);
            foreach (var line in result.Details) Console.WriteLine("STALLDIAG   " + line);
        }
        Console.WriteLine("STALLDIAG " + name + " failed=" + failed + "/" + repeats);
    }

    private static async Task<RunResult> RunOnce(int viewers)
    {
        var details = new List<string>();
        await using var host = await RawMpegTsStallHostTests.HostHarness.StartAsync(TimeSpan.FromSeconds(3));
        var conns = new List<RawMpegTsStallHostTests.Conn>();
        var pumps = new List<Task<int>>();
        try
        {
            for (int i = 0; i < viewers; i++)
            {
                var conn = await host.ConnectAsync();
                conns.Add(conn);
                int delay = i == 1 ? 40 : 0;
                if (i == 2)
                {
                    pumps.Add(host.PauseThenResumeAsync(conn, TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3)));
                }
                else
                {
                    pumps.Add(host.PumpAsync(conn, TimeSpan.FromSeconds(7), delay));
                }
            }

            var until = DateTime.UtcNow + TimeSpan.FromSeconds(7);
            while (DateTime.UtcNow < until)
            {
                details.Add(DateTime.UtcNow.ToString("HH:mm:ss.fff") + " slots=" + LiveTvStreamLimiter.Active + " " + StallDiag.Pool());
                await Task.Delay(1000);
            }
            var counts = new int[pumps.Count];
            for (int i = 0; i < pumps.Count; i++) counts[i] = await pumps[i];

            var server = host.Viewers.ToArray();
            bool ok = counts.All(n => n > 0) && LiveTvStreamLimiter.Active == viewers;
            var summary = "slots=" + LiveTvStreamLimiter.Active + " clientBytes=" + string.Join(",", counts);
            for (int i = 0; i < conns.Count; i++)
            {
                var c = conns[i];
                details.Add("client" + i
                    + " connect=" + c.ConnectedUtc.ToString("HH:mm:ss.fff")
                    + " headers=" + c.HeadersUtc.ToString("HH:mm:ss.fff")
                    + " headerBytes=" + c.HeaderBytes
                    + " leftover=" + c.LeftoverAfterHeaders
                    + " got=" + counts[i]
                    + " avail=" + SafeAvailable(c));
            }
            foreach (var viewer in server) details.Add(viewer.Snapshot());
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.ProcessName.IndexOf("ffmpeg", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        details.Add("proc " + p.ProcessName + " pid=" + p.Id + " start=" + p.StartTime.ToUniversalTime().ToString("HH:mm:ss.fff"));
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return new RunResult(ok, summary, details);
        }
        finally
        {
            foreach (var conn in conns) conn.Dispose();
        }
    }

    private static int SafeAvailable(RawMpegTsStallHostTests.Conn conn)
    {
        try { return conn.Socket.Available; } catch { return -1; }
    }

    private static string? FindRealFfmpeg()
    {
        var roots = new[]
        {
            @"C:\ProgramData\chocolatey\lib\ffmpeg\tools",
            @"C:\ProgramData\chocolatey\lib\ffmpeg"
        };
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.GetFiles(root, "ffmpeg.exe", SearchOption.AllDirectories))
            {
                if (file.IndexOf(@"\bin\ffmpeg.exe", StringComparison.OrdinalIgnoreCase) >= 0) return file;
            }
        }
        return null;
    }

    private sealed record RunResult(bool Ok, string Summary, List<string> Details);
}
