using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

/// <summary>v1.3.1: tvOS AVPlayer HLS polish (EXT-X-PROGRAM-DATE-TIME on every live playlist) and settings page audit guards.</summary>
public class HlsPlaylistPolishTests
{
    private const string FfmpegStylePlaylist =
        "#EXTM3U\n#EXT-X-VERSION:6\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:14\n#EXT-X-INDEPENDENT-SEGMENTS\n" +
        "#EXTINF:2.002000,\n#EXT-X-PROGRAM-DATE-TIME:2026-12-20T21:09:37.951-0500\nseg_00014.ts\n" +
        "#EXTINF:2.002000,\n#EXT-X-PROGRAM-DATE-TIME:2026-12-20T21:09:39.953-0500\nseg_00015.ts\n" +
        "#EXTINF:2.002000,\n#EXT-X-PROGRAM-DATE-TIME:2026-12-20T21:09:41.955-0500\nseg_00016.ts\n";

    [Fact]
    public void HlsMuxerArguments_RequestProgramDateTime()
    {
        var args = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/x/live.m3u8", "/tmp/x/seg_%05d.ts");
        Assert.Contains("program_date_time", args);
        Assert.Contains("delete_segments+independent_segments+omit_endlist+program_date_time", args);
    }

    [Fact]
    public void HlsMuxerArguments_KeepExistingFlags_AndDiscontStart()
    {
        var args = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/x/live.m3u8", "/tmp/x/seg_%05d.ts", 2, 6, 40, true);
        Assert.Contains("delete_segments", args);
        Assert.Contains("independent_segments", args);
        Assert.Contains("omit_endlist", args);
        Assert.Contains("program_date_time+discont_start", args);
        Assert.Contains("-start_number 40", args);
        Assert.Contains("-hls_time 2", args);
        Assert.Contains("-hls_list_size 6", args);
    }

    [Theory]
    [InlineData("2026-12-20T21:09:37.951-0500", "2026-12-21T02:09:37.951Z")]
    [InlineData("2026-12-20T21:09:37.951-05:00", "2026-12-21T02:09:37.951Z")]
    [InlineData("2026-12-21T02:09:37.951+0000", "2026-12-21T02:09:37.951Z")]
    [InlineData("2026-12-21T02:09:37.951+00:00", "2026-12-21T02:09:37.951Z")]
    [InlineData("2026-12-21T02:09:37.951Z", "2026-12-21T02:09:37.951Z")]
    [InlineData("2026-12-21T07:39:37.951+0530", "2026-12-21T02:09:37.951Z")]
    [InlineData("2026-12-21T03:09:37.951+01", "2026-12-21T02:09:37.951Z")]
    [InlineData("2026-12-21T02:09:37Z", "2026-12-21T02:09:37.000Z")]
    [InlineData("2026-12-31T23:59:59.500-0500", "2027-01-01T04:59:59.500Z")]
    public void NormalizeProgramDateTime_WritesCanonicalUtc(string input, string expected)
    {
        var text = "#EXTM3U\n#EXTINF:2.0,\n#EXT-X-PROGRAM-DATE-TIME:" + input + "\nseg_00001.ts\n";
        var result = LiveTvHls.NormalizeProgramDateTime(text);
        Assert.Contains("#EXT-X-PROGRAM-DATE-TIME:" + expected + "\n", result);
    }

    [Fact]
    public void NormalizeProgramDateTime_RewritesEveryTag_AndKeepsOtherLines()
    {
        var result = LiveTvHls.NormalizeProgramDateTime(FfmpegStylePlaylist);
        var tags = result.Split('\n').Where(l => l.StartsWith("#EXT-X-PROGRAM-DATE-TIME:")).ToList();
        Assert.Equal(3, tags.Count);
        Assert.All(tags, t => Assert.EndsWith("Z", t));
        Assert.Equal("#EXT-X-PROGRAM-DATE-TIME:2026-12-21T02:09:37.951Z", tags[0]);
        Assert.Equal("#EXT-X-PROGRAM-DATE-TIME:2026-12-21T02:09:39.953Z", tags[1]);
        Assert.Equal("#EXT-X-PROGRAM-DATE-TIME:2026-12-21T02:09:41.955Z", tags[2]);
        Assert.Contains("#EXT-X-MEDIA-SEQUENCE:14\n", result);
        Assert.Contains("#EXT-X-INDEPENDENT-SEGMENTS\n", result);
        Assert.Contains("seg_00016.ts\n", result);
        Assert.Equal(FfmpegStylePlaylist.Count(c => c == '\n'), result.Count(c => c == '\n'));
    }

    [Fact]
    public void NormalizeProgramDateTime_IsIdempotent()
    {
        var once = LiveTvHls.NormalizeProgramDateTime(FfmpegStylePlaylist);
        Assert.Equal(once, LiveTvHls.NormalizeProgramDateTime(once));
    }

    [Fact]
    public void NormalizeProgramDateTime_LeavesUnparseableValuesAlone()
    {
        var text = "#EXTM3U\n#EXT-X-PROGRAM-DATE-TIME:not-a-date\n#EXTINF:2.0,\nseg_1.ts\n";
        Assert.Equal(text, LiveTvHls.NormalizeProgramDateTime(text));
    }

    [Fact]
    public void NormalizeProgramDateTime_NoTag_ReturnsInputUnchanged()
    {
        var text = "#EXTM3U\r\n#EXTINF:2.0,\r\nseg_1.ts\r\n";
        Assert.Same(text, LiveTvHls.NormalizeProgramDateTime(text));
        Assert.Null(LiveTvHls.NormalizeProgramDateTime(null));
        Assert.Equal(string.Empty, LiveTvHls.NormalizeProgramDateTime(string.Empty));
    }

    [Fact]
    public void HasProgramDateTime_DetectsTag()
    {
        Assert.True(LiveTvHls.HasProgramDateTime(FfmpegStylePlaylist));
        Assert.False(LiveTvHls.HasProgramDateTime("#EXTM3U\n#EXTINF:2.0,\nseg_1.ts\n"));
        Assert.False(LiveTvHls.HasProgramDateTime(null));
        Assert.False(LiveTvHls.HasProgramDateTime(string.Empty));
    }

    [Fact]
    public void PreparePlaylist_NormalizesDates_AndAddsApiKeyToSegmentsOnly()
    {
        var result = LiveTvHls.PreparePlaylist(FfmpegStylePlaylist, "k3y");
        Assert.Contains("seg_00014.ts?api_key=k3y\n", result);
        Assert.Contains("seg_00016.ts?api_key=k3y\n", result);
        Assert.Contains("#EXT-X-PROGRAM-DATE-TIME:2026-12-21T02:09:37.951Z\n", result);
        Assert.DoesNotContain("-0500", result);
        // The api_key must never leak into tag lines.
        Assert.All(result.Split('\n').Where(l => l.StartsWith("#")), l => Assert.DoesNotContain("api_key", l));
    }

    [Fact]
    public void PreparePlaylist_WithoutKey_OnlyNormalizesDates()
    {
        var result = LiveTvHls.PreparePlaylist(FfmpegStylePlaylist, null);
        Assert.DoesNotContain("api_key", result);
        Assert.Contains("seg_00015.ts\n", result);
        Assert.Contains("#EXT-X-PROGRAM-DATE-TIME:2026-12-21T02:09:39.953Z\n", result);
    }

    [Fact]
    public void PreparePlaylist_WithoutDateTags_MatchesRewritePlaylist()
    {
        // Backward compatible: a playlist without program-date-time (an older packager) is served exactly as in v1.3.0.
        var legacy = "#EXTM3U\n#EXT-X-VERSION:6\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:0\n#EXTINF:2.002000,\nseg_00000.ts\n#EXTINF:2.002000,\nseg_00001.ts\n#EXTINF:2.002000,\nseg_00002.ts\n";
        Assert.Equal(LiveTvHls.RewritePlaylist(legacy, "abc"), LiveTvHls.PreparePlaylist(legacy, "abc"));
        Assert.Equal(legacy, LiveTvHls.PreparePlaylist(legacy, null));
    }

    [Fact]
    public void PreparedPlaylist_StillCountsAsReady()
    {
        var result = LiveTvHls.PreparePlaylist(FfmpegStylePlaylist, "k");
        Assert.Equal(3, HlsPlaylistReadiness.CountSegments(result));
        Assert.True(HlsPlaylistReadiness.HasMinimumSegments(result, 3));
        Assert.False(HlsPlaylistReadiness.HasMinimumSegments(result));
    }

    [Fact]
    public void PlaylistContract_Unchanged()
    {
        Assert.Equal("live.m3u8", LiveTvHls.PlaylistFileName);
        Assert.Equal("application/vnd.apple.mpegurl", LiveTvHls.PlaylistContentType);
        Assert.Equal("video/mp2t", LiveTvHls.SegmentContentType);
        Assert.Equal("/RightBack/LiveTv/hls/wcbs/live.m3u8", LiveTvHls.BuildPlaylistPath("wcbs"));
        Assert.True(LiveTvHls.IsPlaylistFileName("LIVE.M3U8"));
        Assert.False(LiveTvHls.IsPlaylistFileName("master.m3u8"));
        Assert.False(LiveTvHls.IsValidSegmentFileName("master.m3u8"));
    }

    // ---- Settings page audit guards (v1.3.1): the page, the plugin configuration and the API routes must agree. ----

    private static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private static string ReadRepo(string relative) => File.ReadAllText(RepoFile(relative));

    [Fact]
    public void ConfigPage_EveryScriptElementIdExistsInHtml()
    {
        var html = ReadRepo("src/RightBack.Emby/Configuration/configPage.html");
        var js = ReadRepo("src/RightBack.Emby/Configuration/configPage.js");
        var htmlIds = new HashSet<string>(Regex.Matches(html, "\\bid=\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value));
        var jsIds = new HashSet<string>();
        foreach (Match m in Regex.Matches(js, "['\"]#([A-Za-z][\\w-]*)")) jsIds.Add(m.Groups[1].Value);
        foreach (Match m in Regex.Matches(js, "getElementById\\(['\"]([^'\"]+)['\"]\\)")) jsIds.Add(m.Groups[1].Value);
        Assert.NotEmpty(jsIds);
        Assert.Empty(jsIds.Where(id => !htmlIds.Contains(id)));
    }

    [Fact]
    public void ConfigPage_EveryConfigPropertyExistsInPluginConfiguration()
    {
        var cfg = ReadRepo("src/RightBack.Emby/PluginConfiguration.cs");
        var js = ReadRepo("src/RightBack.Emby/Configuration/configPage.js");
        var props = new HashSet<string>(Regex.Matches(cfg, "public\\s+[\\w<>\\[\\],?]+\\s+(\\w+)\\s*\\{\\s*get").Cast<Match>().Select(m => m.Groups[1].Value));
        var used = Regex.Matches(js, "\\bconfig\\.([A-Z]\\w*)").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Contains("LiveTvTimeZoneId", used);
        Assert.Empty(used.Where(p => !props.Contains(p)));
    }

    [Theory]
    [InlineData("RightBack/LiveTv/CablePresets/Apply", "POST")]
    [InlineData("RightBack/LiveTv/CablePresets", "GET")]
    [InlineData("RightBack/LiveTv/Dayparts/ApplyDefaults", "POST")]
    [InlineData("RightBack/LiveTv/Proxy/Catalog", "GET")]
    [InlineData("RightBack/Client/Lineup", "GET")]
    [InlineData("RightBack/Client/TopShelf", "GET")]
    [InlineData("RightBack/Client/Health", "GET")]
    public void ConfigPage_ApiRoutesExistOnTheServer(string route, string verb)
    {
        var js = ReadRepo("src/RightBack.Emby/Configuration/configPage.js");
        Assert.Contains(route, js);
        var api = string.Join("\n", Directory.GetFiles(RepoFile("src/RightBack.Emby/Api"), "*.cs").Select(File.ReadAllText));
        Assert.Contains("[Route(\"/" + route + "\", \"" + verb + "\"", api);
    }

    [Fact]
    public void ConfigPage_DaypartFieldNamesMatchTheDaypartRuleContract()
    {
        var js = ReadRepo("src/RightBack.Emby/Configuration/configPage.js");
        var rule = ReadRepo("src/RightBack.Core/LiveTv/DaypartRule.cs");
        foreach (var field in new[] { "name", "daysOfWeek", "startHour", "endHour", "includeGenres", "contentType", "decade" })
        {
            Assert.Contains("DataMember(Name = \"" + field + "\"", rule);
            Assert.Contains("d." + field, js);
        }
        var channel = ReadRepo("src/RightBack.Core/LiveTv/VirtualChannelDefinition.cs");
        foreach (var field in new[] { "enableBumpers", "enableIdents", "dayparts" })
        {
            Assert.Contains("DataMember(Name = \"" + field + "\"", channel);
        }
    }

    [Fact]
    public void ConfigPage_SavesEditedChannelsJsonBeforeServerSideApply()
    {
        var js = ReadRepo("src/RightBack.Emby/Configuration/configPage.js");
        Assert.Contains("function saveEditedChannelsJson", js);
        var cable = js.Substring(js.IndexOf("function applyCablePresets", StringComparison.Ordinal));
        Assert.True(cable.IndexOf("saveEditedChannelsJson(page)", StringComparison.Ordinal) < cable.IndexOf("CablePresets/Apply", StringComparison.Ordinal));
        var dayparts = js.Substring(js.IndexOf("function addDefaultDayparts", StringComparison.Ordinal));
        Assert.True(dayparts.IndexOf("saveEditedChannelsJson(page)", StringComparison.Ordinal) < dayparts.IndexOf("Dayparts/ApplyDefaults", StringComparison.Ordinal));
    }
}
