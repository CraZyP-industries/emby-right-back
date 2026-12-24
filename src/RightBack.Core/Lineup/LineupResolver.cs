using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.Lineup
{
    /// <summary>
    /// Resolves ZIP -> DMA -> local station lineup, with a manual DMA override for border ZIPs
    /// and channel conflict renumbering.
    /// </summary>
    public sealed class LineupResolver
    {
        private readonly ZipToDmaTable _table;
        private readonly Dictionary<int, List<LocalStation>> _stations;

        public LineupResolver(ZipToDmaTable table = null)
        {
            _table = table ?? ZipToDmaTable.CreateDefault();
            _stations = BuiltInStations();
        }

        public ZipToDmaTable Table => _table;

        /// <summary>DMA codes that have a built-in over-the-air station lineup.</summary>
        public static IReadOnlyList<int> BuiltInDmaCodes
        {
            get
            {
                var codes = new List<int>(BuiltInStations().Keys);
                codes.Sort();
                return codes;
            }
        }

        /// <summary>Every built-in local station, grouped by DMA. Copies, safe to modify.</summary>
        public static Dictionary<int, List<LocalStation>> AllBuiltInStations()
        {
            var src = BuiltInStations();
            var copy = new Dictionary<int, List<LocalStation>>();
            foreach (var kv in src)
            {
                var list = new List<LocalStation>();
                foreach (var s in kv.Value)
                {
                    list.Add(new LocalStation(s.ChannelNumber, s.CallSign, s.Network) { FillerChannelKey = s.FillerChannelKey, Notes = s.Notes });
                }
                copy[kv.Key] = list;
            }
            return copy;
        }

        public ChannelLineup Resolve(string zip, int? dmaOverride = null, IEnumerable<string> reservedChannels = null)
        {
            return Resolve(zip, dmaOverride, reservedChannels, null);
        }

        /// <summary>
        /// Resolves a lineup. When <paramref name="asOfYear"/> is null, call signs stay the current built-in values.
        /// When a year is given, CallSign and Network switch to the historical identity for that year.
        /// </summary>
        public ChannelLineup Resolve(string zip, int? dmaOverride, IEnumerable<string> reservedChannels, int? asOfYear)
        {
            var lineup = new ChannelLineup { ZipCode = ZipToDmaTable.NormalizeZip(zip), AsOfYear = asOfYear };
            DmaMarket market = null;

            if (dmaOverride.HasValue)
            {
                lineup.IsOverride = true;
                market = _table.FindByDma(dmaOverride.Value) ?? new DmaMarket(dmaOverride.Value, "DMA " + dmaOverride.Value);
                lineup.Notes.Add("Manual DMA override " + dmaOverride.Value + " used.");
            }
            else if (lineup.ZipCode != null)
            {
                market = _table.FindByZip(lineup.ZipCode);
                if (market == null)
                {
                    lineup.Notes.Add("ZIP " + lineup.ZipCode + " is not in the ZIP-to-DMA table. Load the full table or pass a DMA override.");
                }
            }
            else if (!string.IsNullOrWhiteSpace(zip))
            {
                lineup.Notes.Add("'" + zip + "' is not a valid US ZIP code.");
            }
            else
            {
                lineup.Notes.Add("No ZIP code or DMA given.");
            }

            if (market != null)
            {
                lineup.DmaCode = market.DmaCode;
                lineup.MarketName = market.Name;
                lineup.MarketSlug = market.Slug;
                var historyMarket = StationHistoryCatalog.Default.FindMarket(market.DmaCode);
                if (historyMarket != null && !string.IsNullOrEmpty(historyMarket.Slug))
                {
                    lineup.MarketSlug = historyMarket.Slug;
                }
                List<LocalStation> stations;
                if (_stations.TryGetValue(market.DmaCode, out stations))
                {
                    foreach (var s in stations)
                    {
                        var copy = new LocalStation(s.ChannelNumber, s.CallSign, s.Network) { FillerChannelKey = s.FillerChannelKey, Notes = s.Notes };
                        if (asOfYear.HasValue)
                        {
                            ApplyHistory(copy, market.DmaCode, asOfYear.Value);
                        }
                        lineup.Stations.Add(copy);
                    }
                }
                else
                {
                    lineup.Notes.Add("No built-in station lineup for DMA " + market.DmaCode + ".");
                }
            }

            ResolveConflicts(lineup, reservedChannels);
            return lineup;
        }

        private static void ApplyHistory(LocalStation station, int marketCode, int year)
        {
            var identity = StationHistoryCatalog.Default.Resolve(marketCode, station.ChannelNumber, year);
            station.AsOfYear = year;
            if (identity == null)
            {
                station.HistoricalCallSign = station.CallSign;
                station.HistoricalNetwork = station.Network;
                return;
            }
            station.HistoricalCallSign = identity.CallSign;
            station.HistoricalNetwork = identity.Network;
            station.CallSign = identity.CallSign;
            station.Network = identity.Network;
            station.FillerChannelKey = string.IsNullOrEmpty(identity.Network) ? station.FillerChannelKey : identity.Network.ToLowerInvariant();
        }

        /// <summary>Moves stations whose channel number is reserved to the lowest open channel number.</summary>
        private static void ResolveConflicts(ChannelLineup lineup, IEnumerable<string> reservedChannels)
        {
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (reservedChannels != null)
            {
                foreach (var r in reservedChannels)
                {
                    if (!string.IsNullOrWhiteSpace(r))
                    {
                        reserved.Add(r.Trim());
                    }
                }
            }
            if (reserved.Count == 0)
            {
                return;
            }

            var taken = new HashSet<string>(reserved, StringComparer.OrdinalIgnoreCase);
            foreach (var s in lineup.Stations)
            {
                if (!reserved.Contains(s.ChannelNumber ?? string.Empty))
                {
                    taken.Add(s.ChannelNumber ?? string.Empty);
                }
            }

            foreach (var s in lineup.Stations)
            {
                if (!reserved.Contains(s.ChannelNumber ?? string.Empty))
                {
                    continue;
                }
                int candidate = 2;
                while (taken.Contains(candidate.ToString(CultureInfo.InvariantCulture)))
                {
                    candidate++;
                }
                var old = s.ChannelNumber;
                s.ChannelNumber = candidate.ToString(CultureInfo.InvariantCulture);
                taken.Add(s.ChannelNumber);
                var note = "Moved from channel " + old + " (reserved).";
                s.Notes = string.IsNullOrEmpty(s.Notes) ? note : s.Notes + " " + note;
                lineup.Notes.Add(s.CallSign + ": " + note);
            }
        }

        private static void Add(Dictionary<int, List<LocalStation>> d, int dma, params LocalStation[] stations)
        {
            d[dma] = new List<LocalStation>(stations);
        }

        /// <summary>Built-in over-the-air lineups. Iconic channel numbers; verify against current lineups before relying on them.</summary>
        private static Dictionary<int, List<LocalStation>> BuiltInStations()
        {
            var d = new Dictionary<int, List<LocalStation>>();
            Add(d, 501,
                new LocalStation("2", "WCBS", "CBS"),
                new LocalStation("4", "WNBC", "NBC"),
                new LocalStation("5", "WNYW", "FOX"),
                new LocalStation("7", "WABC", "ABC"),
                new LocalStation("9", "WWOR", "IND"),
                new LocalStation("11", "WPIX", "IND"),
                new LocalStation("13", "WNET", "PBS"));
            Add(d, 803,
                new LocalStation("2", "KCBS", "CBS"),
                new LocalStation("4", "KNBC", "NBC"),
                new LocalStation("5", "KTLA", "CW"),
                new LocalStation("7", "KABC", "ABC"),
                new LocalStation("9", "KCAL", "IND"),
                new LocalStation("11", "KTTV", "FOX"),
                new LocalStation("13", "KCOP", "MNT"));
            Add(d, 602,
                new LocalStation("2", "WBBM", "CBS"),
                new LocalStation("5", "WMAQ", "NBC"),
                new LocalStation("7", "WLS", "ABC"),
                new LocalStation("9", "WGN", "IND"),
                new LocalStation("11", "WTTW", "PBS"),
                new LocalStation("32", "WFLD", "FOX"));
            Add(d, 504,
                new LocalStation("3", "KYW", "CBS"),
                new LocalStation("6", "WPVI", "ABC"),
                new LocalStation("10", "WCAU", "NBC"),
                new LocalStation("17", "WPHL", "MNT"),
                new LocalStation("29", "WTXF", "FOX"),
                new LocalStation("35", "WYBE", "PBS"));
            Add(d, 623,
                new LocalStation("4", "KDFW", "FOX"),
                new LocalStation("5", "KXAS", "NBC"),
                new LocalStation("8", "WFAA", "ABC"),
                new LocalStation("11", "KTVT", "CBS"),
                new LocalStation("13", "KERA", "PBS"));
            Add(d, 807,
                new LocalStation("2", "KTVU", "FOX"),
                new LocalStation("4", "KRON", "MNT"),
                new LocalStation("5", "KPIX", "CBS"),
                new LocalStation("7", "KGO", "ABC"),
                new LocalStation("9", "KQED", "PBS"),
                new LocalStation("11", "KNTV", "NBC"));
            Add(d, 511,
                new LocalStation("4", "WRC", "NBC"),
                new LocalStation("5", "WTTG", "FOX"),
                new LocalStation("7", "WJLA", "ABC"),
                new LocalStation("9", "WUSA", "CBS"),
                new LocalStation("20", "WDCA", "MNT"),
                new LocalStation("26", "WETA", "PBS"));
            Add(d, 618,
                new LocalStation("2", "KPRC", "NBC"),
                new LocalStation("8", "KUHT", "PBS"),
                new LocalStation("11", "KHOU", "CBS"),
                new LocalStation("13", "KTRK", "ABC"),
                new LocalStation("20", "KTXH", "MNT"),
                new LocalStation("26", "KRIV", "FOX"));
            Add(d, 506,
                new LocalStation("4", "WBZ", "CBS"),
                new LocalStation("5", "WCVB", "ABC"),
                new LocalStation("7", "WHDH", "IND"),
                new LocalStation("25", "WFXT", "FOX"),
                new LocalStation("38", "WSBK", "MNT"),
                new LocalStation("44", "WGBX", "PBS"));
            Add(d, 524,
                new LocalStation("2", "WSB", "ABC"),
                new LocalStation("5", "WAGA", "FOX"),
                new LocalStation("8", "WGTV", "PBS"),
                new LocalStation("11", "WXIA", "NBC"),
                new LocalStation("17", "WPCH", "IND"),
                new LocalStation("46", "WGCL", "CBS"));
            Add(d, 505,
                new LocalStation("2", "WJBK", "FOX"),
                new LocalStation("4", "WDIV", "NBC"),
                new LocalStation("7", "WXYZ", "ABC"),
                new LocalStation("20", "WMYD", "MNT"),
                new LocalStation("56", "WTVS", "PBS"),
                new LocalStation("62", "WWJ", "CBS"));
            Add(d, 528,
                new LocalStation("2", "WPBT", "PBS"),
                new LocalStation("4", "WFOR", "CBS"),
                new LocalStation("6", "WTVJ", "NBC"),
                new LocalStation("7", "WSVN", "FOX"),
                new LocalStation("10", "WPLG", "ABC"),
                new LocalStation("33", "WBFS", "MNT"));
            return d;
        }
    }
}
