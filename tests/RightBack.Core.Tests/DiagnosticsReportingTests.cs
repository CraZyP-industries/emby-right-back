using System.Text.Json;
using System.Text.RegularExpressions;
using RightBack.Core.Diagnostics;

namespace RightBack.Core.Tests;

public class DiagnosticsReportingTests
{
    [Fact]
    public void Gate_IsOffByDefault_AndClampsCrashEntries()
    {
        Assert.False(DiagnosticsGate.AllowsAccess(false));
        Assert.True(DiagnosticsGate.AllowsAccess(true));
        Assert.Equal(25, DiagnosticsGate.DefaultMaxCrashEntries);
        Assert.Equal(25, DiagnosticsGate.ClampMaxCrashEntries(0));
        Assert.Equal(25, DiagnosticsGate.ClampMaxCrashEntries(-3));
        Assert.Equal(5, DiagnosticsGate.ClampMaxCrashEntries(1));
        Assert.Equal(5, DiagnosticsGate.ClampMaxCrashEntries(5));
        Assert.Equal(100, DiagnosticsGate.ClampMaxCrashEntries(100));
        Assert.Equal(100, DiagnosticsGate.ClampMaxCrashEntries(250));
        Assert.Equal(40, DiagnosticsGate.ClampMaxCrashEntries(40));
    }

    [Fact]
    public void Collector_DoesNotRecord_WhenDisabled()
    {
        var c = new DiagnosticsCollector(10);
        Assert.False(c.Enabled);
        c.Record("livetv", new InvalidOperationException("api_key=SECRET"));
        Assert.Equal(0, c.Count);
        c.Configure(true, 10, false);
        c.Record("livetv", new InvalidOperationException("boom"));
        Assert.Equal(1, c.Count);
        c.Configure(false, 10, false);
        Assert.Equal(0, c.Count);
        c.Record("livetv", new InvalidOperationException("again"));
        Assert.Equal(0, c.Count);
    }

    [Fact]
    public void Collector_RingBuffer_DropsOldest_AndHonorsClamp()
    {
        var c = new DiagnosticsCollector(5);
        c.Configure(true, 5, false);
        for (int i = 0; i < 8; i++)
        {
            c.Record("scan", "Exception", "err-" + i, "stack", null);
        }
        Assert.Equal(5, c.Count);
        var snap = c.Snapshot();
        Assert.Equal("err-3", snap[0].Message);
        Assert.Equal("err-7", snap[4].Message);

        c.Configure(true, 3, false);
        Assert.Equal(5, c.Capacity); // 3 clamps up to 5
        c.Configure(true, 6, false);
        Assert.Equal(6, c.Capacity);
        Assert.Equal(5, c.Count);
    }

    [Fact]
    public void Collector_IsThreadSafe_UnderConcurrentWrites()
    {
        var c = new DiagnosticsCollector(25);
        c.Configure(true, 25, false);
        Parallel.For(0, 200, i =>
        {
            c.Record("livetv", "Exception", "n" + i, "stack " + i, "/RightBack/LiveTv/stream/{channelId}");
        });
        Assert.Equal(25, c.Count);
        Assert.Equal(25, c.Snapshot().Count);
        c.Clear();
        Assert.Equal(0, c.Count);
    }

    [Fact]
    public void Collector_RedactsSecretsAndPaths_OnRecord()
    {
        var c = new DiagnosticsCollector(5);
        c.Configure(true, 5, false, "10001");
        c.Record("weather", "HttpRequestException", "ZIP 10001 failed for token=abc123 at /home/emby/logs and 192.168.1.20", "at Foo() in /mnt/media/show.cs:12", "/RightBack/Weather/Current");
        var e = Assert.Single(c.Snapshot());
        Assert.DoesNotContain("abc123", e.Message);
        Assert.DoesNotContain("/home/emby", e.Message);
        Assert.DoesNotContain("192.168.1.20", e.Message);
        Assert.DoesNotContain("10001", e.Message);
        Assert.Contains(DiagnosticsRedactor.RedactedSecret, e.Message);
        Assert.Contains(DiagnosticsRedactor.RedactedPath, e.StackTrace);
        Assert.Equal("/RightBack/Weather/Current", e.RoutePattern);
    }

    [Theory]
    [InlineData("api_key=super-secret-key", "super-secret-key")]
    [InlineData("X-Emby-Token: tok_live_123", "tok_live_123")]
    [InlineData("Authorization: Bearer abc.def.ghi", "abc.def.ghi")]
    [InlineData("password=hunter2", "hunter2")]
    [InlineData("pass=letmein", "letmein")]
    [InlineData("token=abcd", "abcd")]
    [InlineData("secret=s3cr3t", "s3cr3t")]
    [InlineData("\"api_key\": \"json-secret-value\"", "json-secret-value")]
    [InlineData("password: \"quoted-pass\"", "quoted-pass")]
    [InlineData("api_key=\"quoted-key\"", "quoted-key")]
    public void Redactor_ScrubsCredentialAssignments(string input, string leaked)
    {
        var redacted = DiagnosticsRedactor.Redact(input);
        Assert.DoesNotContain(leaked, redacted);
        Assert.Contains(DiagnosticsRedactor.RedactedSecret, redacted);
    }

    [Fact]
    public void Redactor_ScrubsHashes()
    {
        var hash = "0123456789abcdef0123456789abcdef";
        var redacted = DiagnosticsRedactor.Redact("md5=" + hash);
        Assert.DoesNotContain(hash, redacted);
        Assert.Contains(DiagnosticsRedactor.RedactedSecret, redacted);
    }

    [Theory]
    [InlineData("/mnt/media/Movies/Film.mkv")]
    [InlineData("/home/emby/plugins/RightBack")]
    [InlineData("/var/lib/emby/metadata")]
    [InlineData("/opt/emby-server/system")]
    [InlineData("/Users/jane/Movies/clip.mp4")]
    [InlineData(@"C:\Users\jane\Videos\show.mkv")]
    [InlineData(@"C:\Users\Jane Doe\Videos\show.mkv")]
    [InlineData(@"\\nas\media\tv\episode.mkv")]
    [InlineData("/config/emby/logs/embyserver.txt")]
    [InlineData("/volume1/media/Movies/Film.mkv")]
    [InlineData("/share/tv/episode.mkv")]
    public void Redactor_ScrubsLocalPaths(string path)
    {
        var redacted = DiagnosticsRedactor.Redact("failed to open " + path);
        Assert.DoesNotContain(path, redacted);
        Assert.Contains(DiagnosticsRedactor.RedactedPath, redacted);
    }

    [Fact]
    public void Redactor_DoesNotScrubPluginRoutes()
    {
        var redacted = DiagnosticsRedactor.Redact("GET /RightBack/LiveTv/stream/classic-tv failed");
        Assert.Contains("/RightBack/LiveTv/stream/classic-tv", redacted);
    }

    [Theory]
    [InlineData("connect to 10.0.0.8 failed")]
    [InlineData("peer 192.168.1.244 timed out")]
    [InlineData("ipv6 fe80::1%eth0")]
    [InlineData("addr 2001:0db8:85a3:0000:0000:8a2e:0370:7334")]
    public void Redactor_ScrubsIpAddresses(string input)
    {
        var redacted = DiagnosticsRedactor.Redact(input);
        Assert.Contains(DiagnosticsRedactor.RedactedIp, redacted);
        Assert.DoesNotContain("10.0.0.8", redacted);
        Assert.DoesNotContain("192.168.1.244", redacted);
        Assert.DoesNotContain("2001:0db8:85a3:0000:0000:8a2e:0370:7334", redacted);
    }

    [Fact]
    public void Redactor_KeepsFourPartSoftwareVersions_AndStillScrubsPublicDnsIp()
    {
        Assert.Contains("1.12.0.0", DiagnosticsRedactor.Redact("plugin 1.12.0.0"));
        Assert.Contains("4.8.11.0", DiagnosticsRedactor.Redact("Emby 4.8.11.0"));
        var dns = DiagnosticsRedactor.Redact("resolver 8.8.8.8");
        Assert.DoesNotContain("8.8.8.8", dns);
        Assert.Contains(DiagnosticsRedactor.RedactedIp, dns);
    }

    [Fact]
    public void Redactor_ScrubsExternalUrlsCredentialsEmailsAndIptv()
    {
        var text = "open https://user:pass@cdn.example/live.m3u8?token=xyz from playlist.m3u for admin@example.com on nas.local";
        var redacted = DiagnosticsRedactor.Redact(text);
        Assert.DoesNotContain("user:pass", redacted);
        Assert.DoesNotContain("cdn.example", redacted);
        Assert.DoesNotContain("playlist.m3u", redacted);
        Assert.DoesNotContain("admin@example.com", redacted);
        Assert.DoesNotContain("nas.local", redacted);
        Assert.Contains(DiagnosticsRedactor.RedactedUrl, redacted);
        Assert.Contains(DiagnosticsRedactor.RedactedEmail, redacted);
    }

    [Fact]
    public void Redactor_ScrubsUsernamesAndTitles()
    {
        var redacted = DiagnosticsRedactor.Redact("username=jane title=\"The Secret Show\" scan failed for 'Hidden Episode'");
        Assert.DoesNotContain("jane", redacted);
        Assert.DoesNotContain("The Secret Show", redacted);
        Assert.DoesNotContain("Hidden Episode", redacted);
        Assert.Contains(DiagnosticsRedactor.RedactedUser, redacted);
        Assert.Contains(DiagnosticsRedactor.RedactedTitle, redacted);
    }

    [Fact]
    public void Redactor_Zip_IsExcludedUnlessOptedIn()
    {
        var text = "weather ZIP 90210-1234 failed for zip=10001";
        var hidden = DiagnosticsRedactor.Redact(text, includeZipRegion: false, zipToScrub: "10001");
        Assert.DoesNotContain("90210", hidden);
        Assert.DoesNotContain("10001", hidden);
        Assert.Contains(DiagnosticsRedactor.RedactedZip, hidden);

        var shown = DiagnosticsRedactor.Redact("region zip=10001", includeZipRegion: true, zipToScrub: "10001");
        Assert.Contains("10001", shown);
    }

    [Fact]
    public void Bundle_HasRequiredFields_AndOmitsZipByDefault()
    {
        var input = SampleInput(includeZip: false);
        var json = DiagnosticsBundleBuilder.BuildJson(input);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("generatedUtc").GetString()));
        Assert.Equal("1.12.0.0", root.GetProperty("pluginVersion").GetString());
        Assert.Equal(DiagnosticsBundleBuilder.PluginGuidDefault, root.GetProperty("pluginGuid").GetString());
        Assert.Equal("Emby", root.GetProperty("hostPlatform").GetString());
        Assert.Equal("4.8.11.0", root.GetProperty("embyServerVersion").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("os").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("architecture").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("dotnetRuntime").GetString()));
        Assert.True(root.GetProperty("ffmpeg").GetProperty("available").GetBoolean());
        Assert.Equal("ffmpeg version 6.1.1", root.GetProperty("ffmpeg").GetProperty("version").GetString());
        Assert.False(root.GetProperty("configSummary").TryGetProperty("zipRegion", out _));
        Assert.Equal(2, root.GetProperty("health").GetProperty("channelCount").GetInt32());
        Assert.Equal(1, root.GetProperty("crashes").GetArrayLength());
        Assert.DoesNotContain("/usr/bin/ffmpeg", json);
        Assert.DoesNotContain("10001", json);
        Assert.Contains("githubIssueUrl", json);
        Assert.DoesNotContain("api_key=leaked", json);
    }

    [Fact]
    public void Bundle_IncludesZip_WhenOptedIn()
    {
        var json = DiagnosticsBundleBuilder.BuildJson(SampleInput(includeZip: true));
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("10001", doc.RootElement.GetProperty("configSummary").GetProperty("zipRegion").GetString());
    }

    [Fact]
    public void Bundle_Rebuild_ScrubsConfiguredZip_AfterZipInclusionIsTurnedOff()
    {
        var input = SampleInput(includeZip: false);
        input.Crashes = new[]
        {
            new DiagnosticsCrashEntry
            {
                TimestampUtc = DateTime.UtcNow,
                Component = "weather",
                ExceptionType = "Exception",
                Message = "forecast failed for 10001",
                StackTrace = "at Weather"
            }
        };
        var json = DiagnosticsBundleBuilder.BuildJson(input);
        Assert.DoesNotContain("10001", json);
        Assert.Contains(DiagnosticsRedactor.RedactedZip, json);
    }

    [Fact]
    public void Bundle_DownloadFileName_UsesUtcStamp()
    {
        var name = DiagnosticsBundleBuilder.DownloadFileName(new DateTime(2026, 12, 24, 3, 31, 9, DateTimeKind.Utc));
        Assert.Equal("wbrb-diagnostics-20261224-033109.json", name);
    }

    [Fact]
    public void Bundle_StripsFfmpegPathFromVersion()
    {
        Assert.Contains("ffmpeg version 6.1.1", DiagnosticsBundleBuilder.StripPathFromVersion("ffmpeg version 6.1.1 Copyright"));
        var stripped = DiagnosticsBundleBuilder.StripPathFromVersion("/usr/bin/ffmpeg version 6.1.1");
        Assert.DoesNotContain("/usr/bin/ffmpeg", stripped);
    }

    [Fact]
    public void GitHubIssueUrl_TargetsRepo_StaysWithinLimit_AndAsksToAttachBundle()
    {
        var input = SampleInput(includeZip: false);
        var url = DiagnosticsGitHubIssueUrlBuilder.Build(input, "wbrb-diagnostics-20261224-033109.json");
        Assert.StartsWith("https://github.com/CraZyP-industries/emby-right-back/issues/new?", url);
        Assert.True(url.Length <= DiagnosticsGitHubIssueUrlBuilder.MaxUrlLength, "url length " + url.Length);
        var decoded = Uri.UnescapeDataString(url);
        Assert.Contains("wbrb-diagnostics-20261224-033109.json", decoded);
        Assert.Contains("Nothing was sent automatically", decoded);
        Assert.DoesNotContain("api_key=leaked", decoded);
        Assert.DoesNotContain("10001", decoded);
    }

    [Fact]
    public void GitHubIssueUrl_KeepsLabeledZip_WhenRegionOptInIsOn()
    {
        var input = SampleInput(includeZip: true);
        input.Crashes = new[]
        {
            new DiagnosticsCrashEntry
            {
                TimestampUtc = DateTime.UtcNow,
                Component = "weather",
                ExceptionType = "Exception",
                Message = "forecast failed for zip=10001",
                StackTrace = "at Weather"
            }
        };
        var decoded = Uri.UnescapeDataString(DiagnosticsGitHubIssueUrlBuilder.Build(input));
        Assert.Contains("10001", decoded);
        Assert.DoesNotContain(DiagnosticsRedactor.RedactedZip, decoded);
    }

    [Fact]
    public void GitHubIssueUrl_TruncatesVeryLongCrashLists()
    {
        var input = SampleInput(includeZip: false);
        var crashes = new List<DiagnosticsCrashEntry>();
        for (int i = 0; i < 40; i++)
        {
            crashes.Add(new DiagnosticsCrashEntry
            {
                TimestampUtc = DateTime.UtcNow,
                Component = "livetv",
                ExceptionType = "Exception",
                Message = new string('x', 400) + " api_key=leaked",
                StackTrace = new string('y', 400)
            });
        }
        input.Crashes = crashes;
        var url = DiagnosticsGitHubIssueUrlBuilder.Build(input);
        Assert.True(url.Length <= DiagnosticsGitHubIssueUrlBuilder.MaxUrlLength);
        Assert.DoesNotContain("api_key=leaked", Uri.UnescapeDataString(url));
    }

    [Fact]
    public void PluginConfig_DefaultsAreOff_AndApiUiFollowOptInPattern()
    {
        var root = V160LiveStateTests.FindRepoRoot();
        var config = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "PluginConfiguration.cs"));
        var html = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Configuration", "configPage.html"));
        var js = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Configuration", "configPage.js"));
        var api = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "DiagnosticsReportingService.cs"));

        Assert.Contains("public bool EnableDiagnosticsReporting { get; set; } = false;", config);
        Assert.Contains("public bool DiagnosticsIncludeZipRegion { get; set; } = false;", config);
        Assert.Contains("DiagnosticsMaxCrashEntries", config);
        Assert.Contains("Debug &amp; Crash Reports (Opt-In)", html);
        Assert.Contains("id=\"chkEnableDiagnosticsReporting\"", html);
        Assert.Contains("id=\"chkDiagnosticsIncludeZipRegion\"", html);
        Assert.Contains("id=\"btnDiagnosticsPreview\"", html);
        Assert.Contains("id=\"btnDiagnosticsDownload\"", html);
        Assert.Contains("id=\"btnDiagnosticsGitHub\"", html);
        Assert.Contains("id=\"btnDiagnosticsClear\"", html);
        Assert.Contains("id=\"txtDiagnosticsPreview\"", html);
        Assert.Contains("RightBack/Diagnostics/Preview", js);
        Assert.Contains("RightBack/Diagnostics/Download", js);
        Assert.Contains("RightBack/Diagnostics/Clear", js);
        Assert.DoesNotContain("getUrl('')", ExtractDiagnosticsJs(js));
        Assert.Contains("[Route(\"/RightBack/Diagnostics/Preview\", \"GET\"", api);
        Assert.Contains("[Route(\"/RightBack/Diagnostics/Download\", \"GET\"", api);
        Assert.Contains("[Route(\"/RightBack/Diagnostics/Clear\", \"POST\"", api);
        Assert.Contains("[Authenticated(Roles = \"Admin\")]", api);
        Assert.Contains("EnableDiagnosticsReporting", api);
        Assert.Contains("403", api);
        Assert.Contains("wbrb-diagnostics-", File.ReadAllText(Path.Combine(root, "src", "RightBack.Core", "Diagnostics", "DiagnosticsBundleBuilder.cs")));
        Assert.DoesNotContain("HttpClient", api);
    }

    [Fact]
    public void CrashHooks_ArePresent_AndDoNotSendNetwork()
    {
        var root = V160LiveStateTests.FindRepoRoot();
        string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { root }.Concat(parts).ToArray()));
        Assert.Contains("DiagnosticsHost.Record(\"livetv\"", Read("src", "RightBack.Emby", "LiveTv", "EmbyLiveTvStreamer.cs"));
        var hls = Read("src", "RightBack.Emby", "LiveTv", "LiveTvHlsSession.cs");
        Assert.Contains("DiagnosticsHost.Record(\"livetv-hls\"", hls);
        Assert.Contains("if (!_disposed && !(ex is OperationCanceledException))", hls);
        Assert.Contains("DiagnosticsHost.Record(\"overnight-scan\"", Read("src", "RightBack.Emby", "Tasks", "OvernightBreakScanTask.cs"));
        Assert.Contains("DiagnosticsHost.Record(\"guide-m3u\"", Read("src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        Assert.Contains("DiagnosticsCollector.TryRecord(\"weather\"", Read("src", "RightBack.Core", "Weather", "LocalWeatherService.cs"));
        Assert.Contains("ApplyDiagnosticsSettings", Read("src", "RightBack.Emby", "Plugin.cs"));
        var host = Read("src", "RightBack.Emby", "DiagnosticsHost.cs");
        Assert.DoesNotContain("github.com", host);
        Assert.Contains("-hide_banner -version", host);
    }

    private static string ExtractDiagnosticsJs(string js)
    {
        int at = js.IndexOf("function previewDiagnostics", StringComparison.Ordinal);
        Assert.True(at > 0);
        int end = js.IndexOf("function runBreakAudit", at, StringComparison.Ordinal);
        return end > at ? js.Substring(at, end - at) : js.Substring(at);
    }

    private static DiagnosticsBundleInput SampleInput(bool includeZip)
    {
        var summary = new DiagnosticsConfigSummary
        {
            DryRunPreviewOnly = true,
            EnableDiagnosticsReporting = true,
            DiagnosticsMaxCrashEntries = 25,
            DiagnosticsIncludeZipRegion = includeZip,
            ChannelCount = 2,
            HasZipConfigured = true,
            ZipRegion = includeZip ? "10001" : null,
            LiveTvHardwareAccelMode = "Auto",
            HdCrtResolutionMode = "1080i",
            FillerConvertProfile = "UniversalMp4"
        };
        return new DiagnosticsBundleInput
        {
            GeneratedUtc = new DateTime(2026, 12, 24, 3, 31, 9, DateTimeKind.Utc),
            PluginVersion = "1.12.0.0",
            PluginGuid = DiagnosticsBundleBuilder.PluginGuidDefault,
            HostPlatform = "Emby",
            ServerVersion = "4.8.11.0",
            OsDescription = "Linux",
            Architecture = "X64",
            Runtime = ".NET 6.0",
            FfmpegAvailable = true,
            FfmpegVersion = "ffmpeg version 6.1.1",
            IncludeZipRegion = includeZip,
            ZipRegion = "10001",
            ConfigSummary = DiagnosticsBundleBuilder.ConfigSummaryMap(summary),
            Health = DiagnosticsBundleBuilder.HealthMap(new DiagnosticsHealthCounters { ChannelCount = 2, EnabledChannelCount = 2, MaxLiveStreams = 2, CrashBufferCapacity = 25, CrashEntryCount = 1 }),
            Crashes = new[]
            {
                new DiagnosticsCrashEntry
                {
                    TimestampUtc = new DateTime(2026, 12, 24, 3, 0, 0, DateTimeKind.Utc),
                    Component = "livetv",
                    ExceptionType = "InvalidOperationException",
                    Message = DiagnosticsRedactor.Redact("failed api_key=leaked at /home/emby/a", includeZip, includeZip ? null : "10001"),
                    StackTrace = "at RightBack.Emby.LiveTv",
                    RoutePattern = "/RightBack/LiveTv/stream/{channelId}"
                }
            }
        };
    }
}
