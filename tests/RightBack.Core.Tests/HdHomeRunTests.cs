using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using RightBack.Core.HdHomeRun;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class HdHomeRunTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { V160LiveStateTests.FindRepoRoot() }.Concat(parts).ToArray()));

    private static VirtualChannelDefinition Channel(string id, string number, string name, bool enabled = true) =>
        new VirtualChannelDefinition { Id = id, Number = number, Name = name, Enabled = enabled };

    [Fact]
    public void DeviceId_IsStable_DiffersByServer_AndPassesTheTunerChecksum()
    {
        var a = HdHomeRunDevice.DeviceId("server-a");
        var b = HdHomeRunDevice.DeviceId("SERVER-A");
        var c = HdHomeRunDevice.DeviceId("server-b");
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.Matches("^[0-9A-F]{8}$", a);
        Assert.StartsWith("10", a);
        Assert.True(HdHomeRunDevice.IsValidDeviceId(a));
        Assert.True(HdHomeRunDevice.IsValidDeviceId(c));
        Assert.False(HdHomeRunDevice.IsValidDeviceId(a.Substring(0, 7) + (a[7] == '0' ? "1" : "0")));
        Assert.False(HdHomeRunDevice.IsValidDeviceId("xyz"));
        Assert.False(HdHomeRunDevice.IsValidDeviceId(null));
    }

    [Fact]
    public void DiscoverAndStatus_MatchTheTunerJsonShape()
    {
        var discover = HdHomeRunDevice.Discover("server-a", "http://nas:8096", 3);
        using var doc = JsonDocument.Parse(HdHomeRunJson.Serialize(discover));
        var root = doc.RootElement;
        Assert.Equal("We'll Be Right Back", root.GetProperty("FriendlyName").GetString());
        Assert.Equal("HDHR5-4US", root.GetProperty("ModelNumber").GetString());
        Assert.Equal("hdhomerun5_atsc", root.GetProperty("FirmwareName").GetString());
        Assert.Equal(HdHomeRunDevice.DeviceId("server-a"), root.GetProperty("DeviceID").GetString());
        Assert.Equal("wbrb", root.GetProperty("DeviceAuth").GetString());
        Assert.Equal("http://nas:8096", root.GetProperty("BaseURL").GetString());
        Assert.Equal("http://nas:8096/lineup.json", root.GetProperty("LineupURL").GetString());
        Assert.Equal(3, root.GetProperty("TunerCount").GetInt32());
        Assert.DoesNotContain("\\/", HdHomeRunJson.Serialize(discover));

        Assert.Equal(1, HdHomeRunDevice.Discover("server-a", "http://nas:8096", 0).TunerCount);

        using var status = JsonDocument.Parse(HdHomeRunJson.Serialize(HdHomeRunDevice.LineupStatus()));
        Assert.Equal(0, status.RootElement.GetProperty("ScanInProgress").GetInt32());
        Assert.Equal(1, status.RootElement.GetProperty("ScanPossible").GetInt32());
        Assert.Equal("Cable", status.RootElement.GetProperty("Source").GetString());
        Assert.Equal("Cable", status.RootElement.GetProperty("SourceList")[0].GetString());
    }

    [Fact]
    public void DeviceXml_NamesTheTunerAndEscapesTheAddress()
    {
        var xml = HdHomeRunDevice.DeviceXml("server-a", "https://tv.example/RightBack/hdhr");
        Assert.Contains("<modelNumber>HDHR5-4US</modelNumber>", xml);
        Assert.Contains("<serialNumber>" + HdHomeRunDevice.DeviceId("server-a") + "</serialNumber>", xml);
        Assert.Contains("<URLBase>https://tv.example/RightBack/hdhr</URLBase>", xml);
        Assert.Contains("We&apos;ll Be Right Back", xml);
        Assert.DoesNotContain("We'll", xml);
    }

    [Theory]
    [InlineData("http://nas:8096/discover.json", null, null, "http://nas:8096")]
    [InlineData("http://nas:8096/discover.json?api_key=secret", null, null, "http://nas:8096")]
    [InlineData("http://nas:8096/emby/discover.json", null, null, "http://nas:8096/emby")]
    [InlineData("http://nas:8096/RightBack/hdhr/lineup.json", null, null, "http://nas:8096/RightBack/hdhr")]
    [InlineData("http://nas:8096/emby/RightBack/hdhr/discover.json?api_key=secret", null, null, "http://nas:8096/emby/RightBack/hdhr")]
    [InlineData("http://127.0.0.1:8096/discover.json", "https", "tv.example", "https://tv.example")]
    [InlineData("http://127.0.0.1:8096/RightBack/hdhr/discover.json", "https,http", "tv.example, other", "https://tv.example/RightBack/hdhr")]
    [InlineData("not a url", null, null, "")]
    public void BaseUrl_FollowsTheFolderTheClientUsed(string uri, string? proto, string? host, string expected)
    {
        Assert.Equal(expected, HdHomeRunUrls.FromRequest(uri, proto, host));
    }

    [Fact]
    public void Lineup_UsesUniqueTunerNumbers_AndStreamUrlsWithoutAKey()
    {
        var channels = new[]
        {
            Channel("classic", "101", "Classic TV"),
            Channel("dash", "4-1", "Local"),
            Channel("dup", "101", "Duplicate"),
            Channel("blank", "", "No Number"),
            Channel("off", "102", "Off", enabled: false),
            Channel("named", "abc", "")
        };
        var numbered = HdHomeRunLineup.Number(channels);
        Assert.Equal(new[] { "101", "4.1", "9001", "9002", "9003" }, numbered.Select(c => c.GuideNumber));
        Assert.Equal("classic", HdHomeRunLineup.Find(channels, "v101")!.Id);
        Assert.Equal("dash", HdHomeRunLineup.Find(channels, "4-1")!.Id);
        Assert.Equal("dup", HdHomeRunLineup.Find(channels, "V9001")!.Id);
        Assert.Null(HdHomeRunLineup.Find(channels, "v102"));
        Assert.Null(HdHomeRunLineup.Find(channels, "nope"));

        var items = HdHomeRunLineup.Build(channels, "https://tv.example", c => c.Id == "classic" ? true : c.Id == "dash" ? false : null);
        var json = HdHomeRunJson.Serialize(items);
        Assert.DoesNotContain("api_key", json);
        Assert.DoesNotContain("\\/", json);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(5, doc.RootElement.GetArrayLength());
        var first = doc.RootElement[0];
        Assert.Equal("101", first.GetProperty("GuideNumber").GetString());
        Assert.Equal("Classic TV", first.GetProperty("GuideName").GetString());
        Assert.Equal("H264", first.GetProperty("VideoCodec").GetString());
        Assert.Equal("AAC", first.GetProperty("AudioCodec").GetString());
        Assert.Equal(1, first.GetProperty("HD").GetInt32());
        Assert.Equal("https://tv.example/auto/v101", first.GetProperty("URL").GetString());
        Assert.False(doc.RootElement[1].TryGetProperty("HD", out _));
        Assert.Equal("https://tv.example/auto/v4.1", doc.RootElement[1].GetProperty("URL").GetString());
        Assert.Equal("named", doc.RootElement[4].GetProperty("GuideName").GetString());
    }

    [Fact]
    public void MostlyHd_NeedsAKnownMajority()
    {
        Assert.Null(HdHomeRunLineup.MostlyHd(new bool?[] { null, null }));
        Assert.Null(HdHomeRunLineup.MostlyHd(Array.Empty<bool?>()));
        Assert.True(HdHomeRunLineup.MostlyHd(new bool?[] { true, true, false, null }));
        Assert.False(HdHomeRunLineup.MostlyHd(new bool?[] { true, false }));
        Assert.False(HdHomeRunLineup.MostlyHd(new bool?[] { false, false, true }));
    }

    [Fact]
    public void Access_RequiresTheConnectionAndEveryForwardedAddressToBeLocal()
    {
        Func<IPAddress, bool> local = ip => IPAddress.IsLoopback(ip) || ip.ToString().StartsWith("192.168.", StringComparison.Ordinal) || ip.ToString().StartsWith("10.", StringComparison.Ordinal);
        var lan = IPAddress.Parse("192.168.1.20");
        Assert.True(HdHomeRunAccess.IsAllowed(lan, null, null, local));
        Assert.True(HdHomeRunAccess.IsAllowed(IPAddress.Parse("::ffff:192.168.1.20"), "192.168.1.8", null, local));
        Assert.True(HdHomeRunAccess.IsAllowed(lan, "192.168.1.8, 10.0.0.4", "192.168.1.8:51234", local));
        Assert.False(HdHomeRunAccess.IsAllowed(null, null, null, local));
        Assert.False(HdHomeRunAccess.IsAllowed(IPAddress.Parse("8.8.8.8"), null, null, local));
        Assert.False(HdHomeRunAccess.IsAllowed(lan, "8.8.8.8", null, local));
        Assert.False(HdHomeRunAccess.IsAllowed(lan, "192.168.1.8, 8.8.8.8", null, local));
        Assert.False(HdHomeRunAccess.IsAllowed(lan, null, "8.8.8.8", local));
        Assert.False(HdHomeRunAccess.IsAllowed(lan, "not-an-address", null, local));
        Assert.False(HdHomeRunAccess.IsAllowed(IPAddress.Loopback, "127.0.0.1", "2001:db8::1", local));
    }

    [Fact]
    public void EmbyRoutes_AreUnauthenticated_Gated_AndOffByDefault()
    {
        var service = Read("src", "RightBack.Emby", "Api", "HdHomeRunService.cs");
        var config = Read("src", "RightBack.Emby", "PluginConfiguration.cs");
        var live = Read("src", "RightBack.Emby", "Api", "LiveTvService.cs");
        var html = Read("src", "RightBack.Emby", "Configuration", "configPage.html");
        var js = Read("src", "RightBack.Emby", "Configuration", "configPage.js");

        Assert.Contains("public bool EnableHdHomeRunEmulation { get; set; } = false;", config);
        Assert.Contains("[Route(\"/discover\", \"GET\"", service);
        Assert.Contains("[Route(\"/lineup\", \"GET\"", service);
        Assert.Contains("[Route(\"/lineup_status\", \"GET\"", service);
        Assert.Contains("[Route(\"/device\", \"GET\"", service);
        Assert.Contains("[Route(\"/auto/{Channel}\", \"GET\"", service);
        Assert.Contains("[Route(\"/RightBack/hdhr/discover\", \"GET\"", service);
        Assert.Contains("[Route(\"/lineup.post\", \"POST\"", service);
        Assert.DoesNotContain("[Route(\"/discover.json\"", service);
        Assert.DoesNotContain("[Route(\"/lineup.json\"", service);
        Assert.DoesNotContain("[Route(\"/device.xml\"", service);
        Assert.Equal(6, Regex.Matches(service, @"(?m)^\s*\[Unauthenticated\]\s*$").Count);
        Assert.DoesNotContain("[Authenticated]", service);
        Assert.Contains("!config.EnableHdHomeRunEmulation || !config.EnableLiveTvChannels", service);
        Assert.Contains("HdHomeRunAccess.IsAllowed", service);
        Assert.Contains("RemoteSocketIpAddress", service);
        Assert.Contains("805 All Tuners In Use", service);
        Assert.Contains("801 Unknown Channel", service);
        Assert.Contains("ChannelsWithSynthetic", service);
        Assert.Contains("TryNowSchedules", service);
        Assert.Contains("[Authenticated]", live);
        Assert.Contains("/RightBack/LiveTv/stream/{ChannelId}", live);

        Assert.Contains("id=\"chkEnableHdHomeRunEmulation\"", html);
        Assert.Contains("id=\"lblHdHomeRunHost\"", html);
        Assert.Contains("id=\"lblHdHomeRunUrl\"", html);
        Assert.Contains("id=\"lblHdHomeRunPath\"", html);
        Assert.Contains("id=\"lblHdHomeRunGuide\"", html);
        Assert.Contains("id=\"lblHdHomeRunHttps\"", html);
        Assert.Contains("config.EnableHdHomeRunEmulation === true", js);
        Assert.Contains("config.EnableHdHomeRunEmulation = page.querySelector('#chkEnableHdHomeRunEmulation').checked", js);
        Assert.Contains("/RightBack/hdhr", js);
        Assert.Contains("guide.xmltv?api_key=YOUR_KEY", js);
        Assert.Contains("X-Forwarded-For or X-Real-IP", html);
        Assert.Contains("must forward the client address", Read("README.md"));
        Assert.DoesNotContain("getUrl('')", js);
        Assert.Contains("ApiClient.getUrl('RightBack')", js);
    }
}
