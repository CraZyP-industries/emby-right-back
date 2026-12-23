using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class StandbyStreamEvictionTests
{
    private static readonly DateTime T0 = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private static readonly HlsViewerMark Unmarked = HlsViewerMark.Parse(null!, null!);

    private readonly HlsViewerRoles _roles = new();
    private readonly Dictionary<string, (DateTime Created, DateTime Last)> _sessions = new();

    private static DateTime At(double s) => T0.AddSeconds(s);

    private static HlsViewerMark Active(string? viewer = null) => HlsViewerMark.Parse(viewer!, null!);

    private static HlsViewerMark Standby(string? viewer = null) => HlsViewerMark.Parse(viewer!, "standby");

    private bool Request(string key, HlsViewerMark mark, double at)
    {
        _sessions[key] = (_sessions.TryGetValue(key, out var s) ? s.Created : At(at), At(at));
        return _roles.Touch(key, mark, At(at));
    }

    private string? Victim(double at, bool allowStandby = true) => IdleHlsEvictionPolicy.SelectVictimKey(
        _sessions.Select(kv => new HlsSessionCandidate
        {
            Key = kv.Key,
            LastAccessUtc = kv.Value.Last,
            HasViewerRoles = true,
            LastActiveUtc = _roles.LastActiveUtc(kv.Key),
            StandbyOrderUtc = _roles.LastWatchedUtc(kv.Key) ?? kv.Value.Created
        }), At(at), IdleHlsEvictionPolicy.DefaultIdleThreshold, allowStandby);

    [Fact]
    public void StandbyOnlySession_IsEvicted_AndWatchedSessionsAreNot()
    {
        Request("watched", Active("a"), 0);
        Request("warm", Standby("b"), 0);
        Assert.Equal("warm", Victim(1));
    }

    [Fact]
    public void IdleSession_GoesBeforeStandby()
    {
        Request("idle", Active("a"), 0);
        Request("warm", Standby("b"), 9);
        Assert.Equal("idle", Victim(10));
    }

    [Fact]
    public void EverySessionWatched_NothingIsEvicted()
    {
        for (int i = 0; i < 4; i++) Request("ch" + i, Active("v" + i), 0);
        Assert.Null(Victim(7.9));
    }

    [Fact]
    public void StandbyRequest_NeverEvictsAnotherStandby_ButMayTakeAnIdleSlot()
    {
        Request("warm", Standby("a"), 9);
        Assert.Null(Victim(10, allowStandby: false));
        Request("idle", Active("b"), 0);
        Assert.Equal("idle", Victim(10, allowStandby: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedSession_WithOneActiveViewer_IsProtected(bool withViewerIds)
    {
        Request("shared", Active(withViewerIds ? "tv1" : null), 0);
        Request("shared", Standby(withViewerIds ? "tv2" : null), 1);
        Assert.Null(Victim(2));
        if (withViewerIds)
        {
            _roles.SetRole("shared", "tv2", true, At(2));
            Assert.Null(Victim(3));
        }
        // The active viewer leaves; only the standby keeps polling.
        Request("shared", Standby(withViewerIds ? "tv2" : null), 9);
        Assert.Equal("shared", Victim(9));
    }

    [Theory]
    [InlineData("v1")]
    [InlineData(null)]
    public void UnmarkedRequest_ClearsTheStandbyMark(string? viewer)
    {
        Assert.True(Request("ch", Standby(viewer), 0));
        Assert.Equal("ch", Victim(1));
        Assert.False(Request("ch", Active(viewer), 2));
        Assert.Null(Victim(3));
        // A late request from the old standby URL must not expose the stream on screen.
        Request("ch", Standby(viewer), 3);
        Assert.Null(Victim(4));
    }

    [Fact]
    public void PromotedInPlace_StaysProtected_WhileItsUrlStillSaysStandby()
    {
        Request("ch", Standby("p"), 0);
        _roles.SetRole("ch", "p", false, At(1));
        for (int t = 2; t < 40; t += 2) Assert.False(Request("ch", Standby("p"), t));
        Assert.Null(Victim(40));
    }

    [Fact]
    public void DemotedInPlace_IsEvictableAtOnce_WhileItsUrlIsStillUnmarked()
    {
        Request("ch", Active("p"), 0);
        _roles.SetRole("ch", "p", true, At(1));
        Assert.Equal("ch", Victim(1));
        Assert.True(Request("ch", Active("p"), 2));
        Assert.Equal("ch", Victim(3));
    }

    [Fact]
    public void LatestStoredRole_Wins_OverAnyRoleInTheUrl()
    {
        Request("ch", Standby("p"), 0);
        _roles.SetRole("ch", "p", false, At(1));
        _roles.SetRole("ch", "p", true, At(2));
        Assert.True(Request("ch", HlsViewerMark.Parse("p", "active"), 3));
        Assert.Equal("ch", Victim(4));
        _roles.SetRole("ch", "p", false, At(5));
        Assert.False(Request("ch", Standby("p"), 6));
        Assert.Null(Victim(6));
    }

    [Fact]
    public void AmongStandbys_TheOneWatchedLongestAgoGoesFirst()
    {
        Request("last", Active("p"), 0);
        Request("prewarm", Standby("q"), 1);
        _roles.SetRole("last", "p", true, At(5));
        Request("last", Active("p"), 6);
        Request("prewarm", Standby("q"), 6);
        Assert.Equal("prewarm", Victim(7));
    }

    [Fact]
    public void Roles_AreForgottenAfterTwoSilentMinutes()
    {
        Request("ch", Active("p"), 0);
        _roles.SetRole("ch", "p", true, At(1));
        _roles.Prune(At(60));
        Assert.True(_roles.Touch("ch", Active("p"), At(60)));
        _roles.Prune(At(181));
        Assert.False(_roles.Touch("ch", Active("p"), At(181)));
    }

    [Theory]
    [InlineData("9F1C-ab_2", "standby", "9F1C-ab_2", "standby")]
    [InlineData("p:1/x=y&z", "STANDBY", "p:1/x=y&z", "standby")]
    [InlineData("p", "active", "p", "active")]
    [InlineData("p", "other", "p", null)]
    [InlineData("p", null, "p", null)]
    [InlineData("a b", "standby", null, "standby")]
    [InlineData(null, null, null, null)]
    public void Mark_Parses(string? viewer, string? role, string? expectedViewer, string? expectedRole)
    {
        var m = HlsViewerMark.Parse(viewer!, role!);
        Assert.Equal(expectedViewer, m.Viewer);
        Assert.Equal(expectedRole, m.Role);
        Assert.Equal(expectedRole == "standby", m.Standby);
        Assert.False(HlsViewerMark.IsValidViewer(new string('a', 129)));
    }

    [Fact]
    public void Playlist_CarriesTheMarkerToSegments_AndIsUnchangedWithoutOne()
    {
        const string pl = "#EXTM3U\n#EXTINF:2.0,\nseg_00001.ts\n#EXTINF:2.0,\nseg_00002.ts\n";
        var marked = LiveTvHls.PreparePlaylist(pl, "k", "crt", Standby("p1"));
        Assert.Contains("seg_00001.ts?api_key=k&profile=crt&rbviewer=p1&rbrole=standby\n", marked);
        Assert.Contains("seg_00002.ts?api_key=k&profile=crt&rbviewer=p1&rbrole=standby\n", marked);
        Assert.Contains("?rbviewer=p%261&rbrole=active\n", LiveTvHls.PreparePlaylist(pl, null!, null!, HlsViewerMark.Parse("p&1", "active")));
        Assert.Contains("seg_00001.ts?rbviewer=p1\n", LiveTvHls.PreparePlaylist(pl, null!, null!, Active("p1")));
        Assert.Equal(LiveTvHls.PreparePlaylist(pl, "k", "crt"), LiveTvHls.PreparePlaylist(pl, "k", "crt", Unmarked));
    }
}
