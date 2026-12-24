using RightBack.Core.Abstractions;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class OnDemandBroadcastTests
{
    [Fact]
    public void DefaultFlag_IsOff_AndCreateIsGated()
    {
        Assert.False(OnDemandBroadcast.DefaultEnabled);
        Assert.False(new OnDemandBroadcastOptions().IncludeClosingBumper);
        Assert.Equal(404, OnDemandBroadcast.CreateStatus(false, true));
        Assert.Equal(404, OnDemandBroadcast.CreateStatus(false, false));
        Assert.Equal(200, OnDemandBroadcast.CreateStatus(true, true));
        Assert.Contains("EnableOnDemandBroadcast { get; set; } = false;", Read("src", "RightBack.Emby", "PluginConfiguration.cs"));
        Assert.Contains("EnableOnDemandBroadcast { get; set; } = false;", Read("src", "RightBack.Jellyfin", "PluginConfiguration.cs"));
        Assert.Contains("EnableOnDemandClosingBumper { get; set; } = false;", Read("src", "RightBack.Emby", "PluginConfiguration.cs"));
        Assert.Contains("EnableOnDemandClosingBumper { get; set; } = false;", Read("src", "RightBack.Jellyfin", "PluginConfiguration.cs"));
        Assert.Contains("id=\"chkEnableOnDemandBroadcast\"", Read("src", "RightBack.Emby", "Configuration", "configPage.html"));
        Assert.Contains("id=\"chkEnableOnDemandBroadcast\"", Read("src", "RightBack.Jellyfin", "Configuration", "configPage.html"));
        Assert.Equal("On-demand broadcast is disabled.", OnDemandBroadcast.DisabledError);
        Assert.Contains("OnDemandBroadcast.DisabledError", Read("src", "RightBack.Emby", "Api", "OnDemandBroadcastService.cs"));
        Assert.Contains("OnDemandBroadcast.DisabledError", Read("src", "RightBack.Jellyfin", "Api", "OnDemandBroadcastService.cs"));
        Assert.Contains("EnableOnDemandBroadcast", Read("src", "RightBack.Emby", "Api", "OnDemandBroadcastService.cs"));
        Assert.Contains("EnableOnDemandBroadcast", Read("src", "RightBack.Jellyfin", "Api", "OnDemandBroadcastService.cs"));
    }

    [Fact]
    public void ScannedBreaks_BuildFiniteContentFillerContentQueue()
    {
        var item = Episode("ep1", 1320, 400, 800);
        var plan = OnDemandBroadcastPlanner.Build(item, Index(), Options());

        Assert.Equal(0, plan.SeekSeconds);
        Assert.True(plan.Queue.Count >= 5);
        Assert.Equal(SegmentKind.Content, plan.Queue[0].Kind);
        Assert.Equal(SegmentKind.Content, plan.Queue[plan.Queue.Count - 1].Kind);
        Assert.Equal(2, OnDemandBroadcastPlanner.CountBreaks(plan));
        Assert.Contains(plan.Queue, s => s.Kind == SegmentKind.Filler);
        Assert.Equal(plan.Queue[0], plan.CurrentSegment);
        AssertContentFillerContent(plan);
        AssertNoWrap(plan, item);
    }

    [Fact]
    public void UnscannedEpisode_UsesMidRollFallback()
    {
        var item = Episode("ep2", 1500);
        var plan = OnDemandBroadcastPlanner.Build(item, Index(), Options());

        Assert.True(plan.CurrentProgram.UsedFallbackBreaks);
        Assert.True(OnDemandBroadcastPlanner.CountBreaks(plan) >= 1);
        Assert.Contains(plan.Queue, s => s.Kind == SegmentKind.Filler);
        Assert.Equal(SegmentKind.Content, plan.Queue[plan.Queue.Count - 1].Kind);
        AssertNoWrap(plan, item);
    }

    [Fact]
    public void ClosingBumper_IsOffByDefault_AndLastSliceIsContent()
    {
        var item = Episode("ep3", 1320, 600);
        var options = Options();
        Assert.False(options.IncludeClosingBumper);
        var plan = OnDemandBroadcastPlanner.Build(item, IndexWithIdent(), options);
        Assert.Equal(SegmentKind.Content, plan.Queue[plan.Queue.Count - 1].Kind);
        Assert.DoesNotContain(plan.Queue, s => s.Role == FillerKind.Ident);

        options.IncludeClosingBumper = true;
        var withBumper = OnDemandBroadcastPlanner.Build(item, IndexWithIdent(), options);
        Assert.Equal(SegmentKind.Filler, withBumper.Queue[withBumper.Queue.Count - 1].Kind);
        Assert.Equal(FillerKind.Ident, withBumper.Queue[withBumper.Queue.Count - 1].Role);
    }

    [Fact]
    public void MovieWithoutMarks_UsesNineHundredSecondGrid()
    {
        var movie = new LiveTvContentItem
        {
            ItemId = "m1",
            Title = "Movie",
            MediaPath = "/m/m1.mkv",
            DurationSeconds = 3600,
            IsMovie = true
        };
        var plan = OnDemandBroadcastPlanner.Build(movie, Index(), Options());
        Assert.True(OnDemandBroadcastPlanner.CountBreaks(plan) >= 2);
        AssertNoWrap(plan, movie);
    }

    [Fact]
    public void UniformFiveMinuteChapters_AreIgnored()
    {
        var chapters = new List<ChapterEntry>();
        for (int i = 0; i < 8; i++)
        {
            chapters.Add(new ChapterEntry(i * 300L * ChapterEntry.TicksPerSecond, "Chapter " + (i + 1)));
        }
        var marks = OnDemandBroadcastPlanner.BreakSecondsFromChapters(chapters, "WBRB Break");
        Assert.Empty(marks);

        var item = Episode("ep4", 2400);
        var plan = OnDemandBroadcastPlanner.Build(item, chapters, Index(), Options());
        Assert.True(plan.CurrentProgram.UsedFallbackBreaks);
    }

    [Fact]
    public void BreakSeconds_ClampToFifteenThroughThreeHundred()
    {
        Assert.Equal(15, OnDemandBroadcast.ClampBreakSeconds(1));
        Assert.Equal(300, OnDemandBroadcast.ClampBreakSeconds(900));
        Assert.Equal(90, OnDemandBroadcast.ResolveBreakSeconds(null, 90));
        Assert.Equal(15, OnDemandBroadcast.ResolveBreakSeconds(3, 90));
    }

    [Fact]
    public void FillerSlices_DoNotInheritShowSubtitleMaps()
    {
        var options = new LiveTvTrackOptions
        {
            PreferredAudioLanguage = "eng",
            PreferredSubtitleLanguage = "eng",
            EnableClosedCaptions608 = true
        };
        Assert.Equal("-map 0:a:0?", ClosedCaptionArgs.BuildAudioMapArguments(options, SegmentKind.Filler));
        Assert.Equal(string.Empty, ClosedCaptionArgs.BuildSubtitleMapArguments(options, SegmentKind.Filler, 0));
        Assert.Contains("language:eng", ClosedCaptionArgs.BuildAudioMapArguments(options, SegmentKind.Content));
    }

    [Fact]
    public void OneItemM3u_IsInfinite_AndIgnoresTimeshift()
    {
        Assert.True(OnDemandBroadcast.IsInfiniteStream);
        Assert.True(OnDemandBroadcast.PauseAllowed);
        Assert.True(OnDemandBroadcast.IgnoreTimeshiftRequest("1"));
        Assert.False(OnDemandBroadcast.TimeshiftSettings().Enabled);
        Assert.Equal(TimeSpan.FromSeconds(30), OnDemandBroadcast.SessionIdleTimeout());
        Assert.NotEqual(LiveTvTimeshift.TimeshiftIdleTimeout, OnDemandBroadcast.SessionIdleTimeout());

        var m3u = OnDemandBroadcast.BuildOneItemM3u("Pilot", "http://host/RightBack/OnDemand/abc/stream", "timeshift=1");
        Assert.StartsWith("#EXTM3U", m3u);
        Assert.Contains("#EXTINF:-1", m3u);
        Assert.Contains("/RightBack/OnDemand/abc/stream", m3u);
        Assert.Equal(1, m3u.Split('\n').Count(l => l.StartsWith("http", StringComparison.Ordinal)));
        Assert.DoesNotContain("timeshift", m3u, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HlsPlaylist_NeverEvent_OmitsEndListWhileRunning_WritesEndListAtEnd()
    {
        const string live = "#EXTM3U\n#EXT-X-PLAYLIST-TYPE:EVENT\n#EXTINF:2.000,\nseg_00000.ts\n#EXT-X-ENDLIST\n";
        var running = OnDemandBroadcast.PrepareHlsPlaylist(live, false);
        Assert.False(OnDemandBroadcast.PlaylistHasEventType(running));
        Assert.False(OnDemandBroadcast.PlaylistHasEndList(running));
        Assert.DoesNotContain("PLAYLIST-TYPE", running, StringComparison.OrdinalIgnoreCase);

        var ended = OnDemandBroadcast.PrepareHlsPlaylist("#EXTM3U\n#EXTINF:2.000,\nseg_00000.ts\n", true);
        Assert.False(OnDemandBroadcast.PlaylistHasEventType(ended));
        Assert.True(OnDemandBroadcast.PlaylistHasEndList(ended));
        Assert.EndsWith("#EXT-X-ENDLIST\n", ended);
        Assert.DoesNotContain("EVENT", ended, StringComparison.Ordinal);
    }

    [Fact]
    public void StreamCap_SessionCreateTakesASharedSlot()
    {
        var limiter = new StreamSlotLimiter();
        Assert.True(limiter.TryAcquire(2, out var first));
        Assert.True(limiter.TryAcquire(2, out var second));
        Assert.False(limiter.TryAcquire(2, out _));
        Assert.Equal(2, limiter.Active);
        Assert.Equal(503, OnDemandBroadcast.CreateStatus(true, false));
        first();
        Assert.True(limiter.TryAcquire(2, out var third));
        second();
        third();
        Assert.Equal(0, limiter.Active);

        Assert.Contains("LiveTvStreamLimiter.TryAcquire", Read("src", "RightBack.Emby", "LiveTv", "OnDemandSessionManager.cs"));
        Assert.Contains("LiveTvStreamLimiter.TryAcquire", Read("src", "RightBack.Jellyfin", "LiveTv", "OnDemandSessionManager.cs"));
        Assert.Contains("OpenMpegTs", Read("src", "RightBack.Emby", "LiveTv", "OnDemandSessionManager.cs"));
        Assert.Contains("OpenMpegTs", Read("src", "RightBack.Jellyfin", "LiveTv", "OnDemandSessionManager.cs"));
        Assert.Contains("LiveTvMaxConcurrentStreams", Read("src", "RightBack.Emby", "Api", "OnDemandBroadcastService.cs"));
        Assert.Contains("LiveTvMaxConcurrentStreams", Read("src", "RightBack.Jellyfin", "Api", "OnDemandBroadcastService.cs"));
    }

    [Fact]
    public void Capabilities_ListsFeatureOnlyWhenEnabled()
    {
        var off = CapabilitiesBuilder.Build("1.0.0.0", false, 0);
        Assert.False(off.Features.OnDemandBroadcast);
        var on = CapabilitiesBuilder.Build("1.0.0.0", false, 0, null, false, 0, false, true);
        Assert.True(on.Features.OnDemandBroadcast);
        Assert.Equal("/RightBack/OnDemand/Sessions", on.Endpoints.OnDemandSessions);
        Assert.Equal("/RightBack/OnDemand/{SessionId}/channels.m3u", on.Endpoints.OnDemandM3u);
    }

    [Fact]
    public void HostSources_DeclareRoutesAuthAndNoCommercialSkipMarkers()
    {
        var emby = Read("src", "RightBack.Emby", "Api", "OnDemandBroadcastService.cs");
        var jelly = Read("src", "RightBack.Jellyfin", "Api", "RightBackController.cs");
        foreach (var route in new[]
        {
            "/RightBack/OnDemand/Sessions",
            "/RightBack/OnDemand/{SessionId}",
            "/RightBack/OnDemand/{SessionId}/stream",
            "/RightBack/OnDemand/{SessionId}/live.m3u8",
            "/RightBack/OnDemand/{SessionId}/channels.m3u",
            "/RightBack/OnDemand/{SessionId}/Stop"
        })
        {
            Assert.Contains(route, emby);
        }
        foreach (var route in new[]
        {
            "/RightBack/OnDemand/Sessions",
            "/RightBack/OnDemand/{sessionId}",
            "/RightBack/OnDemand/{sessionId}/stream",
            "/RightBack/OnDemand/{sessionId}/live.m3u8",
            "/RightBack/OnDemand/{sessionId}/channels.m3u",
            "/RightBack/OnDemand/{sessionId}/Stop"
        })
        {
            Assert.Contains(route, jelly);
        }
        Assert.Contains("[Authenticated]", emby);
        Assert.DoesNotContain("Commercial skip", emby);
        Assert.Contains("PrepareHlsPlaylist", Read("src", "RightBack.Emby", "Api", "OnDemandBroadcastService.cs"));
        Assert.Contains("TimeshiftSettings()", Read("src", "RightBack.Emby", "LiveTv", "OnDemandSessionManager.cs"));
        Assert.Contains("ApiKey", Read("src", "RightBack.Jellyfin", "Api", "HostCall.cs"));
    }

    private static OnDemandBroadcastOptions Options()
    {
        return new OnDemandBroadcastOptions
        {
            Channel = "nbc",
            Decade = 1980,
            BreakSeconds = 60,
            IncludeBumpers = false,
            IncludeClosingBumper = false
        };
    }

    private static LiveTvContentItem Episode(string id, double seconds, params double[] breaks)
    {
        return new LiveTvContentItem
        {
            ItemId = id,
            Title = id,
            MediaPath = "/m/" + id + ".mkv",
            DurationSeconds = seconds,
            IsMovie = false,
            ProductionYear = 1984,
            BreakSeconds = breaks.ToList()
        };
    }

    private static IFillerIndex Index()
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(new[]
        {
            Spot("c1", 30, "nbc", 1980),
            Spot("c2", 30, "nbc", 1980),
            Spot("c3", 30, null, 1980),
            Spot("c4", 30, null, null)
        });
        return idx;
    }

    private static IFillerIndex IndexWithIdent()
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(new[]
        {
            Spot("c1", 30, "nbc", 1980),
            Spot("c2", 30, "nbc", 1980),
            new FillerClip { ItemId = "id1", Name = "Ident", FilePath = "/f/ident.mp4", Type = FillerClipType.StationId, DurationSeconds = 5, Channel = "nbc", Decade = 1980 }
        });
        return idx;
    }

    private static FillerClip Spot(string id, double seconds, string? channel, int? decade)
    {
        return new FillerClip
        {
            ItemId = id,
            Name = "Spot " + id,
            FilePath = "/f/" + id + ".mp4",
            Type = FillerClipType.Commercial,
            DurationSeconds = seconds,
            Channel = channel,
            Decade = decade
        };
    }

    private static void AssertContentFillerContent(LivePlaybackPlan plan)
    {
        bool sawFiller = false;
        bool sawContentAfterFiller = false;
        foreach (var seg in plan.Queue)
        {
            if (seg.Kind == SegmentKind.Filler)
            {
                sawFiller = true;
            }
            else if (sawFiller)
            {
                sawContentAfterFiller = true;
            }
        }
        Assert.True(sawFiller);
        Assert.True(sawContentAfterFiller);
    }

    private static void AssertNoWrap(LivePlaybackPlan plan, LiveTvContentItem item)
    {
        double content = 0;
        foreach (var seg in plan.Queue)
        {
            if (seg.Kind == SegmentKind.Content)
            {
                Assert.Equal(item.ItemId, seg.ItemId);
                content += seg.DurationSeconds;
            }
        }
        Assert.InRange(content, item.DurationSeconds - 0.2, item.DurationSeconds + 0.2);
        Assert.Equal(item.ItemId, plan.CurrentProgram.ProgramItemId);
    }

    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName }.Concat(parts).ToArray()));
    }
}
