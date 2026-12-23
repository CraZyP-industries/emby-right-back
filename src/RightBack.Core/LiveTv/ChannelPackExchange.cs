using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>v1.8.0: Summary of a channel's dayparts included in a portable Channel Pack.</summary>
    [DataContract]
    public sealed class ChannelPackDaypartEntry
    {
        [DataMember(Name = "channelId", Order = 0)]
        public string ChannelId { get; set; }

        [DataMember(Name = "channelName", Order = 1, EmitDefaultValue = false)]
        public string ChannelName { get; set; }

        [DataMember(Name = "rules", Order = 2)]
        public List<DaypartRule> Rules { get; set; } = new List<DaypartRule>();
    }

    /// <summary>
    /// v1.8.0: Portable break, pacing, and loudness settings included in a Channel Pack.
    /// Never contains secrets, API keys, server tokens, or host file paths.
    /// </summary>
    [DataContract]
    public sealed class ChannelPackBreakSettings
    {
        [DataMember(Name = "defaultBreakSeconds", Order = 0)]
        public int DefaultBreakSeconds { get; set; } = 180;

        [DataMember(Name = "liveTvDefaultBreakSeconds", Order = 1)]
        public int LiveTvDefaultBreakSeconds { get; set; } = 90;

        [DataMember(Name = "marathonBlockSize", Order = 2)]
        public int MarathonBlockSize { get; set; } = 1;

        [DataMember(Name = "clockAlignMinutes", Order = 3)]
        public int ClockAlignMinutes { get; set; }

        [DataMember(Name = "clockAlignMaxPadMinutes", Order = 4)]
        public int ClockAlignMaxPadMinutes { get; set; } = 15;

        [DataMember(Name = "fillerCooldownCount", Order = 5)]
        public int FillerCooldownCount { get; set; } = 5;

        [DataMember(Name = "fillerCooldownMinutes", Order = 6)]
        public int FillerCooldownMinutes { get; set; }

        [DataMember(Name = "fillerEraWeight", Order = 7)]
        public double FillerEraWeight { get; set; } = 2.0;

        [DataMember(Name = "unscannedFallbackBreakIntervalMinutes", Order = 8)]
        public int UnscannedFallbackBreakIntervalMinutes { get; set; }

        [DataMember(Name = "unscannedFallbackMinDurationMinutes", Order = 9)]
        public int UnscannedFallbackMinDurationMinutes { get; set; } = UnscannedBreakFallback.DefaultMinDurationMinutes;

        [DataMember(Name = "keepMultiPartEpisodesTogether", Order = 10)]
        public bool KeepMultiPartEpisodesTogether { get; set; } = true;

        [DataMember(Name = "enableHolidayOverrides", Order = 11)]
        public bool EnableHolidayOverrides { get; set; } = true;

        [DataMember(Name = "enableFillerLoudnessNormalization", Order = 12)]
        public bool EnableFillerLoudnessNormalization { get; set; } = true;

        [DataMember(Name = "fillerTargetLufs", Order = 13)]
        public double FillerTargetLufs { get; set; } = FillerLoudnessSettings.DefaultTargetLufs;

        [DataMember(Name = "fillerVolumeDb", Order = 14)]
        public double FillerVolumeDb { get; set; } = FillerLoudnessSettings.DefaultVolumeDb;

        /// <summary>v1.9.1: selected OSD theme (e.g. 80s-crt, 90s-cable, 2000s-digital, modern-hd, monochrome).</summary>
        [DataMember(Name = "osdTheme", Order = 15, EmitDefaultValue = false)]
        public string OsdTheme { get; set; }

        /// <summary>v1.9.1: Weather Channel era theme mode ("auto" or explicit weatherstar-3000/4000/intellistar/modern-hd).</summary>
        [DataMember(Name = "weatherThemeMode", Order = 16, EmitDefaultValue = false)]
        public string WeatherThemeMode { get; set; }

        /// <summary>"cap" or "match". Null in packs from versions without it, and then left as it is on import.</summary>
        [DataMember(Name = "fillerLevelingMode", Order = 17, EmitDefaultValue = false)]
        public string FillerLevelingMode { get; set; }

        [DataMember(Name = "fillerMaxJumpDb", Order = 18, EmitDefaultValue = false)]
        public double? FillerMaxJumpDb { get; set; }
    }

    /// <summary>
    /// v1.8.0: Versioned, portable Channel Pack JSON document (schemaVersion = 1).
    /// Contains channels, dayparts, holiday presets, and break/loudness settings — never secrets or tokens.
    /// </summary>
    [DataContract]
    public sealed class ChannelPackDocument
    {
        public const int CurrentSchemaVersion = 1;

        [DataMember(Name = "schemaVersion", Order = 0)]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        [DataMember(Name = "exportedAtUtc", Order = 1)]
        public string ExportedAtUtc { get; set; } = string.Empty;

        [DataMember(Name = "pluginVersion", Order = 2)]
        public string PluginVersion { get; set; } = string.Empty;

        [DataMember(Name = "channels", Order = 3)]
        public List<VirtualChannelDefinition> Channels { get; set; } = new List<VirtualChannelDefinition>();

        [DataMember(Name = "dayparts", Order = 4)]
        public List<ChannelPackDaypartEntry> Dayparts { get; set; } = new List<ChannelPackDaypartEntry>();

        [DataMember(Name = "holidayPresets", Order = 5)]
        public List<HolidayOverrideRule> HolidayPresets { get; set; } = new List<HolidayOverrideRule>();

        [DataMember(Name = "breakSettings", Order = 6, EmitDefaultValue = false)]
        public ChannelPackBreakSettings BreakSettings { get; set; }
    }

    /// <summary>Outcome of a Channel Pack import (or dry-run preview).</summary>
    [DataContract]
    public sealed class ChannelPackImportResult
    {
        [DataMember(Name = "success", Order = 0)]
        public bool Success { get; set; }

        [DataMember(Name = "dryRun", Order = 1)]
        public bool DryRun { get; set; }

        [DataMember(Name = "mode", Order = 2)]
        public string Mode { get; set; } = ChannelPackExchange.ModeMerge;

        [DataMember(Name = "error", Order = 3, EmitDefaultValue = false)]
        public string Error { get; set; }

        [DataMember(Name = "added", Order = 4)]
        public int Added { get; set; }

        [DataMember(Name = "updated", Order = 5)]
        public int Updated { get; set; }

        [DataMember(Name = "skipped", Order = 6)]
        public int Skipped { get; set; }

        [DataMember(Name = "channelsTotal", Order = 7)]
        public int ChannelsTotal { get; set; }

        [DataMember(Name = "daypartsImported", Order = 8)]
        public int DaypartsImported { get; set; }

        [DataMember(Name = "holidaysAdded", Order = 9)]
        public int HolidaysAdded { get; set; }

        [DataMember(Name = "holidaysUpdated", Order = 10)]
        public int HolidaysUpdated { get; set; }

        [DataMember(Name = "holidaysSkipped", Order = 11)]
        public int HolidaysSkipped { get; set; }

        [DataMember(Name = "holidaysTotal", Order = 12)]
        public int HolidaysTotal { get; set; }

        [DataMember(Name = "breakSettingsIncluded", Order = 13)]
        public bool BreakSettingsIncluded { get; set; }

        [DataMember(Name = "collisions", Order = 14)]
        public List<string> Collisions { get; set; } = new List<string>();

        [DataMember(Name = "warnings", Order = 15)]
        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>Resulting channel list to persist when DryRun is false (not serialized in API response).</summary>
        [IgnoreDataMember]
        public List<VirtualChannelDefinition> ResultingChannels { get; set; } = new List<VirtualChannelDefinition>();

        /// <summary>Resulting holiday list to persist when DryRun is false (not serialized in API response).</summary>
        [IgnoreDataMember]
        public List<HolidayOverrideRule> ResultingHolidays { get; set; } = new List<HolidayOverrideRule>();

        /// <summary>Break settings from the pack, if present (not serialized in API response).</summary>
        [IgnoreDataMember]
        public ChannelPackBreakSettings ResultingBreakSettings { get; set; }
    }

    /// <summary>v1.8.0: Pure-Core serializer and safe merger for portable WBRB Channel Packs.</summary>
    public static class ChannelPackExchange
    {
        public const string ModeMerge = "merge";
        public const string ModeReplace = "replace";

        public static string NormalizeMode(string mode)
        {
            if (string.Equals((mode ?? string.Empty).Trim(), ModeReplace, StringComparison.OrdinalIgnoreCase))
            {
                return ModeReplace;
            }
            return ModeMerge;
        }

        public static ChannelPackDocument Export(
            IEnumerable<VirtualChannelDefinition> channels,
            IEnumerable<HolidayOverrideRule> holidays,
            ChannelPackBreakSettings breakSettings,
            string pluginVersion,
            DateTime utcNow)
        {
            var pack = new ChannelPackDocument
            {
                SchemaVersion = ChannelPackDocument.CurrentSchemaVersion,
                ExportedAtUtc = (utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime())
                    .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                PluginVersion = pluginVersion ?? string.Empty,
                Channels = new List<VirtualChannelDefinition>(),
                Dayparts = new List<ChannelPackDaypartEntry>(),
                HolidayPresets = new List<HolidayOverrideRule>(),
                BreakSettings = breakSettings ?? new ChannelPackBreakSettings()
            };

            if (channels != null)
            {
                foreach (var c in channels)
                {
                    if (c == null) continue;
                    pack.Channels.Add(c);
                    if (c.Dayparts != null && c.Dayparts.Count > 0)
                    {
                        pack.Dayparts.Add(new ChannelPackDaypartEntry
                        {
                            ChannelId = c.Id,
                            ChannelName = c.Name,
                            Rules = new List<DaypartRule>(c.Dayparts)
                        });
                    }
                }
            }

            if (holidays != null)
            {
                foreach (var h in holidays)
                {
                    if (h != null) pack.HolidayPresets.Add(h);
                }
            }

            return pack;
        }

        public static string Serialize(ChannelPackDocument pack)
        {
            if (pack == null)
            {
                throw new ArgumentNullException(nameof(pack));
            }
            var serializer = new DataContractJsonSerializer(typeof(ChannelPackDocument));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, pack);
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static string SerializeResult(ChannelPackImportResult result)
        {
            if (result == null)
            {
                throw new ArgumentNullException(nameof(result));
            }
            var serializer = new DataContractJsonSerializer(typeof(ChannelPackImportResult));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, result);
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static bool TryDeserialize(string json, out ChannelPackDocument pack, out string error)
        {
            pack = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "Channel pack JSON is empty.";
                return false;
            }
            try
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                var serializer = new DataContractJsonSerializer(typeof(ChannelPackDocument));
                using (var ms = new MemoryStream(bytes))
                {
                    pack = (ChannelPackDocument)serializer.ReadObject(ms);
                }
            }
            catch (Exception ex)
            {
                error = "Invalid channel pack JSON: " + ex.Message;
                return false;
            }
            if (pack == null)
            {
                error = "Channel pack JSON deserialized to null.";
                return false;
            }
            if (pack.SchemaVersion != ChannelPackDocument.CurrentSchemaVersion)
            {
                error = "Unsupported channel pack schemaVersion " + pack.SchemaVersion + " (expected " + ChannelPackDocument.CurrentSchemaVersion + ").";
                return false;
            }
            pack.Channels = pack.Channels ?? new List<VirtualChannelDefinition>();
            pack.Dayparts = pack.Dayparts ?? new List<ChannelPackDaypartEntry>();
            pack.HolidayPresets = pack.HolidayPresets ?? new List<HolidayOverrideRule>();
            return true;
        }

        /// <summary>
        /// Safely imports a Channel Pack against the current channels and holidays.
        /// In merge mode, existing channels with the same id are updated, new channels are added unless their channel number
        /// collides with a different existing channel (in which case a collision warning is recorded and the colliding channel is skipped).
        /// In replace mode, the incoming channels replace existing channels (skipping any duplicate ids or numbers within the pack).
        /// </summary>
        public static ChannelPackImportResult Import(
            ChannelPackDocument incoming,
            IEnumerable<VirtualChannelDefinition> existingChannels,
            IEnumerable<HolidayOverrideRule> existingHolidays,
            string mode = ModeMerge,
            bool dryRun = true)
        {
            var normalizedMode = NormalizeMode(mode);
            var result = new ChannelPackImportResult
            {
                DryRun = dryRun,
                Mode = normalizedMode
            };

            if (incoming == null)
            {
                result.Success = false;
                result.Error = "Incoming channel pack is null.";
                return result;
            }
            if (incoming.SchemaVersion != ChannelPackDocument.CurrentSchemaVersion)
            {
                result.Success = false;
                result.Error = "Unsupported channel pack schemaVersion " + incoming.SchemaVersion + ".";
                return result;
            }

            // Index standalone daypart entries by channelId in case a pack stores dayparts separately.
            var standaloneDayparts = new Dictionary<string, List<DaypartRule>>(StringComparer.OrdinalIgnoreCase);
            if (incoming.Dayparts != null)
            {
                foreach (var entry in incoming.Dayparts)
                {
                    if (entry != null && !string.IsNullOrWhiteSpace(entry.ChannelId) && entry.Rules != null && entry.Rules.Count > 0)
                    {
                        standaloneDayparts[entry.ChannelId.Trim()] = entry.Rules;
                    }
                }
            }

            var currentChannels = (existingChannels ?? Enumerable.Empty<VirtualChannelDefinition>())
                .Where(c => c != null)
                .ToList();

            var mergedChannels = normalizedMode == ModeReplace
                ? new List<VirtualChannelDefinition>()
                : new List<VirtualChannelDefinition>(currentChannels);

            var indexById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var ownerByNumber = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < mergedChannels.Count; i++)
            {
                var c = mergedChannels[i];
                var cid = (c.Id ?? string.Empty).Trim();
                var cnum = NormalizeChannelNumber(c.Number);
                if (cid.Length > 0 && !indexById.ContainsKey(cid)) indexById[cid] = i;
                if (cnum.Length > 0 && !ownerByNumber.ContainsKey(cnum)) ownerByNumber[cnum] = cid;
            }

            var incomingChannels = incoming.Channels ?? new List<VirtualChannelDefinition>();
            var seenIncomingIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in incomingChannels)
            {
                if (raw == null)
                {
                    result.Skipped++;
                    continue;
                }
                var id = (raw.Id ?? string.Empty).Trim();
                if (id.Length == 0)
                {
                    id = VirtualChannelStore.Slug(raw.Name);
                }
                if (string.IsNullOrWhiteSpace(id))
                {
                    result.Skipped++;
                    result.Warnings.Add("Skipped a channel with no id or name.");
                    continue;
                }
                raw.Id = id;
                if (string.IsNullOrWhiteSpace(raw.Name))
                {
                    raw.Name = id;
                }
                if (!seenIncomingIds.Add(id))
                {
                    result.Skipped++;
                    result.Warnings.Add("Skipped duplicate channel id '" + id + "' inside pack.");
                    continue;
                }

                // Hydrate dayparts from top-level dayparts array if inline dayparts are empty.
                if ((raw.Dayparts == null || raw.Dayparts.Count == 0) && standaloneDayparts.TryGetValue(id, out var externalRules))
                {
                    raw.Dayparts = new List<DaypartRule>(externalRules);
                }

                var num = NormalizeChannelNumber(raw.Number);
                bool isUpdate = indexById.TryGetValue(id, out int existingIdx);

                // Check channel number collision against any OTHER channel.
                if (num.Length > 0 && ownerByNumber.TryGetValue(num, out string numOwner) && !string.Equals(numOwner, id, StringComparison.OrdinalIgnoreCase))
                {
                    var msg = "Channel number collision on #" + num + ": incoming '" + raw.Name + "' (" + id + ") collides with existing channel '" + numOwner + "'. Skipped.";
                    result.Collisions.Add(msg);
                    result.Warnings.Add(msg);
                    result.Skipped++;
                    continue;
                }

                if (isUpdate)
                {
                    var oldNum = NormalizeChannelNumber(mergedChannels[existingIdx].Number);
                    if (oldNum.Length > 0 && ownerByNumber.TryGetValue(oldNum, out string oldOwner) && string.Equals(oldOwner, id, StringComparison.OrdinalIgnoreCase))
                    {
                        ownerByNumber.Remove(oldNum);
                    }
                    mergedChannels[existingIdx] = raw;
                    if (num.Length > 0) ownerByNumber[num] = id;
                    result.Updated++;
                }
                else
                {
                    indexById[id] = mergedChannels.Count;
                    mergedChannels.Add(raw);
                    if (num.Length > 0) ownerByNumber[num] = id;
                    result.Added++;
                }

                if (raw.Dayparts != null && raw.Dayparts.Count > 0)
                {
                    result.DaypartsImported += raw.Dayparts.Count;
                }
            }

            // Holidays merge/replace
            var currentHolidays = (existingHolidays ?? Enumerable.Empty<HolidayOverrideRule>())
                .Where(h => h != null)
                .ToList();
            var mergedHolidays = normalizedMode == ModeReplace
                ? new List<HolidayOverrideRule>()
                : new List<HolidayOverrideRule>(currentHolidays);

            var holidayIdxByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < mergedHolidays.Count; i++)
            {
                var n = (mergedHolidays[i].Name ?? string.Empty).Trim();
                if (n.Length > 0 && !holidayIdxByName.ContainsKey(n)) holidayIdxByName[n] = i;
            }

            foreach (var h in incoming.HolidayPresets ?? new List<HolidayOverrideRule>())
            {
                if (h == null || string.IsNullOrWhiteSpace(h.Name))
                {
                    result.HolidaysSkipped++;
                    result.Warnings.Add("Skipped holiday preset with blank name.");
                    continue;
                }
                var hName = h.Name.Trim();
                if (holidayIdxByName.TryGetValue(hName, out int hIdx))
                {
                    mergedHolidays[hIdx] = h;
                    result.HolidaysUpdated++;
                }
                else
                {
                    holidayIdxByName[hName] = mergedHolidays.Count;
                    mergedHolidays.Add(h);
                    result.HolidaysAdded++;
                }
            }

            result.Success = true;
            result.ChannelsTotal = mergedChannels.Count;
            result.HolidaysTotal = mergedHolidays.Count;
            result.BreakSettingsIncluded = incoming.BreakSettings != null;
            result.ResultingChannels = mergedChannels;
            result.ResultingHolidays = mergedHolidays;
            result.ResultingBreakSettings = incoming.BreakSettings;
            return result;
        }

        private static string NormalizeChannelNumber(string number)
        {
            return (number ?? string.Empty).Trim();
        }
    }
}
