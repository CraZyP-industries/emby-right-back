using System.Text.Json;
using RightBack.Core.LiveTv;
using RightBack.Jellyfin.Api;

namespace RightBack.Jellyfin.Tests;

[ColdStallOrder]
public class PlaybackSegmentKindJsonTests
{
    [Fact]
    public void TopShelfAndLineup_SerializePlaybackSegmentKind_WithExactPascalCase()
    {
        var live = ChannelLiveStateCalculator.Compute(SampleSchedule(), SampleSchedule()[0].StartUtc.AddMinutes(3));
        Assert.NotNull(live);
        Assert.False(string.IsNullOrEmpty(live!.SegmentKindName));

        var top = new ClientTopShelfItemDto
        {
            ChannelNumber = "101",
            ChannelName = "Movie Night",
            IsWbrbVirtual = true,
            PlaybackSegmentKind = live.SegmentKindName,
            IsInCommercialBreak = live.IsInCommercialBreak,
            ProgramSecondsRemaining = live.ProgramSecondsRemaining,
            ProgressPercent = live.ProgressPercent
        };
        var lineup = new ClientChannelDto
        {
            Number = "101",
            Name = "Movie Night",
            IsWbrbVirtual = true,
            PlaybackSegmentKind = live.SegmentKindName,
            IsInCommercialBreak = live.IsInCommercialBreak,
            ProgramSecondsRemaining = live.ProgramSecondsRemaining,
            Live = new ClientLiveStateDto { PlaybackSegmentKind = live.SegmentKindName }
        };

        var options = new JsonSerializerOptions { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };
        var topJson = JsonSerializer.Serialize(top, options);
        var lineupJson = JsonSerializer.Serialize(lineup, options);
        Assert.Contains("\"PlaybackSegmentKind\":\"" + live.SegmentKindName + "\"", topJson);
        Assert.Contains("\"PlaybackSegmentKind\":\"" + live.SegmentKindName + "\"", lineupJson);
        Assert.DoesNotContain("\"playbackSegmentKind\"", topJson);
        Assert.DoesNotContain("\"playbackSegmentKind\"", lineupJson);

        using var topDoc = JsonDocument.Parse(topJson);
        using var lineupDoc = JsonDocument.Parse(lineupJson);
        Assert.Equal(live.SegmentKindName, topDoc.RootElement.GetProperty("PlaybackSegmentKind").GetString());
        Assert.Equal(live.SegmentKindName, lineupDoc.RootElement.GetProperty("PlaybackSegmentKind").GetString());
        Assert.Equal(live.SegmentKindName, lineupDoc.RootElement.GetProperty("Live").GetProperty("PlaybackSegmentKind").GetString());
    }

    private static List<BroadcastProgram> SampleSchedule()
    {
        var start = new DateTime(2026, 12, 25, 1, 0, 0, DateTimeKind.Utc);
        return new List<BroadcastProgram>
        {
            new BroadcastProgram
            {
                ProgramItemId = "movie-1",
                Title = "Holiday Movie",
                StartUtc = start,
                EndUtc = start.AddMinutes(90),
                TotalDurationSeconds = 90 * 60,
                Segments =
                {
                    new BroadcastSegment
                    {
                        Kind = SegmentKind.Content,
                        ItemId = "movie-1",
                        DurationSeconds = 90 * 60,
                        ChannelStartOffsetSeconds = 0
                    }
                }
            }
        };
    }
}
