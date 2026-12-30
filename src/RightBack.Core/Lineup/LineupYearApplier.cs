using System;
using System.Collections.Generic;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Lineup
{
    public sealed class LineupYearChannelChange
    {
        public string Id { get; set; }

        public string Number { get; set; }

        public string PreviousName { get; set; }

        public string NewName { get; set; }

        public string CallSign { get; set; }

        public string Network { get; set; }
    }

    public sealed class LineupYearApplyResult
    {
        public int Year { get; set; }

        public int? MarketCode { get; set; }

        public bool DryRun { get; set; }

        public List<LineupYearChannelChange> Changes { get; set; } = new List<LineupYearChannelChange>();

        public List<string> Notes { get; set; } = new List<string>();
    }

    /// <summary>
    /// Renames decade / era local channels to the historical call sign for a lineup year.
    /// Channels without a decade or maxYear keep their current names.
    /// </summary>
    public static class LineupYearApplier
    {
        public static LineupYearApplyResult Apply(
            IList<VirtualChannelDefinition> channels,
            int marketCode,
            int year,
            bool dryRun,
            StationHistoryCatalog catalog = null)
        {
            catalog = catalog ?? StationHistoryCatalog.Default;
            var result = new LineupYearApplyResult
            {
                Year = year,
                MarketCode = marketCode,
                DryRun = dryRun
            };
            if (channels == null)
            {
                result.Notes.Add("No virtual channels were supplied.");
                return result;
            }

            var current = LineupResolver.AllBuiltInStations();
            List<LocalStation> stations;
            if (!current.TryGetValue(marketCode, out stations))
            {
                result.Notes.Add("No built-in station lineup for market " + marketCode + ".");
                return result;
            }

            foreach (var channel in channels)
            {
                if (channel == null || !IsEraChannel(channel))
                {
                    continue;
                }
                var station = MatchStation(channel, stations, catalog, marketCode);
                if (station == null)
                {
                    continue;
                }
                var identity = catalog.Resolve(marketCode, station.ChannelNumber, year);
                if (identity == null)
                {
                    continue;
                }
                var newName = identity.CallSign + " (" + identity.Network + ")";
                if (!dryRun)
                {
                    channel.StationYear = year;
                }
                if (string.Equals(channel.Name, newName, StringComparison.Ordinal))
                {
                    continue;
                }
                result.Changes.Add(new LineupYearChannelChange
                {
                    Id = channel.Id,
                    Number = channel.Number,
                    PreviousName = channel.Name,
                    NewName = newName,
                    CallSign = identity.CallSign,
                    Network = identity.Network
                });
                if (!dryRun)
                {
                    channel.Name = newName;
                    channel.StationYear = year;
                }
            }

            if (result.Changes.Count == 0)
            {
                result.Notes.Add("No decade or era local channels matched market " + marketCode + ".");
            }
            return result;
        }

        public static bool IsEraChannel(VirtualChannelDefinition channel)
        {
            if (channel == null)
            {
                return false;
            }
            if (!string.IsNullOrWhiteSpace(channel.Decade))
            {
                return true;
            }
            return channel.MaxYear.HasValue;
        }

        private static LocalStation MatchStation(
            VirtualChannelDefinition channel,
            List<LocalStation> stations,
            StationHistoryCatalog catalog,
            int marketCode)
        {
            foreach (var station in stations)
            {
                if (!string.IsNullOrWhiteSpace(channel.Number)
                    && string.Equals(channel.Number.Trim(), station.ChannelNumber, StringComparison.OrdinalIgnoreCase))
                {
                    return station;
                }
            }

            var tokens = new List<string>();
            AddToken(tokens, channel.Id);
            AddToken(tokens, channel.StationAlias);
            AddToken(tokens, FirstToken(channel.Name));
            foreach (var station in stations)
            {
                if (TokenMatchesStation(tokens, station, catalog, marketCode))
                {
                    return station;
                }
            }
            return null;
        }

        private static bool TokenMatchesStation(
            List<string> tokens,
            LocalStation station,
            StationHistoryCatalog catalog,
            int marketCode)
        {
            var current = StationHistoryCatalog.NormalizeCall(station.CallSign);
            foreach (var token in tokens)
            {
                if (token == current)
                {
                    return true;
                }
                foreach (var alias in catalog.AliasesFor(station.CallSign))
                {
                    if (token == alias)
                    {
                        return true;
                    }
                }
            }
            var found = catalog.FindStationByCallSign(FirstToken(string.Join(" ", tokens.ToArray())));
            return found != null && found.MarketCode == marketCode
                && string.Equals(found.VirtualChannel, station.ChannelNumber, StringComparison.OrdinalIgnoreCase);
        }

        private static void AddToken(List<string> tokens, string value)
        {
            var n = StationHistoryCatalog.NormalizeCall(value);
            if (!string.IsNullOrEmpty(n) && !tokens.Contains(n))
            {
                tokens.Add(n);
            }
        }

        private static string FirstToken(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }
            var trimmed = name.Trim();
            int cut = trimmed.IndexOfAny(new[] { ' ', '(', '-' });
            return cut > 0 ? trimmed.Substring(0, cut) : trimmed;
        }
    }
}
