using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RightBack.Core.LiveTv;

namespace RightBack.Core.HdHomeRun
{
    /// <summary>The emulated tuner: its identity, discover.json, lineup_status.json and device.xml.</summary>
    public static class HdHomeRunDevice
    {
        public const string FriendlyName = "We'll Be Right Back";

        public const string Manufacturer = "Silicondust";

        /// <summary>
        /// A model without a built-in transcoder. For the HDTC models, clients offer transcode profiles and add ?transcode= to stream
        /// addresses, which this plugin does not support.
        /// </summary>
        public const string ModelNumber = "HDHR5-4US";

        public const string FirmwareName = "hdhomerun5_atsc";

        public const string FirmwareVersion = "20250815";

        /// <summary>Clients expect the field. It is a fixed placeholder, not a credential, and opens nothing.</summary>
        public const string DeviceAuth = "wbrb";

        private static readonly byte[] ChecksumTable = { 0xA, 0x5, 0xF, 0x6, 0x7, 0xC, 0x1, 0xB, 0x9, 0x2, 0x8, 0xD, 0x4, 0x3, 0xE, 0x0 };

        /// <summary>
        /// Eight hex digits that stay the same for one Emby server and differ between servers. Clients use the id to recognize a tuner they
        /// already know. The last digit is the checksum that SiliconDust's own library verifies.
        /// </summary>
        public static string DeviceId(string serverId)
        {
            byte[] hash;
            using (var sha = SHA256.Create())
            {
                hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("wbrb-hdhr:" + (serverId ?? string.Empty).Trim().ToLowerInvariant()));
            }
            uint id = 0x10000000u | ((uint)hash[0] << 16) | ((uint)hash[1] << 8) | (hash[2] & 0xF0u);
            return (id | Checksum(id)).ToString("X8", CultureInfo.InvariantCulture);
        }

        public static bool IsValidDeviceId(string deviceId)
        {
            uint id;
            return deviceId != null && deviceId.Length == 8
                && uint.TryParse(deviceId, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out id)
                && Checksum(id) == 0;
        }

        private static uint Checksum(uint id)
        {
            uint sum = 0;
            for (int shift = 28; shift >= 0; shift -= 8)
            {
                sum ^= ChecksumTable[(id >> shift) & 0xF];
                sum ^= (id >> (shift - 4)) & 0xF;
            }
            return sum;
        }

        /// <param name="serverId">Emby's server id.</param>
        /// <param name="baseUrl">Tuner address from <see cref="HdHomeRunUrls.FromRequest"/>.</param>
        /// <param name="tunerCount">Number of streams that can run at once.</param>
        public static HdHomeRunDiscover Discover(string serverId, string baseUrl, int tunerCount)
        {
            return new HdHomeRunDiscover
            {
                FriendlyName = FriendlyName,
                ModelNumber = ModelNumber,
                FirmwareName = FirmwareName,
                FirmwareVersion = FirmwareVersion,
                DeviceID = DeviceId(serverId),
                DeviceAuth = DeviceAuth,
                BaseURL = baseUrl,
                LineupURL = baseUrl + "/lineup.json",
                TunerCount = Math.Max(1, tunerCount)
            };
        }

        /// <summary>The lineup is always complete, so a scan never runs. Clients that ask for one get this answer straight away.</summary>
        public static HdHomeRunLineupStatus LineupStatus()
        {
            return new HdHomeRunLineupStatus
            {
                ScanInProgress = 0,
                ScanPossible = 1,
                Source = "Cable",
                SourceList = new List<string> { "Cable" }
            };
        }

        /// <summary>UPnP device description.</summary>
        public static string DeviceXml(string serverId, string baseUrl)
        {
            var id = DeviceId(serverId);
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.Append("<root xmlns=\"urn:schemas-upnp-org:device-1-0\">\n");
            sb.Append("  <specVersion><major>1</major><minor>0</minor></specVersion>\n");
            sb.Append("  <URLBase>").Append(XmltvGuideBuilder.Esc(baseUrl)).Append("</URLBase>\n");
            sb.Append("  <device>\n");
            sb.Append("    <deviceType>urn:schemas-upnp-org:device:MediaServer:1</deviceType>\n");
            sb.Append("    <friendlyName>").Append(XmltvGuideBuilder.Esc(FriendlyName)).Append("</friendlyName>\n");
            sb.Append("    <manufacturer>").Append(Manufacturer).Append("</manufacturer>\n");
            sb.Append("    <modelName>").Append(ModelNumber).Append("</modelName>\n");
            sb.Append("    <modelNumber>").Append(ModelNumber).Append("</modelNumber>\n");
            sb.Append("    <serialNumber>").Append(id).Append("</serialNumber>\n");
            sb.Append("    <UDN>uuid:57425242-4844-4852-8000-0000").Append(id.ToLowerInvariant()).Append("</UDN>\n");
            sb.Append("  </device>\n");
            sb.Append("</root>\n");
            return sb.ToString();
        }
    }
}
