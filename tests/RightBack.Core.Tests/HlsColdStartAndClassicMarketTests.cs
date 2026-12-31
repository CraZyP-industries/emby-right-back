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
    public void DefaultMinInitialSegments_IsSix()
    {
        Assert.Equal(6, HlsPlaylistReadiness.DefaultMinInitialSegments);
        Assert.Equal(20, HlsPlaylistReadiness.DefaultColdStartTimeoutSeconds);
        Assert.Equal(6 * LiveTvFfmpegArgs.DefaultHlsSegmentSeconds, 12);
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
    [InlineData(3, false)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    [InlineData(8, true)]
    public void HasMinimumSegments_DefaultsToSix(int segments, bool expected)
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
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(6), TimeSpan.Zero, true));
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(8), TimeSpan.Zero, true));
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
    [InlineData(3)]
    [InlineData(5)]
    public void Decide_ColdSession_UnderSixSegments_KeepsWaiting_UntilTimeout(int segments)
    {
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(Playlist(segments), TimeSpan.FromSeconds(1), true));
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(Playlist(segments), TimeSpan.FromSeconds(19.9), true));
        // Safety timeout: serve whatever valid playlist exists.
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(segments), TimeSpan.FromSeconds(20), true));
    }

    [Fact]
    public void Decide_ColdSession_BecomesReady_AsSegmentsAppear()
    {
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(Playlist(3), TimeSpan.FromSeconds(3), true));
        Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.Decide(Playlist(5), TimeSpan.FromSeconds(5), true));
        Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.Decide(Playlist(6), TimeSpan.FromSeconds(6), true));
    }

    [Fact]
    public void Decide_TimeoutWithNothingUsable_GivesUp()
    {
        Assert.Equal(HlsReadinessDecision.GiveUp, HlsPlaylistReadiness.Decide(null, TimeSpan.FromSeconds(20), true));
        Assert.Equal(HlsReadinessDecision.GiveUp, HlsPlaylistReadiness.Decide(Playlist(0), TimeSpan.FromSeconds(21), true));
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
        Assert.Equal(6, HlsPlaylistReadiness.ClampMinInitialSegments(6));
        Assert.Equal(1, HlsPlaylistReadiness.ClampMinInitialSegments(0));
        Assert.Equal(8, HlsPlaylistReadiness.ClampMinInitialSegments(99));
        Assert.Equal(20, HlsPlaylistReadiness.ClampColdStartTimeoutSeconds(20));
        Assert.Equal(1, HlsPlaylistReadiness.ClampColdStartTimeoutSeconds(0));
        Assert.Equal(60, HlsPlaylistReadiness.ClampColdStartTimeoutSeconds(90));
    }

    [Fact]
    public void ListedSegments_MustExistOnDisk_BeforeThePlaylistIsServed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-hls-cold-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var playlist = Playlist(6);
            Assert.Equal(new[] { "seg_00000.ts", "seg_00001.ts", "seg_00002.ts", "seg_00003.ts", "seg_00004.ts", "seg_00005.ts" },
                HlsPlaylistReadiness.ListSegmentFileNames(playlist));
            Assert.False(HlsPlaylistReadiness.ListedSegmentsAreReadable(playlist, dir));
            Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.DecideServedPlaylist(playlist, dir, TimeSpan.FromSeconds(1), true));

            for (int i = 0; i < 6; i++)
            {
                File.WriteAllBytes(Path.Combine(dir, "seg_" + i.ToString("00000") + ".ts"), new byte[] { 0x47, 0x40, 0x00 });
            }
            Assert.True(HlsPlaylistReadiness.ListedSegmentsAreReadable(playlist, dir));
            Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.DecideServedPlaylist(playlist, dir, TimeSpan.Zero, true));

            File.WriteAllBytes(Path.Combine(dir, "seg_00005.ts"), Array.Empty<byte>());
            Assert.False(HlsPlaylistReadiness.ListedSegmentsAreReadable(playlist, dir));
            Assert.Equal(HlsReadinessDecision.Wait, HlsPlaylistReadiness.DecideServedPlaylist(playlist, dir, TimeSpan.FromSeconds(2), true));
            Assert.Equal(HlsReadinessDecision.GiveUp, HlsPlaylistReadiness.DecideServedPlaylist(playlist, dir, TimeSpan.FromSeconds(20), true));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void WarmJoin_WithReadableWindow_DoesNotWait()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-hls-warm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var playlist = Playlist(8);
            for (int i = 0; i < 8; i++)
            {
                File.WriteAllBytes(Path.Combine(dir, "seg_" + i.ToString("00000") + ".ts"), new byte[] { 0x47 });
            }
            var started = DateTime.UtcNow;
            Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.DecideServedPlaylist(playlist, dir, TimeSpan.Zero, true));
            Assert.True((DateTime.UtcNow - started).TotalMilliseconds < 250);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Timeout_ServesAShorterReadablePlaylist_AndGivesUpWhenNothingIsReadable()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wbrb-hls-timeout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var shortPlaylist = Playlist(3);
            for (int i = 0; i < 3; i++)
            {
                File.WriteAllBytes(Path.Combine(dir, "seg_" + i.ToString("00000") + ".ts"), new byte[] { 0x47 });
            }
            Assert.Equal(HlsReadinessDecision.Serve, HlsPlaylistReadiness.DecideServedPlaylist(shortPlaylist, dir, TimeSpan.FromSeconds(20), true));
            Assert.Equal(HlsReadinessDecision.GiveUp, HlsPlaylistReadiness.DecideServedPlaylist(Playlist(0), dir, TimeSpan.FromSeconds(20), true));
            Assert.Equal(HlsReadinessDecision.GiveUp, HlsPlaylistReadiness.DecideServedPlaylist(null, dir, TimeSpan.FromSeconds(20), true));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Hosts_WaitForReadableColdStartPlaylists_AndLeaveOffAirAlone()
    {
        var root = TestRepo.Root;
        foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
        {
            var live = File.ReadAllText(Path.Combine(root, "src", host, "Api", "LiveTvHlsService.cs"));
            var onDemand = File.ReadAllText(Path.Combine(root, "src", host, "Api", "OnDemandBroadcastService.cs"));
            Assert.Contains("DecideServedPlaylist", live);
            Assert.Contains("DecideServedPlaylist", onDemand);
            Assert.Contains("lists 6 fully written segments", live);
            var offAir = live.Substring(live.IndexOf("private object OffAirPlaylist", StringComparison.Ordinal));
            Assert.DoesNotContain("DecideServedPlaylist", offAir);
            Assert.DoesNotContain("WaitForPlaylist", offAir);
            Assert.Contains("OffAirMediaCache.BuildHlsPlaylist", offAir);
        }
    }

    [Fact]
    public void OffAirPlaylist_KeepsItsOwnWindow_AndDoesNotNeedTheLiveColdStartDepth()
    {
        var playlist = OffAirMediaCache.BuildHlsPlaylist(OffAirScreen.HlsSegmentFileName, new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal(4, HlsPlaylistReadiness.CountSegments(playlist));
        Assert.Contains("#EXT-X-DISCONTINUITY", playlist);
        Assert.Contains("#EXT-X-MEDIA-SEQUENCE:", playlist);
        Assert.DoesNotContain("#EXT-X-START:", playlist);
        Assert.False(HlsPlaylistReadiness.HasMinimumSegments(playlist));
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
