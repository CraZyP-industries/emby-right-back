using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>Result of rewriting shipped lettered channel numbers to decimals.</summary>
    public sealed class LetteredChannelNumberMigrationResult
    {
        public bool Changed { get; set; }

        public List<string> Conflicts { get; set; } = new List<string>();
    }

    /// <summary>
    /// Rewrites shipped lettered numbers such as 9A to 9.1. Channel ids stay the same.
    /// A number the owner typed is left alone. A decimal that is already used is not reused.
    /// </summary>
    public static class LetteredChannelNumberMigration
    {
        public static LetteredChannelNumberMigrationResult Apply(IList<VirtualChannelDefinition> channels)
        {
            var result = new LetteredChannelNumberMigrationResult();
            if (channels == null)
            {
                return result;
            }

            foreach (var channel in channels)
            {
                if (channel == null || string.IsNullOrWhiteSpace(channel.Number))
                {
                    continue;
                }
                var era = ShippedChannel(channel);
                if (era == null || string.IsNullOrWhiteSpace(era.ShippedNumber) || string.IsNullOrWhiteSpace(era.Number))
                {
                    continue;
                }
                if (!string.Equals(channel.Number.Trim(), era.ShippedNumber.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (string.Equals(channel.Number.Trim(), era.Number.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var taken = FindOther(channels, channel, era.Number);
                if (taken != null)
                {
                    result.Conflicts.Add(
                        "Channel " + channel.Id + " stays " + channel.Number.Trim()
                        + " because " + era.Number.Trim() + " is already used by " + taken.Id + ".");
                    continue;
                }
                channel.Number = era.Number.Trim();
                result.Changed = true;
            }
            return result;
        }

        private static StationEraChannel ShippedChannel(VirtualChannelDefinition channel)
        {
            return StationEraCatalog.FindById(channel.EraId) ?? StationEraCatalog.FindById(channel.Id);
        }

        private static VirtualChannelDefinition FindOther(IList<VirtualChannelDefinition> channels, VirtualChannelDefinition self, string number)
        {
            foreach (var channel in channels)
            {
                if (channel == null || ReferenceEquals(channel, self) || string.IsNullOrWhiteSpace(channel.Number))
                {
                    continue;
                }
                if (string.Equals(channel.Id, self.Id, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (string.Equals(channel.Number.Trim(), number.Trim(), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(VirtualChannelNumbering.ToDecimal(channel.Number), number.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return channel;
                }
            }
            return null;
        }
    }
}
