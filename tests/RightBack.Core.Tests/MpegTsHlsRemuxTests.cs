using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using RightBack.Core.LiveTv;
using Xunit;

namespace RightBack.Core.Tests;

public class MpegTsHlsRemuxTests
{
    private const string Playlist = """
        #EXTM3U
        #EXTINF:-1 tvg-id="news.one" tvg-chno="5001",News One
        https://streams.example.test/news.ts
        #EXTINF:-1 tvg-id="hls.one" tvg-chno="5002",Already HLS
        https://streams.example.test/live.m3u8
        """;

    [Fact]
    public void Rewrite_WhenDisabled_LeavesUpstreamUrlsUnchanged()
    {
        string rewritten = MpegTsHlsRemux.RewritePlaylist(Playlist, "pluto", "http://media.example.test", false);
        Assert.Equal(Playlist, rewritten);
        Assert.DoesNotContain("/RightBack/LiveTv/Proxy/hls/", rewritten);
    }

    [Fact]
    public void Rewrite_WhenEnabled_PointsMpegTsAtRemuxAndLeavesHlsAlone()
    {
        string rewritten = MpegTsHlsRemux.RewritePlaylist(Playlist, "pluto", "http://media.example.test", true);
        Assert.Contains("http://media.example.test/RightBack/LiveTv/Proxy/hls/pluto/5001/live.m3u8", rewritten);
        Assert.DoesNotContain("api_key=", rewritten);
        Assert.Contains("https://streams.example.test/live.m3u8", rewritten);
        Assert.DoesNotContain("https://streams.example.test/news.ts", rewritten);
        Assert.Equal("https://streams.example.test/news.ts", MpegTsHlsRemux.FindUpstreamUrl(Playlist, "5001"));
    }

    [Fact]
    public void Rewrite_WhenCallerHasApiKey_PutsTheSameKeyOnRemuxPlaylistUrls()
    {
        string rewritten = MpegTsHlsRemux.RewritePlaylist(Playlist, "pluto", "http://media.example.test/emby", true, "fake-tuner-key", true);
        Assert.Contains("http://media.example.test/emby/RightBack/LiveTv/Proxy/hls/pluto/5001/live.m3u8?api_key=fake-tuner-key", rewritten);
        Assert.DoesNotContain("https://streams.example.test/news.ts", rewritten);
        Assert.Contains("https://streams.example.test/live.m3u8", rewritten);
        Assert.DoesNotContain("api_key=", rewritten.Split('\n').First(l => l.Contains("live.m3u8") && l.Contains("streams.example.test")));
    }

    [Fact]
    public void RemuxPlaylist_CopiesApiKeyOntoSegmentUrls()
    {
        const string playlist = "#EXTM3U\n#EXTINF:2.000,\nseg_00001.ts\n#EXTINF:2.000,\nseg_00002.ts\n";
        string served = LiveTvHls.PreparePlaylist(playlist, "fake-tuner-key");
        Assert.Contains("seg_00001.ts?api_key=fake-tuner-key", served);
        Assert.Contains("seg_00002.ts?api_key=fake-tuner-key", served);
        Assert.DoesNotContain("api_key=", LiveTvHls.PreparePlaylist(playlist, null));
    }

    [Fact]
    public void ApplyToCombinedChannels_SkipsVirtualChannels_AndHonorsTheOffSwitch()
    {
        var channels = new List<CombinedChannel>
        {
            new CombinedChannel { IsWbrbVirtual = true, ChannelId = "wcbs", StreamUrl = "http://media.example.test/RightBack/LiveTv/stream/wcbs", Number = "2" },
            new CombinedChannel { IsWbrbVirtual = false, SourceId = "pluto", Number = "5001", StreamUrl = "https://streams.example.test/news.ts" }
        };

        MpegTsHlsRemux.ApplyToCombinedChannels(channels, "http://media.example.test", false);
        Assert.Equal("https://streams.example.test/news.ts", channels[1].StreamUrl);

        MpegTsHlsRemux.ApplyToCombinedChannels(channels, "http://media.example.test", true);
        Assert.Equal("http://media.example.test/RightBack/LiveTv/stream/wcbs", channels[0].StreamUrl);
        Assert.Equal("http://media.example.test/RightBack/LiveTv/Proxy/hls/pluto/5001/live.m3u8", channels[1].StreamUrl);

        channels[1].StreamUrl = "https://streams.example.test/news.ts";
        MpegTsHlsRemux.ApplyToCombinedChannels(channels, "http://media.example.test/emby", true, "fake-tuner-key", true);
        Assert.Equal("http://media.example.test/emby/RightBack/LiveTv/Proxy/hls/pluto/5001/live.m3u8?api_key=fake-tuner-key", channels[1].StreamUrl);
    }

    [Fact]
    public void ApplyDirectHlsToClientChannels_SetsHlsPathMatchingRemuxStreamUrl()
    {
        var channels = ClientChannels();
        MpegTsHlsRemux.ApplyToCombinedChannels(channels, "http://media.example.test/emby", true);
        MpegTsHlsRemux.ApplyDirectHlsToClientChannels(channels, true, true);

        var remuxed = channels.Single(c => c.Name == "Plex One");
        Assert.Equal("/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", remuxed.HlsPath);
        Assert.EndsWith(remuxed.HlsPath, remuxed.StreamUrl);
        Assert.DoesNotContain("api_key", remuxed.HlsPath);
        Assert.DoesNotContain("api_key", remuxed.StreamUrl);

        var pluto = channels.Single(c => c.Name == "Pluto HLS");
        Assert.Equal("https://streams.example.test/live.m3u8", pluto.StreamUrl);
        Assert.Null(pluto.HlsPath);

        var wbrb = channels.Single(c => c.IsWbrbVirtual);
        Assert.Equal("/RightBack/LiveTv/hls/wcbs/live.m3u8", wbrb.HlsPath);
        Assert.Equal("http://media.example.test/RightBack/LiveTv/stream/wcbs", wbrb.StreamUrl);
    }

    [Fact]
    public void ApplyDirectHlsToClientChannels_LeavesHlsFieldsEmptyWhenRemuxOrAdvertiseIsOff()
    {
        var remuxOff = ClientChannels();
        MpegTsHlsRemux.ApplyToCombinedChannels(remuxOff, "http://media.example.test", false);
        MpegTsHlsRemux.ApplyDirectHlsToClientChannels(remuxOff, false, true);
        Assert.All(remuxOff.Where(c => !c.IsWbrbVirtual), c => Assert.Null(c.HlsPath));
        Assert.Equal("https://streams.example.test/plex.ts", remuxOff.Single(c => c.Name == "Plex One").StreamUrl);

        var advertiseOff = ClientChannels();
        MpegTsHlsRemux.ApplyToCombinedChannels(advertiseOff, "http://media.example.test", true);
        MpegTsHlsRemux.ApplyDirectHlsToClientChannels(advertiseOff, true, false);
        var remuxed = advertiseOff.Single(c => c.Name == "Plex One");
        Assert.Equal("http://media.example.test/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", remuxed.StreamUrl);
        Assert.Null(remuxed.HlsPath);
        Assert.Equal("/RightBack/LiveTv/hls/wcbs/live.m3u8", advertiseOff.Single(c => c.IsWbrbVirtual).HlsPath);
    }

    [Fact]
    public void ApplyDirectHlsToClientChannels_SkipsInvalidIds_AndKeepsCachedFieldsTokenFree()
    {
        var channels = new List<CombinedChannel>
        {
            new CombinedChannel { IsWbrbVirtual = false, SourceId = "bad id", Number = "11001", StreamUrl = "http://media.example.test/RightBack/LiveTv/Proxy/hls/bad%20id/11001/live.m3u8" },
            new CombinedChannel { IsWbrbVirtual = false, SourceId = "plex", Number = "11 001", StreamUrl = "http://media.example.test/RightBack/LiveTv/Proxy/hls/plex/11%20001/live.m3u8" },
            new CombinedChannel { IsWbrbVirtual = false, SourceId = "plex", Number = "11001", StreamUrl = "http://media.example.test/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8?api_key=fake-tuner-key" }
        };

        MpegTsHlsRemux.ApplyDirectHlsToClientChannels(channels, true, true);

        Assert.Null(channels[0].HlsPath);
        Assert.Null(channels[1].HlsPath);
        Assert.Equal("/RightBack/LiveTv/Proxy/hls/plex/11001/live.m3u8", channels[2].HlsPath);
        Assert.DoesNotContain("api_key", channels[2].HlsPath);
        Assert.DoesNotContain("fake-tuner-key", channels[2].HlsPath);
    }

    [Fact]
    public void ApplyDirectHlsToClientChannels_UsesTheSameRenumberedAndEscapedPathAsStreamUrl()
    {
        var channels = new List<CombinedChannel>
        {
            new CombinedChannel { IsWbrbVirtual = false, SourceId = "plex-tv", Number = "9.1", StreamUrl = "https://streams.example.test/news.ts" }
        };

        MpegTsHlsRemux.ApplyToCombinedChannels(channels, "http://media.example.test/emby", true);
        MpegTsHlsRemux.ApplyDirectHlsToClientChannels(channels, true, true);

        Assert.Equal("http://media.example.test/emby/RightBack/LiveTv/Proxy/hls/plex-tv/9.1/live.m3u8", channels[0].StreamUrl);
        Assert.Equal("/RightBack/LiveTv/Proxy/hls/plex-tv/9.1/live.m3u8", channels[0].HlsPath);
        Assert.Equal(MpegTsHlsRemux.BuildPlaylistPath("plex-tv", "9.1"), channels[0].HlsPath);
        Assert.EndsWith(channels[0].HlsPath, channels[0].StreamUrl);
    }

    private static List<CombinedChannel> ClientChannels()
    {
        return new List<CombinedChannel>
        {
            new CombinedChannel { IsWbrbVirtual = true, ChannelId = "wcbs", SourceId = "wbrb", Name = "WCBS 2", StreamUrl = "http://media.example.test/RightBack/LiveTv/stream/wcbs", Number = "2", HlsPath = "/RightBack/LiveTv/hls/wcbs/live.m3u8" },
            new CombinedChannel { IsWbrbVirtual = false, SourceId = "plex", Number = "11001", Name = "Plex One", StreamUrl = "https://streams.example.test/plex.ts" },
            new CombinedChannel { IsWbrbVirtual = false, SourceId = "pluto", Number = "5002", Name = "Pluto HLS", StreamUrl = "https://streams.example.test/live.m3u8" }
        };
    }

    [Fact]
    public void ClassifyPackagerFailure_MapsForbiddenAndTimeout_WithoutEchoingTheUrl()
    {
        MpegTsHlsRemux.ClassifyPackagerFailure("HTTP error 403 Forbidden https://cdn.example.test/live.ts?token=secret", out int forbiddenStatus, out string forbidden);
        Assert.Equal(502, forbiddenStatus);
        Assert.Contains("403", forbidden);
        Assert.DoesNotContain("cdn.example.test", forbidden);
        Assert.DoesNotContain("secret", forbidden);
        Assert.DoesNotContain("api_key", forbidden);

        MpegTsHlsRemux.ClassifyPackagerFailure("Connection timed out", out int timeoutStatus, out string timeout);
        Assert.Equal(504, timeoutStatus);
        Assert.Contains("timed out", timeout);
    }

    [Fact]
    public void FindUpstreamUrl_RejectsUnsafeSchemes_AndUnknownNumbers()
    {
        const string bad = """
            #EXTM3U
            #EXTINF:-1 tvg-chno="9",Bad
            file:///tmp/secret.ts
            """;
        Assert.Null(MpegTsHlsRemux.FindUpstreamUrl(bad, "9"));
        Assert.Null(MpegTsHlsRemux.FindUpstreamUrl(Playlist, "9999"));
        Assert.False(MpegTsHlsRemux.NeedsRemux("file:///tmp/secret.ts"));
        Assert.True(MpegTsHlsRemux.LooksLikeHls("https://streams.example.test/live.m3u8?token=1"));
    }

    [Fact]
    public void RemuxArguments_CopyByDefault_AndNeverUpscaleWhenEncoding()
    {
        string copy = LiveTvFfmpegArgs.BuildHlsRemuxArguments("https://streams.example.test/news.ts", "/tmp/live.m3u8", "/tmp/seg_%05d.ts");
        Assert.Contains("-c copy", copy);
        Assert.Contains("-user_agent", copy);
        Assert.Contains("-timeout 15000000", copy);
        Assert.DoesNotContain("scale=", copy);
        Assert.DoesNotContain("libx264", copy);

        string fileCopy = LiveTvFfmpegArgs.BuildHlsRemuxArguments("/tmp/in.ts", "/tmp/live.m3u8", "/tmp/seg_%05d.ts");
        Assert.DoesNotContain("-user_agent", fileCopy);
        Assert.DoesNotContain("-timeout", fileCopy);

        string encode = LiveTvFfmpegArgs.BuildHlsRemuxArguments("https://streams.example.test/news.ts", "/tmp/live.m3u8", "/tmp/seg_%05d.ts", true);
        Assert.Contains("-c:v libx264", encode);
        Assert.DoesNotContain("scale=", encode);
        Assert.DoesNotContain("-c copy", encode);
    }

    [Fact]
    public void CopyRemux_WritesHlsSegmentsFromALocalMpegTsFile()
    {
        string? ffmpeg = FindFfmpeg();
        if (ffmpeg == null)
        {
            return;
        }

        string dir = Path.Combine(Path.GetTempPath(), "wbrb-remux-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string input = Path.Combine(dir, "in.ts");
            Run(ffmpeg, "-hide_banner -loglevel error -f lavfi -i testsrc=duration=14:size=320x240:rate=25 -f lavfi -i sine=duration=14 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest -f mpegts \"" + input + "\"");
            Assert.True(File.Exists(input));

            string playlist = Path.Combine(dir, "live.m3u8");
            string pattern = Path.Combine(dir, "seg_%05d.ts");
            string args = LiveTvFfmpegArgs.BuildHlsRemuxArguments(input, playlist, pattern);
            Run(ffmpeg, args);

            Assert.True(File.Exists(playlist));
            string text = File.ReadAllText(playlist);
            int segments = 0;
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (line.StartsWith("#EXTINF", StringComparison.Ordinal))
                {
                    segments++;
                }
            }
            Assert.True(segments >= 1, "Remux playlist listed no segments.");
            Assert.Contains("seg_", text);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    private static string? FindFfmpeg()
    {
        foreach (var name in new[] { "ffmpeg", "/usr/bin/ffmpeg" })
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = name,
                    Arguments = "-version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null && p.WaitForExit(5000) && p.ExitCode == 0)
                    {
                        return name;
                    }
                }
            }
            catch (Exception)
            {
            }
        }
        return null;
    }

    private static void Run(string ffmpeg, string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using (var p = Process.Start(psi))
        {
            Assert.NotNull(p);
            string err = p.StandardError.ReadToEnd();
            Assert.True(p.WaitForExit(30000), "ffmpeg timed out");
            Assert.True(p.ExitCode == 0, err);
        }
    }
}
