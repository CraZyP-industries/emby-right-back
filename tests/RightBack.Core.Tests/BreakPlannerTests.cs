using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class BreakPlannerTests
{
    private static int _nextId = 1;

    private static FillerClip Clip(FillerClipType type, double seconds, string? channel = null, int? decade = null, string? market = null)
    {
        var id = (_nextId++).ToString();
        return new FillerClip { ItemId = id, Name = type + " " + id, Type = type, DurationSeconds = seconds, Channel = channel, Decade = decade, Market = market };
    }

    private static InMemoryFillerIndex Index(params FillerClip[] clips)
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(clips);
        return idx;
    }

    private static List<FillerClip> Commercials(BreakPlan p) => p.Clips.Where(c => c.Type == FillerClipType.Commercial).ToList();

    [Fact]
    public void ExactChannelAndDecade_IsUsedFirst()
    {
        var idx = Index(
            Clip(FillerClipType.Commercial, 30, "nbc", 1980),
            Clip(FillerClipType.Commercial, 30, "nbc", 1990),
            Clip(FillerClipType.Commercial, 30, null, 1980));
        var plan = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 30, Channel = "NBC", Decade = 1980, Bumps = false });

        Assert.Equal("channel+decade", plan.FallbackUsed);
        Assert.All(Commercials(plan), c => { Assert.Equal("nbc", c.Channel); Assert.Equal(1980, c.Decade); });
    }

    [Fact]
    public void FallsBack_ToChannelAnyDecade()
    {
        var idx = Index(
            Clip(FillerClipType.Commercial, 30, "nbc", 1990),
            Clip(FillerClipType.Commercial, 30, null, 1980));
        var plan = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 30, Channel = "nbc", Decade = 1980, Bumps = false });

        Assert.Equal("channel (any decade)", plan.FallbackUsed);
        Assert.All(plan.Clips, c => Assert.Equal("nbc", c.Channel));
    }

    [Fact]
    public void FallsBack_ToSharedPool_WithDecade()
    {
        var idx = Index(
            Clip(FillerClipType.Commercial, 30, "cbs", 1980),
            Clip(FillerClipType.Commercial, 30, null, 1980),
            Clip(FillerClipType.Commercial, 30, null, 1970));
        var plan = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 30, Channel = "nbc", Decade = 1980, Bumps = false });

        Assert.Equal("shared+decade", plan.FallbackUsed);
        Assert.All(plan.Clips, c => { Assert.Null(c.Channel); Assert.Equal(1980, c.Decade); });
    }

    [Fact]
    public void FallsBack_ToSharedAnyDecade()
    {
        var idx = Index(Clip(FillerClipType.Commercial, 30, null, 1970));
        var plan = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 30, Channel = "nbc", Decade = 1980, Bumps = false });

        Assert.Equal("shared (any decade)", plan.FallbackUsed);
        Assert.Single(plan.Clips);
    }

    [Fact]
    public void Wraps_WithPreAndPostBumps()
    {
        var idx = Index(
            Clip(FillerClipType.PreBump, 5, "nbc"),
            Clip(FillerClipType.PostBump, 5, "nbc"),
            Clip(FillerClipType.Commercial, 30, "nbc"),
            Clip(FillerClipType.Commercial, 30, "nbc"),
            Clip(FillerClipType.Commercial, 30, "nbc"),
            Clip(FillerClipType.Commercial, 25, "nbc"));
        var plan = new BreakPlanner(idx, new Random(3)).Build(new BreakRequest { Seconds = 100, Channel = "nbc", Bumps = true });

        Assert.Equal(FillerClipType.PreBump, plan.Clips.First().Type);
        Assert.Equal(FillerClipType.PostBump, plan.Clips.Last().Type);
        Assert.InRange(plan.TotalSeconds, 85, 115);
    }

    [Fact]
    public void Bumps_FallBackToGenericBump_AndPostPrefersDifferentClip()
    {
        var g1 = Clip(FillerClipType.Bump, 5, "nbc");
        var g2 = Clip(FillerClipType.Bump, 5, "nbc");
        var idx = Index(g1, g2, Clip(FillerClipType.Commercial, 60, "nbc"));
        var plan = new BreakPlanner(idx, new Random(2)).Build(new BreakRequest { Seconds = 70, Channel = "nbc", Bumps = true });

        Assert.Equal(FillerClipType.Bump, plan.Clips.First().Type);
        Assert.Equal(FillerClipType.Bump, plan.Clips.Last().Type);
        Assert.NotEqual(plan.Clips.First().ItemId, plan.Clips.Last().ItemId);
    }

    [Fact]
    public void NoBumps_WhenDisabled()
    {
        var idx = Index(Clip(FillerClipType.PreBump, 5), Clip(FillerClipType.PostBump, 5), Clip(FillerClipType.Commercial, 30));
        var plan = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 30, Bumps = false });
        Assert.All(plan.Clips, c => Assert.Equal(FillerClipType.Commercial, c.Type));
    }

    [Fact]
    public void NoDuplicateClips_InOneBreak()
    {
        var clips = Enumerable.Range(0, 6).Select(_ => Clip(FillerClipType.Commercial, 30, "nbc")).ToArray();
        var idx = Index(clips);
        var plan = new BreakPlanner(idx, new Random(5)).Build(new BreakRequest { Seconds = 600, Channel = "nbc", Bumps = false });

        Assert.Equal(6, plan.Clips.Count);
        Assert.Equal(6, plan.Clips.Select(c => c.ItemId).Distinct().Count());
    }

    [Fact]
    public void Packs_CloseToTarget_WithinOvershoot()
    {
        var clips = new List<FillerClip>();
        foreach (var len in new[] { 15, 30, 30, 45, 60, 10, 20, 30, 15, 25 })
        {
            clips.Add(Clip(FillerClipType.Commercial, len));
        }
        var idx = Index(clips.ToArray());
        for (int seed = 0; seed < 20; seed++)
        {
            var plan = new BreakPlanner(idx, new Random(seed)).Build(new BreakRequest { Seconds = 180, Bumps = false, AllowOvershootSeconds = 15 });
            Assert.InRange(plan.TotalSeconds, 165, 195);
        }
    }

    [Fact]
    public void Respects_MaxClips()
    {
        var idx = Index(Enumerable.Range(0, 30).Select(_ => Clip(FillerClipType.Commercial, 5)).ToArray());
        var plan = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 180, Bumps = false, MaxClips = 4 });
        Assert.Equal(4, plan.Clips.Count);
    }

    [Fact]
    public void EmptyPool_ReturnsEmptyPlan_WithNote()
    {
        var plan = new BreakPlanner(Index(), new Random(1)).Build(new BreakRequest { Seconds = 180, Channel = "nbc" });
        Assert.Empty(plan.Clips);
        Assert.Empty(plan.ItemIds);
        Assert.Equal(0, plan.TotalSeconds);
        Assert.Equal("none", plan.FallbackUsed);
        Assert.Contains(plan.Notes, n => n.Contains("No commercial"));
    }

    [Fact]
    public void DefaultSeconds_Is180()
    {
        var idx = Index(Enumerable.Range(0, 10).Select(_ => Clip(FillerClipType.Commercial, 30)).ToArray());
        var plan = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Bumps = false });
        Assert.Equal(180, plan.RequestedSeconds);
    }

    [Fact]
    public void SeededRuns_AreDeterministic()
    {
        var idx = Index(Enumerable.Range(0, 12).Select(i => Clip(FillerClipType.Commercial, 10 + (i % 4) * 10, "nbc")).ToArray());
        var a = new BreakPlanner(idx, new Random(42)).Build(new BreakRequest { Seconds = 120, Channel = "nbc", Bumps = false });
        var b = new BreakPlanner(idx, new Random(42)).Build(new BreakRequest { Seconds = 120, Channel = "nbc", Bumps = false });
        Assert.Equal(a.ItemIds, b.ItemIds);
    }

    [Fact]
    public void Index_ReplaceAll_And_Summary_And_Filters()
    {
        var idx = Index(
            Clip(FillerClipType.Commercial, 30, "nbc", 1980),
            Clip(FillerClipType.PreBump, 5, "nbc"),
            Clip(FillerClipType.Commercial, 45, null, 1990, "nyc"));
        var s = idx.GetSummary();
        Assert.Equal(3, s.Total);
        Assert.Equal(2, s.ByChannel["nbc"]);
        Assert.Equal(1, s.ByChannel["shared"]);
        Assert.Equal(2, s.ByType["commercial"]);

        Assert.Equal(3, idx.Query(new FillerQuery { Channel = "nbc" }).Count); // 2 nbc + 1 shared
        Assert.Equal(2, idx.Query(new FillerQuery { Channel = "nbc", ChannelExact = true }).Count);
        Assert.Single(idx.Query(new FillerQuery { Type = FillerClipType.Bump }));
        Assert.Single(idx.Query(new FillerQuery { Market = "nyc" }));
        Assert.Equal(2, idx.Query(new FillerQuery { MaxDurationSeconds = 30 }).Count);

        idx.ReplaceAll(new[] { Clip(FillerClipType.Commercial, 30) });
        Assert.Equal(1, idx.Count);
    }
}
