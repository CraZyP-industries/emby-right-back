using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.Tests;

public class BreakPlannerCooldownTests
{
    private sealed class Clock
    {
        public DateTimeOffset Now = new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero);
        public DateTimeOffset Get() => Now;
    }

    private static FillerClip Clip(string id, FillerClipType type, double seconds) =>
        new FillerClip { ItemId = id, Name = id, Type = type, DurationSeconds = seconds };

    private static InMemoryFillerIndex Index(params FillerClip[] clips)
    {
        var idx = new InMemoryFillerIndex();
        idx.ReplaceAll(clips);
        return idx;
    }

    [Fact]
    public void Cooldown_PreventsRepeats_Within60Minutes_AcrossCalls()
    {
        var clock = new Clock();
        var tracker = new InMemoryRecentClipTracker(60, clock.Get);
        var idx = Index(
            Clip("c1", FillerClipType.Commercial, 30),
            Clip("c2", FillerClipType.Commercial, 30),
            Clip("c3", FillerClipType.Commercial, 30),
            Clip("c4", FillerClipType.Commercial, 30));

        var first = new BreakPlanner(idx, new Random(1), 180, tracker).Build(new BreakRequest { Seconds = 60, Bumps = false });
        Assert.Equal(2, first.Clips.Count);

        clock.Now = clock.Now.AddMinutes(10);
        var second = new BreakPlanner(idx, new Random(2), 180, tracker).Build(new BreakRequest { Seconds = 60, Bumps = false });
        Assert.Equal(2, second.Clips.Count);
        Assert.Empty(first.ItemIds.Intersect(second.ItemIds));
        Assert.DoesNotContain(second.Notes, n => n.StartsWith("Cooldown:"));
    }

    [Fact]
    public void Cooldown_Expires_After60Minutes()
    {
        var clock = new Clock();
        var tracker = new InMemoryRecentClipTracker(60, clock.Get);
        var idx = Index(Clip("only", FillerClipType.Commercial, 30));

        var first = new BreakPlanner(idx, new Random(1), 180, tracker).Build(new BreakRequest { Seconds = 30, Bumps = false });
        Assert.Single(first.Clips);
        Assert.True(tracker.IsOnCooldown("only"));

        clock.Now = clock.Now.AddMinutes(61);
        Assert.False(tracker.IsOnCooldown("only"));
        var later = new BreakPlanner(idx, new Random(1), 180, tracker).Build(new BreakRequest { Seconds = 30, Bumps = false });
        Assert.Single(later.Clips);
        Assert.DoesNotContain(later.Notes, n => n.StartsWith("Cooldown:"));
    }

    [Fact]
    public void TinyPool_FallsBack_ToLeastRecentlyUsed_WithNote()
    {
        var clock = new Clock();
        var tracker = new InMemoryRecentClipTracker(60, clock.Get);
        var idx = Index(
            Clip("a", FillerClipType.Commercial, 30),
            Clip("b", FillerClipType.Commercial, 30));

        // Serve "a" first, then "b" later, so "a" is least recently used.
        tracker.MarkServed(new[] { "a" });
        clock.Now = clock.Now.AddMinutes(5);
        tracker.MarkServed(new[] { "b" });

        var plan = new BreakPlanner(idx, new Random(1), 180, tracker).Build(new BreakRequest { Seconds = 30, Bumps = false });
        Assert.Single(plan.Clips);
        Assert.Equal("a", plan.Clips[0].ItemId);
        Assert.Contains(plan.Notes, n => n.StartsWith("Cooldown:"));
    }

    [Fact]
    public void TinyPool_RotatesThroughLeastRecentlyUsed()
    {
        var clock = new Clock();
        var tracker = new InMemoryRecentClipTracker(60, clock.Get);
        var idx = Index(
            Clip("a", FillerClipType.Commercial, 30),
            Clip("b", FillerClipType.Commercial, 30));

        var picks = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            var plan = new BreakPlanner(idx, new Random(i), 180, tracker).Build(new BreakRequest { Seconds = 30, Bumps = false });
            picks.Add(plan.Clips.Single().ItemId);
            clock.Now = clock.Now.AddMinutes(1);
        }
        Assert.NotEqual(picks[0], picks[1]);
        Assert.Equal(picks[0], picks[2]);
        Assert.Equal(picks[1], picks[3]);
    }

    [Fact]
    public void Bumps_AreNotPutOnCooldown_AndNotBlockedByIt()
    {
        var clock = new Clock();
        var tracker = new InMemoryRecentClipTracker(60, clock.Get);
        var idx = Index(
            Clip("pre", FillerClipType.PreBump, 5),
            Clip("post", FillerClipType.PostBump, 5),
            Clip("c1", FillerClipType.Commercial, 30),
            Clip("c2", FillerClipType.Commercial, 30));

        var first = new BreakPlanner(idx, new Random(1), 180, tracker).Build(new BreakRequest { Seconds = 40, Bumps = true });
        Assert.Contains(first.Clips, c => c.ItemId == "pre");
        Assert.Contains(first.Clips, c => c.ItemId == "post");
        Assert.False(tracker.IsOnCooldown("pre"));
        Assert.False(tracker.IsOnCooldown("post"));

        var second = new BreakPlanner(idx, new Random(2), 180, tracker).Build(new BreakRequest { Seconds = 40, Bumps = true });
        Assert.Contains(second.Clips, c => c.ItemId == "pre");
        Assert.Contains(second.Clips, c => c.ItemId == "post");
    }

    [Fact]
    public void WithoutTracker_BehaviorUnchanged()
    {
        var idx = Index(Clip("a", FillerClipType.Commercial, 30));
        var p1 = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 30, Bumps = false });
        var p2 = new BreakPlanner(idx, new Random(1)).Build(new BreakRequest { Seconds = 30, Bumps = false });
        Assert.Single(p1.Clips);
        Assert.Single(p2.Clips);
    }
}
