using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.LiveTv
{
    /// <summary>One optional themed holiday sub-channel the setup wizard can offer. All presets stay off by default.</summary>
    [DataContract]
    public sealed class HolidaySubChannelPreset
    {
        [DataMember(Name = "id")]
        public string Id { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "group")]
        public string Group { get; set; } = HolidayChannelGroups.PopCulture;

        [DataMember(Name = "groupLabel")]
        public string GroupLabel { get; set; }

        /// <summary>Wizard checkbox default. Themed sub-channels are always false.</summary>
        [DataMember(Name = "defaultSelected")]
        public bool DefaultSelected { get; set; }

        [DataMember(Name = "staged")]
        public bool Staged { get; set; }

        [DataMember(Name = "contentType")]
        public string ContentType { get; set; } = "Mixed";

        [DataMember(Name = "duplicateCutPolicy")]
        public string DuplicateCutPolicy { get; set; } = LiveTv.DuplicateCutPolicy.KeepAll;

        [DataMember(Name = "keywords")]
        public List<string> Keywords { get; set; } = new List<string>();

        [DataMember(Name = "themeKeywords")]
        public List<string> ThemeKeywords { get; set; } = new List<string>();

        /// <summary>Distinctive titles that match even when the holiday keyword is missing.</summary>
        [DataMember(Name = "titleKeywords")]
        public List<string> TitleKeywords { get; set; } = new List<string>();

        [DataMember(Name = "excludeKeywords")]
        public List<string> ExcludeKeywords { get; set; } = new List<string>();

        [DataMember(Name = "note")]
        public string Note { get; set; }

        [DataMember(Name = "logoKey")]
        public string LogoKey { get; set; }

        [DataMember(Name = "proposedTag")]
        public string ProposedTag { get; set; }

        [DataMember(Name = "startMonth")]
        public int StartMonth { get; set; }

        [DataMember(Name = "startDay")]
        public int StartDay { get; set; }

        [DataMember(Name = "endMonth")]
        public int EndMonth { get; set; }

        [DataMember(Name = "endDay")]
        public int EndDay { get; set; }

        [DataMember(Name = "priority")]
        public int Priority { get; set; } = 8;

        [DataMember(Name = "minimumItemCount")]
        public int MinimumItemCount { get; set; } = ChannelMediaGate.RecommendedMinimumItemCount;

        [DataMember(Name = "minimumRuntimeMinutes")]
        public int MinimumRuntimeMinutes { get; set; } = ChannelMediaGate.RecommendedMinimumRuntimeMinutes;

        [DataMember(Name = "pairsSeasonalAdPool")]
        public bool PairsSeasonalAdPool { get; set; }
    }

    /// <summary>Themed holiday preset plus observed library counts for the setup wizard.</summary>
    [DataContract]
    public sealed class HolidaySubChannelStatus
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

        [DataMember(Name = "staged")]
        public bool Staged { get; set; }

        [DataMember(Name = "contentType")]
        public string ContentType { get; set; }

        [DataMember(Name = "duplicateCutPolicy")]
        public string DuplicateCutPolicy { get; set; }

        [DataMember(Name = "keywords")]
        public List<string> Keywords { get; set; } = new List<string>();

        [DataMember(Name = "themeKeywords")]
        public List<string> ThemeKeywords { get; set; } = new List<string>();

        [DataMember(Name = "titleKeywords")]
        public List<string> TitleKeywords { get; set; } = new List<string>();

        [DataMember(Name = "excludeKeywords")]
        public List<string> ExcludeKeywords { get; set; } = new List<string>();

        [DataMember(Name = "note")]
        public string Note { get; set; }

        [DataMember(Name = "logoKey")]
        public string LogoKey { get; set; }

        [DataMember(Name = "proposedTag")]
        public string ProposedTag { get; set; }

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

        [DataMember(Name = "autoHidden")]
        public bool AutoHidden { get; set; }

        [DataMember(Name = "statusLabel")]
        public string StatusLabel { get; set; }

        [DataMember(Name = "pairsSeasonalAdPool")]
        public bool PairsSeasonalAdPool { get; set; }
    }

    /// <summary>
    /// Optional themed holiday sub-channel presets. Every entry is disabled by default
    /// (<c>defaultSelected</c> false) and gated by the existing media-threshold auto-hide rules.
    /// Existing Christian / American holiday defaults stay in <see cref="HolidayChannelCatalog"/>.
    /// </summary>
    public static class HolidaySubChannelCatalog
    {
        public const int FirstChannelNumber = ChannelNumberAllocator.DefaultStart;

        public static readonly string[] HolidayKeywords =
        {
            "christmas", "xmas", "holiday", "noel", "yuletide", "winter holiday"
        };

        public static List<HolidaySubChannelPreset> All()
        {
            return new List<HolidaySubChannelPreset>
            {
                Make("xmas-movies", "Holiday Movies & Specials", "Movie", DuplicateCutPolicy.PreferLongest,
                    HolidayKeywords, null, FamilyExcludes(), null,
                    "Family-friendly holiday movies and specials. Duplicate cuts prefer the longest / original broadcast cut.",
                    12, 1, 12, 26, false, false),
                Make("xmas-alt", "Alternative / Cult Holiday Classics", "Movie", DuplicateCutPolicy.PreferLongest,
                    HolidayKeywords, new[] { "cult", "horror", "slasher", "dark comedy", "alternative", "offbeat" }, null, AltTitleKeywords(),
                    "Offbeat and cult holiday movies only. TV series episodes stay out.",
                    12, 1, 12, 26, false, false, 4),
                Make("xmas-sitcoms", "Classic Sitcom Holidays", "Episode", DuplicateCutPolicy.KeepAll,
                    HolidayKeywords, null, null, null,
                    "Holiday TV series episodes only.",
                    12, 1, 12, 26, false, false),
                Make("creepmas", "Creepmas / Sci-Fi Holiday", "Mixed", DuplicateCutPolicy.KeepAll,
                    new[] { "christmas", "xmas", "holiday", "halloween", "creepmas" },
                    new[] { "horror", "sci-fi", "science fiction", "thriller", "slasher", "creepmas" }, null, null,
                    "Darker, sci-fi, and thriller holiday episodes and films.",
                    10, 25, 12, 26, false, false),
                Make("henson-xmas", "Puppet Holiday Specials", "Movie", DuplicateCutPolicy.PreferLongest,
                    HolidayKeywords, HensonThemeKeywords(), null, HensonTitleKeywords(),
                    "Muppet and Henson holiday specials and movies.",
                    12, 1, 12, 26, false, false, 4),
                Make("rankin-bass", "Stop-Motion Holiday Marathons", "Movie", DuplicateCutPolicy.PreferLongest,
                    HolidayKeywords, new[] { "stop-motion", "stop motion", "claymation", "stopmotion", "rankin", "rankin/bass", "rankin bass" }, null, RankinBassTitleKeywords(),
                    "Stop-motion and claymation holiday specials.",
                    12, 1, 12, 26, false, false),
                Make("xmas-tv", "Original Broadcast / Time-Capsule Holiday", "Mixed", DuplicateCutPolicy.PreferOriginalBroadcast,
                    HolidayKeywords, null, FamilyExcludes(), null,
                    "Broadcast-era holiday TV episodes and specials, plus holiday movies, preferring the original broadcast edit, with seasonal ad-pool pairing.",
                    12, 1, 12, 26, false, true),
                Make("halloween-family", "Halloween Family Specials", "Mixed", DuplicateCutPolicy.KeepAll,
                    new[] { "halloween" }, new[] { "family", "kids", "special" }, new[] { "horror", "slasher" }, null,
                    "Staged split: family-friendly Halloween specials. Disabled until a later pass.",
                    10, 25, 10, 31, true, false),
                Make("halloween-after-dark", "Halloween After Dark", "Mixed", DuplicateCutPolicy.KeepAll,
                    new[] { "halloween" }, new[] { "horror", "slasher", "thriller" }, null, null,
                    "Staged split: after-dark spooky / horror Halloween. Disabled until a later pass.",
                    10, 25, 10, 31, true, false)
            };
        }

        public static List<HolidaySubChannelPreset> Selectable()
        {
            var list = new List<HolidaySubChannelPreset>();
            foreach (var p in All())
            {
                if (!p.Staged)
                {
                    list.Add(p);
                }
            }
            return list;
        }

        public static HolidaySubChannelPreset Find(string id)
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

        public static List<HolidaySubChannelStatus> Measure(IEnumerable<LiveTvContentItem> library, string duplicateCutPolicy = null)
        {
            var items = library == null ? new List<LiveTvContentItem>() : new List<LiveTvContentItem>(library);
            var result = new List<HolidaySubChannelStatus>();
            foreach (var preset in All())
            {
                result.Add(MeasureOne(preset, items, duplicateCutPolicy));
            }
            return result;
        }

        public static HolidaySubChannelStatus MeasureOne(HolidaySubChannelPreset preset, IEnumerable<LiveTvContentItem> library, string duplicateCutPolicy = null)
        {
            preset = preset ?? new HolidaySubChannelPreset();
            var matched = MatchItems(preset, library, duplicateCutPolicy);
            var stats = ChannelMediaGate.Measure(matched);
            var probe = new VirtualChannelDefinition
            {
                Enabled = true,
                MinimumItemCount = preset.MinimumItemCount,
                MinimumRuntimeMinutes = preset.MinimumRuntimeMinutes
            };
            var availability = ChannelMediaGate.Evaluate(probe, stats);
            bool meets = availability.EffectivelyEnabled && !preset.Staged;
            return new HolidaySubChannelStatus
            {
                Id = preset.Id,
                Name = preset.Name,
                Group = preset.Group,
                GroupLabel = preset.GroupLabel ?? "Themed holiday",
                DefaultSelected = false,
                Staged = preset.Staged,
                ContentType = preset.ContentType,
                DuplicateCutPolicy = DuplicateCutPolicy.Normalize(string.IsNullOrWhiteSpace(duplicateCutPolicy) ? preset.DuplicateCutPolicy : duplicateCutPolicy),
                Keywords = PreviewKeywords(preset),
                ThemeKeywords = Copy(preset.ThemeKeywords),
                TitleKeywords = Copy(preset.TitleKeywords),
                ExcludeKeywords = Copy(preset.ExcludeKeywords),
                Note = preset.Note,
                LogoKey = preset.LogoKey ?? preset.Id,
                ProposedTag = preset.ProposedTag,
                MatchingItemCount = stats.UniqueItemCount,
                MatchingRuntimeMinutes = stats.RuntimeMinutes,
                MinimumItemCount = preset.MinimumItemCount,
                MinimumRuntimeMinutes = preset.MinimumRuntimeMinutes,
                MeetsMediaThreshold = availability.EffectivelyEnabled,
                Selectable = meets,
                AutoHidden = !availability.EffectivelyEnabled || preset.Staged,
                PairsSeasonalAdPool = preset.PairsSeasonalAdPool,
                StatusLabel = preset.Staged
                    ? "Staged (disabled)"
                    : (availability.EffectivelyEnabled
                        ? stats.UniqueItemCount + " items, " + ((int)Math.Floor(stats.RuntimeMinutes)) + " min"
                        : ChannelMediaGate.NeedsMoreMediaLabel(stats.UniqueItemCount, stats.RuntimeMinutes, preset.MinimumItemCount, preset.MinimumRuntimeMinutes))
            };
        }

        public static List<LiveTvContentItem> MatchItems(HolidaySubChannelPreset preset, IEnumerable<LiveTvContentItem> library, string duplicateCutPolicy = null)
        {
            var matched = new List<LiveTvContentItem>();
            if (preset == null || library == null)
            {
                return matched;
            }
            foreach (var item in library)
            {
                if (ItemMatches(preset, item))
                {
                    matched.Add(item);
                }
            }
            var policy = string.IsNullOrWhiteSpace(duplicateCutPolicy) ? preset.DuplicateCutPolicy : duplicateCutPolicy;
            return DuplicateCutSelector.Apply(matched, policy);
        }

        public static bool ItemMatches(HolidaySubChannelPreset preset, LiveTvContentItem item)
        {
            if (preset == null || item == null)
            {
                return false;
            }
            if (HasAny(preset.ExcludeKeywords) && MatchesAny(preset.ExcludeKeywords, item))
            {
                return false;
            }
            // Distinctive titles match even when the library stores the special as a movie or episode.
            if (HasAny(preset.TitleKeywords) && MatchesAny(preset.TitleKeywords, item))
            {
                return true;
            }
            if (!DaypartMatcher.TypeMatches(item, preset.ContentType))
            {
                return false;
            }
            if (HasAny(preset.Keywords) && !MatchesAny(preset.Keywords, item))
            {
                return false;
            }
            if (HasAny(preset.ThemeKeywords) && !MatchesAny(preset.ThemeKeywords, item))
            {
                return false;
            }
            return HasAny(preset.Keywords) || HasAny(preset.ThemeKeywords) || HasAny(preset.TitleKeywords);
        }

        public static VirtualChannelDefinition CreateChannel(
            HolidaySubChannelPreset preset,
            string number,
            string duplicateCutPolicy = null,
            string seasonalAdPool = null)
        {
            if (preset == null)
            {
                return null;
            }
            var keywords = Copy(preset.Keywords);
            var filler = new List<string>(keywords);
            if (!string.IsNullOrWhiteSpace(seasonalAdPool))
            {
                filler.Add(seasonalAdPool.Trim());
            }
            var channel = new VirtualChannelDefinition
            {
                Id = preset.Id,
                Number = number,
                Name = preset.Name,
                ContentType = string.IsNullOrWhiteSpace(preset.ContentType) ? "Mixed" : preset.ContentType,
                Tier = "custom",
                GroupTitle = "Holidays",
                IncludeKeywords = keywords,
                ThemeKeywords = Copy(preset.ThemeKeywords),
                TitleKeywords = Copy(preset.TitleKeywords),
                ExcludeKeywords = Copy(preset.ExcludeKeywords),
                DuplicateCutPolicy = DuplicateCutPolicy.Normalize(string.IsNullOrWhiteSpace(duplicateCutPolicy) ? preset.DuplicateCutPolicy : duplicateCutPolicy),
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
                        FillerKeywords = filler
                    }
                }
            };
            if (!string.IsNullOrWhiteSpace(seasonalAdPool))
            {
                channel.FillerPools = new ChannelFillerPoolSettings
                {
                    Commercials = new FillerPoolSource { Tags = new List<string> { seasonalAdPool.Trim() } },
                    Bumpers = new FillerPoolSource { Tags = new List<string> { seasonalAdPool.Trim() } }
                };
            }
            return channel;
        }

        public static List<VirtualChannelDefinition> CreateSelectedChannels(
            IEnumerable<string> selectedIds,
            IEnumerable<VirtualChannelDefinition> existing,
            string duplicateCutPolicy = null,
            string seasonalAdPool = null,
            IEnumerable<ChannelNumberRange> reservedRanges = null,
            int? startingChannelNumber = null)
        {
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedNumbers = new List<string>();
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

            var wanted = new List<HolidaySubChannelPreset>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedIds != null)
            {
                foreach (var id in selectedIds)
                {
                    var preset = Find(id);
                    if (preset == null || preset.Staged || usedIds.Contains(preset.Id) || !seen.Add(preset.Id))
                    {
                        continue;
                    }
                    wanted.Add(preset);
                }
            }

            var numbers = ChannelNumberAllocator.AllocateContiguous(
                wanted.Count,
                usedNumbers,
                reservedRanges,
                ChannelNumberAllocator.NormalizeStart(startingChannelNumber ?? FirstChannelNumber));
            var created = new List<VirtualChannelDefinition>();
            for (int i = 0; i < wanted.Count && i < numbers.Count; i++)
            {
                created.Add(CreateChannel(wanted[i], numbers[i], duplicateCutPolicy, seasonalAdPool));
            }
            return created;
        }

        private static HolidaySubChannelPreset Make(
            string id,
            string name,
            string contentType,
            string duplicateCutPolicy,
            string[] keywords,
            string[] themeKeywords,
            string[] excludeKeywords,
            string[] titleKeywords,
            string note,
            int startMonth,
            int startDay,
            int endMonth,
            int endDay,
            bool staged,
            bool pairsSeasonalAdPool,
            int minimumItemCount = ChannelMediaGate.RecommendedMinimumItemCount)
        {
            return new HolidaySubChannelPreset
            {
                Id = id,
                Name = name,
                Group = HolidayChannelGroups.PopCulture,
                GroupLabel = staged ? "Staged holiday split" : "Themed holiday",
                DefaultSelected = false,
                Staged = staged,
                ContentType = contentType,
                DuplicateCutPolicy = DuplicateCutPolicy.Normalize(duplicateCutPolicy),
                Keywords = keywords != null ? new List<string>(keywords) : new List<string>(),
                ThemeKeywords = themeKeywords != null ? new List<string>(themeKeywords) : new List<string>(),
                TitleKeywords = titleKeywords != null ? new List<string>(titleKeywords) : new List<string>(),
                ExcludeKeywords = excludeKeywords != null ? new List<string>(excludeKeywords) : new List<string>(),
                Note = note,
                LogoKey = id,
                ProposedTag = "wbrb-" + id,
                StartMonth = startMonth,
                StartDay = startDay,
                EndMonth = endMonth,
                EndDay = endDay,
                Priority = 8,
                MinimumItemCount = minimumItemCount,
                MinimumRuntimeMinutes = ChannelMediaGate.RecommendedMinimumRuntimeMinutes,
                PairsSeasonalAdPool = pairsSeasonalAdPool
            };
        }

        private static string[] FamilyExcludes()
        {
            return new[]
            {
                "cult", "horror", "slasher", "creepmas",
                "edward scissorhands", "gremlins", "star wars holiday", "turtle christmas", "teenage mutant", "tmnt",
                "ai anime", "nightmare before christmas", "krampus", "black christmas", "silent night", "violent night",
                "die hard", "scrooged", "bad santa", "gremlins 2",
                "muppet", "henson", "emmet otter", "fraggle", "sesame", "john denver"
            };
        }

        private static string[] AltTitleKeywords()
        {
            return new[]
            {
                "gremlins", "edward scissorhands", "star wars holiday", "turtle christmas", "teenage mutant",
                "nightmare before christmas", "die hard", "scrooged", "bad santa", "krampus", "black christmas",
                "silent night", "violent night", "home sweet home alone", "rare exports"
            };
        }

        private static string[] HensonThemeKeywords()
        {
            return new[] { "muppet", "henson", "jim henson", "emmet otter", "fraggle", "sesame", "john denver" };
        }

        private static string[] HensonTitleKeywords()
        {
            return new[] { "emmet otter", "christmas together", "muppet christmas", "muppet family christmas", "the christmas toy", "christmas toy" };
        }

        private static string[] RankinBassTitleKeywords()
        {
            return new[]
            {
                "rudolph", "frosty", "santa claus is comin", "year without a santa", "little drummer boy",
                "miser", "nestor", "jack frost", "life and adventures of santa", "rankin/bass", "rankin bass"
            };
        }

        public static bool MatchesTitleKeywords(LiveTvContentItem item, IList<string> keywords)
        {
            return item != null && MatchesAny(keywords, item);
        }

        private static bool MatchesAny(IList<string> keywords, LiveTvContentItem item)
        {
            return ContainsKeyword(keywords, item.Title, item.SeriesName, item.EpisodeTitle, item.Overview)
                || ContainsKeywordInList(keywords, item.Tags)
                || ContainsKeywordInList(keywords, item.SeriesTags)
                || ContainsKeywordInList(keywords, item.Genres)
                || ContainsKeywordInList(keywords, item.SeriesGenres)
                || ContainsKeywordInList(keywords, item.Studios)
                || ContainsKeywordInList(keywords, item.SeriesStudios);
        }

        private static bool ContainsKeyword(IList<string> keywords, params string[] texts)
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
                    if (KeywordHits(t, kw))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool KeywordHits(string text, string keyword)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(keyword))
            {
                return false;
            }
            string normalizedText = NormalizeMatchText(text);
            string normalizedKeyword = NormalizeMatchText(keyword);
            if (normalizedKeyword.Length > 4)
            {
                return normalizedText.IndexOf(normalizedKeyword, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            text = normalizedText;
            keyword = normalizedKeyword;
            int start = 0;
            while (start <= text.Length - keyword.Length)
            {
                int at = text.IndexOf(keyword, start, StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                {
                    return false;
                }
                bool leftOk = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
                int end = at + keyword.Length;
                bool rightOk = end >= text.Length || !char.IsLetterOrDigit(text[end]);
                if (leftOk && rightOk)
                {
                    return true;
                }
                start = at + 1;
            }
            return false;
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

        private static bool HasAny(IList<string> values)
        {
            if (values == null)
            {
                return false;
            }
            foreach (var v in values)
            {
                if (!string.IsNullOrWhiteSpace(v))
                {
                    return true;
                }
            }
            return false;
        }

        private static List<string> Copy(IList<string> values)
        {
            return values == null ? new List<string>() : new List<string>(values);
        }

        /// <summary>Preview keyword list includes holiday keywords plus distinctive title keywords.</summary>
        internal static List<string> PreviewKeywords(HolidaySubChannelPreset preset)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddUnique(list, seen, preset != null ? preset.Keywords : null);
            AddUnique(list, seen, preset != null ? preset.TitleKeywords : null);
            return list;
        }

        private static void AddUnique(List<string> list, HashSet<string> seen, IList<string> values)
        {
            if (values == null)
            {
                return;
            }
            foreach (var value in values)
            {
                if (string.IsNullOrWhiteSpace(value) || !seen.Add(value.Trim()))
                {
                    continue;
                }
                list.Add(value.Trim());
            }
        }

        internal static string NormalizeMatchText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            var sb = new System.Text.StringBuilder(value.Length);
            bool pendingSpace = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsLetterOrDigit(c))
                {
                    if (pendingSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                    }
                    pendingSpace = false;
                    sb.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    pendingSpace = true;
                }
            }
            return sb.ToString();
        }
    }
}
