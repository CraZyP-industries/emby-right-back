using System.Text.Json;
using RightBack.Core.Diagnostics;

namespace RightBack.Core.Tests;

public class SelfTestTests
{
    private static SelfTestCheck C(string name, string status) => new SelfTestCheck { Name = name, Status = status, Message = status };

    [Fact]
    public void Report_AllPass_IsOverallPass()
    {
        var r = SelfTestReport.Build(new[] { C("a", "pass"), C("b", "pass") }, "1.6.1.0", new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc), 42);
        Assert.True(r.OverallPass);
        Assert.Equal(2, r.PassedCount);
        Assert.Equal(0, r.WarningCount);
        Assert.Equal(0, r.FailedCount);
        Assert.Equal(42, r.DurationMs);
        Assert.Equal("1.6.1.0", r.PluginVersion);
    }

    [Fact]
    public void Report_WarningsDoNotFailTheRun()
    {
        var r = SelfTestReport.Build(new[] { C("a", "pass"), C("b", "warn"), C("c", "warn") }, "1.6.1.0", DateTime.UtcNow, 1);
        Assert.True(r.OverallPass);
        Assert.Equal(1, r.PassedCount);
        Assert.Equal(2, r.WarningCount);
        Assert.Equal(0, r.FailedCount);
    }

    [Fact]
    public void Report_OneFailure_FailsTheRun()
    {
        var r = SelfTestReport.Build(new[] { C("a", "pass"), C("b", "warn"), C("c", "fail") }, "1.6.1.0", DateTime.UtcNow, 1);
        Assert.False(r.OverallPass);
        Assert.Equal(1, r.PassedCount);
        Assert.Equal(1, r.WarningCount);
        Assert.Equal(1, r.FailedCount);
    }

    [Fact]
    public void Report_UnknownStatusCountsAsFailure_AndNullsAreIgnored()
    {
        var r = SelfTestReport.Build(new SelfTestCheck?[] { C("a", "weird"), null, C("b", "PASS") }!, null, DateTime.UtcNow, -5);
        Assert.False(r.OverallPass);
        Assert.Equal(1, r.FailedCount);
        Assert.Equal(1, r.PassedCount);
        Assert.Equal(2, r.Checks.Count);
        Assert.Equal(0, r.DurationMs);
        Assert.Equal(string.Empty, r.PluginVersion);
    }

    [Fact]
    public void Report_Empty_IsPassWithZeroCounts()
    {
        var r = SelfTestReport.Build(null, "1.6.1.0", DateTime.UtcNow, 0);
        Assert.True(r.OverallPass);
        Assert.Empty(r.Checks);
    }

    [Fact]
    public void Report_ToJson_HasTheDocumentedCamelCaseShape()
    {
        var check = new SelfTestCheck { Name = "ChannelsAndStreams", Status = "pass", DurationMs = 3, Message = "ok" };
        check.Details["ChannelCount"] = 23;
        check.Details["Big"] = 5000000000L;
        check.Details["Encoders"] = new List<string> { "h264_nvenc", "h264_vaapi" };
        check.Details["Flag"] = true;
        var r = SelfTestReport.Build(new[] { check }, "1.6.1.0", new DateTime(2026, 12, 20, 12, 30, 0, DateTimeKind.Utc), 7);
        using var doc = JsonDocument.Parse(r.ToJson());
        var root = doc.RootElement;
        Assert.True(root.GetProperty("overallPass").GetBoolean());
        Assert.Equal(1, root.GetProperty("passedCount").GetInt32());
        Assert.Equal(0, root.GetProperty("warningCount").GetInt32());
        Assert.Equal(0, root.GetProperty("failedCount").GetInt32());
        Assert.Equal(7, root.GetProperty("durationMs").GetInt32());
        Assert.Equal("1.6.1.0", root.GetProperty("pluginVersion").GetString());
        Assert.Equal("2026-12-20T12:30:00Z", root.GetProperty("serverTimeUtc").GetString());
        var c0 = root.GetProperty("checks")[0];
        Assert.Equal("ChannelsAndStreams", c0.GetProperty("name").GetString());
        Assert.Equal("pass", c0.GetProperty("status").GetString());
        Assert.Equal(3, c0.GetProperty("durationMs").GetInt32());
        Assert.Equal("ok", c0.GetProperty("message").GetString());
        var d = c0.GetProperty("details");
        Assert.Equal(23, d.GetProperty("ChannelCount").GetInt32());
        Assert.Equal(5000000000d, d.GetProperty("Big").GetDouble());
        Assert.Equal(2, d.GetProperty("Encoders").GetArrayLength());
        Assert.True(d.GetProperty("Flag").GetBoolean());
    }

    [Fact]
    public void Runner_TimesChecks_AndTurnsExceptionsIntoFailures()
    {
        var checks = new List<KeyValuePair<string, Func<SelfTestOutcome>>>
        {
            new("ok", () => SelfTestOutcome.Pass("fine")),
            new("slow", () => { Thread.Sleep(30); return SelfTestOutcome.Warn("hmm"); }),
            new("boom", () => throw new InvalidOperationException("kaput")),
            new("null", () => null!)
        };
        var r = SelfTestRunner.Run(checks, "1.6.1.0", DateTime.UtcNow);
        Assert.Equal(new[] { "ok", "slow", "boom", "null" }, r.Checks.Select(c => c.Name));
        Assert.Equal("pass", r.Checks[0].Status);
        Assert.Equal("warn", r.Checks[1].Status);
        Assert.True(r.Checks[1].DurationMs >= 25);
        Assert.Equal("fail", r.Checks[2].Status);
        Assert.Contains("InvalidOperationException", r.Checks[2].Message);
        Assert.Contains("kaput", r.Checks[2].Message);
        Assert.Equal("fail", r.Checks[3].Status);
        Assert.False(r.OverallPass);
        Assert.Equal(1, r.PassedCount);
        Assert.Equal(1, r.WarningCount);
        Assert.Equal(2, r.FailedCount);
        Assert.True(r.DurationMs >= 25);
    }

    [Fact]
    public void Names_AreTheSixDocumentedChecks()
    {
        Assert.Equal(new[]
        {
            "HardwareAccelProbe", "FfmpegFiltergraphDryRun", "CollectionsAndPlaylistsLoader",
            "FillerIndexHealth", "FieldStation42MountAccess", "ChannelsAndStreams", "BreakPacingAudit"
        }, SelfTestNames.All);
    }

    [Fact]
    public void HardwareAccel_AutoFallbackToSoftware_Passes()
    {
        var o = SelfTestRules.EvaluateHardwareAccel("Auto", "Software", true, "/bin/ffmpeg", false, false, new[] { "h264_nvenc" });
        Assert.Equal("pass", o.Status);
        Assert.Equal("Software", o.Details["EffectiveMode"]);
    }

    [Fact]
    public void HardwareAccel_ForcedHardwareThatFellBack_Warns()
    {
        Assert.Equal("warn", SelfTestRules.EvaluateHardwareAccel("Vaapi", "Software", true, "/bin/ffmpeg", false, false, null).Status);
    }

    [Fact]
    public void HardwareAccel_NoFfmpegPath_Fails()
    {
        Assert.Equal("fail", SelfTestRules.EvaluateHardwareAccel("Auto", "Software", false, "", false, false, null).Status);
        Assert.Equal("fail", SelfTestRules.EvaluateHardwareAccel("Auto", "", false, "/bin/ffmpeg", false, false, null).Status);
    }

    [Fact]
    public void FfmpegDryRun_Arguments_AreNullOutputOnly()
    {
        var a = SelfTestRules.FfmpegDryRunArguments;
        Assert.Contains("-f lavfi -i testsrc=duration=0.2:size=640x360:rate=25", a);
        Assert.Contains("-c:v libx264 -preset ultrafast", a);
        Assert.EndsWith("-f null -", a);
        Assert.Equal(3000, SelfTestRules.FfmpegDryRunTimeoutMs);
    }

    [Fact]
    public void FfmpegDryRun_Decisions()
    {
        Assert.Equal("pass", SelfTestRules.EvaluateFfmpegDryRun("ffmpeg", true, false, 0, "", 120, 0).Status);
        Assert.Equal("fail", SelfTestRules.EvaluateFfmpegDryRun("ffmpeg", true, false, 1, "Unknown encoder 'libx264'", 50, 0).Status);
        Assert.Equal("warn", SelfTestRules.EvaluateFfmpegDryRun("ffmpeg", true, true, -1, "", 3000, 0).Status);
        Assert.Equal("fail", SelfTestRules.EvaluateFfmpegDryRun("ffmpeg", false, false, -1, "No such file", 1, 0).Status);
        Assert.Equal("fail", SelfTestRules.EvaluateFfmpegDryRun("ffmpeg", true, false, 0, "", 50, 1).Status);
    }

    [Fact]
    public void FfmpegDryRun_LongStderrIsTrimmed()
    {
        var o = SelfTestRules.EvaluateFfmpegDryRun("ffmpeg", true, false, 1, new string('x', 5000), 1, 0);
        Assert.True(o.Message.Length < 400);
    }

    [Fact]
    public void Collections_QueryRanCleanly_Passes_AndMissingNamesWarn()
    {
        var ok = SelfTestRules.EvaluateCollectionsAndPlaylists(3, 2, null, null, 1);
        Assert.Equal("pass", ok.Status);
        Assert.Equal(3, ok.Details["CollectionCount"]);
        Assert.Equal(2, ok.Details["PlaylistCount"]);
        var warn = SelfTestRules.EvaluateCollectionsAndPlaylists(0, 0, new[] { "80s Cartoons" }, new[] { "Late Night" }, 2);
        Assert.Equal("warn", warn.Status);
        Assert.Contains("2 channel source name", warn.Message);
    }

    [Fact]
    public void FillerIndex_Decisions()
    {
        var healthy = SelfTestRules.EvaluateFillerIndex(40, 30, 6, 3, 1, "ok");
        Assert.Equal("pass", healthy.Status);
        Assert.Equal(30, healthy.Details["Commercials"]);
        Assert.Equal(40, healthy.Details["Total"]);
        Assert.Equal("warn", SelfTestRules.EvaluateFillerIndex(0, 0, 0, 0, 0, "empty").Status);
        Assert.Equal("warn", SelfTestRules.EvaluateFillerIndex(5, 0, 5, 0, 0, "ok").Status);
    }

    [Fact]
    public void Fs42Mount_Decisions()
    {
        var none = SelfTestRules.EvaluateFs42Mount("", false, false, null);
        Assert.Equal("warn", none.Status);
        Assert.Equal("Not configured", none.Message);
        Assert.Equal("warn", SelfTestRules.EvaluateFs42Mount("   ", false, false, null).Status);
        Assert.Equal("fail", SelfTestRules.EvaluateFs42Mount("/fieldstation42/confs", false, false, null).Status);
        Assert.Equal("fail", SelfTestRules.EvaluateFs42Mount("/fieldstation42/confs", true, false, "Access denied").Status);
        Assert.Equal("pass", SelfTestRules.EvaluateFs42Mount("/fieldstation42/confs", true, true, null).Status);
    }

    [Fact]
    public void ChannelsAndStreams_Decisions()
    {
        var ok = SelfTestRules.EvaluateChannelsAndStreams(23, 4, 5, 0, 1, 2);
        Assert.Equal("pass", ok.Status);
        Assert.Equal(23, ok.Details["ChannelCount"]);
        Assert.Equal(2, ok.Details["MaxConcurrentStreams"]);
        Assert.Equal("warn", SelfTestRules.EvaluateChannelsAndStreams(0, 0, 5, 0, 0, 2).Status);
        Assert.Equal("warn", SelfTestRules.EvaluateChannelsAndStreams(23, 4, 5, 0, 2, 2).Status);
        Assert.Equal("fail", SelfTestRules.EvaluateChannelsAndStreams(23, 4, 5, 0, 3, 2).Status);
    }

    [Fact]
    public void Fs42Mount_Plugin_NeverWritesToRealFiles_TestFileNameIsUniqueTmp()
    {
        // The Emby host names its probe file ".wbrb-selftest-<guid>.tmp" and deletes it in a finally block.
        var src = File.ReadAllText(Path.Combine(FindRoot(), "src", "RightBack.Emby", "Api", "DiagnosticsSelfTestService.cs"));
        Assert.Contains(".wbrb-selftest-", src);
        Assert.Contains("Guid.NewGuid()", src);
        Assert.Contains("finally", src);
        Assert.Contains("File.Delete(testFile)", src);
        Assert.Contains("[Authenticated(Roles = \"Admin\")]", src);
        Assert.Contains("EnableDebugEndpoints", src);
        Assert.Contains("\"/RightBack/Diagnostics/SelfTest\", \"POST\"", src);
    }

    [Fact]
    public void SmokeScript_Exists_IsExecutable_AndReadsKeyFromEnvironmentOnly()
    {
        var path = Path.Combine(FindRoot(), "scripts", "live-emby-smoke.py");
        Assert.True(File.Exists(path));
        var text = File.ReadAllText(path);
        Assert.StartsWith("#!/usr/bin/env python3", text);
        Assert.Contains("os.environ.get(\"EMBY_API_KEY\"", text);
        Assert.Contains("--base-url", text);
        Assert.Contains("--expect-version", text);
        Assert.Contains("--skip-crt", text);
        Assert.Contains("--json", text);
        Assert.DoesNotContain("api_key=", text);
        foreach (var name in new[] { "Plugins", "HardwareAccel", "Channels", "Holidays", "ClientLineupAndTopShelf", "FieldStation42Export", "M3uAndXmltv", "LiveHlsTune", "LiveCrtStream", "ServerSelfTest" })
        {
            Assert.Contains("\"" + name + "\"", text);
        }
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        return dir!.FullName;
    }
}
