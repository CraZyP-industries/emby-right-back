using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Tests;

public class HlsPlaylistReadinessTests
{
    private static string Playlist(int segments, bool header = true)
    {
        var sb = new System.Text.StringBuilder();
        if (header)
        {
            sb.Append("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:0\n");
        }
        for (int i = 0; i < segments; i++)
        {
            sb.Append("#EXTINF:2.000000,\nseg_" + i.ToString("00000") + ".ts\n");
        }
        return sb.ToString();
    }

    [Fact]
    public void DefaultMinInitialSegments_IsThree()
    {
        Assert.Equal(3, HlsPlaylistReadiness.DefaultMinInitialSegments);
        Assert.Equal(12, HlsPlaylistReadiness.DefaultColdStartTimeoutSeconds);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(5, 5)]
    public void CountSegments_CountsExtinfEntries(int segments, int expected)
    {
        Assert.Equal(expected, HlsPlaylistReadiness.CountSegments(Playlist(segments)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a playlist")]
    [InlineData("#EXTM3U\n#EXT-X-VERSION:3\n")]
    public void CountSegments_EmptyOrInvalid_IsZero(string? text)
    {
        Assert.Equal(0, HlsPlaylistReadiness.CountSegments(text!));
        Assert.False(HlsPlaylistReadiness.HasMinimumSegments(text!));
    }

    [Fact]
    public void CountSegments_HandlesCrLf_AndIgnoresMidLineAndOtherTags()
    {
        var text = "#EXTM3U\r\n#EXT-X-TARGETDURATION:2\r\n#EXTINF:2.0,\r\na.ts\r\n#EXTINF:2.0,\r\nb.ts\r\n#EXT-X-DISCONTINUITY\r\n# not #EXTINF:1\r\n";
        Assert.Equal(2, HlsPlaylistReadiness.CountSegments(text));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(5, true)]
    public void HasMinimumSegments_DefaultsToThree(int segments, bool expected)
    {
        Assert.Equal(expected, HlsPlaylistReadiness.HasMinimumSegments(Playlist(segments)));
    }

    [Fact]
    public void HasMinimumSegments_IsConfigurable_AndNeedsAnM3uHeader()
    {
        Assert.True(HlsPlaylistReadiness.HasMinimumSegments(Playlist(1), 1));
        Assert.True(HlsPlaylistReadiness.HasMinimumSegments(Playlist(2), 0)); // clamps to 1
        Assert.False(HlsPlaylistReadiness.HasMinimumSegments(Playlist(5), 6));
        Assert.False(HlsPlaylistReadiness.HasMinimumSegments(Playlist(5, header: false)));
    }

    [Fact]
    public void Decide_WarmSession_ServesImmediately_WithNoExtraWait()
    {
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(3), TimeSpan.Zero, true));
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(6), TimeSpan.Zero, true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Decide_ColdSession_NoPlaylistYet_Waits(string? text)
    {
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(text, TimeSpan.FromSeconds(0.5), true));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Decide_ColdSession_UnderThreeSegments_KeepsWaiting_UntilTimeout(int segments)
    {
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(Playlist(segments), TimeSpan.FromSeconds(1), true));
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(Playlist(segments), TimeSpan.FromSeconds(11.9), true));
        // Safety timeout: serve whatever valid playlist exists.
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(segments), TimeSpan.FromSeconds(12), true));
    }

    [Fact]
    public void Decide_ColdSession_BecomesReady_AsSegmentsAppear()
    {
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(Playlist(2), TimeSpan.FromSeconds(2), true));
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(3), TimeSpan.FromSeconds(3), true));
    }

    [Fact]
    public void Decide_TimeoutWithNothingUsable_GivesUp()
    {
        Assert.Equal(HlsReadinessDecision.GiveUp, HlsPlaylistReadiness.Decide(null, TimeSpan.FromSeconds(12), true));
        Assert.Equal(HlsReadinessDecision.GiveUp, HlsPlaylistReadiness.Decide(Playlist(0), TimeSpan.FromSeconds(13), true));
    }

    [Fact]
    public void Decide_DeadPackager_DoesNotHang()
    {
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(null, TimeSpan.FromSeconds(0.5), false));
        Assert.Equal(HlsReadinessDecision.GiveUp, HlsPlaylistReadiness.Decide(null, TimeSpan.FromSeconds(1.5), false));
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(2), TimeSpan.FromSeconds(1.5), false));
    }

    [Fact]
    public void Decide_RespectsCustomMinimumAndTimeout()
    {
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(2), TimeSpan.Zero, true, 2));
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(1), TimeSpan.FromSeconds(5), true, 3, 5));
    }
}

public class ClassicMarketV122Tests
{
    private static readonly string[] Ids =
    {
        "mtv", "vh1", "nickelodeon", "cartoon-network", "disney-channel", "comedy-central", "usa-network",
        "tnt", "tbs", "syfy", "discovery", "classic-movies", "classic-sports", "tv-land"
    };

    private static int[] Dial(CableProviderLineup p) => Ids.Select(i => p.ChannelNumbers[i]).ToArray();

    [Theory]
    [InlineData("19102", "504", "comcast-philadelphia-classic")]
    [InlineData("90028", "803", "twc-la-conejo-classic")]
    [InlineData("60601", "602", "comcast-chicago-classic")]
    public void NewMarkets_ResolveToTheirClassicDial_AsDefault(string zip, string dma, string providerId)
    {
        var l = new LineupResolver().Resolve(zip);
        Assert.Equal(dma, l.DmaCode?.ToString());
        var p = CableMarketCatalog.ResolveProvider(dma);
        Assert.Equal(providerId, p.ProviderId);
        Assert.False(p.IsNationalFallback);
        Assert.Equal(dma, p.DmaCode);
        Assert.False(string.IsNullOrWhiteSpace(p.EraNote));
        Assert.Equal(14, p.ChannelNumbers.Count);
        Assert.Equal(14, p.ChannelNumbers.Values.Distinct().Count());
        Assert.NotEqual(Dial(CableMarketCatalog.National()), Dial(p));
        Assert.True(CableMarketCatalog.GetProvidersForMarket(dma).Last().IsNationalFallback);
    }

    [Fact]
    public void Philadelphia_Comcast2005_HasTheVerifiedNumbers_AndNoFallbacks()
    {
        var p = CableMarketCatalog.ResolveProvider("504");
        Assert.Equal(new[] { 13, 26, 33, 83, 34, 40, 5, 36, 2, 58, 19, 301, 7, 67 }, Dial(p));
        Assert.Empty(p.FallbackPresetIds);
        Assert.Contains("RadioDiscussions", p.EraNote);
    }

    [Fact]
    public void LosAngeles_TimeWarnerConejo_HasTheVerifiedNumbers_HboFallsBackToNational()
    {
        var p = CableMarketCatalog.ResolveProvider("803");
        Assert.Equal(37, p.ChannelNumbers["mtv"]);
        Assert.Equal(38, p.ChannelNumbers["vh1"]);
        Assert.Equal(63, p.ChannelNumbers["nickelodeon"]);
        Assert.Equal(66, p.ChannelNumbers["cartoon-network"]);
        Assert.Equal(65, p.ChannelNumbers["disney-channel"]);
        Assert.Equal(62, p.ChannelNumbers["comedy-central"]);
        Assert.Equal(58, p.ChannelNumbers["usa-network"]);
        Assert.Equal(51, p.ChannelNumbers["tnt"]);
        Assert.Equal(52, p.ChannelNumbers["tbs"]);
        Assert.Equal(59, p.ChannelNumbers["syfy"]);
        Assert.Equal(67, p.ChannelNumbers["discovery"]);
        Assert.Equal(39, p.ChannelNumbers["classic-sports"]);
        Assert.Equal(75, p.ChannelNumbers["tv-land"]);
        Assert.Equal(new[] { "classic-movies" }, p.FallbackPresetIds);
        Assert.Equal(CableMarketCatalog.National().ChannelNumbers["classic-movies"], p.ChannelNumbers["classic-movies"]);
        Assert.Contains("callutheran.edu", p.EraNote);
    }

    [Fact]
    public void Chicago_Comcast2004_IsDefault_Xfinity2026_StillSelectable()
    {
        var providers = CableMarketCatalog.GetProvidersForMarket("602");
        Assert.Equal(new[] { "comcast-chicago-classic", "xfinity-chicago", CableMarketCatalog.NationalProviderId }, providers.Select(x => x.ProviderId));
        var p = providers[0];
        Assert.Equal(60, p.ChannelNumbers["mtv"]);
        Assert.Equal(61, p.ChannelNumbers["vh1"]);
        Assert.Equal(31, p.ChannelNumbers["nickelodeon"]);
        Assert.Equal(32, p.ChannelNumbers["cartoon-network"]);
        Assert.Equal(33, p.ChannelNumbers["disney-channel"]);
        Assert.Equal(47, p.ChannelNumbers["comedy-central"]);
        Assert.Equal(34, p.ChannelNumbers["usa-network"]);
        Assert.Equal(35, p.ChannelNumbers["tnt"]);
        Assert.Equal(29, p.ChannelNumbers["tbs"]);
        Assert.Equal(63, p.ChannelNumbers["syfy"]);
        Assert.Equal(43, p.ChannelNumbers["discovery"]);
        Assert.Equal(51, p.ChannelNumbers["classic-sports"]);
        Assert.Equal(30, p.ChannelNumbers["tv-land"]);
        Assert.Equal(new[] { "classic-movies" }, p.FallbackPresetIds);
        Assert.Equal(76, providers[1].ChannelNumbers["mtv"]);
    }

    [Theory]
    [InlineData("19102")]
    [InlineData("90028")]
    [InlineData("60601")]
    [InlineData("02108")]
    [InlineData("20001")]
    [InlineData("94102")]
    [InlineData("48226")]
    [InlineData("33101")]
    public void NewMarkets_ClassicResolve_IsCollisionFree_AgainstLocals(string zip)
    {
        var l = new LineupResolver().Resolve(zip);
        var locals = l.Stations.Where(s => !string.IsNullOrWhiteSpace(s.ChannelNumber)).Select(s => s.ChannelNumber.Trim()).ToArray();
        var p = CableMarketCatalog.ResolveProvider(l.DmaCode?.ToString());
        var r = CableChannelCatalog.Resolve(Ids, CableNumberingMode.ClassicCable, locals, null, p);
        Assert.Equal(14, r.Count);
        Assert.Equal(14, r.Select(x => x.Number).Distinct().Count());
        var majors = locals.Select(x => int.Parse(x.Split('.', '-')[0])).ToHashSet();
        Assert.All(r, x => Assert.DoesNotContain(int.Parse(x.Number), majors));
    }

    [Theory]
    [InlineData("75201")] // Dallas 623
    [InlineData("30303")] // Atlanta 524
    [InlineData("77002")] // Houston 618
    public void UnverifiedMarkets_StayOnNationalClassicCable(string zip)
    {
        var l = new LineupResolver().Resolve(zip);
        var providers = CableMarketCatalog.GetProvidersForMarket(l.DmaCode?.ToString() ?? "");
        Assert.Single(providers);
        Assert.True(providers[0].IsNationalFallback);
    }

    [Fact]
    public void ProviderLists_FallbackIdsAreCopied_AndEmptyForFullSources()
    {
        var a = CableMarketCatalog.GetProvidersForMarket("803")[0];
        a.FallbackPresetIds.Clear();
        Assert.Single(CableMarketCatalog.GetProvidersForMarket("803")[0].FallbackPresetIds);
        Assert.Empty(CableMarketCatalog.ResolveProvider("501").FallbackPresetIds);
    }
}
