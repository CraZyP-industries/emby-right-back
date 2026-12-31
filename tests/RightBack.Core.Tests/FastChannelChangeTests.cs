using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class FastChannelChangeTests
{
    private static readonly DateTime T0 = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    private readonly HlsViewerRoles _roles = new();
    private readonly HashSet<string> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly StreamSlotLimiter _slots = new();
    private readonly Dictionary<string, Action> _releases = new(StringComparer.OrdinalIgnoreCase);

    private static HlsViewerMark Active(string? viewer) => HlsViewerMark.Parse(viewer!, "active");
    private static HlsViewerMark Standby(string? viewer) => HlsViewerMark.Parse(viewer!, "standby");
    private static HlsViewerMark Unmarked() => HlsViewerMark.Parse(null!, null!);

    private bool Tune(string channel, HlsViewerMark mark, int maxStreams = 2)
    {
        if (!_roles.CountsAsStandby(channel, mark))
        {
            foreach (var key in HlsViewerHandoff.ReplacePreviousActive(_roles, mark.Viewer!, channel))
            {
                Stop(key);
            }
        }

        _roles.Touch(channel, mark, T0);
        if (_sessions.Contains(channel))
        {
            return true;
        }

        if (!_slots.TryAcquire(maxStreams, out var release, () => TryEvict(!IsStandby(mark))))
        {
            return false;
        }

        _sessions.Add(channel);
        _releases[channel] = release;
        return true;
    }

    private static bool IsStandby(HlsViewerMark mark) => mark.Standby;

    private bool TryEvict(bool allowStandby)
    {
        var candidates = _sessions.Select(key => new HlsSessionCandidate
        {
            Key = key,
            LastAccessUtc = T0,
            HasViewerRoles = true,
            LastActiveUtc = _roles.LastActiveUtc(key),
            StandbyOrderUtc = _roles.LastWatchedUtc(key) ?? T0
        });
        var victim = IdleHlsEvictionPolicy.SelectVictimKey(candidates, T0.AddSeconds(1), IdleHlsEvictionPolicy.DefaultIdleThreshold, allowStandby);
        if (victim == null)
        {
            return false;
        }
        Stop(victim);
        return true;
    }

    private int Release(string? channel, string viewer)
    {
        int stopped = 0;
        foreach (var key in HlsViewerHandoff.ReleaseViewer(_roles, viewer, channel))
        {
            if (Stop(key)) stopped++;
        }
        return stopped;
    }

    private bool Stop(string key)
    {
        if (!_sessions.Remove(key))
        {
            return false;
        }
        if (_releases.TryGetValue(key, out var release))
        {
            release();
            _releases.Remove(key);
        }
        return true;
    }

    [Fact]
    public void IdleEvictionThreshold_IsEightSeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(8), IdleHlsEvictionPolicy.DefaultIdleThreshold);
    }

    [Fact]
    public void OneViewer_RapidChannelChanges_ReuseTheSameSlot()
    {
        Assert.True(Tune("ch1", Active("tv1")));
        for (int i = 2; i <= 8; i++)
        {
            Assert.True(Tune("ch" + i, Active("tv1")), "channel change " + i + " should reuse the viewer's slot");
            Assert.Single(_sessions);
            Assert.Contains("ch" + i, _sessions);
            Assert.Equal(1, _slots.Active);
        }
    }

    [Fact]
    public void TwoViewers_SameChannel_StayUpWhenOneLeaves()
    {
        Assert.True(Tune("shared", Active("a")));
        Assert.True(Tune("shared", Active("b")));
        Assert.Single(_sessions);
        Assert.True(Tune("other", Active("a")));
        Assert.Contains("shared", _sessions);
        Assert.Contains("other", _sessions);
        Assert.Equal(2, _slots.Active);
    }

    [Fact]
    public void TwoViewers_DifferentChannels_DoNotCutEachOtherOff()
    {
        Assert.True(Tune("one", Active("a")));
        Assert.True(Tune("two", Active("b")));
        Assert.True(Tune("three", Active("a")));
        Assert.Contains("two", _sessions);
        Assert.Contains("three", _sessions);
        Assert.DoesNotContain("one", _sessions);
        Assert.False(Tune("four", Active("c")));
        Assert.Contains("two", _sessions);
        Assert.Contains("three", _sessions);
    }

    [Fact]
    public void Standby_GivesWay_BeforeAnActiveStreamIsRefused()
    {
        Assert.True(Tune("watch", Active("a")));
        Assert.True(Tune("warm", Standby("b")));
        Assert.Equal(2, _slots.Active);
        Assert.True(Tune("next", Active("c")));
        Assert.Contains("watch", _sessions);
        Assert.Contains("next", _sessions);
        Assert.DoesNotContain("warm", _sessions);
    }

    [Fact]
    public void Release_FreesOnlyThatViewer_AndStopsWhenNobodyRemains()
    {
        Assert.True(Tune("shared", Active("a")));
        Assert.True(Tune("shared", Active("b")));
        Assert.Equal(0, Release("shared", "a"));
        Assert.Contains("shared", _sessions);
        Assert.Equal(1, Release("shared", "b"));
        Assert.Empty(_sessions);
        Assert.Equal(0, _slots.Active);

        Assert.True(Tune("one", Active("a")));
        Assert.True(Tune("two", Standby("a")));
        Assert.Equal(2, Release(null, "a"));
        Assert.Empty(_sessions);

        Assert.True(Tune("held", Active("b")));
        Assert.Equal(0, Release("held", "a"));
        Assert.Contains("held", _sessions);
        Assert.Equal(1, _slots.Active);
    }

    [Fact]
    public void ClientsWithoutViewerId_KeepTheIdleHold()
    {
        Assert.True(Tune("one", Unmarked()));
        Assert.True(Tune("two", Unmarked()));
        Assert.Equal(2, _slots.Active);
        Assert.False(Tune("three", Unmarked()));
        Assert.Contains("one", _sessions);
        Assert.Contains("two", _sessions);
        Assert.Empty(HlsViewerHandoff.ReplacePreviousActive(_roles, null!, "three"));
        Assert.Empty(HlsViewerHandoff.ReleaseViewer(_roles, "", null));
    }

    [Fact]
    public void LineupQueryKey_MatchesANormalRequest_AndUrlBindKeepsCustomLogos()
    {
        Assert.Equal(
            ClientResponseCache.BuildLineupQueryKey(null, null, null, null),
            ClientResponseCache.BuildLineupQueryKey("", null, null, null));
        Assert.NotEqual(
            ClientResponseCache.BuildLineupQueryKey(null, null, null, null),
            ClientResponseCache.BuildLineupQueryKey(null, true, false, null));
        Assert.Equal("/RightBack/Logos/wcbs.png", ClientPublicUrl.ResolveOrKeepRelative("", "/RightBack/Logos/wcbs.png"));
        Assert.Equal("https://cdn.example/logo.png", ClientPublicUrl.Bind("http://media.local:8096", "https://cdn.example/logo.png"));
        Assert.Equal("http://media.local:8096/RightBack/LiveTv/hls/wcbs/live.m3u8",
            ClientPublicUrl.Bind("http://media.local:8096", "/RightBack/LiveTv/hls/wcbs/live.m3u8"));
    }
}
