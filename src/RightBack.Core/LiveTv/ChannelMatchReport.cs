using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.LiveTv
{
    [DataContract]
    public sealed class ChannelMatchRow
    {
        [DataMember(Name = "key")]
        public string Key { get; set; }

        [DataMember(Name = "title")]
        public string Title { get; set; }

        [DataMember(Name = "year")]
        public int? Year { get; set; }

        [DataMember(Name = "channelId")]
        public string ChannelId { get; set; }

        [DataMember(Name = "channelName")]
        public string ChannelName { get; set; }

        [DataMember(Name = "reason")]
        public string Reason { get; set; }

        [DataMember(Name = "confidence")]
        public string Confidence { get; set; }

        [DataMember(Name = "ownerChoice")]
        public bool OwnerChoice { get; set; }

        [DataMember(Name = "needsChannel")]
        public bool NeedsChannel { get; set; }
    }

    [DataContract]
    public sealed class ChannelMatchReport
    {
        [DataMember(Name = "matches")]
        public List<ChannelMatchRow> Matches { get; set; } = new List<ChannelMatchRow>();

        [DataMember(Name = "needsChannel")]
        public List<ChannelMatchRow> NeedsChannel { get; set; } = new List<ChannelMatchRow>();
    }

    /// <summary>Builds the settings-page match list from the local library. Nothing is sent outside the server.</summary>
    public static class ChannelMatchBuilder
    {
        public const int BatchSize = 200;

        public static ChannelMatchReport Build(IList<LiveTvContentItem> library, IList<VirtualChannelDefinition> channels)
        {
            var report = new ChannelMatchReport();
            if (library == null)
            {
                return report;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int processed = 0;
            foreach (var item in library)
            {
                if (item == null)
                {
                    continue;
                }
                var key = SeriesOriginResolver.MatchKey(item);
                if (string.IsNullOrEmpty(key) || !seen.Add(key))
                {
                    continue;
                }
                report.Matches.Add(Describe(item, channels));
                processed++;
                if (processed % BatchSize == 0)
                {
                    // Batch boundary only. Matching stays on this thread and uses local metadata.
                }
            }
            foreach (var row in report.Matches)
            {
                if (row.NeedsChannel)
                {
                    report.NeedsChannel.Add(row);
                }
            }
            return report;
        }

        public static ChannelMatchRow Describe(LiveTvContentItem item, IList<VirtualChannelDefinition> channels)
        {
            var origin = ChannelProgrammingFit.ResolveOrigin(item);
            var owner = ChannelMatchStore.Find(item);
            var row = new ChannelMatchRow
            {
                Key = SeriesOriginResolver.MatchKey(item),
                Title = !string.IsNullOrWhiteSpace(item.SeriesName) ? item.SeriesName : item.Title,
                Year = item.ProductionYear ?? StationEraCatalog.AirYear(item),
                OwnerChoice = owner != null
            };
            if (owner != null)
            {
                row.ChannelId = owner.ChannelId;
                row.ChannelName = ChannelName(channels, owner.ChannelId);
                row.Confidence = "owner";
                row.Reason = "You chose this channel. Automatic matching will not change it.";
                return row;
            }

            var fitting = FittingChannels(item, channels);
            bool unknownSeries = origin.Kind == SeriesCarriageKind.Unknown && (item == null || !item.IsMovie);
            if (fitting.Count == 0 || unknownSeries)
            {
                row.NeedsChannel = true;
                row.Confidence = "low";
                row.Reason = origin.Kind == SeriesCarriageKind.Unknown
                    ? "Needs a channel. The library does not say where this first aired."
                    : "Needs a channel. No saved channel matches where this first aired.";
                return row;
            }

            row.ChannelId = fitting[0].Id;
            row.ChannelName = fitting[0].Name;
            row.Confidence = origin.Source != null && origin.Source.StartsWith("catalog", StringComparison.OrdinalIgnoreCase) ? "high" : "medium";
            row.Reason = ReasonFor(origin, fitting[0]);
            return row;
        }

        private static List<VirtualChannelDefinition> FittingChannels(LiveTvContentItem item, IList<VirtualChannelDefinition> channels)
        {
            var fitting = new List<VirtualChannelDefinition>();
            if (channels == null)
            {
                return fitting;
            }
            foreach (var channel in channels)
            {
                if (channel != null && ChannelProgrammingFit.AppliesTo(channel) && ChannelProgrammingFit.Fits(channel, item))
                {
                    fitting.Add(channel);
                }
            }
            return fitting;
        }

        private static string ChannelName(IList<VirtualChannelDefinition> channels, string channelId)
        {
            if (channels == null)
            {
                return channelId;
            }
            foreach (var channel in channels)
            {
                if (channel != null && string.Equals(channel.Id, channelId, StringComparison.OrdinalIgnoreCase))
                {
                    return channel.Name;
                }
            }
            return channelId;
        }

        private static string ReasonFor(SeriesOrigin origin, VirtualChannelDefinition channel)
        {
            if (origin.Kind == SeriesCarriageKind.NetworkPrimetime)
            {
                return "First aired on " + (origin.Brand ?? "its network").ToUpperInvariant() + ", so it belongs on " + channel.Name + ".";
            }
            if (origin.Kind == SeriesCarriageKind.FirstRunSyndication)
            {
                return "First-run syndication, so it can air on " + channel.Name + ".";
            }
            if (origin.Kind == SeriesCarriageKind.StreamingOriginal)
            {
                return "A " + (origin.Brand ?? "streaming") + " original, so it belongs on " + channel.Name + ".";
            }
            if (origin.Kind == SeriesCarriageKind.PublicTelevision)
            {
                return "Public television, so it belongs on " + channel.Name + ".";
            }
            if (origin.Kind == SeriesCarriageKind.Unknown)
            {
                return "No first-aired network is listed, so this movie can air on " + channel.Name + ".";
            }
            return "Matched to " + channel.Name + " from the library metadata.";
        }
    }
}
