using System.Text.Json;
using RightBack.Core.Bridge;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class V160Fs42Tests
{
    private static readonly DateTime Now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private static VirtualChannelDefinition Nick()
    {
        var ch = V150TestKit.Channel("nickelodeon");
        ch.Number = "104";
        ch.Name = "Nickelodeon";
        ch.BreakTargetSeconds = 120;
        ch.SignOffStartHour = 2;
        ch.SignOffEndHour = 5;
        ch.Dayparts = new List<DaypartRule>
        {
            new DaypartRule { Name = "Saturday Morning Cartoons", DaysOfWeek = new List<string> { "Saturday" }, StartHour = 7, EndHour = 11, IncludeTags = new List<string> { "Cartoon Classics" }, MarathonBlockSize = 3 },
            new DaypartRule { Name = "Prime Time", StartHour = 20, EndHour = 23 }
        };
        return ch;
    }

    private static JsonElement Conf(Fs42StationFile f) => JsonDocument.Parse(f.Json).RootElement.GetProperty("station_conf");

    private static Fs42ExportBundle Bundle(Fs42ExportOptions? o = null, params VirtualChannelDefinition[] channels)
        => Fs42StationExporter.Build(channels.Length > 0 ? channels : new[] { Nick() }, o ?? new Fs42ExportOptions { SignOffVideo = "runtime/signoff.mp4", OffAirVideo = "runtime/bars.mp4" }, Now);

    // ---------------- station_conf ----------------

    [Fact]
    public void StationConf_HasTheFieldStation42Basics()
    {
        var bundle = Bundle();
        var file = Assert.Single(bundle.Stations);
        Assert.Equal("nickelodeon.json", file.FileName);
        var c = Conf(file);
        Assert.Equal("Nickelodeon", c.GetProperty("network_name").GetString());
        Assert.Equal(104, c.GetProperty("channel_number").GetInt32());
        Assert.Equal("standard", c.GetProperty("network_type").GetString());
        Assert.Equal(30, c.GetProperty("schedule_increment").GetInt32());
        Assert.Equal("standard", c.GetProperty("break_strategy").GetString());
        Assert.Equal(120, c.GetProperty("break_duration").GetInt32());
        Assert.Equal("content/nickelodeon", c.GetProperty("content_dir").GetString());
        Assert.Equal("commercials", c.GetProperty("commercial_dir").GetString());
        Assert.Equal("bumps", c.GetProperty("bump_dir").GetString());
        Assert.Equal("runtime/signoff.mp4", c.GetProperty("sign_off_video").GetString());
        Assert.Equal("runtime/bars.mp4", c.GetProperty("off_air_video").GetString());
    }

    [Fact]
    public void Json_IsValid_AndTopLevelHasStationConfAndTheWbrbMarker()
    {
        var file = Bundle().Stations[0];
        var root = JsonDocument.Parse(file.Json).RootElement;
        Assert.True(root.TryGetProperty("station_conf", out _));
        Assert.Equal("nickelodeon", root.GetProperty("_wbrb").GetProperty("channelId").GetString());
        Assert.Contains("We'll Be Right Back", root.GetProperty("_wbrb").GetProperty("generator").GetString());
        JsonDocument.Parse(Bundle().ToJson());
    }

    [Fact]
    public void AllSevenDaysArePresent_WithHourKeysAsStrings()
    {
        var c = Conf(Bundle().Stations[0]);
        foreach (var day in Fs42StationExporter.DayNames)
        {
            Assert.Equal(JsonValueKind.Object, c.GetProperty(day).ValueKind);
        }
        foreach (var hour in c.GetProperty("monday").EnumerateObject())
        {
            Assert.InRange(int.Parse(hour.Name), 0, 23);
            Assert.True(hour.Value.TryGetProperty("tags", out _));
        }
    }

    [Fact]
    public void Dayparts_BecomeTheHourGrid()
    {
        var c = Conf(Bundle().Stations[0]);
        var sat = c.GetProperty("saturday");
        foreach (var h in new[] { "7", "8", "9", "10" })
        {
            Assert.Equal("cartoon-classics", sat.GetProperty(h).GetProperty("tags").GetString());
        }
        Assert.Equal("nickelodeon", sat.GetProperty("12").GetProperty("tags").GetString());
        Assert.Equal("prime-time", sat.GetProperty("21").GetProperty("tags").GetString());
        // The Saturday block does not apply on Monday.
        Assert.Equal("nickelodeon", c.GetProperty("monday").GetProperty("8").GetProperty("tags").GetString());
    }

    [Fact]
    public void SignOffWindow_BecomesOffAirHours()
    {
        var c = Conf(Bundle().Stations[0]);
        var mon = c.GetProperty("monday");
        foreach (var h in new[] { "2", "3", "4" })
        {
            Assert.False(mon.TryGetProperty(h, out _), "hour " + h + " should be off air");
        }
        Assert.True(mon.TryGetProperty("1", out _));
        Assert.True(mon.TryGetProperty("5", out _));
    }

    [Fact]
    public void Marathon_IsWrittenOnTheFirstSlotOfTheBlock_Only()
    {
        var sat = Conf(Bundle().Stations[0]).GetProperty("saturday");
        var first = sat.GetProperty("7").GetProperty("marathon");
        Assert.Equal(3, first.GetProperty("count").GetInt32());
        Assert.Equal(1.0, first.GetProperty("chance").GetDouble());
        Assert.False(sat.GetProperty("8").TryGetProperty("marathon", out _));
    }

    [Fact]
    public void ChannelWideMarathonSize_AppliesToPlainChannels()
    {
        var ch = V150TestKit.Channel("plain");
        ch.Number = "9";
        ch.MarathonBlockSize = 2;
        var c = Conf(Bundle(new Fs42ExportOptions(), ch).Stations[0]);
        Assert.Equal(2, c.GetProperty("friday").GetProperty("0").GetProperty("marathon").GetProperty("count").GetInt32());
        Assert.False(c.TryGetProperty("sign_off_video", out _));
    }

    [Fact]
    public void HolidayRules_BecomeDateOverrides_IncludingYearWrap()
    {
        var o = new Fs42ExportOptions
        {
            GlobalHolidays = new List<HolidayOverrideRule>
            {
                new HolidayOverrideRule { Name = "Christmas", StartMonth = 12, StartDay = 24, EndMonth = 1, EndDay = 2 },
                new HolidayOverrideRule { Name = "Halloween", StartMonth = 10, StartDay = 31, EndMonth = 10, EndDay = 31 },
                new HolidayOverrideRule { Name = "Off", StartMonth = 7, StartDay = 4, EndMonth = 7, EndDay = 4, Enabled = false }
            }
        };
        var ch = Nick();
        var c = Conf(Bundle(o, ch).Stations[0]);
        var ov = c.GetProperty("date_overrides");
        Assert.Equal("christmas", ov.GetProperty("December 24 - January 2").GetProperty("12").GetProperty("tags").GetString());
        Assert.Equal("halloween", ov.GetProperty("October 31").GetProperty("20").GetProperty("tags").GetString());
        Assert.False(ov.TryGetProperty("July 4", out _));
        // Sign-off hours stay off the air on holidays too.
        Assert.False(ov.GetProperty("October 31").TryGetProperty("3", out _));

        ch.UseHolidayOverrides = false;
        Assert.False(Conf(Bundle(o, ch).Stations[0]).TryGetProperty("date_overrides", out _));
    }

    [Fact]
    public void ContentFolders_ListEveryTagUsed()
    {
        var file = Bundle().Stations[0];
        Assert.Contains("cartoon-classics", file.ContentFolders);
        Assert.Contains("prime-time", file.ContentFolders);
        Assert.Contains("nickelodeon", file.ContentFolders);
    }

    [Fact]
    public void BundleJson_CarriesTheReadableDaypartGrid()
    {
        var root = JsonDocument.Parse(Bundle().ToJson()).RootElement;
        var station = root.GetProperty("stations")[0];
        Assert.Equal("nickelodeon.json", station.GetProperty("fileName").GetString());
        var blocks = station.GetProperty("schedule").EnumerateArray().ToList();
        Assert.Contains(blocks, b => b.GetProperty("day").GetString() == "saturday" && b.GetProperty("startHour").GetInt32() == 7 && b.GetProperty("endHour").GetInt32() == 11 && b.GetProperty("name").GetString() == "Saturday Morning Cartoons");
        Assert.Equal("Nickelodeon", station.GetProperty("config").GetProperty("network_name").GetString());
    }

    [Fact]
    public void Export_IsDeterministic_SkipsDisabledChannels_AndHonorsTheChannelFilter()
    {
        var a = Bundle().ToJson();
        Assert.Equal(a, Bundle().ToJson());

        var off = V150TestKit.Channel("off"); off.Number = "5"; off.Enabled = false;
        var other = V150TestKit.Channel("other"); other.Number = "6";
        var all = Fs42StationExporter.Build(new[] { Nick(), off, other }, new Fs42ExportOptions(), Now);
        Assert.Equal(new[] { "nickelodeon", "other" }, all.Stations.Select(s => s.ChannelId));
        var only = Fs42StationExporter.Build(new[] { Nick(), other }, new Fs42ExportOptions { OnlyChannelIds = new List<string> { "OTHER" } }, Now);
        Assert.Equal(new[] { "other" }, only.Stations.Select(s => s.ChannelId));
    }

    [Fact]
    public void ChannelNumbers_AreMadeUniqueAndWhole_WithWarnings()
    {
        var a = V150TestKit.Channel("a"); a.Number = "7";
        var b = V150TestKit.Channel("b"); b.Number = "7";
        var c = V150TestKit.Channel("c"); c.Number = "news";
        var bundle = Fs42StationExporter.Build(new[] { a, b, c }, new Fs42ExportOptions(), Now);
        var numbers = bundle.Stations.Select(s => s.ChannelNumber).ToList();
        Assert.Equal(3, numbers.Distinct().Count());
        Assert.All(numbers, n => Assert.True(n > 0));
        Assert.Equal(7, numbers[0]);
        Assert.NotEmpty(bundle.Stations[1].Warnings);
        Assert.NotEmpty(bundle.Stations[2].Warnings);
        // The number inside the file matches the number the bundle reports.
        Assert.Equal(numbers[1], Conf(bundle.Stations[1]).GetProperty("channel_number").GetInt32());
    }

    [Fact]
    public void MissingSignOffVideo_IsAWarning_NotAnError()
    {
        var bundle = Fs42StationExporter.Build(new[] { Nick() }, new Fs42ExportOptions(), Now);
        Assert.Contains(bundle.Stations[0].Warnings, w => w.Contains("sign-off video"));
        Assert.False(Conf(bundle.Stations[0]).TryGetProperty("sign_off_video", out _));
    }

    [Fact]
    public void WeirdNames_StillGiveASafeFileName()
    {
        var ch = V150TestKit.Channel("../Evil Name!");
        ch.Number = "3";
        var file = Fs42StationExporter.Build(new[] { ch }, new Fs42ExportOptions(), Now).Stations[0];
        Assert.Matches("^[a-z0-9][a-z0-9_-]*\\.json$", file.FileName);
        var named = V150TestKit.Channel("x"); named.Number = "4"; named.Name = "Say \"Hi\"\n\\o/";
        var json = Fs42StationExporter.Build(new[] { named }, new Fs42ExportOptions(), Now).Stations[0].Json;
        Assert.Equal("Say \"Hi\"\n\\o/", JsonDocument.Parse(json).RootElement.GetProperty("station_conf").GetProperty("network_name").GetString());
    }

    // ---------------- sync ----------------

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wbrb-fs42-" + Guid.NewGuid().ToString("N"));
        public TempDir() { Directory.CreateDirectory(Path); }
        public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
    }

    [Fact]
    public void Sync_DefaultsToDryRun_AndWritesNothing()
    {
        using var dir = new TempDir();
        var result = Fs42ConfSync.Sync(Bundle(), dir.Path);
        Assert.True(result.DryRun);
        Assert.True(result.Ok);
        Assert.Equal(0, result.Written);
        Assert.Equal("create", Assert.Single(result.Files).Action);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Sync_Write_CreatesFiles_ThenReportsUnchanged_ThenUpdatesOurOwnFile()
    {
        using var dir = new TempDir();
        var first = Fs42ConfSync.Sync(Bundle(), dir.Path, dryRun: false);
        Assert.Equal(1, first.Written);
        var path = System.IO.Path.Combine(dir.Path, "nickelodeon.json");
        Assert.True(File.Exists(path));
        Assert.Equal(Bundle().Stations[0].Json, File.ReadAllText(path));

        var second = Fs42ConfSync.Sync(Bundle(), dir.Path, dryRun: false);
        Assert.Equal(0, second.Written);
        Assert.Equal("unchanged", second.Files[0].Action);

        var changed = Nick(); changed.Name = "Nick Renamed";
        var third = Fs42ConfSync.Sync(Bundle(null, changed), dir.Path, dryRun: false);
        Assert.Equal("update", third.Files[0].Action);
        Assert.Contains("Nick Renamed", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".bak"));
    }

    [Fact]
    public void Sync_LeavesFilesItDidNotMake_UnlessOverwriteIsAsked()
    {
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "nickelodeon.json");
        File.WriteAllText(path, "{ \"station_conf\": { \"network_name\": \"Hand made\", \"channel_number\": 4 } }");

        var skipped = Fs42ConfSync.Sync(Bundle(), dir.Path, dryRun: false);
        Assert.Equal("skipped-foreign", skipped.Files[0].Action);
        Assert.Equal(0, skipped.Written);
        Assert.Contains("Hand made", File.ReadAllText(path));

        var forced = Fs42ConfSync.Sync(Bundle(), dir.Path, dryRun: false, overwriteForeign: true);
        Assert.Equal(1, forced.Written);
        Assert.Contains("Nickelodeon", File.ReadAllText(path));
        Assert.Contains("Hand made", File.ReadAllText(path + ".bak"));
    }

    [Theory]
    [InlineData("../evil.json")]
    [InlineData("..\\evil.json")]
    [InlineData("/etc/cron.d/evil.json")]
    [InlineData("sub/evil.json")]
    [InlineData("sub\\evil.json")]
    [InlineData("Evil.json")]
    [InlineData("evil.sh")]
    [InlineData("evil.json.bak")]
    [InlineData(".json")]
    [InlineData("")]
    [InlineData("evil\0.json")]
    public void Sync_RejectsUnsafeFileNames_AndWritesNothingOutside(string name)
    {
        using var dir = new TempDir();
        var confs = System.IO.Path.Combine(dir.Path, "confs");
        Directory.CreateDirectory(confs);
        var bundle = new Fs42ExportBundle();
        bundle.Stations.Add(new Fs42StationFile { FileName = name, ChannelId = "evil", Json = "{}" });
        var result = Fs42ConfSync.Sync(bundle, confs, dryRun: false);
        Assert.Equal("rejected", result.Files[0].Action);
        Assert.Equal(0, result.Written);
        Assert.Empty(Directory.GetFiles(confs));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void ResolveInside_StaysInsideTheFolder()
    {
        using var dir = new TempDir();
        string? error;
        var ok = Fs42ConfSync.ResolveInside(dir.Path, "nick.json", out error);
        Assert.Equal(System.IO.Path.Combine(dir.Path, "nick.json"), ok);
        Assert.Null(error);
        Assert.Null(Fs42ConfSync.ResolveInside(dir.Path, "../nick.json", out error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative/confs")]
    [InlineData("/tmp/../etc")]
    [InlineData("/")]
    public void Sync_RefusesBadFolders(string folder)
    {
        var result = Fs42ConfSync.Sync(Bundle(), folder, dryRun: false);
        Assert.False(result.Ok);
        Assert.Equal(0, result.Written);
    }

    [Fact]
    public void Sync_NeverCreatesAMissingFolder()
    {
        using var dir = new TempDir();
        var missing = System.IO.Path.Combine(dir.Path, "not-there");
        var result = Fs42ConfSync.Sync(Bundle(), missing, dryRun: false);
        Assert.False(result.Ok);
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void Sync_WithNoStations_IsAnError()
    {
        using var dir = new TempDir();
        var result = Fs42ConfSync.Sync(new Fs42ExportBundle(), dir.Path, dryRun: false);
        Assert.False(result.Ok);
    }
}
