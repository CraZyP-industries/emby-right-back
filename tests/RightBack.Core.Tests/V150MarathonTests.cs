using RightBack.Core.LiveTv;
using static RightBack.Core.Tests.V150TestKit;

namespace RightBack.Core.Tests;

public class V150MarathonTests
{
    private static List<LiveTvContentItem> ThreeSeries(int episodes = 8)
    {
        var list = new List<LiveTvContentItem>();
        foreach (var s in new[] { "Alpha", "Bravo", "Charlie" })
        {
            for (int e = 1; e <= episodes; e++)
            {
                list.Add(Ep(s.ToLowerInvariant() + e, s, 1, e));
            }
        }
        return list;
    }

    private static List<List<BroadcastProgram>> Runs(List<BroadcastProgram> schedule)
    {
        var runs = new List<List<BroadcastProgram>>();
        foreach (var p in schedule)
        {
            if (runs.Count > 0 && runs[^1][0].SeriesName == p.SeriesName)
            {
                runs[^1].Add(p);
            }
            else
            {
                runs.Add(new List<BroadcastProgram> { p });
            }
        }
        return runs;
    }

    private static int EpNo(BroadcastProgram p) => int.Parse(p.EpisodeTitle!.Replace("Episode ", string.Empty));

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Marathon_PlaysNConsecutiveEpisodesInOrder_ThenRotatesSeries(int size)
    {
        var options = new SchedulerOptions { MarathonBlockSize = size };
        var schedule = Scheduler(null, options).BuildSchedule(Channel(), ThreeSeries(), DayStartUtc, DayStartUtc.AddHours(24));
        var runs = Runs(schedule);
        Assert.True(runs.Count >= 6);

        // Every run but the last (cut by the end of the window) is a full block, in sequential episode order (wrapping 8 -> 1).
        foreach (var run in runs.Take(runs.Count - 1))
        {
            Assert.Equal(size, run.Count);
            for (int i = 1; i < run.Count; i++)
            {
                Assert.Equal(1, ((EpNo(run[i]) - EpNo(run[i - 1])) % 8 + 8) % 8);
            }
            for (int i = 0; i < run.Count; i++)
            {
                Assert.Equal(size, run[i].MarathonSize);
                Assert.Equal(i + 1, run[i].MarathonIndex);
                Assert.True(run[i].IsMarathon);
                Assert.Equal("Marathon " + (i + 1) + " of " + size, run[i].MarathonLabel);
            }
        }

        // Series rotate: no two blocks in a row are the same series, and every series appears once per cycle of three blocks.
        for (int i = 1; i < runs.Count; i++)
        {
            Assert.NotEqual(runs[i - 1][0].SeriesName, runs[i][0].SeriesName);
        }
        for (int i = 0; i + 2 < runs.Count; i += 3)
        {
            Assert.Equal(3, runs.Skip(i).Take(3).Select(r => r[0].SeriesName).Distinct().Count());
        }
    }

    [Fact]
    public void Marathon_SizeOne_IsNormalSingleEpisodes_WithNoMarathonFlags()
    {
        var schedule = Scheduler(null).BuildSchedule(Channel(), ThreeSeries(), DayStartUtc, DayStartUtc.AddHours(12));
        Assert.All(schedule, p =>
        {
            Assert.False(p.IsMarathon);
            Assert.Equal(0, p.MarathonSize);
            Assert.Null(p.MarathonLabel);
        });
    }

    [Fact]
    public void Marathon_ShortSeriesIsClampedToItsEpisodeCount()
    {
        var pool = new List<LiveTvContentItem> { Ep("s1", "Short", 1, 1), Ep("s2", "Short", 1, 2) };
        var seq = new ProgramSequencer(pool, "k@2026-12-19", 4);
        var block = seq.NextBlock();
        Assert.Equal(2, block.Count);
        Assert.All(block, b => Assert.Equal(2, b.MarathonSize));
        Assert.Equal(1, ((block[1].Item.EpisodeNumber!.Value - block[0].Item.EpisodeNumber!.Value) % 2 + 2) % 2);
    }

    [Fact]
    public void Marathon_SingleEpisodeSeriesAndMoviesPlaySolo()
    {
        var pool = new List<LiveTvContentItem> { Ep("only", "One", 1, 1), Movie("film") };
        var seq = new ProgramSequencer(pool, "k@2026-12-19", 3);
        for (int i = 0; i < 6; i++)
        {
            var block = seq.NextBlock();
            Assert.Single(block);
            Assert.Equal(0, block[0].MarathonSize);
        }
    }

    [Fact]
    public void Marathon_CountsAMultiPartEpisodeAsOneEpisode_AndNeverSplitsIt()
    {
        var pool = new List<LiveTvContentItem>
        {
            Ep("e1", "Saga", 1, 1), Ep("e2", "Saga", 1, 2),
            Ep("p1", "Saga", 1, 3, "Showdown, Part 1"), Ep("p2", "Saga", 1, 4, "Showdown, Part 2"),
            Ep("e5", "Saga", 1, 5), Ep("e6", "Saga", 1, 6)
        };
        var seq = new ProgramSequencer(pool, "k@2026-12-19", 2);
        int sawPair = 0;
        for (int i = 0; i < 12; i++)
        {
            var block = seq.NextBlock();
            var ids = block.Select(b => b.Item.ItemId).ToList();
            int p1 = ids.IndexOf("p1");
            if (p1 >= 0)
            {
                sawPair++;
                Assert.True(p1 + 1 < ids.Count && ids[p1 + 1] == "p2");
                Assert.True(block[p1 + 1].IsContinuation);
                Assert.Equal(2, block[p1].PartCount);
            }
            // The block is 2 episodes, so 2 programs, or 3 when the two-parter is inside it.
            Assert.Equal(ids.Contains("p1") ? 3 : 2, block.Count);
            Assert.All(block, b => Assert.Equal(2, b.MarathonSize));
        }
        Assert.True(sawPair >= 3);
    }

    [Fact]
    public void Marathon_IsDeterministic_AndStableFromAnyWindowStart()
    {
        var options = new SchedulerOptions { MarathonBlockSize = 3 };
        var channel = Channel();
        var items = ThreeSeries();
        var a = Scheduler(null, options).BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(24));
        var b = Scheduler(null, options).BuildSchedule(channel, items, DayStartUtc, DayStartUtc.AddHours(24));
        Assert.Equal(Names(a), Names(b));

        // Asking from the middle of the same day gives the same programs at the same times.
        var late = Scheduler(null, options).BuildSchedule(channel, items, DayStartUtc.AddHours(9), DayStartUtc.AddHours(12));
        foreach (var p in late)
        {
            var same = a.Single(x => x.StartUtc == p.StartUtc);
            Assert.Equal(same.ProgramItemId, p.ProgramItemId);
            Assert.Equal(same.MarathonIndex, p.MarathonIndex);
        }
    }

    [Fact]
    public void Marathon_ChannelOverridesGlobal_AndDaypartOverridesChannel()
    {
        var options = new SchedulerOptions { MarathonBlockSize = 2 };
        var channel = Channel();
        Assert.Equal(2, options.ResolveMarathonBlockSize(channel, null));
        channel.MarathonBlockSize = 4;
        Assert.Equal(4, options.ResolveMarathonBlockSize(channel, null));
        Assert.Equal(4, options.ResolveMarathonBlockSize(channel, new DaypartRule { Name = "x" }));
        Assert.Equal(3, options.ResolveMarathonBlockSize(channel, new DaypartRule { Name = "x", MarathonBlockSize = 3 }));
        channel.EpisodesPerBlock = 5;
        Assert.Equal(5, channel.MarathonBlockSize);
        Assert.Equal(6, options.ResolveMarathonBlockSize(new VirtualChannelDefinition { MarathonBlockSize = 99 }, null));
        // A zero or missing channel value falls back to the global default.
        Assert.Equal(2, options.ResolveMarathonBlockSize(new VirtualChannelDefinition { MarathonBlockSize = 0 }, null));
    }

    [Fact]
    public void Marathon_DaypartSizeAppliesOnlyInsideThatDaypart()
    {
        // Saturday morning block (07:00-11:00 local, 2026-12-19 is a Saturday) runs 3-episode marathons; the rest of the day is normal.
        var channel = Channel("sat");
        channel.Dayparts = new List<DaypartRule>
        {
            new DaypartRule { Name = "Saturday Morning", DaysOfWeek = new List<string> { "Saturday" }, StartHour = 7, EndHour = 11, MarathonBlockSize = 3 }
        };
        var scheduler = Scheduler(null);
        var from = DayStartUtc.AddHours(5);            // local midnight Saturday
        var schedule = scheduler.BuildSchedule(channel, ThreeSeries(), from, from.AddHours(24));
        foreach (var p in schedule)
        {
            var local = scheduler.ToLocal(p.StartUtc);
            if (local.Hour >= 7 && local.Hour < 11 && p.DaypartName == "Saturday Morning")
            {
                // A marathon block that is cut off by the end of the daypart is dropped, so only full blocks are guaranteed to be flagged.
                Assert.True(p.MarathonSize == 3 || p.MarathonSize == 0);
            }
            else
            {
                Assert.Equal(0, p.MarathonSize);
            }
        }
        Assert.Contains(schedule, p => p.MarathonSize == 3);
    }
}
