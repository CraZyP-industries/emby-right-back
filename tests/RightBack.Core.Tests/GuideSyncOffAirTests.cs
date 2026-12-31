using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class GuideSyncOffAirTests
{
    private static readonly DateTime Start = new DateTime(2026, 12, 30, 23, 20, 6, DateTimeKind.Utc);

    private static GuideSnapshot Build(DateTime at, string mode = "off", string title = "Real show", string standbyName = "Standby", bool removeStandby = false)
    {
        var normal = V150TestKit.Channel("normal");
        var standby = V150TestKit.Channel("standby");
        standby.Name = standbyName;
        var end = at.AddHours(48).AddMinutes(30);

        List<BroadcastProgram> Real(string text)
        {
            var result = new List<BroadcastProgram>();
            var cursor = Start.AddHours(-1);
            while (cursor < end)
            {
                var next = cursor.AddHours(1);
                if (next > at)
                    result.Add(new BroadcastProgram { ProgramItemId = "real-" + cursor.Ticks, Title = text, StartUtc = cursor, EndUtc = next });
                cursor = next;
            }
            return result;
        }

        var channels = new List<VirtualChannelDefinition> { normal };
        var map = new Dictionary<string, List<BroadcastProgram>> { [normal.Id] = Real(title) };
        if (!removeStandby)
        {
            standby.StandbyScreen = mode == "off";
            channels.Add(standby);
            map[standby.Id] = mode == "hidden" ? new List<BroadcastProgram>()
                : mode == "off" ? OffAirScreen.GuideForChannel(standby, null, at, end)
                : Real("Back on air");
        }
        return GuideSnapshot.From(channels, map, at, end);
    }

    private static void Import(GuideSyncPlanner planner, GuideSnapshot snapshot)
    {
        planner.ImportStarted();
        planner.GuideServed(snapshot);
        planner.ImportCompleted(true);
    }

    [Fact]
    public void MovingOffAirBlocks_DoNotRepeatRefreshes()
    {
        var planner = new GuideSyncPlanner();
        Import(planner, Build(Start));

        // Each import completes, and two minutes later the plugin rebuilds the guide.
        var at = Start;
        foreach (var seconds in new[] { 1, 22 * 60 + 8, 24 * 60 + 15, 3600, 5 * 3600, 10 * 3600 })
        {
            at = at.AddSeconds(seconds);
            var current = Build(at);
            Assert.True(Build(Start).Matches(current, at), "seconds after original: " + (at - Start));
            var decision = planner.Decide(current, at);
            Assert.False(decision.Refresh);
            Assert.Null(decision.Reason);
            Assert.Null(decision.RetryAtUtc);
        }
    }

    [Theory]
    [InlineData("title")]
    [InlineData("on")]
    [InlineData("off")]
    [InlineData("hidden")]
    [InlineData("rename")]
    [InlineData("remove")]
    public void RealChange_WithOffAirChannels_QueuesExactlyOneRefresh(string change)
    {
        var initialMode = change == "off" ? "on" : "off";
        var nextMode = change switch
        {
            "on" => "on",
            "off" => "off",
            "hidden" => "hidden",
            _ => initialMode
        };
        GuideSnapshot Make(DateTime at, bool changed) => changed
            ? Build(at, nextMode, change == "title" ? "Different show" : "Real show", change == "rename" ? "Renamed" : "Standby", change == "remove")
            : Build(at, initialMode);

        var planner = new GuideSyncPlanner();
        Import(planner, Make(Start, false));
        var refreshes = 0;
        for (int i = 1; i <= 12; i++)
        {
            var at = Start.AddMinutes(i * 65);
            var current = Make(at, true);
            if (planner.Decide(current, at).Refresh)
            {
                refreshes++;
                Import(planner, Make(at.AddSeconds(7), true));
            }
        }
        Assert.Equal(1, refreshes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Planner_WaitsAfterAnyCompletedImport_AndKeepsThePendingChange(bool pluginQueued)
    {
        var planner = new GuideSyncPlanner();
        if (pluginQueued)
            Assert.True(planner.Decide(Build(Start), Start).Refresh);
        var completed = Start.AddMinutes(24);
        planner.ImportStarted();
        planner.GuideServed(Build(Start));
        planner.ImportCompleted(true, completed);

        var soon = completed.AddMinutes(2);
        var changed = Build(soon, title: "Different show");
        var deferred = planner.Decide(changed, soon);
        Assert.False(deferred.Refresh);
        Assert.Equal(completed + GuideSyncPlanner.MinRefreshInterval, deferred.RetryAtUtc);

        var retry = deferred.RetryAtUtc!.Value;
        var reverted = planner.Decide(Build(retry), retry);
        Assert.False(reverted.Refresh);

        Assert.True(planner.Decide(Build(retry, title: "Different show"), retry).Refresh);
        Import(planner, Build(retry.AddSeconds(5), title: "Different show"));
        Assert.False(planner.Decide(Build(retry.AddMinutes(3), title: "Different show"), retry.AddMinutes(3)).Refresh);
    }

    [Fact]
    public void OffAirComparison_StillSeesGapsAndTimingChangesAroundRealPrograms()
    {
        var c = V150TestKit.Channel("mixed");
        GuideSnapshot S(params BroadcastProgram[] programs) => GuideSnapshot.From(
            new[] { c }, new Dictionary<string, List<BroadcastProgram>> { [c.Id] = programs.ToList() },
            Start, Start.AddHours(4));

        var a = new List<BroadcastProgram>();
        a.AddRange(OffAirScreen.BuildGuide(c, Start, Start.AddHours(1)));
        a.Add(new BroadcastProgram { ProgramItemId = "movie", Title = "Off Air", StartUtc = Start.AddHours(1), EndUtc = Start.AddHours(4) });

        var gap = new List<BroadcastProgram>();
        gap.AddRange(OffAirScreen.BuildGuide(c, Start, Start.AddMinutes(30)));
        gap.Add(a.Last());

        var moved = new List<BroadcastProgram>();
        moved.AddRange(a);
        moved[moved.Count - 1] = new BroadcastProgram { ProgramItemId = "movie", Title = "Off Air", StartUtc = Start.AddHours(1), EndUtc = Start.AddHours(3) };

        Assert.True(S(a.ToArray()).Matches(S(a.ToArray()), Start));
        Assert.False(S(a.ToArray()).Matches(S(gap.ToArray()), Start));
        Assert.False(S(a.ToArray()).Matches(S(moved.ToArray()), Start));
    }
}
