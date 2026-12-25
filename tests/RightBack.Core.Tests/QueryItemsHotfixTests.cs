using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using RightBack.Core.Onboarding;

namespace RightBack.Core.Tests;

public class QueryItemsHotfixTests
{
    [Fact]
    public void EmbySeriesQuery_EmptyMediaTypes_DoesNotThrowRecursiveTaggedItems()
    {
        var query = new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = new[] { "Series" },
            IsVirtualItem = false,
            MediaTypes = Array.Empty<string>()
        };

        Assert.NotNull(query.MediaTypes);
        Assert.Empty(query.MediaTypes);
        _ = query.RecursiveTaggedItems;
    }

    [Fact]
    public void EmbyEpisodeQuery_VideoMediaTypes_DoesNotThrowRecursiveTaggedItems()
    {
        var query = new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = new[] { "Episode" },
            IsVirtualItem = false,
            MediaTypes = new[] { MediaType.Video }
        };

        Assert.NotNull(query.MediaTypes);
        _ = query.RecursiveTaggedItems;
    }

    [Fact]
    public void EmbySeriesQuery_NullMediaTypes_ThrowsInRecursiveTaggedItems()
    {
        var query = new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = new[] { "Series" },
            IsVirtualItem = false,
            MediaTypes = null!
        };

        Assert.Throws<NullReferenceException>(() => query.RecursiveTaggedItems);
    }

    [Fact]
    public void Hosts_KeepSafeLibraryQueryShape_AndLogFailedItemTypes()
    {
        var root = FindRoot();
        var emby = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "LiveTv", "LiveTvScheduleSource.cs"));
        var jellyfin = File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "LiveTv", "LiveTvScheduleSource.cs"));

        Assert.DoesNotContain("MediaTypes = type == \"Series\" ? null", emby);
        Assert.DoesNotContain("MediaTypes = videoOnly ? new[] { global::Jellyfin.Data.Enums.MediaType.Video } : null", jellyfin);
        Assert.DoesNotContain("DtoOptions = new DtoOptions", emby);
        Assert.DoesNotContain("DtoOptions = new DtoOptions", jellyfin);
        Assert.Contains("MediaTypes = type == \"Series\" ? new string[0] : new[] { MediaType.Video }", emby);
        Assert.Contains("MediaTypes = videoOnly ? new[] { MediaType.Video } : new MediaType[0]", jellyfin);
        Assert.Contains("Library query failed for ", emby);
        Assert.Contains("Library query failed for ", jellyfin);
        Assert.Contains("Library snapshot hydrate failed query_ms=", emby);
        Assert.Contains("Library snapshot hydrate failed query_ms=", jellyfin);
        Assert.Contains("query_ms=", emby);
        Assert.Contains("copy_ms=", emby);
        Assert.Contains("collections_ms=", emby);
        Assert.Contains("total_ms=", emby);
        Assert.Contains("LibrarySnapshotCache<LibrarySnapshot>", emby);
        Assert.Contains("LibrarySnapshotCache<LibrarySnapshot>", jellyfin);
        var embyChannels = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "LiveTvService.cs"));
        var jellyfinChannels = File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "Api", "LiveTvService.cs"));
        Assert.Contains("TryNowSchedules(TimeSpan.FromSeconds(2))", embyChannels);
        Assert.Contains("TryNowSchedules(TimeSpan.FromSeconds(2))", jellyfinChannels);
        Assert.Contains("scheduleSource.NowSchedules(out nowStatus)", File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs")));
        Assert.Contains("scheduleSource.NowSchedules(out nowStatus)", File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "Api", "CombinedLiveTvService.cs")));
    }

    [Fact]
    public void HolidayPreview_SurfacesLibraryLoadFailures()
    {
        var failed = HolidayPresetSetupPlanner.LibraryLoadFailed("Holiday preset preview could not load the library.");
        Assert.Equal("Holiday preset preview could not load the library.", failed.Error);
        Assert.Contains(failed.Error, failed.Notes);
        Assert.Equal("None", failed.CommercialSkip);
        Assert.Empty(failed.Assignments);

        var ok = HolidayPresetSetupPlanner.Preview(new HolidayPresetSetupRequest
        {
            StartingChannelNumber = 124,
            LibraryItems = new List<RightBack.Core.LiveTv.LiveTvContentItem>()
        });
        Assert.Null(ok.Error);
        Assert.Equal(124, ok.StartingChannelNumber);

        var root = FindRoot();
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var preview = File.ReadAllText(Path.Combine(root, "src", host, "Api", "HolidayPresetService.cs"));
            var wizard = File.ReadAllText(Path.Combine(root, "src", host, "Api", "SetupWizardService.cs"));
            Assert.Contains("Holiday preset preview could not load the library.", preview);
            Assert.Contains("Holiday library load failed", preview);
            Assert.Contains("Holiday library load failed", wizard);
            Assert.DoesNotContain("return new List<LiveTvContentItem>();", preview);
            Assert.DoesNotContain("return new List<LiveTvContentItem>();", wizard);
            Assert.Contains("500", preview);
        }
    }

    [Fact]
    public void ClientTopShelf_StillPublishesPlaybackSegmentKind()
    {
        var root = FindRoot();
        var emby = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));
        var jellyfin = File.ReadAllText(Path.Combine(root, "src", "RightBack.Jellyfin", "Api", "CombinedLiveTvService.cs"));
        var smoke = File.ReadAllText(Path.Combine(root, "scripts", "live-emby-smoke.py"));

        Assert.Contains("item.PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName;", emby);
        Assert.Contains("item.PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName;", jellyfin);
        Assert.Contains("dto.PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName;", emby);
        Assert.Contains("dto.PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName;", jellyfin);
        Assert.Contains("\"PlaybackSegmentKind\"", smoke);
        Assert.Contains("TopShelf missing live-state fields", smoke);
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
