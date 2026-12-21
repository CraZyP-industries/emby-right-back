using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

/// <summary>Shared builders for the v1.5.0 programming tests.</summary>
internal static class V150TestKit
{
    public static readonly TimeZoneInfo Est = TimeZoneInfo.CreateCustomTimeZone("TestEST", TimeSpan.FromHours(-5), "Test EST", "Test EST");

    // Saturday 2026-12-19, local midnight in the test zone is 05:00 UTC.
    public static readonly DateTime DayStartUtc = new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    public static LiveTvContentItem Ep(string id, string series, int season, int episode, string? title = null, double seconds = 1320, params double[] breaks)
    {
        var t = title ?? ("Episode " + episode);
        return new LiveTvContentItem
        {
            ItemId = id, Title = t, SeriesName = series, EpisodeTitle = t, Overview = "About " + id,
            MediaPath = "/m/" + id + ".mkv", DurationSeconds = seconds, IsMovie = false,
            SeasonNumber = season, EpisodeNumber = episode, BreakSeconds = breaks.ToList()
        };
    }

    public static LiveTvContentItem Movie(string id, double seconds = 5820)
    {
        return new LiveTvContentItem { ItemId = id, Title = id, MediaPath = "/m/" + id + ".mkv", DurationSeconds = seconds, IsMovie = true };
    }

    public static VirtualChannelDefinition Channel(string id = "ch1")
    {
        return new VirtualChannelDefinition { Id = id, Number = "101", Name = "Test " + id, ContentType = "Episode", EnableBumpers = false, EnableIdents = false };
    }

    /// <summary>A filler provider that serves fixed-length commercials until the target is reached (the last one may overshoot).</summary>
    public static FillerBreakProvider Commercials(double clipSeconds)
    {
        int n = 0;
        return (channel, breakIndex, target) =>
        {
            var list = new List<FillerClip>();
            double total = 0;
            while (total < target - 0.001 && list.Count < 12)
            {
                list.Add(new FillerClip { ItemId = "c" + (n++ % 1000), Name = "Spot", FilePath = "/f/spot.mp4", Type = FillerClipType.Commercial, DurationSeconds = clipSeconds });
                total += clipSeconds;
            }
            return list;
        };
    }

    public static VirtualChannelScheduler Scheduler(FillerBreakProvider? filler = null, SchedulerOptions? options = null, TimeZoneInfo? zone = null)
    {
        return new VirtualChannelScheduler(filler, null, zone ?? Est, options);
    }

    public static string Names(IEnumerable<BroadcastProgram> programs) => string.Join(" | ", programs.Select(p => p.ProgramItemId));
}
