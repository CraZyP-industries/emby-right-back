using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using RightBack.Core.LiveTv;
using RightBack.Core.Weather;
using Xunit;

namespace RightBack.Core.Tests
{
    public class LocalAuditV1155RegressionTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
            {
                dir = dir.Parent;
            }
            return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }

        private static string ExtractVfArgument(string ffmpegArgs)
        {
            const string marker = " -vf \"";
            int start = ffmpegArgs.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0, "Missing -vf argument in: " + ffmpegArgs);
            int contentStart = start + marker.Length;
            int tail = ffmpegArgs.IndexOf("\" -c:v ", contentStart, StringComparison.Ordinal);
            if (tail < 0)
            {
                tail = ffmpegArgs.IndexOf("\" -", contentStart, StringComparison.Ordinal);
            }
            Assert.True(tail > contentStart, "Could not locate end of -vf argument in: " + ffmpegArgs);
            return ffmpegArgs.Substring(contentStart, tail - contentStart);
        }

        // Finding #1 & #2: Emby SetupWizard and HolidayPresets Apply require Admin role
        [Fact]
        public void Emby_SetupWizardAndHolidayPresetsApply_RequireAdminRole()
        {
            var root = RepoRoot();
            var wizard = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "SetupWizardService.cs"));
            var holiday = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "HolidayPresetService.cs"));

            Assert.Matches(
                new Regex(@"\[Route\(""/RightBack/SetupWizard/Status""[^\]]*\]\s*\[Authenticated\(Roles\s*=\s*""Admin""\)\]", RegexOptions.Singleline),
                wizard);
            Assert.Matches(
                new Regex(@"\[Route\(""/RightBack/SetupWizard/Apply""[^\]]*\]\s*\[Authenticated\(Roles\s*=\s*""Admin""\)\]", RegexOptions.Singleline),
                wizard);
            Assert.Matches(
                new Regex(@"\[Route\(""/RightBack/HolidayPresets/Apply""[^\]]*\]\s*\[Authenticated\(Roles\s*=\s*""Admin""\)\]", RegexOptions.Singleline),
                holiday);
        }

        // Finding #3: Unescaped double quotes in FFmpeg -vf "..." drawtext arguments
        [Fact]
        public void WeatherSlideRenderer_And_TvGuide_NeverEmitUnescapedDoubleQuotesInVf()
        {
            var now = new DateTime(2026, 12, 26, 20, 0, 0);
            var snap = new LocalWeatherSnapshot
            {
                ZipCode = "10001",
                LocationLabel = "New \"Big Apple\" York, NY",
                IsLive = true,
                CurrentTemperature = 42,
                StatusMessage = "Severe \"Winter\" Storm Warning"
            };

            string weatherArgs = WeatherSlideRenderer.BuildWeatherStreamArguments(snap, now, 10, 0, LiveTvStreamProfile.Default);
            string weatherVf = ExtractVfArgument(weatherArgs);
            Assert.DoesNotContain("\"", weatherVf);

            var rows = new[]
            {
                new TvGuideListingRow
                {
                    ChannelNumber = "4",
                    ChannelName = "NBC \"4\"",
                    NowPlaying = "\"Weird Al\" Yankovic Live",
                    NextUp = "The \"Pilot\""
                }
            };
            string guideArgs = TvGuideChannelBuilder.BuildFfmpegArguments(rows, now, 10, 0, LiveTvStreamProfile.Default);
            string guideVf = ExtractVfArgument(guideArgs);
            Assert.DoesNotContain("\"", guideVf);
        }

        [Fact]
        public void DrawtextFontProvider_RejectsOrStripsDoubleQuotes()
        {
            Assert.DoesNotContain("\"", DrawtextFontProvider.EscapeFontFilePath("/tmp/bad\"quote/font.ttf"));
            Assert.Equal(string.Empty, DrawtextFontProvider.BuildFontFileOption("/tmp/bad\"quote/font.ttf"));
        }

        // Finding #4: BreakChapterCache must not poison stamp when reload throws
        [Fact]
        public void BreakChapterCache_RetriesReload_AfterTransientReaderException()
        {
            var cache = new BreakChapterCache();
            var initial = cache.GetOrRead("item-1", 100L, () => new List<double> { 10.0, 20.0 });
            Assert.Equal(new[] { 10.0, 20.0 }, initial);
            Assert.Equal(1, cache.HostReads);

            Assert.Throws<InvalidOperationException>(() =>
                cache.GetOrRead("item-1", 200L, () => throw new InvalidOperationException("transient DB error")));
            Assert.Equal(2, cache.HostReads);

            // Subsequent request with the same new stamp (200L) must invoke reader() again, not return stale [10, 20].
            var refreshed = cache.GetOrRead("item-1", 200L, () => new List<double> { 15.0, 30.0 });
            Assert.Equal(new[] { 15.0, 30.0 }, refreshed);
            Assert.Equal(3, cache.HostReads);
        }

        // Finding #5: ChannelLanguageTags must split on the first unquoted comma, not the last
        [Fact]
        public void ChannelLanguageTags_InsertTvgLanguage_PreservesCommasInChannelDisplayName()
        {
            string m3u = string.Join("\n", new[]
            {
                "#EXTM3U",
                "#EXTINF:-1 tvg-id=\"nbc4\" group-title=\"News, Local\",NBC 4, New York",
                "http://example.invalid/nbc4.ts",
                "#EXTINF:-1 tvg-id=\"nws\",News, Weather & Sports",
                "http://example.invalid/nws.ts"
            });

            var parsed = M3uProxyRewriter.ParseEntries(m3u);
            Assert.Equal(2, parsed.Count);
            var channels = new[]
            {
                new ChannelLanguageInspected { SourceId = "src1", Key = ChannelLanguageFilter.ChannelKey("src1", parsed[0]), Language = "en" },
                new ChannelLanguageInspected { SourceId = "src1", Key = ChannelLanguageFilter.ChannelKey("src1", parsed[1]), Language = "en" }
            };

            string stamped = ChannelLanguageTags.StampM3u(m3u, channels);

            Assert.Contains("#EXTINF:-1 tvg-id=\"nbc4\" group-title=\"News, Local\" tvg-language=\"en\",NBC 4, New York", stamped);
            Assert.Contains("#EXTINF:-1 tvg-id=\"nws\" tvg-language=\"en\",News, Weather & Sports", stamped);
        }

        // Finding #7: XmltvMerger.DecompressIfGzipped enforces decompressed size cap
        [Fact]
        public void XmltvMerger_DecompressIfGzipped_EnforcesMaxDecompressedBytes()
        {
            // Highly compressible payload: 100 KB of repeated ASCII compresses to < 1 KB.
            string largeXml = "<tv>" + new string('A', 100_000) + "</tv>";
            byte[] gzipped;
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                using (var sw = new StreamWriter(gz, System.Text.Encoding.UTF8))
                {
                    sw.Write(largeXml);
                }
                gzipped = ms.ToArray();
            }

            Assert.True(gzipped.Length < 2048, "Expected compressed payload to be small.");

            // Under the cap succeeds
            string ok = XmltvMerger.DecompressIfGzipped(gzipped, 200_000);
            Assert.Equal(largeXml, ok);

            // Over the cap throws InvalidDataException instead of reading unbounded bytes
            Assert.Throws<InvalidDataException>(() => XmltvMerger.DecompressIfGzipped(gzipped, 8_192));

            // Plain uncompressed payload over the cap also throws
            byte[] plain = System.Text.Encoding.UTF8.GetBytes(largeXml);
            Assert.Throws<InvalidDataException>(() => XmltvMerger.DecompressIfGzipped(plain, 8_192));
        }

        // Finding #10: LiveTvOverlayRenderer.WritePng sets ArgumentException.ParamName correctly
        [Fact]
        public void LiveTvOverlayRenderer_WritePng_ThrowsArgumentExceptionWithDirectoryParamName()
        {
            var ex = Assert.Throws<ArgumentException>(() =>
                LiveTvOverlayRenderer.WritePng("   ", "bug.png", Array.Empty<byte>()));
            Assert.Equal("directory", ex.ParamName);
            Assert.Contains("Overlay directory is required", ex.Message);
        }

        // Findings #6, #8, #9: Emby host session manager safety contracts
        [Fact]
        public void Emby_SessionManagers_EnforceAuditSafetyContracts()
        {
            var root = RepoRoot();
            var onDemand = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "LiveTv", "OnDemandSessionManager.cs"));
            var hlsMgr = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "LiveTv", "LiveTvHlsSessionManager.cs"));

            // #6: GetOrStartHls checks _disposed and _sessions.ContainsKey
            Assert.Contains("if (_disposed || !_sessions.ContainsKey(session.SessionId))", onDemand);
            // #9: OnDemandMpegTsStream.Dispose does not re-instantiate OnDemandSessionManager.Instance
            Assert.DoesNotContain("OnDemandSessionManager.Instance.EndMpegTs", onDemand);
            Assert.Contains("OnDemandSessionManager.TryGetExisting()", onDemand);
            // #8: LiveTvHlsSessionManager.GetOrStart does not call blocking DisposeVictim(PopVictimLocked(...)) inside lock
            Assert.DoesNotContain("DisposeVictim(PopVictimLocked(", hlsMgr);
            Assert.DoesNotContain("existing.Dispose();", hlsMgr);
        }
    }
}
