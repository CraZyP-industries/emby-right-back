using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Core.Lineup
{
    /// <summary>
    /// Host-free historical call-sign and affiliation catalog. Loads the embedded
    /// MIT-clean station-history.v1.json once.
    /// </summary>
    public sealed class StationHistoryCatalog
    {
        public const string ResourceName = "RightBack.Core.Lineup.Data.station-history.v1.json";

        public const string ZipMapResourceName = "RightBack.Core.Lineup.Data.zip-to-market.v1.tsv";

        private static readonly object Sync = new object();
        private static StationHistoryCatalog _default;

        private static readonly HashSet<string> AllowedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "census", "fcc-lms", "wikidata-cc0", "project-authored"
        };

        private readonly StationHistoryDocument _doc;
        private readonly Dictionary<int, StationHistoryMarket> _markets = new Dictionary<int, StationHistoryMarket>();
        private readonly Dictionary<int, List<StationHistoryStation>> _byMarket = new Dictionary<int, List<StationHistoryStation>>();
        private readonly Dictionary<string, List<string>> _aliases = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public StationHistoryCatalog(StationHistoryDocument document)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }
            Validate(document);
            _doc = document;
            Index();
        }

        public static StationHistoryCatalog Default
        {
            get
            {
                if (_default != null)
                {
                    return _default;
                }
                lock (Sync)
                {
                    if (_default == null)
                    {
                        _default = LoadEmbedded();
                    }
                    return _default;
                }
            }
        }

        public StationHistoryDocument Document => _doc;

        public static StationHistoryCatalog LoadEmbedded()
        {
            var json = ReadResource(ResourceName);
            if (string.IsNullOrEmpty(json))
            {
                throw new InvalidOperationException("Embedded station history dataset is missing.");
            }
            return Parse(json);
        }

        public static StationHistoryCatalog Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("Station history JSON is empty.", nameof(json));
            }
            var serializer = new DataContractJsonSerializer(typeof(StationHistoryDocument));
            using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
            {
                var doc = (StationHistoryDocument)serializer.ReadObject(ms);
                return new StationHistoryCatalog(doc);
            }
        }

        public static string ReadResource(string logicalName)
        {
            var asm = typeof(StationHistoryCatalog).Assembly;
            using (var stream = asm.GetManifestResourceStream(logicalName))
            {
                if (stream == null)
                {
                    return null;
                }
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        public StationHistoryMarket FindMarket(int marketCode)
        {
            StationHistoryMarket market;
            return _markets.TryGetValue(marketCode, out market) ? market : null;
        }

        public StationYearIdentity Resolve(int marketCode, string virtualChannel, int year)
        {
            List<StationHistoryStation> stations;
            if (!_byMarket.TryGetValue(marketCode, out stations))
            {
                return null;
            }
            foreach (var station in stations)
            {
                if (!string.Equals(station.VirtualChannel, virtualChannel, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(station.RfChannel, virtualChannel, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var span = FindSpan(station, year);
                if (span == null)
                {
                    return null;
                }
                return new StationYearIdentity
                {
                    StationId = station.StationId,
                    MarketCode = marketCode,
                    VirtualChannel = station.VirtualChannel,
                    CallSign = span.CallSign,
                    Network = span.Network,
                    Year = year,
                    Source = span.Source
                };
            }
            return null;
        }

        public StationHistoryStation FindStationByCallSign(string callSign)
        {
            var key = NormalizeCall(callSign);
            if (key == null)
            {
                return null;
            }
            StationHistoryStation historical = null;
            foreach (var kv in _byMarket)
            {
                foreach (var station in kv.Value)
                {
                    if (station.History == null || station.History.Count == 0)
                    {
                        continue;
                    }
                    var current = station.History[station.History.Count - 1];
                    if (current != null && NormalizeCall(current.CallSign) == key)
                    {
                        return station;
                    }
                    if (historical != null)
                    {
                        continue;
                    }
                    foreach (var span in station.History)
                    {
                        if (span != null && NormalizeCall(span.CallSign) == key)
                        {
                            historical = station;
                            break;
                        }
                    }
                }
            }
            return historical;
        }

        /// <summary>Other call signs that belonged to the same station, lower case, no punctuation.</summary>
        public IList<string> AliasesFor(string callSign)
        {
            var key = NormalizeCall(callSign);
            List<string> list;
            if (key != null && _aliases.TryGetValue(key, out list))
            {
                return list;
            }
            return new string[0];
        }

        public IEnumerable<string> AllCallSigns()
        {
            return _aliases.Keys;
        }

        public static string NormalizeCall(string callSign)
        {
            if (string.IsNullOrWhiteSpace(callSign))
            {
                return null;
            }
            var s = callSign.Trim().ToLowerInvariant().Replace("-", string.Empty).Replace(" ", string.Empty);
            if (s.EndsWith("tv", StringComparison.Ordinal) && s.Length > 4)
            {
                // Keep wnewtv as an alias of wnew-tv after hyphen strip: "wnewtv" -> also store "wnew".
            }
            return s;
        }

        private void Index()
        {
            if (_doc.Markets != null)
            {
                foreach (var market in _doc.Markets)
                {
                    if (market != null)
                    {
                        _markets[market.MarketCode] = market;
                    }
                }
            }
            if (_doc.Stations == null)
            {
                return;
            }
            foreach (var station in _doc.Stations)
            {
                if (station == null)
                {
                    continue;
                }
                List<StationHistoryStation> list;
                if (!_byMarket.TryGetValue(station.MarketCode, out list))
                {
                    list = new List<StationHistoryStation>();
                    _byMarket[station.MarketCode] = list;
                }
                list.Add(station);
                IndexAliases(station);
            }
        }

        private void IndexAliases(StationHistoryStation station)
        {
            if (station.History == null)
            {
                return;
            }
            var keys = new List<string>();
            foreach (var span in station.History)
            {
                AddKey(keys, NormalizeCall(span.CallSign));
                var stripped = StripTv(NormalizeCall(span.CallSign));
                AddKey(keys, stripped);
            }
            foreach (var key in keys)
            {
                List<string> aliases;
                if (!_aliases.TryGetValue(key, out aliases))
                {
                    aliases = new List<string>();
                    _aliases[key] = aliases;
                }
                foreach (var other in keys)
                {
                    if (!string.Equals(other, key, StringComparison.OrdinalIgnoreCase) && !aliases.Contains(other))
                    {
                        aliases.Add(other);
                    }
                }
            }
        }

        private static void AddKey(List<string> keys, string key)
        {
            if (!string.IsNullOrEmpty(key) && !keys.Contains(key))
            {
                keys.Add(key);
            }
        }

        private static string StripTv(string call)
        {
            if (string.IsNullOrEmpty(call))
            {
                return call;
            }
            if (call.EndsWith("tv", StringComparison.Ordinal) && call.Length > 4)
            {
                return call.Substring(0, call.Length - 2);
            }
            return call;
        }

        private static StationHistorySpan FindSpan(StationHistoryStation station, int year)
        {
            if (station.History == null)
            {
                return null;
            }
            StationHistorySpan match = null;
            foreach (var span in station.History)
            {
                if (span == null)
                {
                    continue;
                }
                if (span.StartYear.HasValue && year < span.StartYear.Value)
                {
                    continue;
                }
                if (span.EndYear.HasValue && year > span.EndYear.Value)
                {
                    continue;
                }
                match = span;
            }
            return match;
        }

        private static void Validate(StationHistoryDocument document)
        {
            if (document.SchemaVersion != 1)
            {
                throw new InvalidOperationException("Unsupported station history schemaVersion.");
            }
            if (document.Stations == null)
            {
                throw new InvalidOperationException("Station history dataset has no stations.");
            }
            foreach (var station in document.Stations)
            {
                if (station == null || station.History == null || station.History.Count == 0)
                {
                    throw new InvalidOperationException("Station history row is missing history spans.");
                }
                foreach (var span in station.History)
                {
                    if (span == null || string.IsNullOrWhiteSpace(span.Source) || !AllowedSources.Contains(span.Source.Trim()))
                    {
                        throw new InvalidOperationException("Station history row is missing a permitted source.");
                    }
                    if (string.IsNullOrWhiteSpace(span.CallSign) || string.IsNullOrWhiteSpace(span.Network))
                    {
                        throw new InvalidOperationException("Station history row is missing a call sign or network.");
                    }
                }
            }
        }
    }
}
