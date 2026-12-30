using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Jellyfin;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Tests;

[ColdStallOrder]
public class JellyfinTimeshiftTests
{
    private static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
            {
                dir = dir.Parent;
            }
            return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));

    [Fact]
    public void DefaultConfig_KeepsTimeshiftOff_AndShortLivePlaylist()
    {
        var config = new PluginConfiguration();
        Assert.False(config.EnableLiveTvTimeshift);
        Assert.Equal(30, config.LiveTvTimeshiftWindowMinutes);
        Assert.Equal(512, config.LiveTvTimeshiftMaxDiskMb);

        var settings = config.GetLiveTvTimeshiftSettings();
        Assert.False(settings.Enabled);
        Assert.Equal(LiveTvFfmpegArgs.DefaultHlsListSize, LiveTvTimeshift.PlaylistListSize(settings));
        Assert.Equal(TimeSpan.FromSeconds(30), LiveTvTimeshift.IdleTimeout(settings, LiveTvHlsSessionManager.IdleTimeout));

        var session = NewSession(settings);
        Assert.False(session.TimeshiftEnabled);
        Assert.Equal(TimeSpan.FromSeconds(30), session.IdleTimeout);
        var args = session.BuildMuxerArguments();
        Assert.Contains("delete_segments", args);
        Assert.Contains("-hls_list_size " + LiveTvFfmpegArgs.DefaultHlsListSize, args);
        Assert.Contains("omit_endlist", args);
        Assert.DoesNotContain("EXT-X-ENDLIST", args);
        Assert.Equal("#EXTM3U\n", session.ReadServedPlaylist("#EXTM3U\n"));
    }

    [Fact]
    public void OptIn_PassesRetainSegments_AndWindowListSize()
    {
        var config = new PluginConfiguration
        {
            EnableLiveTvTimeshift = true,
            LiveTvTimeshiftWindowMinutes = 30,
            LiveTvTimeshiftMaxDiskMb = 512
        };
        var settings = config.GetLiveTvTimeshiftSettings();
        Assert.True(settings.Enabled);
        Assert.Equal(30, settings.WindowMinutes);
        Assert.Equal(512, settings.MaxDiskMb);
        Assert.Equal(900, LiveTvTimeshift.PlaylistListSize(settings));

        var session = NewSession(settings);
        Assert.True(session.TimeshiftEnabled);
        Assert.Equal(LiveTvTimeshift.TimeshiftIdleTimeout, session.IdleTimeout);
        var args = session.BuildMuxerArguments();
        Assert.DoesNotContain("delete_segments", args);
        Assert.Contains("-hls_list_size 900", args);
        Assert.Contains("independent_segments+omit_endlist+program_date_time", args);
        Assert.DoesNotContain("EXT-X-ENDLIST", args);
    }

    [Fact]
    public void WindowAndDiskCap_AreClampedToEmbyBounds()
    {
        var config = new PluginConfiguration();
        config.LiveTvTimeshiftWindowMinutes = 1;
        Assert.Equal(5, config.LiveTvTimeshiftWindowMinutes);
        config.LiveTvTimeshiftWindowMinutes = 999;
        Assert.Equal(120, config.LiveTvTimeshiftWindowMinutes);
        config.LiveTvTimeshiftMaxDiskMb = 1;
        Assert.Equal(32, config.LiveTvTimeshiftMaxDiskMb);
        config.LiveTvTimeshiftMaxDiskMb = 9000;
        Assert.Equal(4096, config.LiveTvTimeshiftMaxDiskMb);

        config.EnableLiveTvTimeshift = true;
        config.LiveTvTimeshiftWindowMinutes = 3;
        var settings = config.GetLiveTvTimeshiftSettings();
        Assert.Equal(5, settings.WindowMinutes);
        Assert.Equal(LiveTvTimeshift.WindowSegmentCount(5), LiveTvTimeshift.PlaylistListSize(settings));
    }

    [Fact]
    public void OnDemandSessions_IgnoreTimeshift_EvenWhenLiveTvRewindIsOn()
    {
        var config = new PluginConfiguration { EnableLiveTvTimeshift = true, EnableOnDemandBroadcast = true };
        Assert.True(config.GetLiveTvTimeshiftSettings().Enabled);

        var onDemand = OnDemandBroadcast.TimeshiftSettings();
        Assert.False(onDemand.Enabled);
        Assert.Equal(LiveTvFfmpegArgs.DefaultHlsListSize, LiveTvTimeshift.PlaylistListSize(onDemand));
        Assert.Equal(TimeSpan.FromSeconds(30), OnDemandBroadcast.SessionIdleTimeout());
        Assert.NotEqual(LiveTvTimeshift.TimeshiftIdleTimeout, OnDemandBroadcast.SessionIdleTimeout());

        var session = NewSession(onDemand);
        Assert.False(session.TimeshiftEnabled);
        var args = session.BuildMuxerArguments();
        Assert.Contains("delete_segments", args);
        Assert.Contains("-hls_list_size " + LiveTvFfmpegArgs.DefaultHlsListSize, args);
        Assert.Contains("omit_endlist", args);

        var running = OnDemandBroadcast.PrepareHlsPlaylist("#EXTM3U\n#EXTINF:2.000,\nseg_00000.ts\n", false);
        Assert.False(OnDemandBroadcast.PlaylistHasEndList(running));
        var ended = OnDemandBroadcast.PrepareHlsPlaylist("#EXTM3U\n#EXTINF:2.000,\nseg_00000.ts\n", true);
        Assert.True(OnDemandBroadcast.PlaylistHasEndList(ended));

        var manager = Read("src", "RightBack.Jellyfin", "LiveTv", "OnDemandSessionManager.cs");
        Assert.Contains("OnDemandBroadcast.TimeshiftSettings()", manager);
        Assert.DoesNotContain("GetLiveTvTimeshiftSettings()", manager);
        Assert.Contains("Timeshift is never applied.", manager);
    }

    [Fact]
    public void CapabilitiesAndSettingsPage_MatchTheOptInTimeshiftContract()
    {
        var off = new PluginConfiguration().GetLiveTvTimeshiftSettings();
        var offCaps = CapabilitiesBuilder.Build("2.0.0.0", false, 0, null, off.Enabled, off.WindowMinutes, false, false);
        Assert.False(offCaps.Features.LiveTvTimeshift);
        Assert.Equal(0, offCaps.Features.LiveTvTimeshiftWindowMinutes);

        var onConfig = new PluginConfiguration { EnableLiveTvTimeshift = true, LiveTvTimeshiftWindowMinutes = 45 };
        var on = onConfig.GetLiveTvTimeshiftSettings();
        var onCaps = CapabilitiesBuilder.Build("2.0.0.0", false, 0, null, on.Enabled, on.WindowMinutes, false, false);
        Assert.True(onCaps.Features.LiveTvTimeshift);
        Assert.Equal(45, onCaps.Features.LiveTvTimeshiftWindowMinutes);

        var html = Read("src", "RightBack.Jellyfin", "Configuration", "configPage.html");
        var js = Read("src", "RightBack.Jellyfin", "Configuration", "configPage.js");
        var cfg = Read("src", "RightBack.Jellyfin", "PluginConfiguration.cs");
        var caps = Read("src", "RightBack.Jellyfin", "Api", "CapabilitiesService.cs");
        var hls = Read("src", "RightBack.Jellyfin", "Api", "LiveTvHlsService.cs");
        Assert.Contains("id=\"chkEnableLiveTvTimeshift\"", html);
        Assert.Contains("id=\"txtLiveTvTimeshiftWindowMinutes\"", html);
        Assert.Contains("id=\"txtLiveTvTimeshiftMaxDiskMb\"", html);
        Assert.Contains("config.EnableLiveTvTimeshift", js);
        Assert.Contains("config.LiveTvTimeshiftWindowMinutes", js);
        Assert.Contains("config.LiveTvTimeshiftMaxDiskMb", js);
        Assert.Contains("public bool EnableLiveTvTimeshift { get; set; } = false;", cfg);
        Assert.Contains("GetLiveTvTimeshiftSettings()", caps);
        Assert.Contains("GetLiveTvTimeshiftSettings()", hls);
        Assert.Contains("ReadServedPlaylist", hls);
        Assert.Contains("Commercial skip = None", html);
    }

    private static LiveTvHlsSession NewSession(LiveTvTimeshiftSettings timeshift)
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-jf-timeshift-test-" + Guid.NewGuid().ToString("N"));
        return new LiveTvHlsSession("test-channel", dir, "ffmpeg", null, 0, false, null, null, timeshift: timeshift);
    }
}
