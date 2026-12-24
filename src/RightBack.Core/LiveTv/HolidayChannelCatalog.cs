using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.LiveTv
{
    /// <summary>Wizard grouping for holiday channels. Only Christian / American groups default to selected.</summary>
    public static class HolidayChannelGroups
    {
        public const string Christian = "christian";
        public const string American = "american";
        public const string ChristianAndAmerican = "christian_and_american";
        public const string Jewish = "jewish";
        public const string Muslim = "muslim";
        public const string Hindu = "hindu";
        public const string Cultural = "cultural";
        public const string Seasonal = "seasonal";
        public const string Civic = "civic";
        public const string PopCulture = "pop_culture";

        public static readonly string[] All =
        {
            Christian, American, ChristianAndAmerican, Jewish, Muslim, Hindu, Cultural, Seasonal, Civic, PopCulture
        };

        /// <summary>Wizard checkbox default. Does not force-enable a channel that lacks media.</summary>
        public static bool DefaultSelected(string group)
        {
            var g = (group ?? string.Empty).Trim().ToLowerInvariant();
            return g == Christian || g == American || g == ChristianAndAmerican;
        }

        public static string DisplayLabel(string group)
        {
            switch ((group ?? string.Empty).Trim().ToLowerInvariant())
            {
                case Christian: return "Christian";
                case American: return "American";
                case ChristianAndAmerican: return "Christian & American";
                case Jewish: return "Jewish";
                case Muslim: return "Muslim";
                case Hindu: return "Hindu";
                case Cultural: return "Cultural";
                case Seasonal: return "Seasonal";
                case Civic: return "Civic";
                case PopCulture: return "Pop culture";
                default: return string.IsNullOrWhiteSpace(group) ? "Other" : group.Trim();
            }
        }
    }

    /// <summary>One built-in holiday channel the setup wizard can offer.</summary>
    [DataContract]
    public sealed class HolidayChannelPreset
    {
        [DataMember(Name = "id")]
        public string Id { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "group")]
        public string Group { get; set; }

        [DataMember(Name = "groupLabel")]
        public string GroupLabel { get; set; }

        /// <summary>Wizard UI checkbox default only. Does not force-enable a channel that lacks media.</summary>
        [DataMember(Name = "defaultSelected")]
        public bool DefaultSelected { get; set; }

        /// <summary>True for holidays that already shipped as built-in seasonal presets.</summary>
        [DataMember(Name = "builtIn")]
        public bool BuiltIn { get; set; }

        /// <summary>Newly qualifying or borderline entries stay off the air until the media threshold is met.</summary>
        [DataMember(Name = "requiresMediaThreshold")]
        public bool RequiresMediaThreshold { get; set; }

        [DataMember(Name = "keywords")]
        public List<string> Keywords { get; set; } = new List<string>();

        [DataMember(Name = "note")]
        public string Note { get; set; }

        [DataMember(Name = "startMonth")]
        public int StartMonth { get; set; }

        [DataMember(Name = "startDay")]
        public int StartDay { get; set; }

        [DataMember(Name = "endMonth")]
        public int EndMonth { get; set; }

        [DataMember(Name = "endDay")]
        public int EndDay { get; set; }

        [DataMember(Name = "priority")]
        public int Priority { get; set; }

        [DataMember(Name = "minimumItemCount")]
        public int MinimumItemCount { get; set; } = ChannelMediaGate.RecommendedMinimumItemCount;

        [DataMember(Name = "minimumRuntimeMinutes")]
        public int MinimumRuntimeMinutes { get; set; } = ChannelMediaGate.RecommendedMinimumRuntimeMinutes;
    }

    /// <summary>Holiday preset plus observed library counts for the setup wizard.</summary>
    [DataContract]
    public sealed class HolidayChannelStatus
    {
        [DataMember(Name = "id")]
        public string Id { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "group")]
        public string Group { get; set; }

        [DataMember(Name = "groupLabel")]
        public string GroupLabel { get; set; }

        [DataMember(Name = "defaultSelected")]
        public bool DefaultSelected { get; set; }

        [DataMember(Name = "builtIn")]
        public bool BuiltIn { get; set; }

        [DataMember(Name = "requiresMediaThreshold")]
        public bool RequiresMediaThreshold { get; set; }

        [DataMember(Name = "keywords")]
        public List<string> Keywords { get; set; } = new List<string>();

        [DataMember(Name = "note")]
        public string Note { get; set; }

        [DataMember(Name = "matchingItemCount")]
        public int MatchingItemCount { get; set; }

        [DataMember(Name = "matchingRuntimeMinutes")]
        public double MatchingRuntimeMinutes { get; set; }

        [DataMember(Name = "minimumItemCount")]
        public int MinimumItemCount { get; set; }

        [DataMember(Name = "minimumRuntimeMinutes")]
        public int MinimumRuntimeMinutes { get; set; }

        [DataMember(Name = "meetsMediaThreshold")]
        public bool MeetsMediaThreshold { get; set; }

        [DataMember(Name = "selectable")]
        public bool Selectable { get; set; }

        [DataMember(Name = "statusLabel")]
        public string StatusLabel { get; set; }
    }

    /// <summary>
    /// Audited holiday-channel catalog for the setup wizard. Existing <see cref="HolidayPresets.Classic"/> names stay unchanged.
    /// </summary>
    public static class HolidayChannelCatalog
    {
        public const int FirstChannelNumber = 301;

        public static List<HolidayChannelPreset> All()
        {
            return new List<HolidayChannelPreset>
            {
                Make("christmas", "Christmas", HolidayChannelGroups.ChristianAndAmerican, true, false, 12, 15, 12, 26, 10, null, "christmas"),
                Make("halloween", "Halloween / Spooky", HolidayChannelGroups.American, true, false, 10, 25, 10, 31, 10, "Secular American pop-culture holiday", "halloween"),
                Make("thanksgiving", "Thanksgiving", HolidayChannelGroups.American, true, false, 11, 20, 11, 30, 10, null, "thanksgiving"),
                Make("valentines-day", "Valentine's Day", HolidayChannelGroups.ChristianAndAmerican, true, false, 2, 7, 2, 14, 10, "Christian saint / secular romance", "valentine"),
                Make("new-years", "New Year's Eve / New Year's Day", HolidayChannelGroups.American, false, true, 12, 31, 1, 2, 20, null, "new year's eve", "new year's day", "new year"),
                Make("easter", "Easter", HolidayChannelGroups.Christian, false, true, 3, 20, 4, 25, 10, null, "easter", "easter bunny"),
                Make("dia-de-los-muertos", "Día de los Muertos", HolidayChannelGroups.Cultural, false, true, 10, 31, 11, 2, 10, "Matches Día de Muertos titles; generic zombie films are left out", "día de muertos", "dia de muertos", "dia de los muertos"),
                Make("hanukkah", "Hanukkah", HolidayChannelGroups.Jewish, false, true, 11, 27, 12, 30, 10, null, "hanukkah", "chanukah"),
                Make("independence-day", "Independence Day / Fourth of July", HolidayChannelGroups.American, false, true, 7, 1, 7, 4, 10, null, "fourth of july", "4th of july", "july 4", "independence day"),
                Make("mardi-gras", "Mardi Gras", HolidayChannelGroups.Cultural, false, true, 2, 1, 3, 10, 8, null, "mardi gras", "fat tuesday"),
                Make("mothers-day", "Mother's Day", HolidayChannelGroups.American, false, true, 5, 1, 5, 15, 8, null, "mother's day", "mothers day", "mother’s day"),
                Make("lunar-new-year", "Chinese / Lunar New Year", HolidayChannelGroups.Cultural, false, true, 1, 20, 2, 20, 8, null, "lunar new year", "chinese new year")
            };
        }

        public static HolidayChannelPreset Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            foreach (var p in All())
            {
                if (string.Equals(p.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return p;
                }
            }
            return null;
        }

        public static List<string> DefaultSelectedIds()
        {
            var ids = new List<string>();
            foreach (var p in All())
            {
                if (p.DefaultSelected)
                {
                    ids.Add(p.Id);
                }
            }
            return ids;
        }

        public static List<HolidayChannelStatus> Measure(IEnumerable<LiveTvContentItem> library)
        {
            var items = library == null ? new List<LiveTvContentItem>() : new List<LiveTvContentItem>(library);
            var result = new List<HolidayChannelStatus>();
            foreach (var preset in All())
            {
                result.Add(MeasureOne(preset, items));
            }
            return result;
        }

        public static HolidayChannelStatus MeasureOne(HolidayChannelPreset preset, IEnumerable<LiveTvContentItem> library)
        {
            preset = preset ?? new HolidayChannelPreset();
            var matched = new List<LiveTvContentItem>();
            if (library != null)
            {
                foreach (var item in library)
                {
                    if (ItemMatches(preset, item))
                    {
                        matched.Add(item);
                    }
                }
            }
            var stats = ChannelMediaGate.Measure(matched);
            var probe = new VirtualChannelDefinition
            {
                Enabled = true,
                MinimumItemCount = preset.MinimumItemCount,
                MinimumRuntimeMinutes = preset.MinimumRuntimeMinutes
            };
            var availability = ChannelMediaGate.Evaluate(probe, stats);
            return new HolidayChannelStatus
            {
                Id = preset.Id,
                Name = preset.Name,
                Group = preset.Group,
                GroupLabel = preset.GroupLabel ?? HolidayChannelGroups.DisplayLabel(preset.Group),
                DefaultSelected = preset.DefaultSelected,
                BuiltIn = preset.BuiltIn,
                RequiresMediaThreshold = preset.RequiresMediaThreshold,
                Keywords = preset.Keywords != null ? new List<string>(preset.Keywords) : new List<string>(),
                Note = preset.Note,
                MatchingItemCount = stats.UniqueItemCount,
                MatchingRuntimeMinutes = stats.RuntimeMinutes,
                MinimumItemCount = preset.MinimumItemCount,
                MinimumRuntimeMinutes = preset.MinimumRuntimeMinutes,
                MeetsMediaThreshold = availability.EffectivelyEnabled,
                Selectable = availability.EffectivelyEnabled,
                StatusLabel = availability.EffectivelyEnabled
                    ? stats.UniqueItemCount + " items, " + ((int)Math.Floor(stats.RuntimeMinutes)) + " min"
                    : ChannelMediaGate.NeedsMoreMediaLabel(stats.UniqueItemCount, stats.RuntimeMinutes, preset.MinimumItemCount, preset.MinimumRuntimeMinutes)
            };
        }

        public static bool ItemMatches(HolidayChannelPreset preset, LiveTvContentItem item)
        {
            if (preset == null || item == null || preset.Keywords == null)
            {
                return false;
            }
            return ContainsKeyword(preset.Keywords, item.Title, item.SeriesName, item.EpisodeTitle)
                || ContainsKeywordInList(preset.Keywords, item.Tags)
                || ContainsKeywordInList(preset.Keywords, item.SeriesTags)
                || ContainsKeywordInList(preset.Keywords, item.Genres)
                || ContainsKeywordInList(preset.Keywords, item.SeriesGenres);
        }

        public static VirtualChannelDefinition CreateChannel(HolidayChannelPreset preset, string number)
        {
            if (preset == null)
            {
                return null;
            }
            var keywords = preset.Keywords != null ? new List<string>(preset.Keywords) : new List<string>();
            return new VirtualChannelDefinition
            {
                Id = preset.Id,
                Number = number,
                Name = preset.Name,
                ContentType = "Mixed",
                Tier = "custom",
                GroupTitle = "Holidays",
                IncludeKeywords = keywords,
                FallbackToAllWhenEmpty = false,
                MinimumItemCount = preset.MinimumItemCount,
                MinimumRuntimeMinutes = preset.MinimumRuntimeMinutes,
                Enabled = true,
                UseHolidayOverrides = true,
                HolidayOverrides = new List<HolidayOverrideRule>
                {
                    new HolidayOverrideRule
                    {
                        Name = preset.Name,
                        StartMonth = preset.StartMonth,
                        StartDay = preset.StartDay,
                        EndMonth = preset.EndMonth,
                        EndDay = preset.EndDay,
                        Priority = preset.Priority,
                        Enabled = true,
                        TagKeywords = new List<string>(keywords),
                        ProgramKeywords = new List<string>(keywords),
                        FillerKeywords = new List<string>(keywords)
                    }
                }
            };
        }

        public static List<VirtualChannelDefinition> CreateSelectedChannels(
            IEnumerable<string> selectedIds,
            IEnumerable<VirtualChannelDefinition> existing)
        {
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existing != null)
            {
                foreach (var ch in existing)
                {
                    if (ch == null)
                    {
                        continue;
                    }
                    if (!string.IsNullOrWhiteSpace(ch.Id))
                    {
                        usedIds.Add(ch.Id.Trim());
                    }
                    if (!string.IsNullOrWhiteSpace(ch.Number))
                    {
                        usedNumbers.Add(ch.Number.Trim());
                    }
                }
            }

            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedIds != null)
            {
                foreach (var id in selectedIds)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        wanted.Add(id.Trim());
                    }
                }
            }

            var created = new List<VirtualChannelDefinition>();
            int next = FirstChannelNumber;
            foreach (var preset in All())
            {
                if (!wanted.Contains(preset.Id) || usedIds.Contains(preset.Id))
                {
                    continue;
                }
                while (usedNumbers.Contains(next.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                {
                    next++;
                }
                var number = next.ToString(System.Globalization.CultureInfo.InvariantCulture);
                usedNumbers.Add(number);
                usedIds.Add(preset.Id);
                created.Add(CreateChannel(preset, number));
                next++;
            }
            return created;
        }

        private static HolidayChannelPreset Make(
            string id,
            string name,
            string group,
            bool builtIn,
            bool requiresMediaThreshold,
            int startMonth,
            int startDay,
            int endMonth,
            int endDay,
            int priority,
            string note,
            params string[] keywords)
        {
            return new HolidayChannelPreset
            {
                Id = id,
                Name = name,
                Group = group,
                GroupLabel = HolidayChannelGroups.DisplayLabel(group),
                DefaultSelected = HolidayChannelGroups.DefaultSelected(group),
                BuiltIn = builtIn,
                RequiresMediaThreshold = requiresMediaThreshold,
                Keywords = new List<string>(keywords),
                Note = note,
                StartMonth = startMonth,
                StartDay = startDay,
                EndMonth = endMonth,
                EndDay = endDay,
                Priority = priority,
                MinimumItemCount = ChannelMediaGate.RecommendedMinimumItemCount,
                MinimumRuntimeMinutes = ChannelMediaGate.RecommendedMinimumRuntimeMinutes
            };
        }

        private static bool ContainsKeywordInList(IList<string> keywords, IList<string> values)
        {
            if (values == null)
            {
                return false;
            }
            foreach (var v in values)
            {
                if (ContainsKeyword(keywords, v))
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool ContainsKeyword(IList<string> keywords, params string[] texts)
        {
            if (keywords == null || texts == null)
            {
                return false;
            }
            foreach (var k in keywords)
            {
                if (string.IsNullOrWhiteSpace(k))
                {
                    continue;
                }
                var kw = k.Trim();
                foreach (var t in texts)
                {
                    if (!string.IsNullOrEmpty(t) && t.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
