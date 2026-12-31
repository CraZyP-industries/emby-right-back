using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RightBack.Core.LiveTv
{
    /// <summary>One offered old-branding or streaming channel from the era table.</summary>
    [DataContract]
    public sealed class StationEraChannel
    {
        [DataMember(Name = "id")]
        public string Id { get; set; }

        [DataMember(Name = "number")]
        public string Number { get; set; }

        /// <summary>Lettered number this channel shipped with, such as 9A. Used only to migrate saved lineups and keep logo keys.</summary>
        [DataMember(Name = "shippedNumber")]
        public string ShippedNumber { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "brand")]
        public string Brand { get; set; }

        [DataMember(Name = "callSign")]
        public string CallSign { get; set; }

        [DataMember(Name = "logoNetwork")]
        public string LogoNetwork { get; set; }

        [DataMember(Name = "kind")]
        public string Kind { get; set; }

        [DataMember(Name = "parentNumber")]
        public string ParentNumber { get; set; }

        [DataMember(Name = "parentCallSign")]
        public string ParentCallSign { get; set; }

        [DataMember(Name = "start")]
        public string Start { get; set; }

        [DataMember(Name = "end")]
        public string End { get; set; }

        public bool IsStreaming => string.Equals(Kind, "streaming", StringComparison.OrdinalIgnoreCase);

        public bool IsOldBranding => string.Equals(Kind, "old-branding", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Optional rename offered for a present-day channel. Saved custom names are left alone.</summary>
    [DataContract]
    public sealed class StationEraRename
    {
        [DataMember(Name = "number")]
        public string Number { get; set; }

        [DataMember(Name = "callSign")]
        public string CallSign { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "alias")]
        public string Alias { get; set; }

        [DataMember(Name = "from")]
        public string From { get; set; }

        [DataMember(Name = "defaultNames")]
        public List<string> DefaultNames { get; set; }
    }

    [DataContract]
    public sealed class StationEraMarket
    {
        [DataMember(Name = "marketCode")]
        public int MarketCode { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "channels")]
        public List<StationEraChannel> Channels { get; set; }

        [DataMember(Name = "detectCallSigns")]
        public List<string> DetectCallSigns { get; set; }

        [DataMember(Name = "regularRename")]
        public StationEraRename RegularRename { get; set; }
    }

    [DataContract]
    public sealed class StationEraFile
    {
        [DataMember(Name = "version")]
        public int Version { get; set; }

        [DataMember(Name = "reservedStreamingStart")]
        public int ReservedStreamingStart { get; set; }

        [DataMember(Name = "reservedStreamingEnd")]
        public int ReservedStreamingEnd { get; set; }

        [DataMember(Name = "minimumItemCount")]
        public int MinimumItemCount { get; set; }

        [DataMember(Name = "minimumRuntimeMinutes")]
        public int MinimumRuntimeMinutes { get; set; }

        [DataMember(Name = "streaming")]
        public List<StationEraChannel> Streaming { get; set; }

        [DataMember(Name = "markets")]
        public List<StationEraMarket> Markets { get; set; }
    }

    /// <summary>
    /// Data-driven old-branding and streaming channels. The table is embedded JSON so another market
    /// can be added without changing the fit rules.
    /// </summary>
    public static class StationEraCatalog
    {
        public const string ResourceName = "RightBack.Core.LiveTv.Data.station-eras.v1.json";

        private static readonly StationEraFile File = Load();

        public static int ReservedStreamingStart => File.ReservedStreamingStart > 0 ? File.ReservedStreamingStart : 180;

        public static int ReservedStreamingEnd => File.ReservedStreamingEnd > 0 ? File.ReservedStreamingEnd : 199;

        public static int MinimumItemCount => File.MinimumItemCount > 0 ? File.MinimumItemCount : 8;

        public static int MinimumRuntimeMinutes => File.MinimumRuntimeMinutes > 0 ? File.MinimumRuntimeMinutes : 720;

        public static IList<StationEraChannel> Streaming => File.Streaming ?? new List<StationEraChannel>();

        public static IList<StationEraMarket> Markets => File.Markets ?? new List<StationEraMarket>();

        public static StationEraChannel FindById(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            foreach (var channel in AllChannels())
            {
                if (channel != null && string.Equals(channel.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return channel;
                }
            }
            return null;
        }

        public static StationEraChannel FindForChannel(VirtualChannelDefinition channel)
        {
            if (channel == null)
            {
                return null;
            }
            var byId = FindById(channel.EraId) ?? FindById(channel.Id);
            if (byId != null)
            {
                return byId;
            }
            if (string.IsNullOrWhiteSpace(channel.Number) || string.IsNullOrWhiteSpace(channel.Name))
            {
                return null;
            }
            foreach (var era in AllChannels())
            {
                if (era != null
                    && (string.Equals(era.Number, channel.Number.Trim(), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(era.ShippedNumber, channel.Number.Trim(), StringComparison.OrdinalIgnoreCase))
                    && string.Equals(era.Name, channel.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return era;
                }
            }
            return null;
        }

        public static StationEraMarket FindMarket(int marketCode)
        {
            foreach (var market in Markets)
            {
                if (market != null && market.MarketCode == marketCode)
                {
                    return market;
                }
            }
            return null;
        }

        public static bool IsReservedStreamingNumber(string number)
        {
            int major;
            if (!VirtualChannelNumbering.TryParseMajor(number, out major))
            {
                return false;
            }
            return major >= ReservedStreamingStart && major <= ReservedStreamingEnd;
        }

        public static IEnumerable<StationEraChannel> AllChannels()
        {
            foreach (var channel in Streaming)
            {
                if (channel != null)
                {
                    yield return channel;
                }
            }
            foreach (var market in Markets)
            {
                if (market == null || market.Channels == null)
                {
                    continue;
                }
                foreach (var channel in market.Channels)
                {
                    if (channel != null)
                    {
                        yield return channel;
                    }
                }
            }
        }

        /// <summary>Year used for era fit: episode air date when present, otherwise production year.</summary>
        public static int? AirYear(LiveTvContentItem item)
        {
            if (item == null)
            {
                return null;
            }
            if (item.PremiereDate.HasValue)
            {
                return item.PremiereDate.Value.Year;
            }
            return item.ProductionYear;
        }

        public static bool YearInEra(StationEraChannel era, int year)
        {
            if (era == null)
            {
                return false;
            }
            int startYear;
            int endYear;
            if (!TryYear(era.Start, out startYear))
            {
                startYear = int.MinValue;
            }
            if (!TryYear(era.End, out endYear))
            {
                endYear = int.MaxValue;
            }
            return year >= startYear && year <= endYear;
        }

        public static bool TryYear(string value, out int year)
        {
            year = 0;
            if (string.IsNullOrWhiteSpace(value) || value.Trim().Length < 4)
            {
                return false;
            }
            return int.TryParse(value.Trim().Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out year);
        }

        private static StationEraFile Load()
        {
            var asm = typeof(StationEraCatalog).Assembly;
            using (var stream = asm.GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                {
                    return Empty();
                }
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                {
                    var json = reader.ReadToEnd();
                    var serializer = new DataContractJsonSerializer(typeof(StationEraFile));
                    using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                    {
                        var file = serializer.ReadObject(ms) as StationEraFile ?? Empty();
                        NormalizeOfferedNumbers(file);
                        return file;
                    }
                }
            }
        }

        /// <summary>Any offered lettered number becomes its decimal. The lettered form is kept as ShippedNumber.</summary>
        private static void NormalizeOfferedNumbers(StationEraFile file)
        {
            if (file == null)
            {
                return;
            }
            NormalizeList(file.Streaming);
            if (file.Markets == null)
            {
                return;
            }
            foreach (var market in file.Markets)
            {
                if (market != null)
                {
                    NormalizeList(market.Channels);
                }
            }
        }

        private static void NormalizeList(List<StationEraChannel> channels)
        {
            if (channels == null)
            {
                return;
            }
            foreach (var channel in channels)
            {
                if (channel == null || string.IsNullOrWhiteSpace(channel.Number))
                {
                    continue;
                }
                int major;
                char letter;
                if (!VirtualChannelNumbering.TryParse(channel.Number, out major, out letter) || letter == '\0')
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(channel.ShippedNumber))
                {
                    channel.ShippedNumber = channel.Number.Trim().ToUpperInvariant();
                }
                channel.Number = VirtualChannelNumbering.ToDecimal(channel.Number);
            }
        }

        private static StationEraFile Empty()
        {
            return new StationEraFile
            {
                ReservedStreamingStart = 180,
                ReservedStreamingEnd = 199,
                MinimumItemCount = 8,
                MinimumRuntimeMinutes = 720,
                Streaming = new List<StationEraChannel>(),
                Markets = new List<StationEraMarket>()
            };
        }
    }
}
