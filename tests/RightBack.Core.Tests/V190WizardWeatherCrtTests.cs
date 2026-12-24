using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.LiveTv;
using RightBack.Core.Onboarding;
using RightBack.Core.Weather;
using Xunit;

namespace RightBack.Core.Tests
{
    public sealed class V190WizardWeatherCrtTests
    {
        // ============================================================
        // 1. First-Run Setup Wizard (Onboarding)
        // ============================================================

        [Fact]
        public void SetupWizard_BuildsRecommendation_ForHdCrtAndZip()
        {
            var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
            {
                ZipCode = "12590",
                DisplayProfile = "hd-crt",
                FillerLibraryName = "Filler",
                FillerClipCount = 200,
                VideoLibraryCount = 2,
                IncludeClassicCablePresets = true,
                IncludeLocalStations = true,
                IncludeLocalWeather = true,
                IncludeTvGuideChannel = true
            });

            Assert.Equal("12590", rec.ZipCode);
            Assert.Equal("hd-crt", rec.DisplayProfile);
            Assert.Equal("hd-crt", rec.RecommendedStreamProfile);
            Assert.Equal("1080i", rec.HdCrtResolutionMode);
            Assert.False(rec.HdCrtAvoidUpscalingSd);
            Assert.True(rec.EnableClosedCaptions608);
            Assert.True(rec.EnableLocalWeather);
            Assert.True(rec.EnableWeatherChannel);
            Assert.True(rec.EnableTvGuideChannel);
            Assert.True(rec.LocalStationCount > 0);
            Assert.True(rec.CableChannelCount > 0);
            Assert.Equal(rec.LocalStationCount + rec.CableChannelCount + rec.HolidayChannelCount, rec.RecommendedChannelCount);
            Assert.True(rec.HolidayChannelCount > 0);
            Assert.Empty(rec.Warnings);

            // Ensure no duplicate channel IDs or channel numbers
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nums = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ch in rec.RecommendedChannels)
            {
                Assert.True(ids.Add(ch.Id), "Duplicate channel id: " + ch.Id);
                Assert.True(nums.Add(ch.Number), "Duplicate channel number: " + ch.Number);
            }
        }

        [Fact]
        public void SetupWizard_WarnsWhenFillerAndLibrariesAreEmpty()
        {
            var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
            {
                ZipCode = "",
                DisplayProfile = "sd-crt",
                FillerLibraryName = "Commercials",
                FillerClipCount = 0,
                VideoLibraryCount = 0,
                IncludeLocalWeather = true
            });

            Assert.Equal("sd-crt", rec.DisplayProfile);
            Assert.Equal("crt", rec.RecommendedStreamProfile);
            Assert.Contains(rec.Warnings, w => w.IndexOf("Commercials", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(rec.Warnings, w => w.IndexOf("media library", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Contains(rec.Warnings, w => w.IndexOf("ZIP", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        [Fact]
        public void SetupWizard_MergeChannels_PreservesExistingAndResolvesNumberCollision()
        {
            var existing = new List<VirtualChannelDefinition>
            {
                new VirtualChannelDefinition { Id = "mtv", Number = "33", Name = "My Custom MTV", Enabled = true },
                new VirtualChannelDefinition { Id = "custom-1", Number = "42", Name = "Custom 42", Enabled = true }
            };
            var recommended = new List<VirtualChannelDefinition>
            {
                new VirtualChannelDefinition { Id = "mtv", Number = "33", Name = "Preset MTV", Enabled = true },
                new VirtualChannelDefinition { Id = "cartoon-network", Number = "42", Name = "Cartoon Network", Enabled = true }
            };

            int added;
            var merged = SetupWizardPlanner.MergeChannels(existing, recommended, replaceExisting: false, out added);

            Assert.Equal(1, added);
            Assert.Equal(3, merged.Count);
            Assert.Equal("My Custom MTV", merged[0].Name);
            var cn = merged.Find(c => c.Id == "cartoon-network");
            Assert.NotNull(cn);
            Assert.NotEqual("42", cn.Number);
        }

        // ============================================================
        // 2. Free NOAA/NWS Local Weather & Weather Channel
        // ============================================================

        [Fact]
        public void ZipCoordinateLookup_ResolvesExactAndPrefixZips()
        {
            var exact = ZipCoordinateLookup.Resolve("12590");
            Assert.NotNull(exact);
            Assert.Equal("Wappingers Falls", exact.City);
            Assert.Equal("NY", exact.State);

            var prefix = ZipCoordinateLookup.Resolve("97209");
            Assert.NotNull(prefix);
            Assert.Equal("OR", prefix.State);

            Assert.Null(ZipCoordinateLookup.Resolve("not-a-zip"));
        }

        [Fact]
        public async Task LocalWeatherService_FetchesCachesAndDegradesGracefully()
        {
            int fetchCount = 0;
            var now = new DateTime(2026, 12, 21, 18, 0, 0, DateTimeKind.Utc);
            var pointsJson = "{\"properties\":{\"forecast\":\"https://api.weather.gov/gridpoints/ALY/60,15/forecast\",\"relativeLocation\":{\"properties\":{\"city\":\"Wappingers Falls\",\"state\":\"NY\"}}}}";
            var forecastJson = "{\"properties\":{\"periods\":[{\"name\":\"Tonight\",\"temperature\":28,\"temperatureUnit\":\"F\",\"windSpeed\":\"8 mph\",\"windDirection\":\"NW\",\"shortForecast\":\"Partly Cloudy\",\"isDaytime\":false},{\"name\":\"Tuesday\",\"temperature\":39,\"temperatureUnit\":\"F\",\"windSpeed\":\"10 mph\",\"windDirection\":\"W\",\"shortForecast\":\"Mostly Sunny\",\"isDaytime\":true}]}}";

            var svc = new LocalWeatherService(
                (url, ct) =>
                {
                    fetchCount++;
                    return Task.FromResult(url.Contains("/points/") ? pointsJson : forecastJson);
                },
                () => now);

            var first = await svc.GetForecastAsync("12590", 30);
            Assert.True(first.IsLive);
            Assert.False(first.FromCache);
            Assert.Equal("Wappingers Falls, NY", first.LocationLabel);
            Assert.Equal(28, first.CurrentTemperature);
            Assert.Equal("Partly Cloudy", first.ShortConditions);
            Assert.Equal("NW 8 mph", first.WindSummary);
            Assert.Equal(2, first.ForecastPeriods.Count);
            Assert.Equal(2, fetchCount);

            // Second call within TTL comes from cache
            var cached = await svc.GetForecastAsync("12590", 30);
            Assert.True(cached.FromCache);
            Assert.Equal(2, fetchCount);

            // Force refresh hits API again
            var refreshed = await svc.GetForecastAsync("12590", 30, forceRefresh: true);
            Assert.False(refreshed.FromCache);
            Assert.Equal(4, fetchCount);

            // Non-US / invalid ZIP degrades gracefully without throwing
            var invalid = await svc.GetForecastAsync("SW1A 1AA", 30);
            Assert.False(invalid.IsLive);
            Assert.Contains("US ZIP", invalid.StatusMessage);
        }

        [Fact]
        public void WeatherSlideRenderer_BuildsCardLinesAndAutoShiftsChannelNumber()
        {
            var snap = new LocalWeatherSnapshot
            {
                ZipCode = "12590",
                LocationLabel = "Wappingers Falls, NY",
                CurrentTemperature = 34,
                TemperatureUnit = "F",
                ShortConditions = "Mostly Clear",
                WindSummary = "NW 7 mph",
                IsLive = true,
                ForecastPeriods = new List<WeatherForecastPeriod>
                {
                    new WeatherForecastPeriod { Name = "Tonight", Temperature = 26, TemperatureUnit = "F", ShortForecast = "Clear" },
                    new WeatherForecastPeriod { Name = "Tomorrow", Temperature = 41, TemperatureUnit = "F", ShortForecast = "Sunny" }
                }
            };

            var lines = WeatherSlideRenderer.BuildCardLines(snap, new DateTime(2026, 12, 21, 20, 8, 0));
            Assert.True(lines.Count >= 5);
            Assert.Contains("WAPPINGERS FALLS, NY", lines[0]);
            Assert.Contains("34 F", lines[2]);

            var existing = new List<VirtualChannelDefinition>
            {
                new VirtualChannelDefinition { Id = "tnt", Number = "36", Enabled = true }
            };
            var ch = WeatherSlideRenderer.CreateChannelDefinition("36", existing);
            Assert.Equal("weather-local", ch.Id);
            Assert.Equal("37", ch.Number);
        }

        // ============================================================
        // 3. Rolling TV Guide / Prevue Channel
        // ============================================================

        [Fact]
        public void TvGuideChannelBuilder_OrdersListingsAndShiftsConflictingSlot()
        {
            var existing = new List<VirtualChannelDefinition>
            {
                new VirtualChannelDefinition { Id = "ch99", Number = "99", Enabled = true }
            };
            var guideDef = TvGuideChannelBuilder.CreateChannelDefinition("99", "Prevue Guide", existing);
            Assert.Equal("tv-guide", guideDef.Id);
            Assert.Equal("100", guideDef.Number);
            Assert.Equal("Prevue Guide", guideDef.Name);

            var sorted = TvGuideChannelBuilder.BuildListings(new[]
            {
                new TvGuideListingRow { ChannelNumber = "203", ChannelName = "Nickelodeon", NowPlaying = "Rugrats", NextUp = "Doug" },
                new TvGuideListingRow { ChannelNumber = "4", ChannelName = "WNBC", NowPlaying = "Seinfeld", NextUp = "Friends" },
                new TvGuideListingRow { ChannelNumber = "36", ChannelName = "TNT", NowPlaying = "", NextUp = "" }
            });

            Assert.Equal(3, sorted.Count);
            Assert.Equal("4", sorted[0].ChannelNumber);
            Assert.Equal("36", sorted[1].ChannelNumber);
            Assert.Equal("Off Air", sorted[1].NowPlaying);
            Assert.Equal("203", sorted[2].ChannelNumber);
        }

        // ============================================================
        // 4. Multi-Audio, Subtitles & Date-Range Content Filtering
        // ============================================================

        [Fact]
        public void ChannelContentFilter_DateRange_FiltersByMinAndMaxYear()
        {
            var items = new List<LiveTvContentItem>
            {
                new LiveTvContentItem { ItemId = "1", Title = "1978 Classic", ProductionYear = 1978 },
                new LiveTvContentItem { ItemId = "2", Title = "1989 Hit", ProductionYear = 1989 },
                new LiveTvContentItem { ItemId = "3", Title = "1995 Sitcom", ProductionYear = 1995 },
                new LiveTvContentItem { ItemId = "4", Title = "2012 Drama", ProductionYear = 2012 },
                new LiveTvContentItem { ItemId = "5", Title = "Unknown Year", ProductionYear = null }
            };

            var ch = new VirtualChannelDefinition
            {
                Id = "90s-tv",
                MinYear = 1985,
                MaxYear = 1999
            };

            Assert.True(ChannelContentFilter.HasFilters(ch));
            Assert.True(ch.HasDateRangeFilter);

            var result = ChannelContentFilter.Apply(items, ch);
            Assert.True(result.FilterActive);
            Assert.Equal(2, result.Items.Count);
            Assert.Equal("2", result.Items[0].ItemId);
            Assert.Equal("3", result.Items[1].ItemId);

            // Swapped min/max still works safely
            var swapped = new VirtualChannelDefinition { Id = "swapped", MinYear = 1999, MaxYear = 1985 };
            Assert.Equal(2, ChannelContentFilter.Apply(items, swapped).Items.Count);

            // Signature changes when date range changes
            var ch2 = new VirtualChannelDefinition { Id = "90s-tv", MinYear = 1990, MaxYear = 1999 };
            Assert.NotEqual(ChannelContentFilter.Signature(ch), ChannelContentFilter.Signature(ch2));
        }

        [Fact]
        public void ChannelPackExchange_RoundTripsV190TrackAndDateRangeFields()
        {
            var channels = new List<VirtualChannelDefinition>
            {
                new VirtualChannelDefinition
                {
                    Id = "anime-90s",
                    Number = "220",
                    Name = "90s Anime",
                    PreferredAudioLanguage = "jpn",
                    PreferredSubtitleLanguage = "eng",
                    BurnInSubtitles = true,
                    MinYear = 1990,
                    MaxYear = 1999,
                    Enabled = true
                }
            };

            var doc = ChannelPackExchange.Export(channels, null, null, "1.9.0", DateTime.UtcNow);
            var json = ChannelPackExchange.Serialize(doc);
            ChannelPackDocument pack;
            string err;
            Assert.True(ChannelPackExchange.TryDeserialize(json, out pack, out err), err);
            Assert.NotNull(pack);
            Assert.Single(pack.Channels);
            var ch = pack.Channels[0];
            Assert.Equal("jpn", ch.PreferredAudioLanguage);
            Assert.Equal("eng", ch.PreferredSubtitleLanguage);
            Assert.True(ch.BurnInSubtitles);
            Assert.Equal(1990, ch.MinYear);
            Assert.Equal(1999, ch.MaxYear);
        }

        [Fact]
        public void LiveTvFfmpegArgs_MultiAudioSubtitleAndCea608_GeneratedCorrectly()
        {
            var track = new LiveTvTrackOptions
            {
                PreferredAudioLanguage = "spa",
                PreferredSubtitleLanguage = "eng",
                BurnInSubtitles = false,
                EnableClosedCaptions608 = true
            };

            var contentArgs = LiveTvFfmpegArgs.BuildSegmentArguments(
                "/media/show.mkv", 0, 60, 0,
                LiveTvStreamProfile.Default,
                HardwareAccelResolution.SoftwareDefault,
                null, SegmentKind.Content, null, null, null, track);

            Assert.Contains("-map 0:a:m:language:spa:? -map 0:a:0?", contentArgs);
            Assert.Contains("-map 0:s:m:language:eng:? -c:s copy", contentArgs);
            Assert.Contains("-a53cc 1", contentArgs);

            // Filler segments should NOT apply show audio/subtitle language preferences
            var fillerArgs = LiveTvFfmpegArgs.BuildSegmentArguments(
                "/filler/ad.mp4", 0, 30, 60,
                LiveTvStreamProfile.Default,
                HardwareAccelResolution.SoftwareDefault,
                null, SegmentKind.Filler, null, null, null, track);

            Assert.DoesNotContain("m:language:spa", fillerArgs);
            Assert.Contains("-map 0:a:0?", fillerArgs);

            // VAAPI omits -a53cc 1 so builds without VAAPI a53cc support never fail
            var vaapiHw = new HardwareAccelResolution { EffectiveMode = HardwareAccelMode.Vaapi, VaapiDevicePath = "/dev/dri/renderD128" };
            var vaapiArgs = LiveTvFfmpegArgs.BuildSegmentArguments(
                "/media/show.mkv", 0, 60, 0,
                LiveTvStreamProfile.Default, vaapiHw,
                null, SegmentKind.Content, null, null, null, track);
            Assert.DoesNotContain("-a53cc 1", vaapiArgs);
        }

        [Fact]
        public void ClosedCaptionArgs_BurnInSubtitlesAndSidecarSupport()
        {
            var burnOpts = new LiveTvTrackOptions
            {
                PreferredSubtitleLanguage = "eng",
                BurnInSubtitles = true,
                SidecarSubtitlePath = "/media/show.en.srt"
            };
            var args = LiveTvFfmpegArgs.BuildSegmentArguments(
                "/media/show.mkv", 0, 60, 0,
                LiveTvStreamProfile.CrtNtsc,
                HardwareAccelResolution.SoftwareDefault,
                null, SegmentKind.Content, p => p == "/media/show.en.srt", null, null, burnOpts);

            Assert.Contains("subtitles='/media/show.en.srt'", args);
            Assert.DoesNotContain("-c:s copy", args);
        }

        // ============================================================
        // 5. Real ffmpeg execution verification (TV Guide, Weather, Multi-Audio, CEA-608)
        // ============================================================

        [Fact]
        public void RealFfmpeg_RendersTvGuideWeatherMultiAudioAndA53ccCleanly()
        {
            var ffmpeg = File.Exists("/usr/bin/ffmpeg") ? "/usr/bin/ffmpeg" : null;
            if (ffmpeg == null)
            {
                return;
            }

            // 1) Rolling TV Guide channel (CRT profile, 1 second)
            var guideArgs = TvGuideChannelBuilder.BuildFfmpegArguments(
                new[]
                {
                    new TvGuideListingRow { ChannelNumber = "4", ChannelName = "WNBC", NowPlaying = "Seinfeld", NextUp = "Friends" },
                    new TvGuideListingRow { ChannelNumber = "203", ChannelName = "Nickelodeon", NowPlaying = "Rugrats", NextUp = "Doug" }
                },
                new DateTime(2026, 12, 21, 21, 30, 0),
                durationSeconds: 1.0,
                timelineOffsetSeconds: 0,
                profile: LiveTvStreamProfile.CrtNtsc);

            var guideBytes = RunFfmpegToMemory(ffmpeg, guideArgs);
            Assert.True(guideBytes.Length > 4096, "TV Guide CRT MPEG-TS output too small: " + guideBytes.Length);
            Assert.Equal(0x47, guideBytes[0]); // MPEG-TS sync byte

            // 2) Local on the 8s Weather card (Default 720p profile, 1 second)
            var weatherArgs = WeatherSlideRenderer.BuildWeatherStreamArguments(
                new LocalWeatherSnapshot
                {
                    ZipCode = "12590",
                    LocationLabel = "Wappingers Falls, NY",
                    CurrentTemperature = 32,
                    TemperatureUnit = "F",
                    ShortConditions = "Partly Cloudy",
                    WindSummary = "NW 8 mph",
                    IsLive = true,
                    ForecastPeriods = new List<WeatherForecastPeriod>
                    {
                        new WeatherForecastPeriod { Name = "Tonight", Temperature = 24, TemperatureUnit = "F", ShortForecast = "Clear" }
                    }
                },
                new DateTime(2026, 12, 21, 21, 8, 0),
                durationSeconds: 1.0,
                profile: LiveTvStreamProfile.Default);

            var weatherBytes = RunFfmpegToMemory(ffmpeg, weatherArgs);
            Assert.True(weatherBytes.Length > 4096, "Weather MPEG-TS output too small: " + weatherBytes.Length);
            Assert.Equal(0x47, weatherBytes[0]);

            // 3) Multi-audio language fallback + CEA-608 (-a53cc 1) on a synthetic file
            var tmpInput = Path.Combine(Path.GetTempPath(), "wbrb_v190_test_" + Guid.NewGuid().ToString("N") + ".ts");
            try
            {
                File.WriteAllBytes(tmpInput, weatherBytes);
                var segArgs = LiveTvFfmpegArgs.BuildSegmentArguments(
                    tmpInput, 0, 1.0, 0,
                    LiveTvStreamProfile.Default,
                    HardwareAccelResolution.SoftwareDefault,
                    null, SegmentKind.Content, File.Exists, null, null,
                    new LiveTvTrackOptions
                    {
                        PreferredAudioLanguage = "jpn", // absent -> must safely fall back to 0:a:0?
                        EnableClosedCaptions608 = true  // emits -a53cc 1
                    });

                var segBytes = RunFfmpegToMemory(ffmpeg, segArgs);
                Assert.True(segBytes.Length > 4096, "Multi-audio + a53cc MPEG-TS output too small: " + segBytes.Length);
                Assert.Equal(0x47, segBytes[0]);
            }
            finally
            {
                try { if (File.Exists(tmpInput)) File.Delete(tmpInput); } catch (Exception) { }
            }
        }

        private static byte[] RunFfmpegToMemory(string ffmpegPath, string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var proc = Process.Start(psi)!)
            using (var ms = new MemoryStream())
            {
                var errTask = proc.StandardError.ReadToEndAsync();
                proc.StandardOutput.BaseStream.CopyTo(ms);
                proc.WaitForExit(30000);
                var stderr = errTask.GetAwaiter().GetResult();
                Assert.True(proc.ExitCode == 0, "ffmpeg failed (exit " + proc.ExitCode + "): " + stderr + " | args: " + arguments);
                return ms.ToArray();
            }
        }
    }
}
