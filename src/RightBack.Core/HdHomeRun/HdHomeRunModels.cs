using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RightBack.Core.HdHomeRun
{
    /// <summary>discover.json of an HDHomeRun tuner.</summary>
    [DataContract]
    public sealed class HdHomeRunDiscover
    {
        [DataMember(Name = "FriendlyName", Order = 0)]
        public string FriendlyName { get; set; }

        [DataMember(Name = "ModelNumber", Order = 1)]
        public string ModelNumber { get; set; }

        [DataMember(Name = "FirmwareName", Order = 2)]
        public string FirmwareName { get; set; }

        [DataMember(Name = "FirmwareVersion", Order = 3)]
        public string FirmwareVersion { get; set; }

        [DataMember(Name = "DeviceID", Order = 4)]
        public string DeviceID { get; set; }

        [DataMember(Name = "DeviceAuth", Order = 5)]
        public string DeviceAuth { get; set; }

        [DataMember(Name = "BaseURL", Order = 6)]
        public string BaseURL { get; set; }

        [DataMember(Name = "LineupURL", Order = 7)]
        public string LineupURL { get; set; }

        [DataMember(Name = "TunerCount", Order = 8)]
        public int TunerCount { get; set; }
    }

    /// <summary>lineup_status.json. The flags are 0 or 1, as on a real tuner.</summary>
    [DataContract]
    public sealed class HdHomeRunLineupStatus
    {
        [DataMember(Name = "ScanInProgress", Order = 0)]
        public int ScanInProgress { get; set; }

        [DataMember(Name = "ScanPossible", Order = 1)]
        public int ScanPossible { get; set; }

        [DataMember(Name = "Source", Order = 2)]
        public string Source { get; set; }

        [DataMember(Name = "SourceList", Order = 3)]
        public List<string> SourceList { get; set; }
    }

    /// <summary>One channel in lineup.json.</summary>
    [DataContract]
    public sealed class HdHomeRunLineupItem
    {
        [DataMember(Name = "GuideNumber", Order = 0)]
        public string GuideNumber { get; set; }

        [DataMember(Name = "GuideName", Order = 1)]
        public string GuideName { get; set; }

        [DataMember(Name = "VideoCodec", Order = 2)]
        public string VideoCodec { get; set; }

        [DataMember(Name = "AudioCodec", Order = 3)]
        public string AudioCodec { get; set; }

        /// <summary>1 for HD. A real tuner leaves the field out for SD channels.</summary>
        [DataMember(Name = "HD", Order = 4, EmitDefaultValue = false)]
        public int HD { get; set; }

        [DataMember(Name = "URL", Order = 5)]
        public string URL { get; set; }
    }

    public static class HdHomeRunJson
    {
        public static string Serialize<T>(T value)
        {
            using (var ms = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(ms, value);
                // The serializer writes every slash as "\/". That is valid JSON, but real tuners do not, and simple clients may not unescape it.
                return System.Text.Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/");
            }
        }
    }
}
