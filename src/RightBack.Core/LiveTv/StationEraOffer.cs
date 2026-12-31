using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.LiveTv
{
    /// <summary>Preview of old-branding and streaming channels that can be added to a saved lineup.</summary>
    [DataContract]
    public sealed class StationEraOfferPreview
    {
        [DataMember(Name = "marketCode")]
        public int? MarketCode { get; set; }

        [DataMember(Name = "channels")]
        public List<VirtualChannelDefinition> Channels { get; set; } = new List<VirtualChannelDefinition>();

        [DataMember(Name = "renameChannelId")]
        public string RenameChannelId { get; set; }

        [DataMember(Name = "renameFrom")]
        public string RenameFrom { get; set; }

        [DataMember(Name = "renameTo")]
        public string RenameTo { get; set; }

        [DataMember(Name = "renameAlias")]
        public string RenameAlias { get; set; }

        [DataMember(Name = "notes")]
        public List<string> Notes { get; set; } = new List<string>();
    }

    /// <summary>
    /// Offers era and streaming channels without rewriting channels the owner already saved.
    /// </summary>
    public static class StationEraOffer
    {
        public static StationEraOfferPreview Preview(IEnumerable<VirtualChannelDefinition> existing, int? marketCode)
        {
            var preview = new StationEraOfferPreview { MarketCode = marketCode };
            var saved = existing == null ? new List<VirtualChannelDefinition>() : new List<VirtualChannelDefinition>(existing);
            var market = ResolveMarket(saved, marketCode);
            if (market != null)
            {
                preview.MarketCode = market.MarketCode;
                if (market.Channels != null)
                {
                    foreach (var era in market.Channels)
                    {
                        AddIfMissing(preview, saved, era);
                    }
                }
                OfferRename(preview, saved, market.RegularRename);
            }
            else
            {
                preview.Notes.Add("No old-branding market matched this lineup. Streaming channels are still offered.");
            }

            foreach (var era in StationEraCatalog.Streaming)
            {
                AddIfMissing(preview, saved, era);
            }
            foreach (var note in LetteredChannelNumberMigration.Apply(Clone(saved)).Conflicts)
            {
                preview.Notes.Add(note);
            }
            return preview;
        }

        private static List<VirtualChannelDefinition> Clone(List<VirtualChannelDefinition> saved)
        {
            var copy = new List<VirtualChannelDefinition>();
            foreach (var channel in saved)
            {
                if (channel != null)
                {
                    copy.Add(new VirtualChannelDefinition { Id = channel.Id, EraId = channel.EraId, Number = channel.Number, Name = channel.Name });
                }
            }
            return copy;
        }

        public static List<VirtualChannelDefinition> Apply(
            IEnumerable<VirtualChannelDefinition> existing,
            StationEraOfferPreview preview,
            out int addedCount,
            out bool renamed)
        {
            addedCount = 0;
            renamed = false;
            var result = new List<VirtualChannelDefinition>();
            if (existing != null)
            {
                foreach (var channel in existing)
                {
                    if (channel != null)
                    {
                        result.Add(channel);
                    }
                }
            }
            if (preview == null)
            {
                return result;
            }

            if (!string.IsNullOrWhiteSpace(preview.RenameChannelId) && !string.IsNullOrWhiteSpace(preview.RenameTo))
            {
                foreach (var channel in result)
                {
                    if (channel == null || !string.Equals(channel.Id, preview.RenameChannelId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (!IsDefaultName(channel.Name, preview.RenameFrom))
                    {
                        break;
                    }
                    channel.Name = preview.RenameTo;
                    if (!string.IsNullOrWhiteSpace(preview.RenameAlias)
                        && (string.IsNullOrWhiteSpace(channel.StationAlias)
                            || string.Equals(channel.StationAlias, "ind", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(channel.StationAlias, "mnt", StringComparison.OrdinalIgnoreCase)))
                    {
                        channel.StationAlias = preview.RenameAlias;
                    }
                    renamed = true;
                    break;
                }
            }

            int ignored;
            var merged = RightBack.Core.Onboarding.SetupWizardPlanner.MergeChannels(result, preview.Channels, false, out ignored);
            addedCount = ignored;
            VirtualChannelNumbering.Sort(merged);
            return merged;
        }

        public static VirtualChannelDefinition CreateChannel(StationEraChannel era)
        {
            if (era == null)
            {
                return null;
            }
            return new VirtualChannelDefinition
            {
                Id = era.Id,
                Number = era.Number,
                Name = era.Name,
                StationAlias = FillerAlias(era),
                Tier = era.IsStreaming ? "cable" : "local",
                EraId = era.Id,
                ContentType = "Mixed",
                FallbackToAllWhenEmpty = false,
                MinimumItemCount = StationEraCatalog.MinimumItemCount,
                MinimumRuntimeMinutes = StationEraCatalog.MinimumRuntimeMinutes,
                EnableBumpers = true,
                EnableIdents = true
            };
        }

        /// <summary>
        /// Independent old-branding channels keep the period call sign so filler can prefer matching station IDs.
        /// Network and streaming channels keep the brand token used by programming fit.
        /// </summary>
        private static string FillerAlias(StationEraChannel era)
        {
            if (era != null
                && era.IsOldBranding
                && string.Equals(era.Brand, "ind", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(era.CallSign))
            {
                return era.CallSign;
            }
            return era != null ? era.Brand : null;
        }

        private static void AddIfMissing(StationEraOfferPreview preview, List<VirtualChannelDefinition> saved, StationEraChannel era)
        {
            if (era == null || string.IsNullOrWhiteSpace(era.Id))
            {
                return;
            }
            foreach (var channel in saved)
            {
                if (channel == null)
                {
                    continue;
                }
                if (string.Equals(channel.Id, era.Id, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(channel.EraId, era.Id, StringComparison.OrdinalIgnoreCase)
                    || VirtualChannelNumbering.SameNumber(channel.Number, era.Number)
                    || (!string.IsNullOrWhiteSpace(era.ShippedNumber) && string.Equals(channel.Number, era.ShippedNumber, StringComparison.OrdinalIgnoreCase)))
                {
                    return;
                }
            }
            preview.Channels.Add(CreateChannel(era));
        }

        private static void OfferRename(StationEraOfferPreview preview, List<VirtualChannelDefinition> saved, StationEraRename rename)
        {
            if (rename == null)
            {
                return;
            }
            foreach (var channel in saved)
            {
                if (channel == null)
                {
                    continue;
                }
                bool numberMatch = string.Equals(channel.Number, rename.Number, StringComparison.OrdinalIgnoreCase);
                bool callMatch = ContainsCall(channel, rename.CallSign);
                if (!numberMatch && !callMatch)
                {
                    continue;
                }
                if (string.Equals(channel.Name, rename.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (!IsDefaultSavedName(channel.Name, rename))
                {
                    preview.Notes.Add("Channel " + channel.Number + " keeps the saved name \"" + channel.Name + "\".");
                    return;
                }
                preview.RenameChannelId = channel.Id;
                preview.RenameFrom = channel.Name;
                preview.RenameTo = rename.Name;
                preview.RenameAlias = rename.Alias;
                return;
            }
        }

        private static bool IsDefaultSavedName(string name, StationEraRename rename)
        {
            if (string.IsNullOrWhiteSpace(name) || rename.DefaultNames == null)
            {
                return false;
            }
            foreach (var candidate in rename.DefaultNames)
            {
                if (string.Equals(name.Trim(), candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return IsShippedNumberedName(name, rename);
        }

        /// <summary>
        /// Recognizes the "CALL NUMBER (BRAND)" form used for built-in station labels, such as "WWOR 9 (My9)".
        /// A name the owner typed does not match this pattern.
        /// </summary>
        private static bool IsShippedNumberedName(string name, StationEraRename rename)
        {
            if (rename == null || string.IsNullOrWhiteSpace(rename.CallSign) || string.IsNullOrWhiteSpace(rename.Number))
            {
                return false;
            }
            var trimmed = name.Trim();
            var prefix = rename.CallSign.Trim() + " " + rename.Number.Trim() + " (";
            if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !trimmed.EndsWith(")", StringComparison.Ordinal))
            {
                return false;
            }
            var brand = trimmed.Substring(prefix.Length, trimmed.Length - prefix.Length - 1).Trim();
            if (brand.Length == 0 || rename.DefaultNames == null)
            {
                return false;
            }
            foreach (var candidate in rename.DefaultNames)
            {
                if (candidate != null && candidate.IndexOf("(" + brand + ")", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
                if (string.Equals(candidate, brand, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return string.Equals(brand, "My9", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "IND", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "MNT", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDefaultName(string current, string expectedFrom)
        {
            return string.Equals((current ?? string.Empty).Trim(), (expectedFrom ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsCall(VirtualChannelDefinition channel, string callSign)
        {
            if (string.IsNullOrWhiteSpace(callSign))
            {
                return false;
            }
            var token = callSign.Trim();
            return ContainsToken(channel.Id, token) || ContainsToken(channel.Name, token) || ContainsToken(channel.StationAlias, token);
        }

        private static bool ContainsToken(string value, string token)
        {
            return !string.IsNullOrWhiteSpace(value) && value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static StationEraMarket ResolveMarket(List<VirtualChannelDefinition> saved, int? marketCode)
        {
            if (marketCode.HasValue)
            {
                var named = StationEraCatalog.FindMarket(marketCode.Value);
                if (named != null)
                {
                    return named;
                }
            }
            foreach (var market in StationEraCatalog.Markets)
            {
                if (market == null || market.Channels == null)
                {
                    continue;
                }
                foreach (var channel in saved)
                {
                    if (LooksLikeMarket(channel, market))
                    {
                        return market;
                    }
                }
            }
            return null;
        }

        private static bool LooksLikeMarket(VirtualChannelDefinition channel, StationEraMarket market)
        {
            if (channel == null)
            {
                return false;
            }
            if (market.RegularRename != null && ContainsCall(channel, market.RegularRename.CallSign))
            {
                return true;
            }
            foreach (var era in market.Channels)
            {
                if (era != null && (ContainsCall(channel, era.CallSign) || ContainsCall(channel, era.ParentCallSign)))
                {
                    return true;
                }
            }
            if (market.DetectCallSigns == null)
            {
                return false;
            }
            foreach (var callSign in market.DetectCallSigns)
            {
                if (ContainsCall(channel, callSign))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
