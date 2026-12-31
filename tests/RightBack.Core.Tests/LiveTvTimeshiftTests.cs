using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class LiveTvTimeshiftTests
{
    [Fact]
    public void Defaults_AreOff_WithClampedWindowAndDiskCap()
    {
        var settings = LiveTvTimeshift.Resolve(false, 30, 512);
        Assert.False(settings.Enabled);
        Assert.Equal(30, settings.WindowMinutes);
        Assert.Equal(512, settings.MaxDiskMb);
        Assert.Equal(5, LiveTvTimeshift.ClampWindowMinutes(1));
        Assert.Equal(120, LiveTvTimeshift.ClampWindowMinutes(999));
        Assert.Equal(32, LiveTvTimeshift.ClampMaxDiskMb(1));
        Assert.Equal(4096, LiveTvTimeshift.ClampMaxDiskMb(9000));
        Assert.Equal(LiveTvFfmpegArgs.DefaultHlsListSize, LiveTvTimeshift.PlaylistListSize(settings));
        Assert.Equal(TimeSpan.FromSeconds(30), LiveTvTimeshift.IdleTimeout(settings, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void EnabledSettings_UseWindowListSize_AndLongerIdleTimeout()
    {
        var settings = LiveTvTimeshift.Resolve(true, 30, 512);
        Assert.True(settings.Enabled);
        Assert.Equal(900, LiveTvTimeshift.WindowSegmentCount(30));
        Assert.Equal(900, LiveTvTimeshift.PlaylistListSize(settings));
        Assert.Equal(LiveTvTimeshift.TimeshiftIdleTimeout, LiveTvTimeshift.IdleTimeout(settings, TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Disabled_KeepsOnlyTheLiveList_AndLeavesTheFfmpegPlaylistAlone()
    {
        var segments = MakeSegments(20, 1000);
        var retained = LiveTvTimeshift.SelectRetained(segments, LiveTvTimeshiftSettings.Disabled());
        Assert.Equal(LiveTvFfmpegArgs.DefaultHlsListSize, retained.Count);
        Assert.Equal(12, retained[0].Number);
        Assert.Equal(19, retained[retained.Count - 1].Number);

        const string ffmpeg = "#EXTM3U\n#EXTINF:2.000,\nseg_00019.ts\n";
        Assert.Equal(ffmpeg, LiveTvTimeshift.RewritePlaylist(ffmpeg, retained, LiveTvTimeshiftSettings.Disabled()));
    }

    [Fact]
    public void WindowPruning_KeepsNewestSegmentsInsideTheConfiguredMinutes()
    {
        var settings = LiveTvTimeshift.Resolve(true, 5, 4096);
        int window = LiveTvTimeshift.WindowSegmentCount(5);
        Assert.Equal(150, window);
        var segments = MakeSegments(200, 1000);
        var retained = LiveTvTimeshift.SelectRetained(segments, settings);
        Assert.Equal(window, retained.Count);
        Assert.Equal(50, retained[0].Number);
        Assert.Equal(199, retained[retained.Count - 1].Number);
        var delete = LiveTvTimeshift.FilesToDelete(segments, retained);
        Assert.Equal(50, delete.Count);
        Assert.Contains("seg_00000.ts", delete);
        Assert.DoesNotContain("seg_00199.ts", delete);
    }

    [Fact]
    public void DiskCap_DropsOldestSegments_ButKeepsTheLiveList()
    {
        var settings = LiveTvTimeshift.Resolve(true, 30, 32);
        long cap = LiveTvTimeshift.MaxDiskBytes(32);
        // 40 segments of 2 MB = 80 MB, over the 32 MB cap.
        var segments = MakeSegments(40, 2 * 1024 * 1024);
        var retained = LiveTvTimeshift.SelectRetained(segments, settings);
        Assert.True(retained.Count >= LiveTvFfmpegArgs.DefaultHlsListSize);
        Assert.True(retained.Sum(s => s.SizeBytes) <= cap || retained.Count == LiveTvFfmpegArgs.DefaultHlsListSize);
        Assert.Equal(39, retained[retained.Count - 1].Number);
        Assert.True(retained[0].Number > 0);
        Assert.DoesNotContain(retained, s => s.Number == 0);
    }

    [Fact]
    public void Playlist_IsSeekableSlidingWindow_WithoutEndList_AndStartsNearLive()
    {
        var settings = LiveTvTimeshift.Resolve(true, 5, 512);
        var retained = LiveTvTimeshift.SelectRetained(MakeSegments(20, 1000, withPdt: true), settings);
        var playlist = LiveTvTimeshift.BuildPlaylist(retained);
        Assert.StartsWith("#EXTM3U\n", playlist);
        Assert.Contains("#EXT-X-MEDIA-SEQUENCE:0\n", playlist);
        Assert.Contains("#EXT-X-INDEPENDENT-SEGMENTS\n", playlist);
        Assert.Contains("#EXT-X-START:TIME-OFFSET=-6.000,PRECISE=NO\n", playlist);
        Assert.DoesNotContain("#EXT-X-ENDLIST", playlist);
        Assert.DoesNotContain("#EXT-X-PLAYLIST-TYPE:EVENT", playlist);
        Assert.Equal(20, HlsPlaylistReadiness.CountSegments(playlist));
        Assert.Contains("seg_00000.ts\n", playlist);
        Assert.Contains("seg_00019.ts\n", playlist);
        Assert.Contains("#EXT-X-PROGRAM-DATE-TIME:2026-12-24T03:00:00.000Z\n", playlist);
        Assert.EndsWith("seg_00019.ts", playlist.TrimEnd());
    }

    [Fact]
    public void ShortPlaylist_OmitsStartHint_SoColdStartStaysUnchanged()
    {
        var playlist = LiveTvTimeshift.BuildPlaylist(MakeSegments(3, 1000));
        Assert.DoesNotContain("#EXT-X-START:", playlist);
        Assert.Equal(3, HlsPlaylistReadiness.CountSegments(playlist));
        Assert.True(HlsPlaylistReadiness.HasMinimumSegments(playlist, 3));
        Assert.False(HlsPlaylistReadiness.HasMinimumSegments(playlist));
    }

    [Fact]
    public void ParsePlaylist_ReadsDurationsDatesAndSegmentNumbers()
    {
        const string text =
            "#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:14\n" +
            "#EXTINF:2.002000,\n#EXT-X-PROGRAM-DATE-TIME:2026-12-24T03:00:00.000Z\nseg_00014.ts\n" +
            "#EXT-X-DISCONTINUITY\n#EXTINF:1.500,\nseg_00015.ts?api_key=abc\n";
        var parsed = LiveTvTimeshift.ParsePlaylistSegments(text);
        Assert.Equal(2, parsed.Count);
        Assert.Equal(14, parsed[0].Number);
        Assert.Equal(2.002, parsed[0].DurationSeconds, 3);
        Assert.Equal("2026-12-24T03:00:00.000Z", parsed[0].ProgramDateTime);
        Assert.Equal(15, parsed[1].Number);
        Assert.True(parsed[1].DiscontinuityBefore);
        Assert.Equal("seg_00015.ts", parsed[1].FileName);
    }

    [Fact]
    public void MuxerArguments_DropDeleteSegments_WhenTimeshiftRetainsFiles()
    {
        var live = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/x/live.m3u8", "/tmp/x/seg_%05d.ts");
        Assert.Contains("delete_segments", live);
        Assert.Contains("-hls_list_size 8", live);

        var rewind = LiveTvFfmpegArgs.BuildHlsMuxerArguments("/tmp/x/live.m3u8", "/tmp/x/seg_%05d.ts", 2, 900, 0, false, true);
        Assert.DoesNotContain("delete_segments", rewind);
        Assert.Contains("independent_segments+omit_endlist+program_date_time", rewind);
        Assert.Contains("-hls_list_size 900", rewind);
    }

    [Fact]
    public void ApplyAndBuildPlaylist_PrunesDisk_AndTeardownDeletesEveryFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-timeshift-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var playlist = new System.Text.StringBuilder("#EXTM3U\n");
            for (int i = 0; i < 20; i++)
            {
                var name = LiveTvTimeshift.SegmentFileName(i);
                File.WriteAllBytes(Path.Combine(dir, name), new byte[1024]);
                playlist.Append("#EXTINF:2.000,\n").Append(name).Append('\n');
            }
            File.WriteAllText(Path.Combine(dir, LiveTvHls.PlaylistFileName), playlist.ToString());

            var disabled = LiveTvTimeshift.ApplyAndBuildPlaylist(dir, playlist.ToString(), LiveTvTimeshiftSettings.Disabled());
            Assert.Equal(playlist.ToString(), disabled);
            Assert.Equal(20, Directory.GetFiles(dir, "seg_*.ts").Length);

            var enabled = LiveTvTimeshift.Resolve(true, 5, 32);
            // 5 minutes keeps 150 published segments. File 160 is still being written and is not in the playlist yet.
            for (int i = 20; i < 161; i++)
            {
                var name = LiveTvTimeshift.SegmentFileName(i);
                File.WriteAllBytes(Path.Combine(dir, name), new byte[256 * 1024]);
                if (i < 160)
                {
                    playlist.Append("#EXTINF:2.000,\n").Append(name).Append('\n');
                }
            }
            var served = LiveTvTimeshift.ApplyAndBuildPlaylist(dir, playlist.ToString(), enabled);
            var left = Directory.GetFiles(dir, "seg_*.ts");
            Assert.True(left.Length <= LiveTvTimeshift.WindowSegmentCount(5) + 1);
            Assert.True(left.Length >= LiveTvFfmpegArgs.DefaultHlsListSize);
            Assert.Contains("seg_00159.ts", served);
            Assert.DoesNotContain("seg_00160.ts", served);
            Assert.True(File.Exists(Path.Combine(dir, "seg_00160.ts")));
            Assert.DoesNotContain("#EXT-X-ENDLIST", served);
            Assert.DoesNotContain("seg_00000.ts", served);

            Assert.True(LiveTvTimeshift.DeleteWorkDirectory(dir));
            Assert.False(Directory.Exists(dir));
            Assert.True(LiveTvTimeshift.DirectoryHasNoSegmentFiles(dir));
        }
        finally
        {
            LiveTvTimeshift.DeleteWorkDirectory(dir);
        }
    }

    [Fact]
    public void PublishedOnDisk_OmitsTheSegmentFfmpegHasNotListedYet()
    {
        var onDisk = MakeSegments(4, 1000);
        var published = LiveTvTimeshift.PublishedOnDisk(onDisk, 2);
        Assert.Equal(new[] { 0, 1, 2 }, published.Select(s => s.Number).ToArray());
        var retained = LiveTvTimeshift.SelectRetained(published, LiveTvTimeshift.Resolve(true, 5, 512));
        var playlist = LiveTvTimeshift.BuildPlaylist(retained);
        Assert.Equal(3, HlsPlaylistReadiness.CountSegments(playlist));
        Assert.DoesNotContain("seg_00003.ts", playlist);
        var delete = LiveTvTimeshift.FilesToDelete(onDisk, retained, 2);
        Assert.DoesNotContain("seg_00003.ts", delete);
    }

    [Fact]
    public void RestartDiscontinuity_StaysOnTheRestartSegmentAfterTheWindowSlides()
    {
        var segments = MakeSegments(12, 1000);
        var first = LiveTvTimeshift.BuildPlaylist(segments.GetRange(2, 10), true, 2);
        Assert.Contains("#EXT-X-MEDIA-SEQUENCE:2\n", first);
        Assert.Contains("#EXT-X-DISCONTINUITY\n#EXTINF:2.000,\nseg_00002.ts\n", first);

        var slid = LiveTvTimeshift.BuildPlaylist(segments.GetRange(4, 8), true, 2);
        Assert.Contains("#EXT-X-MEDIA-SEQUENCE:4\n", slid);
        Assert.DoesNotContain("#EXT-X-DISCONTINUITY\n#EXTINF:2.000,\nseg_00004.ts\n", slid);
        Assert.DoesNotContain("#EXT-X-DISCONTINUITY", slid);

        segments[2].DiscontinuityBefore = true;
        var rewind = LiveTvTimeshift.BuildPlaylist(segments.GetRange(2, 10), true, 2);
        var discontinuityAt = rewind.IndexOf("#EXT-X-DISCONTINUITY\n", StringComparison.Ordinal);
        var restartAt = rewind.IndexOf("seg_00002.ts", StringComparison.Ordinal);
        var laterAt = rewind.IndexOf("seg_00003.ts", StringComparison.Ordinal);
        Assert.True(discontinuityAt >= 0 && discontinuityAt < restartAt && restartAt < laterAt);
        Assert.Equal(discontinuityAt, rewind.LastIndexOf("#EXT-X-DISCONTINUITY\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Capabilities_ReportTimeshiftSupportAndWindow()
    {
        var off = CapabilitiesBuilder.Build("1.12.0.0", false, 0);
        Assert.False(off.Features.LiveTvTimeshift);
        Assert.Equal(0, off.Features.LiveTvTimeshiftWindowMinutes);

        var on = CapabilitiesBuilder.Build("1.12.0.0", false, 0, null, true, 45);
        Assert.True(on.Features.LiveTvTimeshift);
        Assert.Equal(45, on.Features.LiveTvTimeshiftWindowMinutes);

        var clamped = CapabilitiesBuilder.Build("1.12.0.0", false, 0, null, true, 3);
        Assert.Equal(5, clamped.Features.LiveTvTimeshiftWindowMinutes);
    }

    [Fact]
    public void SettingsPage_ExposesTimeshiftControls()
    {
        var html = ReadRepoFile("src/RightBack.Emby/Configuration/configPage.html");
        var js = ReadRepoFile("src/RightBack.Emby/Configuration/configPage.js");
        var cfg = ReadRepoFile("src/RightBack.Emby/PluginConfiguration.cs");
        Assert.Contains("id=\"chkEnableLiveTvTimeshift\"", html);
        Assert.Contains("id=\"txtLiveTvTimeshiftWindowMinutes\"", html);
        Assert.Contains("id=\"txtLiveTvTimeshiftMaxDiskMb\"", html);
        Assert.Contains("config.EnableLiveTvTimeshift", js);
        Assert.Contains("config.LiveTvTimeshiftWindowMinutes", js);
        Assert.Contains("config.LiveTvTimeshiftMaxDiskMb", js);
        Assert.Contains("public bool EnableLiveTvTimeshift { get; set; } = false;", cfg);
        Assert.Contains("LiveTvTimeshiftWindowMinutes", cfg);
        Assert.Contains("LiveTvTimeshiftMaxDiskMb", cfg);
    }

    private static List<HlsTimeshiftSegment> MakeSegments(int count, long sizeBytes, bool withPdt = false)
    {
        var list = new List<HlsTimeshiftSegment>(count);
        var start = new DateTime(2026, 12, 24, 3, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < count; i++)
        {
            list.Add(new HlsTimeshiftSegment
            {
                Number = i,
                FileName = LiveTvTimeshift.SegmentFileName(i),
                DurationSeconds = 2,
                SizeBytes = sizeBytes,
                ProgramDateTime = withPdt ? start.AddSeconds(i * 2).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'") : null
            });
        }
        return list;
    }

    private static string ReadRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, relative.Replace('/', Path.DirectorySeparatorChar)));
    }
}
