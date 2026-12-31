using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.Lineup;

namespace RightBack.Core.Weather
{
    [DataContract]
    public sealed class WeatherLocation
    {
        [DataMember(Name = "zipCode")]
        public string ZipCode { get; set; }

        [DataMember(Name = "city")]
        public string City { get; set; }

        [DataMember(Name = "state")]
        public string State { get; set; }

        [DataMember(Name = "latitude")]
        public double Latitude { get; set; }

        [DataMember(Name = "longitude")]
        public double Longitude { get; set; }

        [DataMember(Name = "source")]
        public string Source { get; set; }

        public string DisplayLabel =>
            !string.IsNullOrWhiteSpace(City) && !string.IsNullOrWhiteSpace(State)
                ? City.Trim() + ", " + State.Trim()
                : (!string.IsNullOrWhiteSpace(City) ? City.Trim() : "ZIP " + (ZipCode ?? string.Empty));
    }

    [DataContract]
    public sealed class WeatherForecastPeriod
    {
        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "temperature")]
        public int Temperature { get; set; }

        [DataMember(Name = "temperatureUnit")]
        public string TemperatureUnit { get; set; } = "F";

        [DataMember(Name = "windSpeed")]
        public string WindSpeed { get; set; }

        [DataMember(Name = "windDirection")]
        public string WindDirection { get; set; }

        [DataMember(Name = "shortForecast")]
        public string ShortForecast { get; set; }

        [DataMember(Name = "detailedForecast")]
        public string DetailedForecast { get; set; }

        [DataMember(Name = "isDaytime")]
        public bool IsDaytime { get; set; } = true;
    }

    [DataContract]
    public sealed class LocalWeatherSnapshot
    {
        [DataMember(Name = "zipCode")]
        public string ZipCode { get; set; }

        [DataMember(Name = "locationLabel")]
        public string LocationLabel { get; set; }

        [DataMember(Name = "latitude")]
        public double Latitude { get; set; }

        [DataMember(Name = "longitude")]
        public double Longitude { get; set; }

        [DataMember(Name = "fetchedAtUtc")]
        public DateTime FetchedAtUtc { get; set; }

        [DataMember(Name = "expiresAtUtc")]
        public DateTime ExpiresAtUtc { get; set; }

        [DataMember(Name = "isLive")]
        public bool IsLive { get; set; }

        [DataMember(Name = "fromCache")]
        public bool FromCache { get; set; }

        [DataMember(Name = "statusMessage")]
        public string StatusMessage { get; set; }

        [DataMember(Name = "currentTemperature")]
        public int? CurrentTemperature { get; set; }

        [DataMember(Name = "temperatureUnit")]
        public string TemperatureUnit { get; set; } = "F";

        [DataMember(Name = "shortConditions")]
        public string ShortConditions { get; set; }

        [DataMember(Name = "windSummary")]
        public string WindSummary { get; set; }

        [DataMember(Name = "forecastPeriods")]
        public List<WeatherForecastPeriod> ForecastPeriods { get; set; } = new List<WeatherForecastPeriod>();

        /// <summary>v1.9.1: resolved Weather Channel era theme matched to the selected OSD theme (or manual override).</summary>
        [DataMember(Name = "weatherTheme", EmitDefaultValue = false)]
        public WeatherChannelThemeDefinition WeatherTheme { get; set; }
    }

    /// <summary>
    /// Built-in US ZIP coordinate lookup (exact starter ZIPs + 3-digit US ZIP prefix centroids) so NWS
    /// api.weather.gov works offline-friendly with zero paid geocoding APIs or API keys.
    /// </summary>
    public static class ZipCoordinateLookup
    {
        private static readonly Dictionary<string, WeatherLocation> ExactZips = new Dictionary<string, WeatherLocation>(StringComparer.Ordinal)
        {
            ["12590"] = Loc("12590", "Wappingers Falls", "NY", 41.5965, -73.9110),
            ["12533"] = Loc("12533", "Hopewell Junction", "NY", 41.5776, -73.8037),
            ["10001"] = Loc("10001", "New York", "NY", 40.7506, -73.9972),
            ["90001"] = Loc("90001", "Los Angeles", "CA", 33.9731, -118.2479),
            ["60601"] = Loc("60601", "Chicago", "IL", 41.8853, -87.6219),
            ["19101"] = Loc("19101", "Philadelphia", "PA", 39.9526, -75.1652),
            ["75201"] = Loc("75201", "Dallas", "TX", 32.7876, -96.7994),
            ["94102"] = Loc("94102", "San Francisco", "CA", 37.7793, -122.4193),
            ["20001"] = Loc("20001", "Washington", "DC", 38.9121, -77.0170),
            ["77001"] = Loc("77001", "Houston", "TX", 29.7604, -95.3698),
            ["02101"] = Loc("02101", "Boston", "MA", 42.3601, -71.0589),
            ["30301"] = Loc("30301", "Atlanta", "GA", 33.7490, -84.3880),
            ["85001"] = Loc("85001", "Phoenix", "AZ", 33.4484, -112.0740),
            ["33601"] = Loc("33601", "Tampa", "FL", 27.9506, -82.4572),
            ["98101"] = Loc("98101", "Seattle", "WA", 47.6101, -122.3344),
            ["48201"] = Loc("48201", "Detroit", "MI", 42.3487, -83.0567),
            ["55401"] = Loc("55401", "Minneapolis", "MN", 44.9833, -93.2667),
            ["33101"] = Loc("33101", "Miami", "FL", 25.7617, -80.1918),
            ["80201"] = Loc("80201", "Denver", "CO", 39.7392, -104.9903),
            ["32801"] = Loc("32801", "Orlando", "FL", 28.5383, -81.3792),
            ["44101"] = Loc("44101", "Cleveland", "OH", 41.4993, -81.6944)
        };

        // 2-digit US ZIP prefix centroids (01..99) covering all 50 states + DC.
        private static readonly Dictionary<string, WeatherLocation> Prefix2 = new Dictionary<string, WeatherLocation>(StringComparer.Ordinal)
        {
            ["01"] = Loc("", "Springfield", "MA", 42.1015, -72.5898),
            ["02"] = Loc("", "Boston", "MA", 42.3601, -71.0589),
            ["03"] = Loc("", "Manchester", "NH", 42.9956, -71.4548),
            ["04"] = Loc("", "Portland", "ME", 43.6591, -70.2568),
            ["05"] = Loc("", "Burlington", "VT", 44.4759, -73.2121),
            ["06"] = Loc("", "Hartford", "CT", 41.7658, -72.6734),
            ["07"] = Loc("", "Newark", "NJ", 40.7357, -74.1724),
            ["08"] = Loc("", "Trenton", "NJ", 40.2206, -74.7597),
            ["10"] = Loc("", "New York", "NY", 40.7128, -74.0060),
            ["11"] = Loc("", "Long Island", "NY", 40.7891, -73.1350),
            ["12"] = Loc("", "Hudson Valley", "NY", 41.7004, -73.9210),
            ["13"] = Loc("", "Syracuse", "NY", 43.0481, -76.1474),
            ["14"] = Loc("", "Buffalo", "NY", 42.8864, -78.8784),
            ["15"] = Loc("", "Pittsburgh", "PA", 40.4406, -79.9959),
            ["16"] = Loc("", "Erie", "PA", 42.1292, -80.0851),
            ["17"] = Loc("", "Harrisburg", "PA", 40.2732, -76.8867),
            ["18"] = Loc("", "Allentown", "PA", 40.6084, -75.4902),
            ["19"] = Loc("", "Philadelphia", "PA", 39.9526, -75.1652),
            ["20"] = Loc("", "Washington", "DC", 38.9072, -77.0369),
            ["21"] = Loc("", "Baltimore", "MD", 39.2904, -76.6122),
            ["22"] = Loc("", "Arlington", "VA", 38.8816, -77.0910),
            ["23"] = Loc("", "Richmond", "VA", 37.5407, -77.4360),
            ["24"] = Loc("", "Roanoke", "VA", 37.2710, -79.9414),
            ["25"] = Loc("", "Charleston", "WV", 38.3498, -81.6326),
            ["26"] = Loc("", "Morgantown", "WV", 39.6295, -79.9559),
            ["27"] = Loc("", "Raleigh", "NC", 35.7796, -78.6382),
            ["28"] = Loc("", "Charlotte", "NC", 35.2271, -80.8431),
            ["29"] = Loc("", "Columbia", "SC", 34.0007, -81.0348),
            ["30"] = Loc("", "Atlanta", "GA", 33.7490, -84.3880),
            ["31"] = Loc("", "Savannah", "GA", 32.0809, -81.0912),
            ["32"] = Loc("", "Orlando", "FL", 28.5383, -81.3792),
            ["33"] = Loc("", "Miami", "FL", 25.7617, -80.1918),
            ["34"] = Loc("", "Tampa", "FL", 27.9506, -82.4572),
            ["35"] = Loc("", "Birmingham", "AL", 33.5186, -86.8104),
            ["36"] = Loc("", "Montgomery", "AL", 32.3792, -86.3077),
            ["37"] = Loc("", "Nashville", "TN", 36.1627, -86.7816),
            ["38"] = Loc("", "Memphis", "TN", 35.1495, -90.0490),
            ["39"] = Loc("", "Jackson", "MS", 32.2988, -90.1848),
            ["40"] = Loc("", "Louisville", "KY", 38.2527, -85.7585),
            ["41"] = Loc("", "Lexington", "KY", 38.0406, -84.5037),
            ["42"] = Loc("", "Bowling Green", "KY", 36.9685, -86.4808),
            ["43"] = Loc("", "Columbus", "OH", 39.9612, -82.9988),
            ["44"] = Loc("", "Cleveland", "OH", 41.4993, -81.6944),
            ["45"] = Loc("", "Cincinnati", "OH", 39.1031, -84.5120),
            ["46"] = Loc("", "Indianapolis", "IN", 39.7684, -86.1581),
            ["47"] = Loc("", "Bloomington", "IN", 39.1653, -86.5264),
            ["48"] = Loc("", "Detroit", "MI", 42.3314, -83.0458),
            ["49"] = Loc("", "Grand Rapids", "MI", 42.9634, -85.6681),
            ["50"] = Loc("", "Des Moines", "IA", 41.5868, -93.6250),
            ["51"] = Loc("", "Sioux City", "IA", 42.4963, -96.4049),
            ["52"] = Loc("", "Cedar Rapids", "IA", 41.9779, -91.6656),
            ["53"] = Loc("", "Milwaukee", "WI", 43.0389, -87.9065),
            ["54"] = Loc("", "Green Bay", "WI", 44.5133, -88.0133),
            ["55"] = Loc("", "Minneapolis", "MN", 44.9778, -93.2650),
            ["56"] = Loc("", "St. Cloud", "MN", 45.5579, -94.1632),
            ["57"] = Loc("", "Sioux Falls", "SD", 43.5460, -96.7313),
            ["58"] = Loc("", "Fargo", "ND", 46.8772, -96.7898),
            ["59"] = Loc("", "Billings", "MT", 45.7833, -108.5007),
            ["60"] = Loc("", "Chicago", "IL", 41.8781, -87.6298),
            ["61"] = Loc("", "Peoria", "IL", 40.6936, -89.5890),
            ["62"] = Loc("", "Springfield", "IL", 39.7817, -89.6501),
            ["63"] = Loc("", "St. Louis", "MO", 38.6270, -90.1994),
            ["64"] = Loc("", "Kansas City", "MO", 39.0997, -94.5786),
            ["65"] = Loc("", "Columbia", "MO", 38.9517, -92.3341),
            ["66"] = Loc("", "Topeka", "KS", 39.0473, -95.6752),
            ["67"] = Loc("", "Wichita", "KS", 37.6872, -97.3301),
            ["68"] = Loc("", "Omaha", "NE", 41.2565, -95.9345),
            ["69"] = Loc("", "North Platte", "NE", 41.1403, -100.7601),
            ["70"] = Loc("", "New Orleans", "LA", 29.9511, -90.0715),
            ["71"] = Loc("", "Shreveport", "LA", 32.5252, -93.7502),
            ["72"] = Loc("", "Little Rock", "AR", 34.7465, -92.2896),
            ["73"] = Loc("", "Oklahoma City", "OK", 35.4676, -97.5164),
            ["74"] = Loc("", "Tulsa", "OK", 36.1540, -95.9928),
            ["75"] = Loc("", "Dallas", "TX", 32.7767, -96.7970),
            ["76"] = Loc("", "Fort Worth", "TX", 32.7555, -97.3308),
            ["77"] = Loc("", "Houston", "TX", 29.7604, -95.3698),
            ["78"] = Loc("", "San Antonio", "TX", 29.4241, -98.4936),
            ["79"] = Loc("", "El Paso", "TX", 31.7619, -106.4850),
            ["80"] = Loc("", "Denver", "CO", 39.7392, -104.9903),
            ["81"] = Loc("", "Colorado Springs", "CO", 38.8339, -104.8214),
            ["82"] = Loc("", "Cheyenne", "WY", 41.1400, -104.8202),
            ["83"] = Loc("", "Boise", "ID", 43.6150, -116.2023),
            ["84"] = Loc("", "Salt Lake City", "UT", 40.7608, -111.8910),
            ["85"] = Loc("", "Phoenix", "AZ", 33.4484, -112.0740),
            ["86"] = Loc("", "Flagstaff", "AZ", 35.1983, -111.6513),
            ["87"] = Loc("", "Albuquerque", "NM", 35.0844, -106.6504),
            ["88"] = Loc("", "Las Cruces", "NM", 32.3199, -106.7637),
            ["89"] = Loc("", "Las Vegas", "NV", 36.1699, -115.1398),
            ["90"] = Loc("", "Los Angeles", "CA", 34.0522, -118.2437),
            ["91"] = Loc("", "Pasadena", "CA", 34.1478, -118.1445),
            ["92"] = Loc("", "San Diego", "CA", 32.7157, -117.1611),
            ["93"] = Loc("", "Fresno", "CA", 36.7378, -119.7871),
            ["94"] = Loc("", "San Francisco", "CA", 37.7749, -122.4194),
            ["95"] = Loc("", "Sacramento", "CA", 38.5816, -121.4944),
            ["96"] = Loc("", "Honolulu", "HI", 21.3069, -157.8583),
            ["97"] = Loc("", "Portland", "OR", 45.5152, -122.6784),
            ["98"] = Loc("", "Seattle", "WA", 47.6062, -122.3321),
            ["99"] = Loc("", "Anchorage", "AK", 61.2181, -149.9003)
        };

        private static WeatherLocation Loc(string zip, string city, string state, double lat, double lon)
        {
            return new WeatherLocation
            {
                ZipCode = zip,
                City = city,
                State = state,
                Latitude = lat,
                Longitude = lon,
                Source = string.IsNullOrEmpty(zip) ? "zip-prefix" : "exact-zip"
            };
        }

        public static WeatherLocation Resolve(string zip)
        {
            var norm = ZipToDmaTable.NormalizeZip(zip);
            if (string.IsNullOrEmpty(norm))
            {
                return null;
            }
            WeatherLocation exact;
            if (ExactZips.TryGetValue(norm, out exact))
            {
                return new WeatherLocation
                {
                    ZipCode = norm,
                    City = exact.City,
                    State = exact.State,
                    Latitude = exact.Latitude,
                    Longitude = exact.Longitude,
                    Source = "exact-zip"
                };
            }
            WeatherLocation prefix;
            if (Prefix2.TryGetValue(norm.Substring(0, 2), out prefix))
            {
                return new WeatherLocation
                {
                    ZipCode = norm,
                    City = prefix.City,
                    State = prefix.State,
                    Latitude = prefix.Latitude,
                    Longitude = prefix.Longitude,
                    Source = "zip-prefix"
                };
            }
            return null;
        }
    }

    /// <summary>
    /// Host-free NOAA/NWS weather client (api.weather.gov — free, no API key). Caches per ZIP and degrades
    /// gracefully when offline or given a non-US ZIP code.
    /// </summary>
    public sealed class LocalWeatherService
    {
        public const string UserAgent = "EmbyRightBack/1.15.10 (https://github.com/CraZyP-industries/emby-right-back)";
        public const int DefaultRefreshMinutes = 30;
        public const int MinRefreshMinutes = 5;
        public const int MaxRefreshMinutes = 240;

        private static readonly HttpClient SharedHttp = CreateDefaultHttpClient();

        private readonly Func<string, CancellationToken, Task<string>> _fetchJson;
        private readonly Func<DateTime> _utcNow;
        private readonly object _sync = new object();
        private readonly Dictionary<string, LocalWeatherSnapshot> _cache = new Dictionary<string, LocalWeatherSnapshot>(StringComparer.Ordinal);

        public static readonly LocalWeatherService Shared = new LocalWeatherService();

        public LocalWeatherService(
            Func<string, CancellationToken, Task<string>> fetchJson = null,
            Func<DateTime> utcNow = null)
        {
            _fetchJson = fetchJson ?? DefaultFetchJsonAsync;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public static int ClampRefreshMinutes(int minutes)
        {
            if (minutes <= 0) return DefaultRefreshMinutes;
            return Math.Max(MinRefreshMinutes, Math.Min(MaxRefreshMinutes, minutes));
        }

        public async Task<LocalWeatherSnapshot> GetForecastAsync(
            string zip,
            int refreshMinutes = DefaultRefreshMinutes,
            bool forceRefresh = false,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var now = _utcNow();
            int ttlMinutes = ClampRefreshMinutes(refreshMinutes);
            var normZip = ZipToDmaTable.NormalizeZip(zip);
            if (string.IsNullOrEmpty(normZip))
            {
                return OfflineSnapshot(zip, "Weather requires a valid 5-digit US ZIP code (NOAA/NWS covers US locations only).", now, ttlMinutes);
            }

            if (!forceRefresh)
            {
                lock (_sync)
                {
                    LocalWeatherSnapshot cached;
                    if (_cache.TryGetValue(normZip, out cached) && cached.ExpiresAtUtc > now)
                    {
                        var copy = Clone(cached);
                        copy.FromCache = true;
                        return copy;
                    }
                }
            }

            var loc = ZipCoordinateLookup.Resolve(normZip);
            if (loc == null)
            {
                return OfflineSnapshot(normZip, "ZIP " + normZip + " could not be mapped to a US NWS grid location.", now, ttlMinutes);
            }

            var ci = CultureInfo.InvariantCulture;
            var pointsUrl = "https://api.weather.gov/points/" + loc.Latitude.ToString("0.####", ci) + "," + loc.Longitude.ToString("0.####", ci);
            try
            {
                var pointsJson = await _fetchJson(pointsUrl, cancellationToken).ConfigureAwait(false);
                var points = Deserialize<NwsPointsResponse>(pointsJson);
                var forecastUrl = points?.Properties?.Forecast;
                if (string.IsNullOrWhiteSpace(forecastUrl))
                {
                    return FallbackOrOffline(normZip, loc, "NOAA/NWS did not return a forecast endpoint for ZIP " + normZip + ".", now, ttlMinutes);
                }

                var relCity = points.Properties.RelativeLocation?.Properties?.City;
                var relState = points.Properties.RelativeLocation?.Properties?.State;
                if (!string.IsNullOrWhiteSpace(relCity)) loc.City = relCity.Trim();
                if (!string.IsNullOrWhiteSpace(relState)) loc.State = relState.Trim();

                var forecastJson = await _fetchJson(forecastUrl, cancellationToken).ConfigureAwait(false);
                var forecast = Deserialize<NwsForecastResponse>(forecastJson);
                var periods = forecast?.Properties?.Periods;
                if (periods == null || periods.Count == 0)
                {
                    return FallbackOrOffline(normZip, loc, "NOAA/NWS returned an empty forecast for " + loc.DisplayLabel + ".", now, ttlMinutes);
                }

                var snap = new LocalWeatherSnapshot
                {
                    ZipCode = normZip,
                    LocationLabel = loc.DisplayLabel,
                    Latitude = loc.Latitude,
                    Longitude = loc.Longitude,
                    FetchedAtUtc = now,
                    ExpiresAtUtc = now.AddMinutes(ttlMinutes),
                    IsLive = true,
                    FromCache = false,
                    StatusMessage = "Live NOAA/NWS forecast for " + loc.DisplayLabel + "."
                };

                int count = Math.Min(6, periods.Count);
                for (int i = 0; i < count; i++)
                {
                    var p = periods[i];
                    if (p == null) continue;
                    var mapped = new WeatherForecastPeriod
                    {
                        Name = p.Name ?? string.Empty,
                        Temperature = p.Temperature,
                        TemperatureUnit = string.IsNullOrWhiteSpace(p.TemperatureUnit) ? "F" : p.TemperatureUnit.Trim(),
                        WindSpeed = p.WindSpeed ?? string.Empty,
                        WindDirection = p.WindDirection ?? string.Empty,
                        ShortForecast = p.ShortForecast ?? string.Empty,
                        DetailedForecast = p.DetailedForecast ?? string.Empty,
                        IsDaytime = p.IsDaytime
                    };
                    snap.ForecastPeriods.Add(mapped);
                }

                if (snap.ForecastPeriods.Count > 0)
                {
                    var first = snap.ForecastPeriods[0];
                    snap.CurrentTemperature = first.Temperature;
                    snap.TemperatureUnit = first.TemperatureUnit;
                    snap.ShortConditions = first.ShortForecast;
                    snap.WindSummary = string.Join(" ", new[] { first.WindDirection, first.WindSpeed }).Trim();
                }

                lock (_sync)
                {
                    _cache[normZip] = Clone(snap);
                }
                return snap;
            }
            catch (Exception ex)
            {
                RightBack.Core.Diagnostics.DiagnosticsCollector.TryRecord("weather", ex, "/RightBack/Weather/Current");
                return FallbackOrOffline(normZip, loc, "NOAA/NWS weather unavailable (" + ex.Message + ").", now, ttlMinutes);
            }
        }

        private LocalWeatherSnapshot FallbackOrOffline(string normZip, WeatherLocation loc, string message, DateTime now, int ttlMinutes)
        {
            lock (_sync)
            {
                LocalWeatherSnapshot stale;
                if (_cache.TryGetValue(normZip, out stale))
                {
                    var copy = Clone(stale);
                    copy.FromCache = true;
                    copy.StatusMessage = "Using cached forecast (" + message + ")";
                    return copy;
                }
            }
            var snap = OfflineSnapshot(normZip, message, now, ttlMinutes);
            if (loc != null)
            {
                snap.LocationLabel = loc.DisplayLabel;
                snap.Latitude = loc.Latitude;
                snap.Longitude = loc.Longitude;
            }
            return snap;
        }

        private static LocalWeatherSnapshot OfflineSnapshot(string zip, string message, DateTime now, int ttlMinutes)
        {
            return new LocalWeatherSnapshot
            {
                ZipCode = zip ?? string.Empty,
                LocationLabel = string.IsNullOrWhiteSpace(zip) ? "Local Area" : "ZIP " + zip.Trim(),
                FetchedAtUtc = now,
                ExpiresAtUtc = now.AddMinutes(Math.Min(5, ttlMinutes)),
                IsLive = false,
                FromCache = false,
                StatusMessage = message,
                ShortConditions = "Forecast Temporarily Unavailable"
            };
        }

        private static LocalWeatherSnapshot Clone(LocalWeatherSnapshot src)
        {
            var copy = new LocalWeatherSnapshot
            {
                ZipCode = src.ZipCode,
                LocationLabel = src.LocationLabel,
                Latitude = src.Latitude,
                Longitude = src.Longitude,
                FetchedAtUtc = src.FetchedAtUtc,
                ExpiresAtUtc = src.ExpiresAtUtc,
                IsLive = src.IsLive,
                FromCache = src.FromCache,
                StatusMessage = src.StatusMessage,
                CurrentTemperature = src.CurrentTemperature,
                TemperatureUnit = src.TemperatureUnit,
                ShortConditions = src.ShortConditions,
                WindSummary = src.WindSummary
            };
            if (src.ForecastPeriods != null)
            {
                foreach (var p in src.ForecastPeriods)
                {
                    copy.ForecastPeriods.Add(new WeatherForecastPeriod
                    {
                        Name = p.Name,
                        Temperature = p.Temperature,
                        TemperatureUnit = p.TemperatureUnit,
                        WindSpeed = p.WindSpeed,
                        WindDirection = p.WindDirection,
                        ShortForecast = p.ShortForecast,
                        DetailedForecast = p.DetailedForecast,
                        IsDaytime = p.IsDaytime
                    });
                }
            }
            return copy;
        }

        private static HttpClient CreateDefaultHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/geo+json");
            return client;
        }

        private static async Task<string> DefaultFetchJsonAsync(string url, CancellationToken ct)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            using (var resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        private static T Deserialize<T>(string json) where T : class
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
            {
                return serializer.ReadObject(ms) as T;
            }
        }

        [DataContract]
        private sealed class NwsPointsResponse
        {
            [DataMember(Name = "properties")]
            public NwsPointsProperties Properties { get; set; }
        }

        [DataContract]
        private sealed class NwsPointsProperties
        {
            [DataMember(Name = "forecast")]
            public string Forecast { get; set; }

            [DataMember(Name = "relativeLocation")]
            public NwsRelativeLocation RelativeLocation { get; set; }
        }

        [DataContract]
        private sealed class NwsRelativeLocation
        {
            [DataMember(Name = "properties")]
            public NwsRelativeLocationProperties Properties { get; set; }
        }

        [DataContract]
        private sealed class NwsRelativeLocationProperties
        {
            [DataMember(Name = "city")]
            public string City { get; set; }

            [DataMember(Name = "state")]
            public string State { get; set; }
        }

        [DataContract]
        private sealed class NwsForecastResponse
        {
            [DataMember(Name = "properties")]
            public NwsForecastProperties Properties { get; set; }
        }

        [DataContract]
        private sealed class NwsForecastProperties
        {
            [DataMember(Name = "periods")]
            public List<NwsPeriod> Periods { get; set; }
        }

        [DataContract]
        private sealed class NwsPeriod
        {
            [DataMember(Name = "name")]
            public string Name { get; set; }

            [DataMember(Name = "temperature")]
            public int Temperature { get; set; }

            [DataMember(Name = "temperatureUnit")]
            public string TemperatureUnit { get; set; }

            [DataMember(Name = "windSpeed")]
            public string WindSpeed { get; set; }

            [DataMember(Name = "windDirection")]
            public string WindDirection { get; set; }

            [DataMember(Name = "shortForecast")]
            public string ShortForecast { get; set; }

            [DataMember(Name = "detailedForecast")]
            public string DetailedForecast { get; set; }

            [DataMember(Name = "isDaytime")]
            public bool IsDaytime { get; set; }
        }
    }
}
