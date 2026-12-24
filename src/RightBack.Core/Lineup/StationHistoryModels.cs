using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.Lineup
{
    [DataContract]
    public sealed class StationHistoryDocument
    {
        [DataMember(Name = "schemaVersion")]
        public int SchemaVersion { get; set; }

        [DataMember(Name = "generatedUtc")]
        public string GeneratedUtc { get; set; }

        [DataMember(Name = "markets")]
        public List<StationHistoryMarket> Markets { get; set; }

        [DataMember(Name = "stations")]
        public List<StationHistoryStation> Stations { get; set; }

        [DataMember(Name = "zipToMarket")]
        public List<StationHistoryZip> ZipToMarket { get; set; }
    }

    [DataContract]
    public sealed class StationHistoryMarket
    {
        [DataMember(Name = "marketCode")]
        public int MarketCode { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "slug")]
        public string Slug { get; set; }
    }

    [DataContract]
    public sealed class StationHistoryStation
    {
        [DataMember(Name = "stationId")]
        public string StationId { get; set; }

        [DataMember(Name = "marketCode")]
        public int MarketCode { get; set; }

        [DataMember(Name = "rfChannel")]
        public string RfChannel { get; set; }

        [DataMember(Name = "virtualChannel")]
        public string VirtualChannel { get; set; }

        [DataMember(Name = "fccFacilityId")]
        public int? FccFacilityId { get; set; }

        [DataMember(Name = "history")]
        public List<StationHistorySpan> History { get; set; }
    }

    [DataContract]
    public sealed class StationHistorySpan
    {
        [DataMember(Name = "callSign")]
        public string CallSign { get; set; }

        [DataMember(Name = "network")]
        public string Network { get; set; }

        [DataMember(Name = "startYear")]
        public int? StartYear { get; set; }

        [DataMember(Name = "endYear")]
        public int? EndYear { get; set; }

        [DataMember(Name = "source")]
        public string Source { get; set; }

        [DataMember(Name = "notes")]
        public string Notes { get; set; }
    }

    [DataContract]
    public sealed class StationHistoryZip
    {
        [DataMember(Name = "zip")]
        public string Zip { get; set; }

        [DataMember(Name = "marketCode")]
        public int MarketCode { get; set; }
    }

    /// <summary>Call sign and network in force for one station in one calendar year.</summary>
    public sealed class StationYearIdentity
    {
        public string StationId { get; set; }

        public int MarketCode { get; set; }

        public string VirtualChannel { get; set; }

        public string CallSign { get; set; }

        public string Network { get; set; }

        public int Year { get; set; }

        public string Source { get; set; }
    }
}
