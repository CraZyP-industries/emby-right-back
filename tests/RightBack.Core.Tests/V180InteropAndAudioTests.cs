using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using RightBack.Core.Bridge;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

/// <summary>v1.8.0: Filler loudness control, Channel Pack export/import, FS42 Station API + streaming export, and Break-Pacing & Dead-Air Audit.</summary>
public class V180InteropAndAudioTests
{
    private static string RepoFile(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { V160LiveStateTests.FindRepoRoot() }.Concat(parts).ToArray()));

    // ---- 1. Filler Loudness Control ----

    [Fact]
    public void FillerLoudness_DefaultsAndClamping()
    {
        var d = FillerLoudnessSettings.Default;
        Assert.True(d.EnableFillerLoudnessNormalization);
        Assert.Equal(-16.0, d.FillerTargetLufs);
        Assert.Equal(-2.0, d.FillerVolumeDb);
        Assert.True(d.FillerConvertNormalizeAudio);

        Assert.Equal(-30.0, FillerLoudnessFilter.ClampTargetLufs(-99.0));
        Assert.Equal(-10.0, FillerLoudnessFilter.ClampTargetLufs(0.0));
        Assert.Equal(-16.0, FillerLoudnessFilter.ClampTargetLufs(double.NaN));
        Assert.Equal(-16.0, FillerLoudnessFilter.ClampTargetLufs(double.PositiveInfinity));

        Assert.Equal(-12.0, FillerLoudnessFilter.ClampVolumeDb(-40.0));
        Assert.Equal(6.0, FillerLoudnessFilter.ClampVolumeDb(20.0));
        Assert.Equal(-2.0, FillerLoudnessFilter.ClampVolumeDb(double.NaN));
    }

    [Fact]
    public void FillerLoudness_FilterStrings_AndZeroDbOmitted()
    {
        Assert.Equal("loudnorm=I=-16:TP=-1.5:LRA=11", FillerLoudnessFilter.BuildLoudnormFilter(-16.0));
        Assert.Equal("loudnorm=I=-18.5:TP=-1.5:LRA=11", FillerLoudnessFilter.BuildLoudnormFilter(-18.5));
        Assert.Equal("volume=-2dB", FillerLoudnessFilter.BuildVolumeFilter(-2.0));
        Assert.Equal("volume=3.5dB", FillerLoudnessFilter.BuildVolumeFilter(3.5));
        Assert.Equal(string.Empty, FillerLoudnessFilter.BuildVolumeFilter(0.0));
    }

    [Fact]
    public void FillerLoudness_LiveTvFilter_AppliesOnlyToFillerNeverToContent()
    {
        var s = FillerLoudnessSettings.Default;
        Assert.Equal(string.Empty, FillerLoudnessFilter.BuildLiveTvAudioFilter(s, SegmentKind.Content));
        Assert.Equal("loudnorm=I=-16:TP=-1.5:LRA=11,volume=-2dB", FillerLoudnessFilter.BuildLiveTvAudioFilter(s, SegmentKind.Filler));

        var volOnly = new FillerLoudnessSettings { EnableFillerLoudnessNormalization = false, FillerVolumeDb = -3.0 };
        Assert.Equal("volume=-3dB", FillerLoudnessFilter.BuildLiveTvAudioFilter(volOnly, SegmentKind.Filler));

        Assert.Equal(string.Empty, FillerLoudnessFilter.BuildLiveTvAudioFilter(FillerLoudnessSettings.Disabled, SegmentKind.Filler));
    }

    [Theory]
    [InlineData(LiveTvStreamProfile.Default)]
    [InlineData(LiveTvStreamProfile.CrtNtsc)]
    [InlineData(LiveTvStreamProfile.HdCrt)]
    public void LiveTvFfmpegArgs_AppliesAudioFilterOnlyOnFillerSegments(LiveTvStreamProfile profile)
    {
        var loudness = FillerLoudnessSettings.Default;
        var contentArgs = LiveTvFfmpegArgs.BuildSegmentArguments("/media/show.mkv", 0, 1200, 0, profile, null, null, SegmentKind.Content, null, null, loudness);
        var fillerArgs = LiveTvFfmpegArgs.BuildSegmentArguments("/media/ad.mp4", 0, 30, 1200, profile, null, null, SegmentKind.Filler, null, null, loudness);

        Assert.DoesNotContain("-af ", contentArgs);
        Assert.DoesNotContain("loudnorm=", contentArgs);
        Assert.Contains("-af \"loudnorm=I=-16:TP=-1.5:LRA=11,volume=-2dB\"", fillerArgs);
    }

    [Fact]
    public void FillerConvert_AppliesLoudnormOnlyWhenReencodingAudio_NeverOnRemux()
    {
        var probe = new MediaProbeInfo { Path = "/filler/ad.mkv", HasAudio = true, Width = 640, Height = 480, VideoCodec = "mpeg2video", AudioCodec = "mp2" };
        var reencodeAudit = new FillerAuditResult { Status = FillerAuditStatus.NeedsReencode, TargetWidth = 640, TargetHeight = 480 };
        var remuxAudit = new FillerAuditResult { Status = FillerAuditStatus.NeedsRemux };
        var profile = FillerCompatProfiles.UniversalMp4();

        var reencodeArgs = FillerFormatAuditor.BuildConvertArguments(probe, reencodeAudit, profile, "/tmp/out.mp4", null, FillerLoudnessSettings.Default);
        Assert.Contains("-af \"loudnorm=I=-16:TP=-1.5:LRA=11\"", reencodeArgs);

        var remuxArgs = FillerFormatAuditor.BuildConvertArguments(probe, remuxAudit, profile, "/tmp/out.mp4", null, FillerLoudnessSettings.Default);
        Assert.Contains("-c copy", remuxArgs);
        Assert.DoesNotContain("-af ", remuxArgs);
        Assert.DoesNotContain("loudnorm=", remuxArgs);

        var disabledArgs = FillerFormatAuditor.BuildConvertArguments(probe, reencodeAudit, profile, "/tmp/out.mp4", null, FillerLoudnessSettings.Disabled);
        Assert.DoesNotContain("-af ", disabledArgs);

        var noAudioProbe = new MediaProbeInfo { Path = "/filler/silent.mkv", HasAudio = false, Width = 640, Height = 480 };
        var noAudioArgs = FillerFormatAuditor.BuildConvertArguments(noAudioProbe, reencodeAudit, profile, "/tmp/out.mp4", null, FillerLoudnessSettings.Default);
        Assert.Contains("-an", noAudioArgs);
        Assert.DoesNotContain("loudnorm=", noAudioArgs);
    }

    [Fact]
    public void RealFfmpeg_AcceptsGeneratedFillerLoudnessFiltergraph()
    {
        var ffmpegPath = File.Exists("/usr/bin/ffmpeg") ? "/usr/bin/ffmpeg" : "ffmpeg";
        var af = FillerLoudnessFilter.BuildLiveTvAudioFilter(FillerLoudnessSettings.Default, SegmentKind.Filler);
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            Arguments = "-hide_banner -nostdin -loglevel error -f lavfi -i anullsrc=r=48000:cl=stereo -t 1 -af \"" + af + "\" -c:a aac -b:a 160k -ac 2 -ar 48000 -f null -",
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        using var proc = Process.Start(psi);
        Assert.NotNull(proc);
        string err = proc!.StandardError.ReadToEnd();
        Assert.True(proc.WaitForExit(15000), "ffmpeg timed out");
        Assert.True(proc.ExitCode == 0, "ffmpeg rejected filtergraph '" + af + "': " + err);
    }

    // ---- 2. Channel Pack Export & Import ----

    private static VirtualChannelDefinition MakeChannel(string id, string number, string name, bool withDaypart = false)
    {
        var c = new VirtualChannelDefinition { Id = id, Number = number, Name = name, Enabled = true };
        if (withDaypart)
        {
            c.Dayparts = new List<DaypartRule> { new DaypartRule { Name = "Prime Time", StartHour = 20, EndHour = 23 } };
        }
        return c;
    }

    [Fact]
    public void ChannelPack_ExportSerializeRoundTrip_AndContainsNoSecrets()
    {
        var channels = new[] { MakeChannel("nick", "33", "Nickelodeon", withDaypart: true), MakeChannel("mtv", "44", "MTV") };
        var holidays = new[] { new HolidayOverrideRule { Name = "Halloween", StartMonth = 10, StartDay = 25, EndMonth = 10, EndDay = 31, Enabled = true } };
        var pack = ChannelPackExchange.Export(channels, holidays, new ChannelPackBreakSettings { FillerTargetLufs = -17.0, FillerVolumeDb = -1.5 }, "1.8.0", new DateTime(2026, 12, 21, 23, 0, 0, DateTimeKind.Utc));

        Assert.Equal(1, pack.SchemaVersion);
        Assert.Equal("1.8.0", pack.PluginVersion);
        Assert.Equal("2026-12-21T23:00:00Z", pack.ExportedAtUtc);
        Assert.Equal(2, pack.Channels.Count);
        Assert.Single(pack.Dayparts);
        Assert.Single(pack.HolidayPresets);

        var json = ChannelPackExchange.Serialize(pack);
        Assert.DoesNotContain("apiKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fs42Api", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);

        Assert.True(ChannelPackExchange.TryDeserialize(json, out var parsed, out var err), err);
        Assert.Equal(2, parsed.Channels.Count);
        Assert.Single(parsed.HolidayPresets);
        Assert.Equal(-17.0, parsed.BreakSettings.FillerTargetLufs);
    }

    [Fact]
    public void ChannelPack_RejectsInvalidJsonAndUnsupportedSchemaVersion()
    {
        Assert.False(ChannelPackExchange.TryDeserialize("", out _, out var err1));
        Assert.Contains("empty", err1, StringComparison.OrdinalIgnoreCase);

        Assert.False(ChannelPackExchange.TryDeserialize("{not-json", out _, out var err2));
        Assert.Contains("Invalid", err2, StringComparison.OrdinalIgnoreCase);

        Assert.False(ChannelPackExchange.TryDeserialize("{\"schemaVersion\":99,\"channels\":[]}", out _, out var err3));
        Assert.Contains("99", err3);
    }

    [Fact]
    public void ChannelPack_MergeMode_AddsUpdatesAndSkipsNumberCollisions()
    {
        var existing = new[] { MakeChannel("nick", "33", "Nick Old"), MakeChannel("hbo", "20", "HBO") };
        var incomingPack = ChannelPackExchange.Export(
            new[]
            {
                MakeChannel("nick", "33", "Nickelodeon Updated", withDaypart: true),
                MakeChannel("cn", "34", "Cartoon Network"),
                MakeChannel("showtime", "20", "Showtime")
            },
            new[] { new HolidayOverrideRule { Name = "Christmas", StartMonth = 12, StartDay = 20, EndMonth = 12, EndDay = 26, Enabled = true } },
            new ChannelPackBreakSettings(),
            "1.8.0",
            DateTime.UtcNow);

        var dry = ChannelPackExchange.Import(incomingPack, existing, Array.Empty<HolidayOverrideRule>(), ChannelPackExchange.ModeMerge, dryRun: true);
        Assert.True(dry.Success);
        Assert.True(dry.DryRun);
        Assert.Equal("merge", dry.Mode);
        Assert.Equal(1, dry.Added);
        Assert.Equal(1, dry.Updated);
        Assert.Equal(1, dry.Skipped);
        Assert.Equal(3, dry.ChannelsTotal);
        Assert.Equal(1, dry.DaypartsImported);
        Assert.Equal(1, dry.HolidaysAdded);
        Assert.Single(dry.Collisions);
        Assert.Contains("#20", dry.Collisions[0]);
    }

    [Fact]
    public void ChannelPack_ReplaceMode_ReplacesChannelsAndHydratesStandaloneDayparts()
    {
        var existing = new[] { MakeChannel("old1", "10", "Old 1"), MakeChannel("old2", "11", "Old 2") };
        var pack = new ChannelPackDocument
        {
            SchemaVersion = 1,
            Channels = new List<VirtualChannelDefinition> { MakeChannel("mtv", "44", "MTV") },
            Dayparts = new List<ChannelPackDaypartEntry>
            {
                new ChannelPackDaypartEntry
                {
                    ChannelId = "mtv",
                    Rules = new List<DaypartRule> { new DaypartRule { Name = "Late Night", StartHour = 0, EndHour = 4 } }
                }
            }
        };

        var res = ChannelPackExchange.Import(pack, existing, Array.Empty<HolidayOverrideRule>(), ChannelPackExchange.ModeReplace, dryRun: false);
        Assert.True(res.Success);
        Assert.Equal("replace", res.Mode);
        Assert.Equal(1, res.Added);
        Assert.Equal(1, res.ChannelsTotal);
        Assert.Single(res.ResultingChannels);
        Assert.Single(res.ResultingChannels[0].Dayparts);
        Assert.Equal("Late Night", res.ResultingChannels[0].Dayparts[0].Name);
    }

    // ---- 3. FieldStation42 Station API (:4242 / X-API-Key) & streaming station export ----

    [Fact]
    public void Fs42_StreamingExport_MatchesFs42StreamingSchema()
    {
        var channels = new[] { MakeChannel("nickelodeon", "33", "Nickelodeon") };
        var opts = new Fs42ExportOptions
        {
            EmbyBaseUrl = "http://192.168.1.244:9096/",
            StreamProfile = "crt",
            StreamDurationMinutes = 30,
            GeneratorVersion = "1.8.0"
        };

        var bundle = Fs42StationExporter.BuildStreamingBundle(channels, opts, new DateTime(2026, 12, 21, 23, 0, 0, DateTimeKind.Utc));
        Assert.Single(bundle.Stations);
        using var doc = JsonDocument.Parse(bundle.Stations[0].Json);
        var sc = doc.RootElement.GetProperty("station_conf");
        Assert.Equal("Nickelodeon", sc.GetProperty("network_name").GetString());
        Assert.Equal(33, sc.GetProperty("channel_number").GetInt32());
        Assert.Equal("streaming", sc.GetProperty("network_type").GetString());
        var streams = sc.GetProperty("streams");
        Assert.Equal(1, streams.GetArrayLength());
        Assert.Equal("http://192.168.1.244:9096/RightBack/LiveTv/hls/nickelodeon/live.m3u8?profile=crt", streams[0].GetProperty("url").GetString());
        Assert.Equal(30, streams[0].GetProperty("duration").GetInt32());
        Assert.Equal("Nickelodeon", streams[0].GetProperty("title").GetString());

        Assert.Equal("http://emby:8096/RightBack/LiveTv/hls/nick/live.m3u8?profile=hd-crt",
            Fs42StationExporter.BuildStreamingHlsUrl("http://emby:8096", "nick", "hd-crt"));
        Assert.Equal("http://emby:8096/RightBack/LiveTv/hls/nick/live.m3u8",
            Fs42StationExporter.BuildStreamingHlsUrl("http://emby:8096", "nick", "default"));
    }

    [Fact]
    public void Fs42StationApiClient_RequestBuilder_SetsXApiKeyHeaderAndNeverInUrl()
    {
        Assert.Equal("http://localhost:4242", Fs42StationApiClient.NormalizeBaseUrl("http://localhost:4242/"));
        Assert.Equal(string.Empty, Fs42StationApiClient.NormalizeBaseUrl("ftp://bad"));
        Assert.Equal("http://localhost:4242/stations/Nick%20TV", Fs42StationApiClient.BuildStationsUrl("http://localhost:4242", "Nick TV"));

        using var req = Fs42StationApiClient.BuildRequest(HttpMethod.Post, "http://localhost:4242/stations", "secret-fs42-key", "{\"station_conf\":{}}");
        Assert.True(req.Headers.TryGetValues(Fs42StationApiClient.ApiKeyHeaderName, out var vals));
        Assert.Equal("secret-fs42-key", vals!.Single());
        Assert.DoesNotContain("secret-fs42-key", req.RequestUri!.ToString());

        using var noKeyReq = Fs42StationApiClient.BuildRequest(HttpMethod.Get, "http://localhost:4242/stations", "");
        Assert.False(noKeyReq.Headers.Contains(Fs42StationApiClient.ApiKeyHeaderName));
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public List<HttpRequestMessage> Requests { get; } = new();
        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_fn(request));
        }
    }

    [Fact]
    public async Task Fs42StationApiClient_DryRunAndLivePush_PostNewAndPutExisting()
    {
        var channels = new[] { MakeChannel("nick", "33", "Nickelodeon"), MakeChannel("mtv", "44", "MTV") };
        var bundle = Fs42StationExporter.BuildStreamingBundle(channels, new Fs42ExportOptions { EmbyBaseUrl = "http://emby:8096" }, DateTime.UtcNow);

        var dryClient = new Fs42StationApiClient(new StubHttpHandler(_ => throw new InvalidOperationException("Should not call HTTP in dry run")));
        var dryRes = await dryClient.PushStationsAsync(bundle, new Fs42ApiPushOptions { BaseUrl = "http://fs42:4242", ApiKey = "super-secret-key", DryRun = true });
        Assert.True(dryRes.Success);
        Assert.True(dryRes.DryRun);
        Assert.True(dryRes.ApiKeyConfigured);
        Assert.Equal(2, dryRes.Planned);
        Assert.DoesNotContain("super-secret-key", dryRes.ToJson());

        var handler = new StubHttpHandler(req =>
        {
            Assert.True(req.Headers.TryGetValues("X-API-Key", out var h) && h!.Single() == "super-secret-key");
            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"count\":1,\"stations\":[{\"network_name\":\"Nickelodeon\"}]}", System.Text.Encoding.UTF8, "application/json")
                };
            }
            if (req.Method == HttpMethod.Put)
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"success\":true}") };
            }
            return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("{\"success\":true}") };
        });

        var liveClient = new Fs42StationApiClient(handler);
        var liveRes = await liveClient.PushStationsAsync(bundle, new Fs42ApiPushOptions { BaseUrl = "http://fs42:4242", ApiKey = "super-secret-key", DryRun = false });
        Assert.True(liveRes.Success);
        Assert.True(liveRes.Reachable);
        Assert.Equal(1, liveRes.Updated);
        Assert.Equal(1, liveRes.Created);
        Assert.Equal(0, liveRes.Failed);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.Equal(HttpMethod.Put, handler.Requests[1].Method);
        Assert.Equal(HttpMethod.Post, handler.Requests[2].Method);
    }

    [Fact]
    public async Task Fs42StationApiClient_HandlesOfflineAndUnauthorizedGracefully()
    {
        var bundle = Fs42StationExporter.BuildStreamingBundle(new[] { MakeChannel("nick", "33", "Nickelodeon") }, new Fs42ExportOptions(), DateTime.UtcNow);

        var offlineClient = new Fs42StationApiClient(new StubHttpHandler(_ => throw new HttpRequestException("Connection refused")));
        var offline = await offlineClient.PushStationsAsync(bundle, new Fs42ApiPushOptions { BaseUrl = "http://fs42:4242", DryRun = false });
        Assert.False(offline.Success);
        Assert.False(offline.Reachable);
        Assert.Contains("unreachable", offline.Error, StringComparison.OrdinalIgnoreCase);

        var unauthClient = new Fs42StationApiClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var unauth = await unauthClient.PushStationsAsync(bundle, new Fs42ApiPushOptions { BaseUrl = "http://fs42:4242", DryRun = false });
        Assert.False(unauth.Success);
        Assert.True(unauth.Reachable);
        Assert.Contains("401", unauth.Error);
    }

    // ---- 4. Break-Pacing & Dead-Air Audit ----

    [Fact]
    public void BreakPacingAuditor_HealthyChannels_PassWithZeroFindings()
    {
        var inputs = new[]
        {
            new BreakAuditChannelInput
            {
                ChannelId = "nick", ChannelNumber = "33", ChannelName = "Nickelodeon", Enabled = true,
                ProgramCount = 120, ScannedProgramCount = 120, UnscannedProgramCount = 0,
                CommercialPoolCount = 50, BumperPoolCount = 12, IdentPoolCount = 4, SignOffPoolCount = 2,
                LongestUnbrokenMinutes = 14.5, MaxScheduleGapMinutes = 0
            }
        };

        var report = BreakPacingAuditor.Audit(inputs, BreakAuditOptions.Default, new DateTime(2026, 12, 21, 23, 0, 0, DateTimeKind.Utc));
        Assert.Equal("pass", report.OverallStatus);
        Assert.Equal(1, report.ChannelsAudited);
        Assert.Equal(1, report.HealthyChannels);
        Assert.Equal(0, report.TotalFindings);

        var outcome = report.ToSelfTestOutcome();
        Assert.Equal(SelfTestStatus.Pass, outcome.Status);

        using var doc = JsonDocument.Parse(report.ToJson());
        Assert.Equal("pass", doc.RootElement.GetProperty("overallStatus").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("channelsAudited").GetInt32());
    }

    [Fact]
    public void BreakPacingAuditor_FlagsThinFillerLongUnbrokenDeadAirAndEmptyPrograms_NeverFailsSelfTest()
    {
        var inputs = new[]
        {
            new BreakAuditChannelInput
            {
                ChannelId = "empty", ChannelNumber = "99", ChannelName = "Empty Ch", Enabled = true,
                ProgramCount = 0, CommercialPoolCount = 2, BumperPoolCount = 0,
                HasSignOffWindow = true, SignOffPoolCount = 0,
                LongUnbrokenCount = 3, LongestUnbrokenMinutes = 52.0, HasFallbackBreaks = false,
                MaxScheduleGapMinutes = 18.0, ActiveHolidayName = "Halloween"
            },
            new BreakAuditChannelInput
            {
                ChannelId = "fallback", ChannelNumber = "55", ChannelName = "Fallback Ch", Enabled = true,
                ProgramCount = 10, CommercialPoolCount = 10, BumperPoolCount = 3,
                LongUnbrokenCount = 5, LongestUnbrokenMinutes = 45.0, HasFallbackBreaks = true,
                MaxScheduleGapMinutes = 0
            }
        };

        var report = BreakPacingAuditor.Audit(inputs);
        Assert.Equal("warn", report.OverallStatus);
        Assert.Equal(2, report.ChannelsAudited);
        Assert.Equal(1, report.HealthyChannels);
        Assert.Equal(1, report.ChannelsWithWarnings);
        Assert.Equal(1, report.EmptyProgramCount);
        Assert.Equal(3, report.ThinFillerCount);
        Assert.Equal(1, report.LongUnbrokenCount);
        Assert.Equal(1, report.DeadAirGapCount);
        Assert.Contains(report.Findings, f => f.Message.Contains("Halloween"));

        var outcome = report.ToSelfTestOutcome();
        Assert.Equal(SelfTestStatus.Warn, outcome.Status);
    }

    [Fact]
    public void BreakPacingAuditor_AnalyzeProgramBreaks_ComputesLongestUnbrokenMinutes()
    {
        var items = new[]
        {
            new LiveTvContentItem { DurationSeconds = 1800, BreakSeconds = new List<double> { 600, 1200 } },
            new LiveTvContentItem { DurationSeconds = 2700, BreakSeconds = new List<double>() }
        };
        BreakPacingAuditor.AnalyzeProgramBreaks(items, 35.0, out int scanned, out int unscanned, out int longUnbroken, out double longest);
        Assert.Equal(1, scanned);
        Assert.Equal(1, unscanned);
        Assert.Equal(1, longUnbroken);
        Assert.Equal(45.0, longest, 1);
    }

    // ---- 5. Settings UI & Wiring ----

    [Theory]
    [InlineData("chkEnableFillerLoudnessNormalization", "EnableFillerLoudnessNormalization")]
    [InlineData("txtFillerTargetLufs", "FillerTargetLufs")]
    [InlineData("txtFillerVolumeDb", "FillerVolumeDb")]
    [InlineData("chkFillerConvertNormalizeAudio", "FillerConvertNormalizeAudio")]
    [InlineData("txtFs42ApiBaseUrl", "Fs42ApiBaseUrl")]
    [InlineData("txtFs42ApiKey", "Fs42ApiKey")]
    public void V180Settings_AreWiredAcrossHtmlJsAndPluginConfiguration(string elementId, string configProp)
    {
        var html = RepoFile("src", "RightBack.Emby", "Configuration", "configPage.html");
        var js = RepoFile("src", "RightBack.Emby", "Configuration", "configPage.js");
        var cfg = RepoFile("src", "RightBack.Emby", "PluginConfiguration.cs");

        Assert.Contains("id=\"" + elementId + "\"", html);
        Assert.Contains("#" + elementId, js);
        Assert.Contains(configProp, js);
        Assert.Contains(configProp, cfg);
    }

    [Fact]
    public void V180EndpointsAndUiButtons_ArePresent()
    {
        var html = RepoFile("src", "RightBack.Emby", "Configuration", "configPage.html");
        var js = RepoFile("src", "RightBack.Emby", "Configuration", "configPage.js");
        var packSvc = RepoFile("src", "RightBack.Emby", "Api", "ChannelPackService.cs");
        var fs42Svc = RepoFile("src", "RightBack.Emby", "Api", "Fs42Service.cs");
        var diagSvc = RepoFile("src", "RightBack.Emby", "Api", "DiagnosticsSelfTestService.cs");

        Assert.Contains("/RightBack/ChannelPack/Export", packSvc);
        Assert.Contains("/RightBack/ChannelPack/Import", packSvc);
        Assert.Contains("/RightBack/FieldStation42/Push", fs42Svc);
        Assert.Contains("/RightBack/Diagnostics/BreakAudit", diagSvc);

        Assert.Contains("btnChannelPackExport", html);
        Assert.Contains("btnChannelPackApply", html);
        Assert.Contains("btnFs42PushLive", html);
        Assert.Contains("btnBreakAuditRun", html);
        Assert.Contains("RightBack/ChannelPack/Export", js);
        Assert.Contains("RightBack/FieldStation42/Push", js);
        Assert.Contains("RightBack/Diagnostics/BreakAudit", js);
    }
}
