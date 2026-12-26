using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.Encoding;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using Xunit;

namespace RightBack.Core.Tests;

public sealed class BugbotV1152AndPr5FixesTests
{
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
        var root = RepoRoot();
        var candidates = new[]
        {
            Path.Combine(root, "src", "RightBack.Emby", "bin", "Debug", "netstandard2.0", "RightBack.Emby.dll"),
            Path.Combine(root, "src", "RightBack.Emby", "bin", "Release", "netstandard2.0", "RightBack.Emby.dll")
        };
        var path = candidates.FirstOrDefault(File.Exists);
        Assert.False(string.IsNullOrEmpty(path), "RightBack.Emby.dll was not found. Build RightBack.Emby first.");
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "RightBack.Emby");
        return loaded ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(path!);
    }

    // -------------------------------------------------------------------------
    // Fix #1: Cached now schedules must not block on an in-flight guide build
    // -------------------------------------------------------------------------

    [Fact]
    public async Task RefreshingCacheCoordinator_ReturnsCachedNowWindow_WhileGuideIsBuilding()
    {
        var guide = new RefreshingCache<string>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));
        var now = new RefreshingCache<string>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));

        // Populate NowCache first.
        Assert.Equal("now-window", now.Get(() => "now-window"));
        Assert.True(now.HasValue);
        Assert.False(guide.HasValue);

        // Start a slow cold GuideCache build that blocks until released.
        var guideEntered = new ManualResetEventSlim();
        var releaseGuide = new ManualResetEventSlim();
        var guideTask = Task.Run(() => guide.Get(() =>
        {
            guideEntered.Set();
            releaseGuide.Wait(TimeSpan.FromSeconds(10));
            return "guide-window";
        }));

        try
        {
            Assert.True(guideEntered.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(guide.IsBuilding);
            Assert.False(guide.HasValue);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var fromGet = RefreshingCacheCoordinator.GetPreferred(guide, () => "guide-window", now, () => "unexpected", out var status);
            var fromTry = RefreshingCacheCoordinator.TryGetPreferred(guide, () => "guide-window", now, () => "unexpected", TimeSpan.FromMilliseconds(50));
            sw.Stop();

            Assert.Equal("now-window", fromGet);
            Assert.Equal("now-window", fromTry);
            Assert.Equal(ClientCacheStatus.Hit, status);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"Expected fast NowCache hit, took {sw.ElapsedMilliseconds}ms");
        }
        finally
        {
            releaseGuide.Set();
            await guideTask;
        }
    }

    [Fact]
    public async Task RefreshingCacheCoordinator_ColdTryRespectsTimeout_AndColdGetCoalescesOntoGuide()
    {
        var guide = new RefreshingCache<string>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));
        var now = new RefreshingCache<string>(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));

        var guideEntered = new ManualResetEventSlim();
        var releaseGuide = new ManualResetEventSlim();
        int fallbackBuilds = 0;

        var guideTask = Task.Run(() => guide.Get(() =>
        {
            guideEntered.Set();
            releaseGuide.Wait(TimeSpan.FromSeconds(10));
            return "guide-window";
        }));

        try
        {
            Assert.True(guideEntered.Wait(TimeSpan.FromSeconds(5)));

            // Neither cache has a value; TryGetPreferred must respect its timeout.
            var timedOut = RefreshingCacheCoordinator.TryGetPreferred(
                guide,
                () => "guide-window",
                now,
                () => { Interlocked.Increment(ref fallbackBuilds); return "now-window"; },
                TimeSpan.FromMilliseconds(40));
            Assert.Null(timedOut);

            // GetPreferred still coalesces onto the in-flight GuideCache build without starting a duplicate fallback build.
            var joinedTask = Task.Run(() => RefreshingCacheCoordinator.GetPreferred(
                guide,
                () => "guide-window",
                now,
                () => { Interlocked.Increment(ref fallbackBuilds); return "now-window"; },
                out _));

            await Task.Delay(30);
            releaseGuide.Set();

            Assert.Equal("guide-window", await guideTask);
            Assert.Equal("guide-window", await joinedTask);
            Assert.Equal(0, fallbackBuilds);
        }
        finally
        {
            releaseGuide.Set();
        }
    }

    // -------------------------------------------------------------------------
    // Fix #2: Bumper filters applied before station preference
    // -------------------------------------------------------------------------

    [Fact]
    public void BumperSelector_FallsBackToFreshAffiliate_WhenExactStationClipIsCoolingOrExcluded()
    {
        var exactLocal = new FillerClip
        {
            ItemId = "b-wnbc",
            Name = "WNBC Right Back",
            FilePath = "/filler/wnbc_brb.mp4",
            Type = FillerClipType.PreBump,
            Channel = "ny_wnbc",
            Decade = 1980,
            DurationSeconds = 5
        };
        var affiliate = new FillerClip
        {
            ItemId = "b-nbc",
            Name = "NBC Right Back",
            FilePath = "/filler/nbc_brb.mp4",
            Type = FillerClipType.PreBump,
            Channel = "nbc",
            Decade = 1980,
            DurationSeconds = 5
        };
        var generic = new FillerClip
        {
            ItemId = "b-generic",
            Name = "Generic Right Back",
            FilePath = "/filler/generic_brb.mp4",
            Type = FillerClipType.PreBump,
            Channel = null,
            Decade = 1980,
            DurationSeconds = 5
        };

        var index = new InMemoryFillerIndex();
        index.ReplaceAll(new[] { exactLocal, affiliate, generic });

        // Sanity: when nothing is cooling or excluded, exact station wins.
        var freshPick = BumperSelector.SelectBumperOut(index, "wnbc", 1980, null, new Random(1));
        Assert.Equal("b-wnbc", freshPick.Clip?.ItemId);
        Assert.Equal(BumperTier.StationDecade, freshPick.Tier);

        // When exact station is on cooldown, BreakPlanner (which uses BumperSelector.SelectWithCooldown) must pick fresh affiliate instead of generic.
        var cooldown = new InMemoryRecentClipTracker(60);
        Assert.True(cooldown.TryReserve("b-wnbc"));
        var breakPlan = new BreakPlanner(index, new Random(1), 60) { BumperCooldown = cooldown }.Build(new BreakRequest
        {
            Channel = "wnbc",
            Decade = 1980,
            IncludeBumps = true,
            Seconds = 30
        });
        Assert.Equal("b-nbc", breakPlan.Clips.FirstOrDefault()?.ItemId);
        Assert.Equal(BumperTier.StationDecade, breakPlan.BumperOutTier);

        // When exact station is excluded, affiliate must win instead of generic (and match uncached path).
        var exclude = new HashSet<string>(StringComparer.Ordinal) { "b-wnbc" };
        var excludedCached = BumperSelector.SelectBumperOut(index, "wnbc", 1980, null, new Random(1), exclude);
        var uncachedProxy = new FilteredFillerIndex(index, _ => true);
        var excludedUncached = BumperSelector.SelectBumperOut(uncachedProxy, "wnbc", 1980, null, new Random(1), exclude);

        Assert.Equal("b-nbc", excludedCached.Clip?.ItemId);
        Assert.Equal(BumperTier.StationDecade, excludedCached.Tier);
        Assert.Equal(excludedUncached.Clip?.ItemId, excludedCached.Clip?.ItemId);
        Assert.Equal(excludedUncached.Tier, excludedCached.Tier);
    }

    // -------------------------------------------------------------------------
    // Fix #3: LiveTvDefaultBreakSeconds honored unless channel overrides it
    // -------------------------------------------------------------------------

    [Fact]
    public void VirtualChannelStore_HonorsDefaultBreakSeconds_AndPreservesExplicitOverrides()
    {
        // Default channels: Classic TV inherits configured default; Movie Night stays at its explicit 150s.
        var defaults = VirtualChannelStore.DefaultChannels(120);
        Assert.Equal(120, defaults.Single(c => c.Id == "classic-tv").BreakTargetSeconds);
        Assert.Equal(150, defaults.Single(c => c.Id == "movie-night").BreakTargetSeconds);

        // JSON omitting breakTargetSeconds or setting 0 inherits defaultBreakSeconds; explicit value stays.
        const string json = """
            [
              {"id":"omitted","number":"10","name":"Omitted","contentType":"Episode"},
              {"id":"zero","number":"11","name":"Zero","contentType":"Episode","breakTargetSeconds":0},
              {"id":"explicit","number":"12","name":"Explicit","contentType":"Movie","breakTargetSeconds":180}
            ]
            """;
        var parsed = VirtualChannelStore.Parse(json, 135);
        Assert.Equal(135, parsed.Single(c => c.Id == "omitted").BreakTargetSeconds);
        Assert.Equal(135, parsed.Single(c => c.Id == "zero").BreakTargetSeconds);
        Assert.Equal(180, parsed.Single(c => c.Id == "explicit").BreakTargetSeconds);

        // Clamping bounds (15..300) still apply.
        Assert.Equal(15, VirtualChannelStore.Parse(json, 5).Single(c => c.Id == "omitted").BreakTargetSeconds);
        Assert.Equal(300, VirtualChannelStore.Parse(json, 999).Single(c => c.Id == "omitted").BreakTargetSeconds);

        // Both hosts wire LiveTvDefaultBreakSeconds into VirtualChannelStore.Parse.
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var src = File.ReadAllText(Path.Combine(RepoRoot(), "src", host, "LiveTv", "LiveTvScheduleSource.cs"));
            Assert.Contains("VirtualChannelStore.Parse(config?.LiveTvChannelsJson, config?.LiveTvDefaultBreakSeconds ?? 90)", src);
        }
    }

    // -------------------------------------------------------------------------
    // Fix #4: _failedInARow resets after a segment produces output
    // -------------------------------------------------------------------------

    [Fact]
    public void LiveTvStreamers_ResetFailedInARow_WhenSegmentProducesOutput()
    {
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var src = File.ReadAllText(Path.Combine(RepoRoot(), "src", host, "LiveTv", "EmbyLiveTvStreamer.cs"));
            Assert.Contains("if (_segmentProducedOutput && (exitCode == 0 || _segmentBytesRead >= MinHealthySegmentBytes))", src);
            Assert.Contains("_failedInARow = 0;", src);
            Assert.Contains("_queueRefiller.NoteOutput();", src);
        }
    }

    // -------------------------------------------------------------------------
    // Fix #5: Second probe runs CheckFastStart so non-faststart MP4 isn't skipped
    // -------------------------------------------------------------------------

    [Fact]
    public void EmbyFillerConverter_AuditWithFastStart_FlagsNonFastStartMp4AfterFreshProbe()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), "wbrb-faststart-test-" + Guid.NewGuid().ToString("N") + ".mp4");
        try
        {
            // Write a minimal valid MP4 box header sequence with mdat BEFORE moov (non-faststart).
            using (var fs = File.Create(tempFile))
            {
                WriteAtom(fs, "ftyp", new byte[12]);
                WriteAtom(fs, "mdat", new byte[16]);
                WriteAtom(fs, "moov", new byte[16]);
            }

            var embyAsm = LoadEmbyAssembly();
            var fi = new FileInfo(tempFile);
            dynamic probe = Activator.CreateInstance(embyAsm.GetType("RightBack.Core.Encoding.MediaProbeInfo", throwOnError: true)!)!;
            probe.Path = tempFile;
            probe.FileExists = true;
            probe.FileSizeBytes = fi.Length;
            probe.FileLastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks;
            probe.HasStreamMetadata = true;
            probe.HasVideo = true;
            probe.HasAudio = true;
            probe.DurationSeconds = 30;
            probe.Container = "mp4";
            probe.VideoCodec = "h264";
            probe.AudioCodec = "aac";
            probe.PixelFormat = "yuv420p";
            probe.Width = 1280;
            probe.Height = 720;
            probe.HasFastStart = null; // Fresh ffprobe result has null HasFastStart

            var profilesType = embyAsm.GetType("RightBack.Core.Encoding.FillerCompatProfiles", throwOnError: true)!;
            var profile = profilesType.GetMethod("Resolve", BindingFlags.Static | BindingFlags.Public)!.Invoke(null, new object[] { "UniversalMp4" })!;

            var converterType = embyAsm.GetType("RightBack.Emby.Encoding.EmbyFillerConverter", throwOnError: true)!;
            var method = converterType.GetMethod("AuditWithFastStart", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(method);

            dynamic audit = method!.Invoke(null, new object[] { tempFile, "item-1", probe, profile, true })!;

            Assert.Equal(false, (bool?)probe.HasFastStart);
            Assert.Equal("NeedsRemux", audit.Status.ToString());

            var src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Emby", "Encoding", "EmbyFillerConverter.cs"));
            Assert.Contains("audit = AuditWithFastStart(clip.Path, clip.ItemId, probe, profile);", src);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    private static void WriteAtom(Stream s, string type, byte[] payload)
    {
        int size = 8 + payload.Length;
        s.WriteByte((byte)((size >> 24) & 0xFF));
        s.WriteByte((byte)((size >> 16) & 0xFF));
        s.WriteByte((byte)((size >> 8) & 0xFF));
        s.WriteByte((byte)(size & 0xFF));
        var tag = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(tag, 0, 4);
        s.Write(payload, 0, payload.Length);
    }

    // -------------------------------------------------------------------------
    // Fix #6: Live stream replenishes lookahead queue instead of ending at 6h
    // -------------------------------------------------------------------------

    [Fact]
    public void LiveTvQueueRefiller_AdvancesHorizonIndefinitelyWithOutput_AndCapsEmptyLoops()
    {
        var t0 = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        LivePlaybackPlan MakePlan(DateTime startUtc) => new LivePlaybackPlan
        {
            ChannelId = "classic-tv",
            TunedAtUtc = startUtc,
            CurrentSegmentRemainingSeconds = 1800,
            Queue = new List<BroadcastSegment>
            {
                new BroadcastSegment { ItemId = "s1", DurationSeconds = 1800 },
                new BroadcastSegment { ItemId = "s2", DurationSeconds = 19800 }
            }
        };

        var refiller = new LiveTvQueueRefiller(MakePlan(t0));
        Assert.Equal(t0.AddHours(6), refiller.NextRefillUtc);

        var requestedStarts = new List<DateTime>();
        for (int i = 0; i < 5; i++)
        {
            var ok = refiller.TryRefill(utc =>
            {
                requestedStarts.Add(utc);
                return MakePlan(utc);
            }, CancellationToken.None, out var next, out var err);

            Assert.True(ok);
            Assert.Null(err);
            Assert.NotNull(next);
            refiller.NoteOutput();
        }

        Assert.Equal(new[] { t0.AddHours(6), t0.AddHours(12), t0.AddHours(18), t0.AddHours(24), t0.AddHours(30) }, requestedStarts);

        // Without NoteOutput(), consecutive refills stop after MaxRefillsWithoutOutput.
        for (int i = 0; i < LiveTvQueueRefiller.MaxRefillsWithoutOutput; i++)
        {
            Assert.True(refiller.TryRefill(MakePlan, CancellationToken.None, out _, out _));
        }
        Assert.False(refiller.TryRefill(MakePlan, CancellationToken.None, out _, out _));

        // Cancelled token stops refill immediately.
        var cts = new CancellationTokenSource();
        cts.Cancel();
        refiller.NoteOutput();
        Assert.False(refiller.TryRefill(MakePlan, cts.Token, out _, out _));
    }

    [Fact]
    public void LiveTvQueueRefiller_UsesHorizonEndUtc_WhenScheduleContainsGaps()
    {
        var t0 = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        var channel = new VirtualChannelDefinition { Id = "gap-ch", Number = "105", Name = "Gap Channel", ContentType = "Episode" };
        // Program 1: 12:00 - 12:30; Gap: 12:30 - 14:00; Program 2: 14:00 - 14:30.
        var schedule = new List<BroadcastProgram>
        {
            new BroadcastProgram
            {
                ProgramItemId = "p1",
                StartUtc = t0,
                EndUtc = t0.AddMinutes(30),
                Segments = new List<BroadcastSegment> { new BroadcastSegment { ItemId = "s1", DurationSeconds = 1800, ChannelStartOffsetSeconds = 0 } }
            },
            new BroadcastProgram
            {
                ProgramItemId = "p2",
                StartUtc = t0.AddHours(2),
                EndUtc = t0.AddHours(2.5),
                Segments = new List<BroadcastSegment> { new BroadcastSegment { ItemId = "s2", DurationSeconds = 1800, ChannelStartOffsetSeconds = 0 } }
            }
        };

        var plan = VirtualChannelScheduler.PlanFromSchedule(channel, schedule, t0);
        // Sum of segments is only 1h (13:00), but actual horizon end is 14:30.
        Assert.Equal(t0.AddHours(2.5), plan.HorizonEndUtc);
        var refiller = new LiveTvQueueRefiller(plan);
        Assert.Equal(t0.AddHours(2.5), refiller.NextRefillUtc);
    }

    // -------------------------------------------------------------------------
    // Fix #7: StreamingHttpResult unwraps TargetInvocationException on disconnect
    // -------------------------------------------------------------------------

    private sealed class ThrowingPipeWriter
    {
        private readonly Func<Exception>? _onWrite;
        private readonly Func<Exception>? _onFlush;

        public ThrowingPipeWriter(Func<Exception>? onWrite = null, Func<Exception>? onFlush = null)
        {
            _onWrite = onWrite;
            _onFlush = onFlush;
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> source, CancellationToken cancellationToken)
        {
            if (_onWrite != null) throw _onWrite();
            return default;
        }

        public ValueTask FlushAsync(CancellationToken cancellationToken)
        {
            if (_onFlush != null) throw _onFlush();
            return default;
        }
    }

    [Fact]
    public async Task EmbyStreamingHttpResult_UnwrapsTargetInvocationException_OnClientDisconnect()
    {
        var resultType = LoadEmbyAssembly().GetType("RightBack.Emby.Api.StreamingHttpResult", throwOnError: true)!;
        var invokeAsync = resultType.GetMethod("InvokeAsync", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(invokeAsync);
        var invokeDelegate = (Func<MethodInfo, object, object[], Task>)Delegate.CreateDelegate(
            typeof(Func<MethodInfo, object, object[], Task>), invokeAsync!);

        var writeMethod = typeof(ThrowingPipeWriter).GetMethod(nameof(ThrowingPipeWriter.WriteAsync))!;
        var flushMethod = typeof(ThrowingPipeWriter).GetMethod(nameof(ThrowingPipeWriter.FlushAsync))!;
        var mem = new ReadOnlyMemory<byte>(System.Text.Encoding.UTF8.GetBytes("hello-stream"));

        // 1. Synchronous IOException from WriteAsync unwraps directly to IOException (not TargetInvocationException).
        var writer1 = new ThrowingPipeWriter(onWrite: () => new IOException("Broken pipe"));
        var ioEx = await Assert.ThrowsAsync<IOException>(() => invokeDelegate(writeMethod, writer1, new object[] { mem, CancellationToken.None }));
        Assert.Equal("Broken pipe", ioEx.Message);

        // 2. Synchronous OperationCanceledException from FlushAsync unwraps directly to OperationCanceledException.
        var writer2 = new ThrowingPipeWriter(onFlush: () => new OperationCanceledException("Client aborted"));
        var cancelEx = await Assert.ThrowsAsync<OperationCanceledException>(() => invokeDelegate(flushMethod, writer2, new object[] { CancellationToken.None }));
        Assert.Equal("Client aborted", cancelEx.Message);

        // 3. Healthy ValueTask completes cleanly.
        var writerOk = new ThrowingPipeWriter();
        await invokeDelegate(writeMethod, writerOk, new object[] { mem, CancellationToken.None });
        await invokeDelegate(flushMethod, writerOk, new object[] { CancellationToken.None });

        // 4. WriteToAsync routes both WriteAsync and FlushAsync through InvokeAsync inside its disconnect catch blocks.
        var src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "RightBack.Emby", "Api", "StreamingHttpResult.cs"));
        Assert.Contains("await InvokeAsync(writeAsync, writer,", src);
        Assert.Contains("await InvokeAsync(flush, writer,", src);
    }
}
