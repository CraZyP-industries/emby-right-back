using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace RightBack.Core.LiveTv
{
    [DataContract]
    public sealed class NetworkEraRow
    {
        [DataMember(Name = "brand")]
        public string Brand { get; set; }

        [DataMember(Name = "startYear")]
        public int StartYear { get; set; }

        [DataMember(Name = "endYear")]
        public int? EndYear { get; set; }
    }

    [DataContract]
    public sealed class NetworkEraFile
    {
        [DataMember(Name = "networks")]
        public List<NetworkEraRow> Networks { get; set; }
    }

    /// <summary>Launch years for networks and services. Used to reject a studio name that did not exist yet.</summary>
    public static class NetworkEraCatalog
    {
        public const string ResourceName = "RightBack.Core.LiveTv.Data.network-eras.v1.json";

        private static readonly Dictionary<string, NetworkEraRow> ByBrand = Load();

        public static bool ExistedAt(string brand, int? year)
        {
            if (string.IsNullOrWhiteSpace(brand) || !year.HasValue)
            {
                return true;
            }
            NetworkEraRow row;
            if (!ByBrand.TryGetValue(brand.Trim(), out row) || row == null)
            {
                return true;
            }
            if (year.Value < row.StartYear)
            {
                return false;
            }
            return !row.EndYear.HasValue || year.Value <= row.EndYear.Value;
        }

        private static Dictionary<string, NetworkEraRow> Load()
        {
            var map = new Dictionary<string, NetworkEraRow>(StringComparer.OrdinalIgnoreCase);
            var asm = typeof(NetworkEraCatalog).Assembly;
            using (var stream = asm.GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                {
                    return map;
                }
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                {
                    var json = reader.ReadToEnd();
                    var serializer = new DataContractJsonSerializer(typeof(NetworkEraFile));
                    using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                    {
                        var file = serializer.ReadObject(ms) as NetworkEraFile;
                        if (file == null || file.Networks == null)
                        {
                            return map;
                        }
                        foreach (var row in file.Networks)
                        {
                            if (row != null && !string.IsNullOrWhiteSpace(row.Brand))
                            {
                                map[row.Brand.Trim()] = row;
                            }
                        }
                    }
                }
            }
            return map;
        }
    }
}
