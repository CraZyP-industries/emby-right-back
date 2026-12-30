using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;

namespace RightBack.Jellyfin.Tests;

[ColdStallOrder]
public class QueryItemsHotfixTests
{
    [Fact]
    public void JellyfinInternalItemsQuery_DefaultMediaTypes_AreNonNull()
    {
        var query = new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = new[] { BaseItemKind.Series },
            IsVirtualItem = false,
            MediaTypes = new MediaType[0]
        };

        Assert.NotNull(query.MediaTypes);
        Assert.Empty(query.MediaTypes);
        _ = query.MediaTypes.Length;
    }

    [Fact]
    public void JellyfinInternalItemsQuery_NullMediaTypes_ThrowsOnLength()
    {
        var query = new InternalItemsQuery
        {
            Recursive = true,
            IncludeItemTypes = new[] { BaseItemKind.Series },
            IsVirtualItem = false,
            MediaTypes = null!
        };

        Assert.Throws<NullReferenceException>(() => query.MediaTypes.Length);
    }

    [Fact]
    public void JellyfinQueryItems_NeverAssignsNullMediaTypes()
    {
        var source = Read("src", "RightBack.Jellyfin", "LiveTv", "LiveTvScheduleSource.cs");
        Assert.Contains("MediaTypes = videoOnly ? new[] { MediaType.Video } : new MediaType[0]", source);
        Assert.DoesNotContain("MediaTypes = videoOnly ? new[] { global::Jellyfin.Data.Enums.MediaType.Video } : null", source);
        Assert.DoesNotContain("DtoOptions = new DtoOptions", source);
        Assert.Contains("Library query failed for ", source);
        Assert.Contains("Library snapshot hydrate failed query_ms=", source);
        Assert.Contains("LibrarySnapshotCache<LibrarySnapshot>", source);
        var channels = Read("src", "RightBack.Jellyfin", "Api", "LiveTvService.cs");
        Assert.Contains("TryNowSchedules(TimeSpan.FromSeconds(2))", channels);
        Assert.Contains("scheduleSource.NowSchedules(out nowStatus)", Read("src", "RightBack.Jellyfin", "Api", "CombinedLiveTvService.cs"));
    }

    [Fact]
    public void HolidayPreview_DoesNotSwallowLibraryLoadFailures()
    {
        var preview = Read("src", "RightBack.Jellyfin", "Api", "HolidayPresetService.cs");
        var wizard = Read("src", "RightBack.Jellyfin", "Api", "SetupWizardService.cs");
        Assert.Contains("Holiday preset preview could not load the library.", preview);
        Assert.Contains("Holiday library load failed", preview);
        Assert.Contains("Holiday library load failed", wizard);
        Assert.DoesNotContain("return new List<LiveTvContentItem>();", preview);
        Assert.DoesNotContain("return new List<LiveTvContentItem>();", wizard);
        Assert.Contains("500", preview);
    }

    [Fact]
    public void ClientTopShelf_StillPublishesPlaybackSegmentKind()
    {
        var combined = Read("src", "RightBack.Jellyfin", "Api", "CombinedLiveTvService.cs");
        Assert.Contains("item.PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName;", combined);
        Assert.Contains("dto.PlaybackSegmentKind = string.IsNullOrEmpty(live.SegmentKindName) ? live.SegmentKind.ToString() : live.SegmentKindName;", combined);
        Assert.Contains("public string PlaybackSegmentKind { get; set; }", combined);
    }

    private static string Read(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
        {
            dir = dir.Parent;
        }
        var root = dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        return File.ReadAllText(Path.Combine(new[] { root }.Concat(parts).ToArray()));
    }
}
