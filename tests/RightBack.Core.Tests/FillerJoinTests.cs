using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

/// <summary>Fades and loudness steps at the joins of a commercial break.</summary>
public class FillerJoinTests
{
    private static BroadcastSegment Show(string path = "/m/show.mkv", double start = 0, double seconds = 600) =>
        new() { Kind = SegmentKind.Content, MediaPath = path, StartOffsetSeconds = start, DurationSeconds = seconds };

    private static BroadcastSegment Ad(string path = "/f/ad.mp4", double seconds = 30, bool loop = false) =>
        new() { Kind = SegmentKind.Filler, MediaPath = path, DurationSeconds = seconds, IsSignOffLoop = loop };

    private static LoudnessMeasurement Level(double lufs, double peak = -20) => new() { Lufs = lufs, PeakDb = peak };

    private static string Args(SegmentKind kind, FillerJoinFades? fades, LiveTvStreamProfile profile = LiveTvStreamProfile.Default,
        HardwareAccelResolution? hw = null, ChannelBugConfig? bug = null, double seconds = 30, FillerLevel? level = null) =>
        LiveTvFfmpegArgs.BuildSegmentArguments("/f/ad.mp4", 0, seconds, 100, profile, hw, bug, kind, null, null, FillerLoudnessSettings.Default, null, fades, level);

    // ---- Fades ----

    [Fact]
    public void Filler_FadesBothSides_AndTheFadeOutEndsWithTheClip()
    {
        var fades = FillerJoinFades.For(new[] { Ad("/a"), Ad("/b") }, 1, true);
        Assert.Equal("afade=t=in:st=0:d=0.2,afade=t=out:st=29.8:d=0.2", fades.BuildAudioFilter(30));
        Assert.EndsWith("fade=t=in:st=0:d=0.2,fade=t=out:st=29.8:d=0.2", fades.BuildVideoFilter(30));
        Assert.EndsWith("st=12.137:d=0.2", fades.BuildAudioFilter(12.337));
        Assert.InRange(FillerJoinFades.FadeSeconds * 30, 4, 8);
    }

    [Fact]
    public void VeryShortClip_GetsShorterFades()
    {
        var fades = new FillerJoinFades { FadeIn = true, FadeOut = true };
        Assert.Equal("afade=t=in:st=0:d=0.1,afade=t=out:st=0.3:d=0.1", fades.BuildAudioFilter(0.4));
    }

    [Fact]
    public void Show_GetsNoFades_EvenNextToFiller()
    {
        var queue = new[] { Ad(), Show(), Ad() };
        Assert.Null(FillerJoinFades.For(queue, 1, true));
        var untouched = LiveTvFfmpegArgs.BuildSegmentArguments("/f/ad.mp4", 0, 30, 100);
        Assert.Equal(untouched, Args(SegmentKind.Content, new FillerJoinFades { FadeIn = true, FadeOut = true }, level: new FillerLevel { GainDb = -5 }));
    }

    [Fact]
    public void TuneIn_DoesNotFadeIn_ButTheNextJoinStillFades()
    {
        var fades = FillerJoinFades.For(new[] { Ad(), Ad() }, 0, false);
        Assert.False(fades.FadeIn);
        Assert.True(fades.FadeOut);
    }

    [Fact]
    public void OffAirLoop_DipsWhenItStarts_NotOnEveryRepeat()
    {
        var queue = new[] { Ad("/anthem"), Ad("/loop", loop: true), Ad("/loop", loop: true), Show() };
        var first = FillerJoinFades.For(queue, 1, true);
        var last = FillerJoinFades.For(queue, 2, true);
        Assert.True(first.FadeIn);
        Assert.False(first.FadeOut);
        Assert.False(last.FadeIn);
        Assert.True(last.FadeOut);
    }

    [Fact]
    public void VideoFade_ComesBeforeScalingAndGpuUpload()
    {
        var fades = new FillerJoinFades { FadeIn = true, FadeOut = true };
        var crt = Args(SegmentKind.Filler, fades, LiveTvStreamProfile.CrtNtsc);
        Assert.InRange(crt.IndexOf("fade=t=out"), 0, crt.IndexOf("pad=720"));
        var vaapi = new HardwareAccelResolution { EffectiveMode = HardwareAccelMode.Vaapi, VaapiDevicePath = "/dev/dri/renderD128" };
        var gpu = Args(SegmentKind.Filler, fades, hw: vaapi);
        Assert.InRange(gpu.IndexOf("fade=t=out"), 0, gpu.IndexOf("hwupload"));
    }

    [Theory]
    [InlineData(LiveTvStreamProfile.Default)]
    [InlineData(LiveTvStreamProfile.CrtNtsc)]
    [InlineData(LiveTvStreamProfile.HdCrt)]
    public void VideoFade_WorksWithAChannelBugThatStaysOnDuringBreaks(LiveTvStreamProfile profile)
    {
        var bug = new ChannelBugConfig { Enabled = true, ImagePath = "/logo.png", HideDuringBreaks = false };
        var args = Args(SegmentKind.Filler, new FillerJoinFades { FadeIn = true, FadeOut = true }, profile, bug: bug);
        Assert.Single(Regex.Matches(args, Regex.Escape("[0:v]")));
        Assert.Equal(2, Regex.Matches(args, Regex.Escape("[faded]")).Count);
    }

    // ---- Loudness steps ----

    [Theory]
    [InlineData(-20)]
    [InlineData(-10)]
    [InlineData(-45)]
    public void Cap_KeepsEveryStepFromTheShowWithinTheLimit(double clip)
    {
        var level = FillerLevelPlanner.Plan(FillerLoudnessSettings.Default, Level(clip, clip + 5), Level(-24), null);
        Assert.InRange(level.OutputLufs!.Value, -30, -18);
        Assert.Equal(level.OutputLufs.Value, clip + level.GainDb!.Value, 3);
    }

    [Fact]
    public void Cap_LeavesAModeratelyLouderCommercialLouder()
    {
        var s = FillerLoudnessSettings.Default;
        var ad = FillerLevelPlanner.Plan(s, Level(-18), Level(-24), null);
        Assert.Equal(-2.0, ad.GainDb); // only the volume trim
        Assert.Equal(-20.0, ad.OutputLufs);
        var softer = FillerLevelPlanner.Plan(s, Level(-22), Level(-24), ad.OutputLufs);
        Assert.Equal(-24.0, softer.OutputLufs); // not flattened to the clip before it
    }

    [Fact]
    public void Cap_LimitsTheStepBetweenClipsToo()
    {
        var s = FillerLoudnessSettings.Default;
        var quiet = FillerLevelPlanner.Plan(s, Level(-28), Level(-24), null);
        Assert.Equal(-30.0, quiet.OutputLufs);
        var loud = FillerLevelPlanner.Plan(s, Level(-10), Level(-24), quiet.OutputLufs);
        Assert.Equal(-24.0, loud.OutputLufs);
        var next = FillerLevelPlanner.Plan(s, Level(-10), Level(-24), loud.OutputLufs);
        Assert.Equal(-18.0, next.OutputLufs);
    }

    [Fact]
    public void Cap_LimitIsConfigurable()
    {
        var wide = new FillerLoudnessSettings { FillerMaxJumpDb = 12, FillerVolumeDb = 0 };
        Assert.Equal(-12.0, FillerLevelPlanner.Plan(wide, Level(-8), Level(-24), null).OutputLufs);
        var none = new FillerLoudnessSettings { FillerMaxJumpDb = 0 };
        Assert.Equal(-24.0, FillerLevelPlanner.Plan(none, Level(-8), Level(-24), null).OutputLufs);
        Assert.Equal(20.0, FillerLoudnessFilter.ClampMaxJumpDb(99));
        Assert.Equal(0.0, FillerLoudnessFilter.ClampMaxJumpDb(-1));
        Assert.Equal(6.0, FillerLoudnessFilter.ClampMaxJumpDb(double.NaN));
    }

    [Fact]
    public void Cap_NeverBoostsIntoClipping()
    {
        var level = FillerLevelPlanner.Plan(FillerLoudnessSettings.Default, Level(-40, -4), Level(-20), null);
        Assert.Equal(2.5, level.GainDb);
    }

    [Fact]
    public void Cap_SilentOrUnknownAudio()
    {
        var s = FillerLoudnessSettings.Default;
        var silent = FillerLevelPlanner.Plan(s, Level(-70, -120), Level(-24), -20);
        Assert.Equal(0.0, silent.GainDb);
        Assert.Null(silent.OutputLufs);

        var unmeasured = FillerLevelPlanner.Plan(s, null, Level(-24), null);
        Assert.Equal("loudnorm=I=-26:TP=-1.5:LRA=11", FillerLoudnessFilter.BuildLiveTvAudioFilter(s, SegmentKind.Filler, unmeasured));

        Assert.Equal(-16.0, FillerLevelPlanner.Plan(s, Level(-14), null, null).OutputLufs);
        Assert.Equal(-29.0, FillerLevelPlanner.Plan(s, Level(-14), Level(-50), null).OutputLufs);
    }

    [Fact]
    public void Defaults_CapAt6Db_AndMatchModeKeepsLoudnorm()
    {
        Assert.Equal(FillerLevelingMode.CapJumps, FillerLoudnessSettings.Default.LevelingMode);
        Assert.Equal(6.0, FillerLoudnessSettings.Default.FillerMaxJumpDb);
        Assert.Equal(FillerLevelingMode.Match, FillerLoudnessFilter.ParseMode(" MATCH "));
        Assert.Equal(FillerLevelingMode.CapJumps, FillerLoudnessFilter.ParseMode("nonsense"));
        Assert.Contains("-af \"loudnorm=I=-16:TP=-1.5:LRA=11,volume=-2dB\"", Args(SegmentKind.Filler, null));
        Assert.Contains("-af \"volume=-4.5dB,afade=t=out", Args(SegmentKind.Filler, new FillerJoinFades { FadeOut = true }, level: new FillerLevel { GainDb = -4.5 }));
    }

    [Fact]
    public void Windows_UseTheEndOfTheShowBefore_ElseTheStartOfTheShowAfter()
    {
        var queue = new[] { Show(start: 100, seconds: 500), Ad("/a"), Ad("/b"), Show("/m/next.mkv", 0, 20) };
        var before = FillerLevelPlanner.ShowWindow(queue, 2)!;
        Assert.Equal(("/m/show.mkv", 540.0, 60.0), (before.MediaPath, before.StartSeconds, before.DurationSeconds));
        var after = FillerLevelPlanner.ShowWindow(queue.Skip(1).ToList(), 0)!;
        Assert.Equal(("/m/next.mkv", 0.0, 20.0), (after.MediaPath, after.StartSeconds, after.DurationSeconds));
        Assert.Equal(new[] { "/m/show.mkv", "/a", "/b" }, FillerLevelPlanner.Upcoming(queue, 0).Select(w => w.MediaPath));
        Assert.Empty(FillerLevelPlanner.Upcoming(queue, 2));
    }

    [Fact]
    public void Measurement_ParsesTheEbur128Summary()
    {
        const string text = "[Parsed_ebur128_1 @ 0x1] Summary:\n\n  Integrated loudness:\n    I:         -27.8 LUFS\n    Threshold: -37.8 LUFS\n\n  True peak:\n    Peak:      -26.2 dBFS\n";
        var m = LoudnessMeasurement.Parse(text)!;
        Assert.Equal(-27.8, m.Lufs);
        Assert.Equal(-26.2, m.PeakDb);
        Assert.True(LoudnessMeasurement.Parse(text.Replace("-27.8", "-70.0").Replace("-26.2", "-inf"))!.IsSilent);
        Assert.Null(LoudnessMeasurement.Parse("Stream map '' matches no streams."));
    }

    [Fact]
    public void ChannelPack_CarriesTheSettings_AndOldPacksLeaveThemUnset()
    {
        var pack = ChannelPackExchange.Export(new List<VirtualChannelDefinition>(), null, new ChannelPackBreakSettings { FillerLevelingMode = "match", FillerMaxJumpDb = 0 }, "1", DateTime.UtcNow);
        var json = ChannelPackExchange.Serialize(pack);
        Assert.Contains("\"fillerLevelingMode\":\"match\"", json.Replace(" ", ""));
        Assert.Contains("\"fillerMaxJumpDb\":0", json.Replace(" ", ""));
        var old = ChannelPackExchange.Serialize(ChannelPackExchange.Export(new List<VirtualChannelDefinition>(), null, new ChannelPackBreakSettings(), "1", DateTime.UtcNow));
        Assert.DoesNotContain("fillerMaxJumpDb", old);
        Assert.DoesNotContain("fillerLevelingMode", old);
    }

    [Theory]
    [InlineData("selFillerLevelingMode", "FillerLevelingMode")]
    [InlineData("txtFillerMaxJumpDb", "FillerMaxJumpDb")]
    public void Settings_AreOnThePageAndInTheConfiguration(string elementId, string property)
    {
        string Repo(params string[] parts) => File.ReadAllText(Path.Combine(new[] { V160LiveStateTests.FindRepoRoot(), "src", "RightBack.Emby" }.Concat(parts).ToArray()));
        Assert.Contains("id=\"" + elementId + "\"", Repo("Configuration", "configPage.html"));
        var js = Repo("Configuration", "configPage.js");
        Assert.Equal(2, Regex.Matches(js, "#" + elementId + "'").Count);
        Assert.Contains("config." + property + " =", js);
        Assert.Contains(" " + property + "\n", Repo("PluginConfiguration.cs").Replace("\r", ""));
    }

    // ---- Continuity counters ----

    [Fact]
    public void Continuity_RunsOnAcrossSegments_WhateverTheChunkSize()
    {
        byte[] Packet(int pid, int counter, bool payload = true)
        {
            var p = Enumerable.Repeat((byte)0x47, 188).ToArray();
            p[1] = (byte)(pid >> 8);
            p[2] = (byte)pid;
            p[3] = (byte)((payload ? 0x10 : 0x20) | counter);
            return p;
        }
        var first = Packet(256, 0).Concat(Packet(257, 0)).Concat(Packet(256, 1)).ToArray();
        var second = Packet(256, 0, false).Concat(Packet(256, 0)).Concat(Packet(257, 0)).ToArray();
        foreach (var chunk in new[] { 1, 3, 187, 188, 189, 1000 })
        {
            var fix = new MpegTsContinuity();
            var output = new List<byte>();
            foreach (var segment in new[] { first, second })
            {
                fix.StartSegment();
                var copy = segment.ToArray();
                for (int i = 0; i < copy.Length; i += chunk)
                {
                    fix.Rewrite(copy, i, Math.Min(chunk, copy.Length - i));
                }
                output.AddRange(copy);
            }
            Assert.Equal(new[] { 0, 0, 1, 1, 2, 1 }, Enumerable.Range(0, 6).Select(n => output[n * 188 + 3] & 0x0F));
            var original = first.Concat(second).ToArray();
            Assert.All(Enumerable.Range(0, original.Length).Where(i => i % 188 != 3), i => Assert.Equal(original[i], output[i]));
        }
    }

    // ---- The real streamer with real ffmpeg ----

    private static (int Exit, string Out, string Err) Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo { FileName = exe, Arguments = args, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var err = p.StandardError.ReadToEndAsync();
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, text, err.Result);
    }

    private static Type EmbyType(string name)
    {
        // The newest build: this one, not a stale one of the other configuration.
        var bin = Path.Combine(V160LiveStateTests.FindRepoRoot(), "src", "RightBack.Emby", "bin");
        var dll = Directory.GetFiles(bin, "RightBack.Emby.dll", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        return Assembly.LoadFrom(dll).GetType(name, true)!;
    }

    private static double Loudness(string file, double start, double seconds)
    {
        var r = Run("ffmpeg", new LoudnessWindow(file, start, seconds, SegmentKind.Filler).BuildArguments(null));
        return LoudnessMeasurement.Parse(r.Err)!.Lufs;
    }

    /// <summary>Average brightness of every picture by its time. White is 235, black is 16.</summary>
    private static List<(double Time, double Luma)> Brightness(string file)
    {
        var r = Run("ffmpeg", "-v error -copyts -i \"" + file + "\" -an -fps_mode passthrough -vf signalstats,metadata=print:key=lavfi.signalstats.YAVG:file=- -f null -");
        return Regex.Matches(r.Out, @"pts_time:([\d.]+)\s+lavfi\.signalstats\.YAVG=([\d.]+)")
            .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)))
            .ToList();
    }

    [Fact]
    public void RealStream_DipsBetweenClips_CapsLargeJumps_AndLeavesTheShowAlone()
    {
        try
        {
            Run("ffmpeg", "-version");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return; // ffmpeg not installed on this machine
        }
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-joins-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // A stereo sine at volume v dB measures about v - 21 LUFS.
            string Clip(string name, string size, string rate, int volumeDb, double videoSeconds = 4)
            {
                var path = Path.Combine(dir, name + ".mp4");
                var r = Run("ffmpeg", string.Format(CultureInfo.InvariantCulture,
                    "-v error -y -f lavfi -i color=white:s={0}:r={1}:d={2} -f lavfi -i \"sine=f=1000:r=48000:d=4,volume={3}dB,aformat=channel_layouts=stereo\" -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac \"{4}\"",
                    size, rate, videoSeconds, volumeDb, path));
                Assert.True(r.Exit == 0, r.Err);
                return path;
            }
            var show = Clip("show", "640x360", "24", -6);
            var paths = new[] { show, Clip("loud", "640x480", "30000/1001", 14), Clip("moderate", "320x240", "30", 0, 3.6), Clip("quiet", "640x360", "25", -30), show };

            var segType = EmbyType("RightBack.Core.LiveTv.BroadcastSegment");
            dynamic plan = Activator.CreateInstance(EmbyType("RightBack.Core.LiveTv.LivePlaybackPlan"))!;
            var kinds = EmbyType("RightBack.Core.LiveTv.SegmentKind");
            for (int i = 0; i < paths.Length; i++)
            {
                dynamic seg = Activator.CreateInstance(segType)!;
                seg.Kind = (dynamic)Enum.ToObject(kinds, i == 0 || i == 4 ? 0 : 1);
                seg.MediaPath = paths[i];
                seg.DurationSeconds = 4.0;
                plan.Queue.Add(seg);
            }
            plan.CurrentSegmentRemainingSeconds = 4.0;

            var ctor = EmbyType("RightBack.Emby.LiveTv.LiveTvMpegTsStream").GetConstructors().Single();
            var parms = ctor.GetParameters();
            var values = parms.Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray();
            values[0] = plan;
            values[1] = "ffmpeg";
            values[2] = CancellationToken.None;
            values[Array.FindIndex(parms, p => p.Name == "burstSeconds")] = 1000.0; // no real-time pacing
            var ts = Path.Combine(dir, "out.ts");
            using (var stream = (Stream)ctor.Invoke(values))
            using (var file = File.Create(ts))
            {
                stream.CopyTo(file);
            }

            double showLufs = Loudness(ts, 0.5, 3);
            double loud = Loudness(ts, 4.5, 3), moderate = Loudness(ts, 8.5, 3), quiet = Loudness(ts, 12.5, 3);
            Assert.InRange(loud - showLufs, 5, 7);       // was about 20 dB louder
            Assert.InRange(moderate - showLufs, 3, 5);   // 6 dB louder less the 2 dB trim: not capped
            Assert.InRange(quiet - moderate, -7, -5);    // was about 30 dB quieter
            Assert.InRange(Loudness(ts, 16.5, 3) - showLufs, -0.5, 0.5);

            var pictures = Brightness(ts);
            const double edge = 0.001;
            Assert.All(pictures.Where(p => p.Time < 4 - edge || p.Time > 16 - edge), p => Assert.InRange(p.Luma, 230, 240)); // the show never fades
            foreach (var join in new[] { 8.0, 12.0 })
            {
                var before = pictures.Where(p => p.Time > join - 0.2 && p.Time < join - edge).ToList();
                var after = pictures.Where(p => p.Time > join - edge && p.Time < join + 0.2 - edge).ToList();
                Assert.InRange(before.Count, 4, 8);
                Assert.InRange(after.Count, 4, 8);
                Assert.InRange(before[^1].Luma, 16, 65);
                Assert.InRange(after[0].Luma, 16, 65);
                Assert.Equal(before.Select(p => p.Luma).OrderByDescending(l => l), before.Select(p => p.Luma));
                Assert.Equal(after.Select(p => p.Luma).OrderBy(l => l), after.Select(p => p.Luma));
                Assert.All(pictures.Where(p => p.Time > join + 0.21 && p.Time < join + 3.79), p => Assert.InRange(p.Luma, 230, 240));
            }

            var demux = Run("ffmpeg", "-v verbose -f mpegts -i \"" + ts + "\" -map 0 -c copy -f null -");
            Assert.DoesNotContain("corrupt", demux.Err);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }
}
