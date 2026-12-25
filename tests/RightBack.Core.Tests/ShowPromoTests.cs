using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class ShowPromoTests
{
    private static FillerClip Clip(string id, FillerClipType type, double dur, string? promo = null) =>
        new FillerClip { ItemId = id, Name = id, FilePath = "/f/" + id + ".mp4", Type = type, DurationSeconds = dur, PromotedTitle = promo };

    private static InMemoryFillerIndex Index()
    {
        var idx = new InMemoryFillerIndex();
        var clips = new List<FillerClip>();
        for (int i = 0; i < 30; i++)
        {
            clips.Add(Clip("ad" + i, FillerClipType.Commercial, 30));
        }
        clips.Add(Clip("tzpromo", FillerClipType.Promo, 27, "The Twilight Zone"));
        clips.Add(Clip("tzpromo2", FillerClipType.Promo, 27, "Twilight Zone"));
        clips.Add(Clip("cheerspromo", FillerClipType.Promo, 20, "Cheers"));
        idx.ReplaceAll(clips);
        return idx;
    }

    [Fact]
    public void TagParsing()
    {
        Assert.Equal("Cheers", ShowPromoCatalog.TitleFromTags(new[] { "promo-for:Cheers" }));
        Assert.Equal("Cheers", ShowPromoCatalog.TitleFromTags(new[] { "weight:2", "Promo-For = Cheers" }));
        Assert.Null(ShowPromoCatalog.TitleFromTags(new[] { "promo-format:x" }));
        Assert.Null(ShowPromoCatalog.TitleFromTags(null));
    }

    [Fact]
    public void BuiltInListIsLoaded()
    {
        Assert.Equal(162, ShowPromoCatalog.BuiltInCount);
        Assert.Equal("The Twilight Zone", ShowPromoCatalog.TitleFromPath("/fieldstation42/catalog/_shared/bumps/scifi_fantasy/tz_promos_s1_1959-60__Twilight Zone promo (S1E08 Time Enough At Last).mp4"));
        Assert.Null(ShowPromoCatalog.TitleFromPath("/fieldstation42/catalog/_shared/bumps/ny_wliw/youtube-eiLKYFawbKo__eiLKYFawbKo.mp4"));
        Assert.Equal("Kung Fu", ShowPromoCatalog.Resolve("/x.mp4", new[] { "promo-for:Kung Fu" }));
    }

    [Fact]
    public void Matching()
    {
        var ep = new LiveTvContentItem { Title = "Time Enough at Last", SeriesName = "The Twilight Zone" };
        Assert.True(ShowPromoCatalog.Matches("twilight zone", ep));
        Assert.False(ShowPromoCatalog.Matches("Cheers", ep));
        // An episode title alone must not match a different series.
        var other = new LiveTvContentItem { Title = "Cheers", SeriesName = "Something Else" };
        Assert.False(ShowPromoCatalog.Matches("Cheers", other));
        var movie = new LiveTvContentItem { Title = "Cocoon", IsMovie = true };
        Assert.True(ShowPromoCatalog.Matches("Cocoon", movie));
    }

    [Fact]
    public void TaggedClipsNeverAppearInOrdinaryBreaks()
    {
        var idx = Index();
        var planner = new BreakPlanner(idx, new Random(1));
        for (int s = 0; s < 20; s++)
        {
            var plan = new BreakPlanner(idx, new Random(s)).Build(new BreakRequest { Seconds = 240, IncludeBumps = true });
            Assert.DoesNotContain(plan.Clips, c => c.ItemId.EndsWith("promo"));
        }
        Assert.DoesNotContain(idx.Query(new FillerQuery()), c => !string.IsNullOrEmpty(c.PromotedTitle));
    }

    private static List<LiveTvContentItem> Programs()
    {
        var list = new List<LiveTvContentItem>();
        for (int i = 0; i < 6; i++)
        {
            list.Add(new LiveTvContentItem { ItemId = "tz" + i, Title = "TZ ep " + i, SeriesName = "The Twilight Zone", MediaPath = "/m/" + i + "tz.mkv", DurationSeconds = 1500, BreakSeconds = new List<double> { 500, 1000 } });
            list.Add(new LiveTvContentItem { ItemId = "fh" + i, Title = "FH ep " + i, SeriesName = "Full House", MediaPath = "/m/" + i + "fh.mkv", DurationSeconds = 1400, BreakSeconds = new List<double> { 700 } });
        }
        return list;
    }

    [Fact]
    public void PromoPlaysOnlyRightBeforeMatchingProgram()
    {
        var idx = Index();
        var channel = new VirtualChannelDefinition { Id = "c1", Name = "Test", EnableBumpers = true, EnableIdents = false };
        var from = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        var plain = new VirtualChannelScheduler(VirtualChannelScheduler.FromPlanner(idx), VirtualChannelScheduler.FromSlotPlanner(idx));
        var withPromo = new VirtualChannelScheduler(VirtualChannelScheduler.FromPlanner(idx), VirtualChannelScheduler.FromSlotPlanner(idx)) { ShowPromoIndex = idx };

        var a = plain.BuildSchedule(channel, Programs(), from, from.AddHours(12));
        var b = withPromo.BuildSchedule(channel, Programs(), from, from.AddHours(12));
        Assert.True(a.Count > 5);

        int promosSeen = 0;
        int tzPrograms = b.Count(x => x.SeriesName == "The Twilight Zone");
        for (int p = 0; p < b.Count; p++)
        {
            var segs = b[p].Segments;
            for (int k = 0; k < segs.Count; k++)
            {
                var s = segs[k];
                bool isPromo = s.ItemId == "tzpromo" || s.ItemId == "tzpromo2" || s.ItemId == "cheerspromo";
                if (!isPromo)
                {
                    continue;
                }
                promosSeen++;
                Assert.NotEqual("cheerspromo", s.ItemId);
                Assert.Equal("The Twilight Zone", b[p].SeriesName);
                // It must be immediately followed by this program's content.
                Assert.True(k + 1 < segs.Count);
                Assert.Equal(SegmentKind.Content, segs[k + 1].Kind);
                Assert.Equal(b[p].ProgramItemId, segs[k + 1].ItemId);
                // And nothing of this program comes before it.
                for (int j = 0; j < k; j++)
                {
                    Assert.NotEqual(SegmentKind.Content, segs[j].Kind);
                }
            }
        }
        Assert.True(tzPrograms > 0);
        Assert.Equal(tzPrograms, promosSeen);

        // Programs without a matching promo keep exactly the same segments as before.
        // Pair by order among non-promo programs: promo inserts change later start times, and a leftover
        // that began before the window can shift indexes.
        var beforePlain = a.Where(p => p.SeriesName != "The Twilight Zone").ToList();
        var afterPlain = b.Where(p => p.SeriesName != "The Twilight Zone").ToList();
        Assert.True(afterPlain.Count > 3);
        foreach (var after in afterPlain)
        {
            Assert.DoesNotContain(after.Segments, s => s.ItemId == "tzpromo" || s.ItemId == "tzpromo2" || s.ItemId == "cheerspromo");
            var before = beforePlain.FirstOrDefault(p => p.ProgramItemId == after.ProgramItemId);
            if (before != null)
            {
                Assert.Equal(
                    before.Segments.Where(s => s.Kind == SegmentKind.Content).Select(s => s.ItemId),
                    after.Segments.Where(s => s.Kind == SegmentKind.Content).Select(s => s.ItemId));
            }
        }
    }
}
