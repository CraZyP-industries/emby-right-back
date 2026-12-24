using System.Text;
using System.Text.Json;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Xtream;

namespace RightBack.Core.Tests;

/// <summary>Optional Xtream Codes API: login, channel mapping, JSON, playlist, guide URLs and stream names.</summary>
public class XtreamApiTests
{
    private const string User = "livingroom";
    private const string Password = "secret-pass-9";

    private static readonly DateTime Noon = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Defaults_AreOff_AndRejectEveryLogin()
    {
        var auth = new XtreamAuthenticator();
        Assert.Equal(XtreamAccess.Disabled, auth.Check(false, User, Hash(), User, Password));
        Assert.Equal(XtreamAccess.Disabled, auth.Check(true, "", Hash(), User, Password));
        Assert.Equal(XtreamAccess.Disabled, auth.Check(true, User, "", User, Password));
        Assert.Equal(XtreamAccess.Disabled, auth.Check(true, User, "not-a-hash", User, Password));
    }

    [Fact]
    public void Login_AcceptsTheSavedPassword_AndRejectsWrongOnes()
    {
        var hash = Hash();
        var auth = new XtreamAuthenticator();
        Assert.Equal(XtreamAccess.Allowed, auth.Check(true, User, hash, User, Password));
        Assert.Equal(XtreamAccess.Allowed, auth.Check(true, User, hash, User, Password));
        Assert.Equal(XtreamAccess.Denied, auth.Check(true, User, hash, User, "wrong-pass-9"));
        Assert.Equal(XtreamAccess.Denied, auth.Check(true, User, hash, "otheruser", Password));
        Assert.Equal(XtreamAccess.Denied, auth.Check(true, User, hash, User, "short"));
        Assert.Equal(XtreamAccess.Denied, auth.Check(true, User, hash, null, null));
        Assert.Equal(XtreamAccess.Denied, auth.Check(true, User, hash, User, Password + "x"));

        Assert.Equal(XtreamAccess.Allowed, auth.Check(true, User, hash, User, Password));
        Assert.Equal(XtreamAccess.Denied, auth.Check(true, "bedroom", hash, User, Password));
        Assert.Equal(XtreamAccess.Allowed, auth.Check(true, "bedroom", hash, "bedroom", Password));
    }

    [Fact]
    public void ConcurrentCorrectLogins_AreAccepted()
    {
        var hash = XtreamCredentials.Hash(Password, 20000);
        var auth = new XtreamAuthenticator();
        var results = new XtreamAccess[8];
        Parallel.For(0, results.Length, i => results[i] = auth.Check(true, User, hash, User, Password));
        Assert.All(results, access => Assert.Equal(XtreamAccess.Allowed, access));
    }

    [Fact]
    public void PasswordHash_UsesPbkdf2Sha256_AndNeverStoresThePassword()
    {
        var stored = "pbkdf2-sha256$1$AAAAAAAAAAAAAAAAAAAAAA==$H+/hJasT3SwG24ZxHsRI6UkObHMCTX2NZZEmxvn63Wg=";
        Assert.True(XtreamCredentials.IsStoredHash(stored));
        Assert.True(XtreamCredentials.Verify("password", stored));
        Assert.False(XtreamCredentials.Verify("Password", stored));
        Assert.False(XtreamCredentials.Verify("password", stored.Replace("pbkdf2-sha256", "plain")));

        var hashed = XtreamCredentials.Hash(Password, 2);
        Assert.StartsWith("pbkdf2-sha256$2$", hashed);
        Assert.DoesNotContain(Password, hashed);
        Assert.True(XtreamCredentials.Verify(Password, hashed));
        Assert.NotEqual(hashed, XtreamCredentials.Hash(Password, 2));
        Assert.Throws<ArgumentException>(() => XtreamCredentials.Hash("bad pass"));
        Assert.Throws<ArgumentException>(() => XtreamCredentials.Hash("short"));
    }

    [Theory]
    [InlineData("livingroom", true)]
    [InlineData("ab", false)]
    [InlineData("Living.Room_1~x", true)]
    [InlineData("has space", false)]
    [InlineData("slash/user", false)]
    [InlineData("plus+user", false)]
    [InlineData("-leading", false)]
    [InlineData("", false)]
    public void UsernameRules_AllowOnlyUrlSafeCharacters(string username, bool ok)
    {
        Assert.Equal(ok, XtreamCredentials.IsValidUsername(username));
    }

    [Theory]
    [InlineData("secret-pass-9", true)]
    [InlineData("1234567", false)]
    [InlineData("12345678", true)]
    [InlineData("has space!", false)]
    public void PasswordRules_RequireEightUrlSafeCharacters(string password, bool ok)
    {
        Assert.Equal(ok, XtreamCredentials.IsValidPassword(password));
    }

    [Fact]
    public void Catalog_KeepsStableStreamIds_AndWholeChannelNumbers()
    {
        var catalog = new XtreamCatalog(SampleChannels());
        Assert.Equal(4, catalog.Channels.Count);
        Assert.DoesNotContain(catalog.Channels, c => c.Definition.Id == "off-air");

        var classic = catalog.Channels.Single(c => c.Definition.Id == "classic-tv");
        var local = catalog.Channels.Single(c => c.Definition.Id == "wnbc");
        var cable = catalog.Channels.Single(c => c.Definition.Id == "mtv");
        var sub = catalog.Channels.Single(c => c.Definition.Id == "subchannel");

        Assert.Equal(101, classic.Number);
        Assert.Equal(4, local.Number);
        Assert.Equal(214, cable.Number);
        Assert.True(sub.Number > 214);
        Assert.Equal("3", classic.Category.Id);
        Assert.Equal("1", local.Category.Id);
        Assert.Equal("2", cable.Category.Id);
        Assert.Equal(new[] { "1", "2", "3" }, catalog.Categories().Select(c => c.Id));
        Assert.Equal(classic.StreamId, catalog.Find(classic.StreamId.ToString())!.StreamId);
        Assert.Null(catalog.Find("5"));
        Assert.Single(catalog.InCategory("3"));
        Assert.Equal(2, catalog.InCategory("1").Count);

        var again = new XtreamCatalog(SampleChannels());
        Assert.Equal(classic.StreamId, again.Channels.Single(c => c.Definition.Id == "classic-tv").StreamId);
        Assert.InRange(classic.StreamId, 100000000, 998999999);

        var renamed = SampleChannels();
        renamed[0].Name = "Renamed";
        renamed[0].Number = "150";
        Assert.Equal(classic.StreamId, new XtreamCatalog(renamed).Channels.Single(c => c.Definition.Id == "classic-tv").StreamId);
    }

    [Fact]
    public void Catalog_DisabledChannelDoesNotMoveAnotherChannelsStreamId()
    {
        var channels = SampleChannels();
        var before = new XtreamCatalog(channels).Channels.Single(c => c.Definition.Id == "mtv").StreamId;
        channels.Single(c => c.Id == "wnbc").Enabled = false;
        var after = new XtreamCatalog(channels);
        Assert.Equal(before, after.Channels.Single(c => c.Definition.Id == "mtv").StreamId);
        Assert.DoesNotContain(after.Channels, c => c.Definition.Id == "wnbc");
        Assert.Contains(after.Categories(), c => c.Id == "1");
    }

    [Theory]
    [InlineData("221681108.ts", "221681108", "ts", true)]
    [InlineData("221681108.m3u8", "221681108", "m3u8", true)]
    [InlineData("221681108.M3U8", "221681108", "m3u8", true)]
    [InlineData("221681108", "221681108", "ts", true)]
    [InlineData("221681108.mp4", "221681108", "mp4", false)]
    [InlineData("", "", "ts", false)]
    public void StreamName_ReadsTheIdAndTheFormat(string name, string id, string format, bool ok)
    {
        Assert.Equal(ok, XtreamStreamName.TryParse(name, out var streamId, out var got));
        Assert.Equal(id, streamId);
        Assert.Equal(format, got);
    }

    [Theory]
    [InlineData("m3u8", "m3u8")]
    [InlineData("hls", "m3u8")]
    [InlineData("ts", "ts")]
    [InlineData("", "ts")]
    [InlineData(null, "ts")]
    public void PlaylistOutput_DefaultsToMpegTs(string? output, string format)
    {
        Assert.Equal(format, XtreamStreamName.FormatOf(output));
    }

    [Fact]
    public void Urls_KeepThePrefixTheAppCalled_AndHonorForwardedHeaders()
    {
        var root = XtreamUrls.FromRequest("http://localhost:8096/player_api.php?username=a", "/player_api.php");
        Assert.Equal("http://localhost:8096", root.Root);
        Assert.Equal("http://localhost:8096", root.EmbyBase);

        var plugin = XtreamUrls.FromRequest("http://emby.local:8096/RightBack/xtream/get.php", "/get.php");
        Assert.Equal("http://emby.local:8096/RightBack/xtream", plugin.Root);
        Assert.Equal("http://emby.local:8096", plugin.EmbyBase);

        var emby = XtreamUrls.FromRequest("http://emby.local:8096/emby/RightBack/xtream/xmltv.php", "/xmltv.php");
        Assert.Equal("http://emby.local:8096/emby/RightBack/xtream", emby.Root);
        Assert.Equal("http://emby.local:8096/emby", emby.EmbyBase);

        var proxy = XtreamUrls.FromRequest("http://127.0.0.1:8096/player_api.php", "/player_api.php", "https", "tv.example");
        Assert.Equal("https://tv.example", proxy.Root);

        Assert.Equal("http://localhost:8096/live/livingroom/secret-pass-9/12.ts", root.Stream(User, Password, 12, "ts"));
        Assert.Contains("xmltv.php?username=livingroom&password=secret-pass-9", root.Guide(User, Password));
    }

    [Fact]
    public void PlayerApi_AccountCategoriesStreamsAndEpg_MatchWhatAppsRead()
    {
        var catalog = new XtreamCatalog(SampleChannels());
        var urls = XtreamUrls.FromRequest("http://tv.local:8096/player_api.php", "/player_api.php");
        var account = JsonDocument.Parse(XtreamResponses.Account(User, Password, urls, 1, 2, Noon)).RootElement;
        Assert.Equal(1, account.GetProperty("user_info").GetProperty("auth").GetInt32());
        Assert.Equal(User, account.GetProperty("user_info").GetProperty("username").GetString());
        Assert.Equal(Password, account.GetProperty("user_info").GetProperty("password").GetString());
        Assert.Equal("Active", account.GetProperty("user_info").GetProperty("status").GetString());
        Assert.Equal("tv.local", account.GetProperty("server_info").GetProperty("url").GetString());
        Assert.Equal("8096", account.GetProperty("server_info").GetProperty("port").GetString());
        Assert.Equal("http", account.GetProperty("server_info").GetProperty("server_protocol").GetString());
        Assert.Equal("UTC", account.GetProperty("server_info").GetProperty("timezone").GetString());

        var refused = JsonDocument.Parse(XtreamResponses.Refused(XtreamAccess.Denied)).RootElement;
        Assert.Equal(0, refused.GetProperty("user_info").GetProperty("auth").GetInt32());
        Assert.Equal("Denied", refused.GetProperty("user_info").GetProperty("status").GetString());
        Assert.Equal("Disabled", JsonDocument.Parse(XtreamResponses.Refused(XtreamAccess.Disabled)).RootElement.GetProperty("user_info").GetProperty("status").GetString());

        var categories = JsonDocument.Parse(XtreamResponses.LiveCategories(catalog)).RootElement;
        Assert.Equal(3, categories.GetArrayLength());
        Assert.Equal("Local Channels", categories[0].GetProperty("category_name").GetString());

        var streams = JsonDocument.Parse(XtreamResponses.LiveStreams(catalog, urls)).RootElement;
        Assert.Equal(4, streams.GetArrayLength());
        var first = streams.EnumerateArray().Single(s => s.GetProperty("name").GetString() == "WBRB Classic TV");
        Assert.Equal("live", first.GetProperty("stream_type").GetString());
        Assert.Equal("wbrb.classic-tv", first.GetProperty("epg_channel_id").GetString());
        Assert.Equal("3", first.GetProperty("category_id").GetString());
        Assert.StartsWith("http://tv.local:8096/RightBack/Logos/", first.GetProperty("stream_icon").GetString());
        Assert.Equal(2, JsonDocument.Parse(XtreamResponses.LiveStreams(catalog, urls, "1")).RootElement.GetArrayLength());
        Assert.Equal(0, JsonDocument.Parse(XtreamResponses.LiveStreams(catalog, urls, "9")).RootElement.GetArrayLength());

        var channel = catalog.Channels.Single(c => c.Definition.Id == "classic-tv");
        var programs = new[]
        {
            Program("Earlier", Noon.AddHours(-2), Noon.AddHours(-1)),
            Program("Now Show", Noon.AddMinutes(-10), Noon.AddMinutes(20), "The Show", "Pilot", "A plot"),
            Program("Next Show", Noon.AddMinutes(20), Noon.AddMinutes(50)),
            Program("Later Show", Noon.AddMinutes(50), Noon.AddMinutes(80)),
            Program("Last Show", Noon.AddMinutes(80), Noon.AddMinutes(110))
        };
        var shortEpg = JsonDocument.Parse(XtreamResponses.Epg(channel, programs, Noon, XtreamResponses.ShortEpgLimit(null))).RootElement.GetProperty("epg_listings");
        Assert.Equal(4, shortEpg.GetArrayLength());
        Assert.Equal("The Show - Pilot", Decode(shortEpg[0].GetProperty("title").GetString()));
        Assert.Equal("A plot", Decode(shortEpg[0].GetProperty("description").GetString()));
        Assert.Equal(1, shortEpg[0].GetProperty("now_playing").GetInt32());
        Assert.Equal(0, shortEpg[1].GetProperty("now_playing").GetInt32());
        Assert.Equal("wbrb.classic-tv", shortEpg[0].GetProperty("channel_id").GetString());
        Assert.Equal(2, JsonDocument.Parse(XtreamResponses.Epg(channel, programs, Noon, 2)).RootElement.GetProperty("epg_listings").GetArrayLength());
        Assert.Equal(0, JsonDocument.Parse(XtreamResponses.Epg(null, programs, Noon)).RootElement.GetProperty("epg_listings").GetArrayLength());
        Assert.Equal(4, XtreamResponses.ShortEpgLimit(""));
        Assert.Equal(3, XtreamResponses.ShortEpgLimit("3"));
        Assert.Equal("[]", XtreamResponses.EmptyList);
    }

    [Fact]
    public void Playlist_PutsCredentialsInStreamUrls_AndHonorsTypeAndOutput()
    {
        var catalog = new XtreamCatalog(SampleChannels());
        var urls = XtreamUrls.FromRequest("http://tv.local:8096/get.php", "/get.php");
        var plus = XtreamResponses.Playlist(catalog, urls, User, Password, "m3u_plus", "m3u8");
        Assert.StartsWith("#EXTM3U x-tvg-url=\"http://tv.local:8096/xmltv.php?username=livingroom&password=secret-pass-9\"", plus);
        Assert.Contains("tvg-id=\"wbrb.classic-tv\"", plus);
        Assert.Contains("group-title=\"We'll Be Right Back\"", plus);
        Assert.Contains("/live/livingroom/secret-pass-9/", plus);
        Assert.Contains(".m3u8", plus);
        Assert.DoesNotContain(".ts\n", plus);

        var plain = XtreamResponses.Playlist(catalog, urls, User, Password, "m3u", "ts");
        Assert.StartsWith("#EXTM3U\n", plain);
        Assert.DoesNotContain("tvg-id=", plain);
        Assert.Contains(".ts", plain);
        Assert.DoesNotContain("x-tvg-url", plain);
    }

    [Fact]
    public void HlsPlaylist_PutsTheStreamFolderInFrontOfEachSegment()
    {
        var playlist = "#EXTM3U\n#EXTINF:2,\nseg_00001.ts\n#EXTINF:2,\nseg_00002.ts\n";
        var prefixed = LiveTvHls.PrefixSegmentLines(playlist, "221681108/");
        Assert.Contains("\n221681108/seg_00001.ts\n", prefixed);
        Assert.Contains("\n221681108/seg_00002.ts\n", prefixed);
        Assert.DoesNotContain("\nseg_00001.ts\n", prefixed);
        Assert.Equal(playlist, LiveTvHls.PrefixSegmentLines(playlist, null));
        Assert.True(LiveTvHls.IsValidSegmentFileName("seg_00001.ts"));
        Assert.False(LiveTvHls.IsValidSegmentFileName("live.m3u8"));
    }

    [Fact]
    public void Capabilities_ReportTheXtreamFlagAndPluginPaths_WithoutSecrets()
    {
        var off = CapabilitiesBuilder.Build("1.12.0.0", false, 0);
        Assert.False(off.Features.XtreamApi);
        Assert.Equal("/RightBack/xtream/player_api.php", off.Endpoints.XtreamPlayerApi);
        Assert.Equal("/RightBack/xtream/get.php", off.Endpoints.XtreamPlaylist);
        Assert.Equal("/RightBack/xtream/xmltv.php", off.Endpoints.XtreamGuide);

        var on = CapabilitiesBuilder.Build("1.12.0.0", false, 0, null, true);
        Assert.True(on.Features.XtreamApi);
        var json = JsonSerializer.Serialize(on);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, json);
        Assert.DoesNotContain(User, json);
    }

    [Fact]
    public void ChannelPackExport_DoesNotCarryXtreamSettings()
    {
        var json = ChannelPackExchange.Serialize(ChannelPackExchange.Export(SampleChannels(), null, null, "1.12.0", Noon));
        Assert.DoesNotContain("Xtream", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
    }

    private static string Hash() => XtreamCredentials.Hash(Password, 2);

    private static string Decode(string? value) => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(value ?? string.Empty));

    private static BroadcastProgram Program(string title, DateTime start, DateTime end, string? series = null, string? episode = null, string? overview = null)
    {
        return new BroadcastProgram
        {
            Title = title,
            SeriesName = series,
            EpisodeTitle = episode,
            Overview = overview,
            StartUtc = start,
            EndUtc = end
        };
    }

    private static List<VirtualChannelDefinition> SampleChannels()
    {
        return new List<VirtualChannelDefinition>
        {
            new() { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV" },
            new() { Id = "wnbc", Number = "4", Name = "WNBC", Tier = "local" },
            new() { Id = "mtv", Number = "214", Name = "MTV", Tier = "cable" },
            new() { Id = "subchannel", Number = "4.1", Name = "WNBC 4.1", Tier = "local" },
            new() { Id = "off-air", Number = "199", Name = "Off", Enabled = false }
        };
    }
}
