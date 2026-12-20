using System.Collections.Generic;

namespace RightBack.Core.Lineup
{
    public sealed class DmaMarket
    {
        public DmaMarket()
        {
        }

        public DmaMarket(int dmaCode, string name)
        {
            DmaCode = dmaCode;
            Name = name;
            Slug = MakeSlug(name);
        }

        public int DmaCode { get; set; }

        public string Name { get; set; }

        public string Slug { get; set; }

        public static string MakeSlug(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }
            var sb = new System.Text.StringBuilder();
            foreach (var ch in name.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                }
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-')
                {
                    sb.Append('-');
                }
            }
            return sb.ToString().Trim('-');
        }
    }

    public sealed class LocalStation
    {
        public LocalStation()
        {
        }

        public LocalStation(string channelNumber, string callSign, string network)
        {
            ChannelNumber = channelNumber;
            CallSign = callSign;
            Network = network;
            FillerChannelKey = string.IsNullOrEmpty(network) ? null : network.ToLowerInvariant();
        }

        /// <summary>Display channel number, e.g. "2" or "4.1".</summary>
        public string ChannelNumber { get; set; }

        public string CallSign { get; set; }

        public string Network { get; set; }

        /// <summary>Key used to pick network-matched filler, e.g. "nbc".</summary>
        public string FillerChannelKey { get; set; }

        public string Notes { get; set; }
    }

    public sealed class ChannelLineup
    {
        public string ZipCode { get; set; }

        public int? DmaCode { get; set; }

        public string MarketName { get; set; }

        public List<LocalStation> Stations { get; set; } = new List<LocalStation>();

        /// <summary>True when a manual DMA override chose the market.</summary>
        public bool IsOverride { get; set; }

        public List<string> Notes { get; set; } = new List<string>();
    }
}
