using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.LiveTv;
using RightBack.Core.Weather;
using Xunit;

namespace RightBack.Core.Tests
{
    public class V191CacheGzipWeatherThemesTests
    {
        private static string RepoRoot()
        {
            var dir = AppContext.BaseDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (File.Exists(Path.Combine(dir, "CHANGELOG.md")) && Directory.Exists(Path.Combine(dir, "src")))
                {
                    return dir;
                }
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new InvalidOperationException("Could not locate repository root.");
        }

        [Fact]
        public void ClientResponseCache_MissThenFreshHitThenInvalidate()
        {
            DateTime now = new DateTime(2026, 12, 22, 4, 0, 0, DateTimeKind.Utc);
            var cache = new ClientResponseCache(
                freshTtl: TimeSpan.FromSeconds(30),
                staleWindow: TimeSpan.FromMinutes(5),
                utcNow: () => now);

            int builds = 0;
            string key = ClientResponseCache.BuildLineupCacheKey("http://192.168.1.244:9096/emby", null, true, false, null);

            var r1 = cache.GetOrAdd(key, () =>
            {
                builds++;
                return System.Text.Encoding.UTF8.GetBytes("{\"TotalChannels\":23,\"Build\":1}");
            });
            Assert.Equal(ClientCacheStatus.Miss, r1.Status);
            Assert.Equal("MISS", r1.CacheHeaderValue);
            Assert.Equal(1, builds);

            now = now.AddSeconds(15);
            var r2 = cache.GetOrAdd(key, () =>
            {
                builds++;
                return System.Text.Encoding.UTF8.GetBytes("{\"TotalChannels\":23,\"Build\":2}");
            });
            Assert.Equal(ClientCacheStatus.Hit, r2.Status);
            Assert.Equal("HIT", r2.CacheHeaderValue);
            Assert.Equal(1, builds);
            Assert.Equal(r1.UncompressedBytes, r2.UncompressedBytes);

            cache.InvalidateAll();
            Assert.Equal(0, cache.EntryCount);

            var r3 = cache.GetOrAdd(key, () =>
            {
                builds++;
                return System.Text.Encoding.UTF8.GetBytes("{\"TotalChannels\":24,\"Build\":3}");
            });
            Assert.Equal(ClientCacheStatus.Miss, r3.Status);
            Assert.Equal(2, builds);
            Assert.Contains("\"TotalChannels\":24", System.Text.Encoding.UTF8.GetString(r3.UncompressedBytes));
        }

        [Fact]
        public void ClientResponseCache_StaleWhileRevalidateReturnsImmediatelyAndRefreshesInBackground()
        {
            DateTime now = new DateTime(2026, 12, 22, 4, 0, 0, DateTimeKind.Utc);
            var cache = new ClientResponseCache(
                freshTtl: TimeSpan.FromSeconds(30),
                staleWindow: TimeSpan.FromMinutes(5),
                utcNow: () => now);

            int builds = 0;
            var refreshedSignal = new ManualResetEventSlim(false);
            string key = ClientResponseCache.BuildTopShelfCacheKey("http://192.168.1.244:9096/emby", 12);

            var cold = cache.GetOrAdd(key, () =>
            {
                int n = Interlocked.Increment(ref builds);
                return System.Text.Encoding.UTF8.GetBytes("{\"Version\":" + n + "}");
            });
            Assert.Equal(ClientCacheStatus.Miss, cold.Status);
            Assert.Equal("{\"Version\":1}", System.Text.Encoding.UTF8.GetString(cold.UncompressedBytes));

            now = now.AddSeconds(45);
            var stale = cache.GetOrAdd(key, () =>
            {
                int n = Interlocked.Increment(ref builds);
                var payload = System.Text.Encoding.UTF8.GetBytes("{\"Version\":" + n + "}");
                refreshedSignal.Set();
                return payload;
            });
            Assert.Equal(ClientCacheStatus.Stale, stale.Status);
            Assert.Equal("STALE", stale.CacheHeaderValue);
            Assert.Equal("{\"Version\":1}", System.Text.Encoding.UTF8.GetString(stale.UncompressedBytes));

            Assert.True(refreshedSignal.Wait(TimeSpan.FromSeconds(5)), "Background refresh did not run within 5s.");

            ClientCacheResult? fresh = null;
            for (int i = 0; i < 40; i++)
            {
                fresh = cache.GetOrAdd(key, () => System.Text.Encoding.UTF8.GetBytes("{\"Version\":999}"));
                if (fresh.Status == ClientCacheStatus.Hit && System.Text.Encoding.UTF8.GetString(fresh.UncompressedBytes) == "{\"Version\":2}")
                {
                    break;
                }
                Thread.Sleep(25);
            }

            Assert.NotNull(fresh);
            Assert.Equal(ClientCacheStatus.Hit, fresh!.Status);
            Assert.Equal("{\"Version\":2}", System.Text.Encoding.UTF8.GetString(fresh!.UncompressedBytes));
            Assert.Equal(2, builds);
        }

        [Fact]
        public async Task ClientResponseCache_SingleFlightDeduplicatesConcurrentColdRequests()
        {
            var cache = new ClientResponseCache(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
            int buildCalls = 0;
            var startGate = new ManualResetEventSlim(false);
            string key = ClientResponseCache.BuildLineupCacheKey("http://emby:9096", "all", true, false, 500);

            var tasks = new Task<ClientCacheResult>[8];
            for (int i = 0; i < tasks.Length; i++)
            {
                tasks[i] = Task.Run(() =>
                {
                    startGate.Wait();
                    return cache.GetOrAdd(key, () =>
                    {
                        Interlocked.Increment(ref buildCalls);
                        Thread.Sleep(80);
                        return System.Text.Encoding.UTF8.GetBytes("{\"Coalesced\":true,\"Channels\":350}");
                    });
                });
            }

            startGate.Set();
            var results = await Task.WhenAll(tasks);

            Assert.Equal(1, buildCalls);
            int misses = 0;
            int hits = 0;
            foreach (var r in results)
            {
                Assert.Equal("{\"Coalesced\":true,\"Channels\":350}", System.Text.Encoding.UTF8.GetString(r.UncompressedBytes));
                if (r.Status == ClientCacheStatus.Miss) misses++;
                else if (r.Status == ClientCacheStatus.Hit) hits++;
            }
            Assert.Equal(1, misses);
            Assert.Equal(7, hits);
        }

        [Fact]
        public async Task ClientResponseCache_SingleFlightSurvivesLateColdCallers()
        {
            // A caller can miss the empty cache, then arrive after the builder has
            // stored the entry and removed the in-flight marker. That caller must
            // read the stored entry instead of starting a second build.
            for (int round = 0; round < 80; round++)
            {
                var cache = new ClientResponseCache(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
                int buildCalls = 0;
                var startGate = new ManualResetEventSlim(false);
                string key = "late-cold|" + round;
                var tasks = new Task<ClientCacheResult>[24];
                for (int i = 0; i < tasks.Length; i++)
                {
                    tasks[i] = Task.Run(() =>
                    {
                        startGate.Wait();
                        return cache.GetOrAdd(key, () =>
                        {
                            Interlocked.Increment(ref buildCalls);
                            Thread.SpinWait(4000);
                            return System.Text.Encoding.UTF8.GetBytes("{\"Late\":true}");
                        });
                    });
                }

                startGate.Set();
                var results = await Task.WhenAll(tasks);
                Assert.Equal(1, buildCalls);
                foreach (var r in results)
                {
                    Assert.Equal("{\"Late\":true}", System.Text.Encoding.UTF8.GetString(r.UncompressedBytes));
                }
            }
        }

        [Fact]
        public void ClientResponseCache_GzipRoundTripExactParityAndHighCompressionRatio()
        {
            var sb = new StringBuilder(320 * 1024);
            sb.Append("{\"GeneratedUtc\":\"2026-12-22T04:00:00Z\",\"TotalChannels\":350,\"Channels\":[");
            for (int i = 1; i <= 350; i++)
            {
                if (i > 1) sb.Append(',');
                sb.Append("{\"Number\":\"").Append(i).Append("\",\"Name\":\"Classic Channel ").Append(i)
                  .Append("\",\"Group\":\"Retro Cable\",\"Tier\":\"cable\",\"SourceId\":\"wbrb-virtual\",\"SourceName\":\"We'll Be Right Back\",")
                  .Append("\"LogoUrl\":\"http://192.168.1.244:9096/emby/Items/12345/Images/Primary\",")
                  .Append("\"StreamUrl\":\"http://192.168.1.244:9096/emby/RightBack/LiveTv/stream/ch").Append(i).Append("\",")
                  .Append("\"HlsPath\":\"/RightBack/LiveTv/hls/ch").Append(i).Append("/live.m3u8\",")
                  .Append("\"CurrentProgram\":{\"Title\":\"Evening Sitcom Block Episode ").Append(i)
                  .Append("\",\"Description\":\"Classic half-hour broadcast with era-matched commercial breaks and station idents.\",")
                  .Append("\"StartUtc\":\"2026-12-22T04:00:00Z\",\"EndUtc\":\"2026-12-22T04:30:00Z\",\"ProgressPercent\":42.5},")
                  .Append("\"NextProgram\":{\"Title\":\"Late Night Classic ").Append(i)
                  .Append("\",\"StartUtc\":\"2026-12-22T04:30:00Z\",\"EndUtc\":\"2026-12-22T05:00:00Z\"}}");
            }
            sb.Append("]}");
            byte[] raw = System.Text.Encoding.UTF8.GetBytes(sb.ToString());

            var cache = new ClientResponseCache();
            var entry = cache.GetOrAdd("lineup|bench", () => raw);

            Assert.Equal(raw, entry.UncompressedBytes);
            Assert.True(entry.GzipBytes.Length > 0);
            Assert.Equal(0x1f, entry.GzipBytes[0]);
            Assert.Equal(0x8b, entry.GzipBytes[1]);

            double reduction = 1.0 - ((double)entry.GzipBytes.Length / raw.Length);
            Assert.True(reduction > 0.70, $"Expected >70% gzip size reduction, got {reduction:P1} ({raw.Length} -> {entry.GzipBytes.Length}).");

            byte[] decompressed = ClientResponseCache.DecompressGzip(entry.GzipBytes);
            Assert.Equal(raw, decompressed);
        }

        [Theory]
        [InlineData("gzip, deflate, br", true)]
        [InlineData("gzip", true)]
        [InlineData("GZIP;q=1.0, deflate;q=0.5", true)]
        [InlineData("br, x-gzip", true)]
        [InlineData("deflate, br", false)]
        [InlineData("gzip;q=0", false)]
        [InlineData("gzip; q=0.0, br", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void ClientResponseCache_AcceptsGzipHeaderParsing(string? header, bool expected)
        {
            Assert.Equal(expected, ClientResponseCache.AcceptsGzip(header));
        }

        [Theory]
        [InlineData("80s-crt", "weatherstar-3000", "1980s")]
        [InlineData("crt", "weatherstar-3000", "1980s")]
        [InlineData("monochrome", "weatherstar-3000", "1980s")]
        [InlineData("90s-cable", "weatherstar-4000", "1990s")]
        [InlineData("prevue", "weatherstar-4000", "1990s")]
        [InlineData("2000s-digital", "intellistar", "2000s")]
        [InlineData("digital-cable", "intellistar", "2000s")]
        [InlineData("modern-hd", "modern-hd", "Modern HD")]
        [InlineData("tvos", "modern-hd", "Modern HD")]
        [InlineData(null, "weatherstar-4000", "1990s")]
        public void WeatherChannelThemeResolver_AutoMatchesSelectedOsdTheme(string? osdTheme, string expectedThemeId, string expectedEra)
        {
            var resolved = WeatherChannelThemeResolver.Resolve("auto", osdTheme);
            Assert.Equal(expectedThemeId, resolved.Id);
            Assert.Equal(expectedEra, resolved.Era);
            Assert.StartsWith("#", resolved.BackgroundHex);
            Assert.StartsWith("#", resolved.HeaderHex);
            Assert.StartsWith("#", resolved.AccentHex);
        }

        [Theory]
        [InlineData("weatherstar-3000", "modern-hd", "weatherstar-3000", "#001f5b")]
        [InlineData("weatherstar-4000", "80s-crt", "weatherstar-4000", "#0b2d6b")]
        [InlineData("intellistar", "90s-cable", "intellistar", "#0e3b4e")]
        [InlineData("modern-hd", "80s-crt", "modern-hd", "#111827")]
        public void WeatherChannelThemeResolver_ManualOverrideTakesPrecedenceOverOsdTheme(
            string explicitMode,
            string osdTheme,
            string expectedId,
            string expectedBg)
        {
            var resolved = WeatherChannelThemeResolver.Resolve(explicitMode, osdTheme);
            Assert.Equal(expectedId, resolved.Id);
            Assert.Equal(expectedBg, resolved.BackgroundHex);
            Assert.Equal(WeatherChannelThemeResolver.NormalizeOsdTheme(osdTheme), resolved.MatchedOsdTheme);
        }

        [Fact]
        public void WeatherSlideRenderer_AllFourEraThemesProduceDistinctPalettes()
        {
            var snap = new LocalWeatherSnapshot
            {
                ZipCode = "12590",
                LocationLabel = "Wappingers Falls, NY",
                CurrentTemperature = 42,
                TemperatureUnit = "F",
                ShortConditions = "Partly Cloudy",
                WindSummary = "8 mph NW",
                ForecastPeriods = new List<WeatherForecastPeriod>
                {
                    new WeatherForecastPeriod { Name = "Tonight", Temperature = 29, TemperatureUnit = "F", ShortForecast = "Mostly Clear" },
                    new WeatherForecastPeriod { Name = "Tuesday", Temperature = 44, TemperatureUnit = "F", ShortForecast = "Sunny" }
                }
            };
            var now = new DateTime(2026, 12, 22, 8, 8, 0);

            var ws3000 = WeatherSlideRenderer.BuildWeatherStreamArguments(snap, now, 3, 0, LiveTvStreamProfile.Default, null, null, WeatherChannelThemeResolver.WeatherStar3000);
            var ws4000 = WeatherSlideRenderer.BuildWeatherStreamArguments(snap, now, 3, 0, LiveTvStreamProfile.Default, null, null, WeatherChannelThemeResolver.WeatherStar4000);
            var intelli = WeatherSlideRenderer.BuildWeatherStreamArguments(snap, now, 3, 0, LiveTvStreamProfile.Default, null, null, WeatherChannelThemeResolver.IntelliStar);
            var modern = WeatherSlideRenderer.BuildWeatherStreamArguments(snap, now, 3, 0, LiveTvStreamProfile.Default, null, null, WeatherChannelThemeResolver.ModernHd);

            Assert.Contains("color=c=#001f5b", ws3000);
            Assert.Contains("WEATHERSTAR 3000", ws3000);
            Assert.Contains("#ff8c00", ws3000);

            Assert.Contains("color=c=#0b2d6b", ws4000);
            Assert.Contains("LOCAL ON THE 8s", ws4000);
            Assert.Contains("#f5c518", ws4000);

            Assert.Contains("color=c=#0e3b4e", intelli);
            Assert.Contains("INTELLISTAR", intelli);
            Assert.Contains("#a8e6ff", intelli);

            Assert.Contains("color=c=#111827", modern);
            Assert.Contains("LOCAL WEATHER", modern);
            Assert.Contains("#38bdf8", modern);
        }

        [Fact]
        public async Task WeatherSlideRenderer_RealFfmpegRendersWeatherStar3000AndWeatherStar4000MpegTs()
        {
            if (!File.Exists("/usr/bin/ffmpeg"))
            {
                return;
            }

            var snap = new LocalWeatherSnapshot
            {
                ZipCode = "12590",
                LocationLabel = "Wappingers Falls, NY",
                CurrentTemperature = 38,
                TemperatureUnit = "F",
                ShortConditions = "Light Snow",
                WindSummary = "10 mph N",
                ForecastPeriods = new List<WeatherForecastPeriod>
                {
                    new WeatherForecastPeriod { Name = "Tonight", Temperature = 26, TemperatureUnit = "F", ShortForecast = "Snow Showers" },
                    new WeatherForecastPeriod { Name = "Tomorrow", Temperature = 36, TemperatureUnit = "F", ShortForecast = "Partly Sunny" }
                }
            };
            var now = new DateTime(2026, 12, 22, 8, 8, 0);

            var themesToVerify = new[]
            {
                (Theme: WeatherChannelThemeResolver.WeatherStar3000, Profile: LiveTvStreamProfile.CrtNtsc),
                (Theme: WeatherChannelThemeResolver.WeatherStar4000, Profile: LiveTvStreamProfile.Default),
                (Theme: WeatherChannelThemeResolver.IntelliStar, Profile: LiveTvStreamProfile.Default)
            };

            foreach (var item in themesToVerify)
            {
                string args = WeatherSlideRenderer.BuildWeatherStreamArguments(snap, now, 1.5, 0, item.Profile, null, null, item.Theme);
                var psi = new ProcessStartInfo("/usr/bin/ffmpeg", args)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var proc = Process.Start(psi)!)
                using (var ms = new MemoryStream())
                {
                    var errTask = proc.StandardError.ReadToEndAsync();
                    proc.StandardOutput.BaseStream.CopyTo(ms);
                    Assert.True(proc.WaitForExit(30000), $"ffmpeg timed out for theme {item.Theme.Id}");
                    string err = await errTask;
                    Assert.True(proc.ExitCode == 0, $"ffmpeg failed for {item.Theme.Id}: {err}");
                    byte[] bytes = ms.ToArray();
                    Assert.True(bytes.Length > 10000, $"Expected >10KB MPEG-TS for {item.Theme.Id}, got {bytes.Length}");
                    Assert.Equal(0x47, bytes[0]);
                }
            }
        }

        [Fact]
        public void ChannelPackExchange_RoundTripsOsdThemeAndWeatherThemeMode()
        {
            var settings = new ChannelPackBreakSettings
            {
                OsdTheme = WeatherChannelThemeResolver.Osd80sCrt,
                WeatherThemeMode = WeatherChannelThemeResolver.ThemeWeatherStar3000
            };
            var pack = ChannelPackExchange.Export(new List<VirtualChannelDefinition>(), null, settings, "1.9.1", DateTime.UtcNow);
            string json = ChannelPackExchange.Serialize(pack);

            ChannelPackDocument parsed;
            string err;
            Assert.True(ChannelPackExchange.TryDeserialize(json, out parsed, out err), err);
            Assert.NotNull(parsed.BreakSettings);
            Assert.Equal("80s-crt", parsed.BreakSettings.OsdTheme);
            Assert.Equal("weatherstar-3000", parsed.BreakSettings.WeatherThemeMode);
        }

        [Fact]
        public void EmbyPluginWiring_CacheGzipInvalidationAndWeatherThemesPresent()
        {
            var root = RepoRoot();
            var combined = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "CombinedLiveTvService.cs"));
            Assert.Contains("ClientResponseCache ClientCache", combined);
            Assert.Contains("Content-Encoding", combined);
            Assert.Contains("Vary", combined);
            Assert.Contains("X-Wbrb-Cache", combined);
            Assert.Contains("WarmClientCaches", combined);

            var plugin = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Plugin.cs"));
            Assert.Contains("UpdateConfiguration", plugin);
            Assert.Contains("InvalidateClientCache()", plugin);

            foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
            {
                var matches = File.ReadAllText(Path.Combine(root, "src", host, "Api", "ChannelMatchService.cs"));
                Assert.Contains("SaveConfiguration()", matches);
                Assert.Contains("ClientCache.InvalidateAll()", matches);
                var eras = File.ReadAllText(Path.Combine(root, "src", host, "Api", "StationEraService.cs"));
                Assert.Contains("ClientCache.InvalidateAll()", eras);
            }

            foreach (var host in new[] { "RightBack.Emby", "RightBack.Jellyfin" })
            {
                var matches = File.ReadAllText(Path.Combine(root, "src", host, "Api", "ChannelMatchService.cs"));
                Assert.Contains("SaveConfiguration()", matches);
                Assert.Contains("ClientCache.InvalidateAll()", matches);
                var eras = File.ReadAllText(Path.Combine(root, "src", host, "Api", "StationEraService.cs"));
                Assert.Contains("ClientCache.InvalidateAll()", eras);
            }

            var weatherSvc = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Api", "WeatherService.cs"));
            Assert.Contains("GetResolvedWeatherTheme", weatherSvc);
            Assert.Contains("WeatherTheme", weatherSvc);

            var html = File.ReadAllText(Path.Combine(root, "src", "RightBack.Emby", "Configuration", "configPage.html"));
            Assert.Contains("selOsdTheme", html);
            Assert.Contains("selWeatherThemeMode", html);
            Assert.Contains("weatherstar-3000", html);
            Assert.Contains("weatherstar-4000", html);
            Assert.Contains("intellistar", html);
        }
    }
}
