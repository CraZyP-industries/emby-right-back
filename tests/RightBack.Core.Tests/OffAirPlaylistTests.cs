using System.Globalization;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class OffAirPlaylistTests
{
    private static string Build(DateTime time) => OffAirMediaCache.BuildHlsPlaylist(OffAirScreen.HlsSegmentFileName, time);

    private static long Header(string playlist, string name)
    {
        var lines = playlist.Split('\n').Where(l => l.StartsWith(name + ":", StringComparison.Ordinal)).ToArray();
        var line = Assert.Single(lines);
        return long.Parse(line.Substring(name.Length + 1), CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData(2026, 12, 30)]
    [InlineData(2038, 1, 19)]
    [InlineData(2040, 2, 29)]
    [InlineData(2100, 1, 1)]
    [InlineData(2500, 6, 15)]
    [InlineData(9999, 12, 30)]
    public void Sequences_UseUnixEpoch_AndAdvanceMonotonically(int year, int month, int day)
    {
        var start = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);
        long unix = new DateTimeOffset(start).ToUnixTimeSeconds();
        Assert.Equal(unix / 4L, Header(Build(start), "#EXT-X-MEDIA-SEQUENCE"));

        long previous = -1;
        for (int i = 0; i <= 40; i++)
        {
            var playlist = Build(start.AddMilliseconds(i * 500));
            long media = Header(playlist, "#EXT-X-MEDIA-SEQUENCE");
            long discontinuity = Header(playlist, "#EXT-X-DISCONTINUITY-SEQUENCE");
            Assert.True(media >= 0);
            Assert.True(discontinuity >= 0);
            if (i == 0)
                Assert.Equal(unix / 4L, media);
            else
                Assert.InRange(media - previous, 0L, 1L);
            Assert.Equal(media, discontinuity);
            Assert.Equal(media, Header(Build(start.AddMilliseconds(i * 500)), "#EXT-X-MEDIA-SEQUENCE"));
            previous = media;
        }
        Assert.Equal(unix / 4L + 5L, previous);
    }

    [Fact]
    public void DatesBeforeOrAtUnixEpoch_AndMaximumDate_AreNeverNegative()
    {
        var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var time in new[] { DateTime.MinValue, epoch.AddTicks(-1), epoch })
        {
            Assert.Equal(0L, Header(Build(time), "#EXT-X-MEDIA-SEQUENCE"));
            Assert.Equal(0L, Header(Build(time), "#EXT-X-DISCONTINUITY-SEQUENCE"));
        }
        Assert.True(Header(Build(DateTime.MaxValue), "#EXT-X-MEDIA-SEQUENCE") > 0);
        Assert.True(Header(Build(DateTime.UtcNow), "#EXT-X-MEDIA-SEQUENCE") > 0);
    }

    [Fact]
    public void LocalTime_ProducesTheSameSequenceAsUtc()
    {
        var utc = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(Build(utc), Build(utc.ToLocalTime()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void SlidingWindow_AdvancesBothSequences_ByTheNumberOfRemovedSegments(int removed)
    {
        var start = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var first = Build(start);
        var same = Build(start.AddSeconds(4).AddTicks(-1));
        var later = Build(start.AddSeconds(4 * removed));

        Assert.Equal(first, same);
        long firstMedia = Header(first, "#EXT-X-MEDIA-SEQUENCE");
        long laterMedia = Header(later, "#EXT-X-MEDIA-SEQUENCE");
        long firstDisc = Header(first, "#EXT-X-DISCONTINUITY-SEQUENCE");
        long laterDisc = Header(later, "#EXT-X-DISCONTINUITY-SEQUENCE");

        Assert.Equal(firstMedia + removed, laterMedia);
        Assert.Equal(firstDisc + removed, laterDisc);

        // Any segment still in both windows keeps its discontinuity sequence number.
        var a = SegmentDiscontinuities(first);
        var b = SegmentDiscontinuities(later);
        foreach (var pair in b.Where(x => a.ContainsKey(x.Key)))
            Assert.Equal(a[pair.Key], pair.Value);
    }

    [Fact]
    public void Playlist_MarksEachLoopTransition_AndPreservesTagsWhenRewritten()
    {
        var playlist = Build(new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        long sequence = Header(playlist, "#EXT-X-MEDIA-SEQUENCE");

        var prepared = LiveTvHls.PreparePlaylist(playlist, "test-key", "crt", HlsViewerMark.Parse("viewer1", "active"));
        prepared = LiveTvHls.AppendQueryToSegmentLines(prepared, "offAirLook", "present-day");
        prepared = LiveTvHls.PrefixSegmentLines(prepared, "123/");

        foreach (var text in new[] { playlist, prepared })
        {
            var lines = text.Split('\n');
            Assert.Equal("#EXTM3U", lines[0]);
            Assert.Equal(4, lines.Count(l => l == "#EXTINF:4.0,"));
            Assert.Equal(4, lines.Count(l => l.Length > 0 && l[0] != '#'));
            Assert.Equal(3, lines.Count(l => l == "#EXT-X-DISCONTINUITY"));
            Assert.Single(lines.Where(l => l.StartsWith("#EXT-X-DISCONTINUITY-SEQUENCE:", StringComparison.Ordinal)));
            Assert.Equal(sequence, Header(text, "#EXT-X-DISCONTINUITY-SEQUENCE"));

            var segmentIndexes = Enumerable.Range(0, lines.Length).Where(i => lines[i].StartsWith("#EXTINF:", StringComparison.Ordinal)).ToArray();
            Assert.NotEqual("#EXT-X-DISCONTINUITY", lines[segmentIndexes[0] - 1]);
            for (int i = 1; i < segmentIndexes.Length; i++)
            {
                Assert.Equal("#EXT-X-DISCONTINUITY", lines[segmentIndexes[i] - 1]);
            }
            Assert.DoesNotContain("#EXT-X-ENDLIST", text);
        }
    }

    private static Dictionary<long, long> SegmentDiscontinuities(string playlist)
    {
        long media = Header(playlist, "#EXT-X-MEDIA-SEQUENCE");
        long discontinuity = Header(playlist, "#EXT-X-DISCONTINUITY-SEQUENCE");
        var result = new Dictionary<long, long>();
        foreach (var line in playlist.Split('\n'))
        {
            if (line == "#EXT-X-DISCONTINUITY") discontinuity++;
            else if (line.StartsWith("#EXTINF:", StringComparison.Ordinal)) result[media++] = discontinuity;
        }
        return result;
    }
}
