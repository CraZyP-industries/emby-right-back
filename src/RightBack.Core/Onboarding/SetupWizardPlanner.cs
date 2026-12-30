using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Onboarding
{
    /// <summary>Target display setup chosen during the v1.9.0 First-Run Setup Wizard.</summary>
    public enum SetupDisplayProfile
    {
        ModernHd = 0,
        SdCrt = 1,
        HdCrt = 2,
        Mixed = 3
    }

    /// <summary>Inputs collected by the First-Run Setup Wizard.</summary>
    [DataContract]
    public sealed class SetupWizardInput
    {
        [DataMember(Name = "zipCode")]
        public string ZipCode { get; set; }

        [DataMember(Name = "dmaOverride")]
        public int? DmaOverride { get; set; }

        [DataMember(Name = "displayProfile")]
        public string DisplayProfile { get; set; } = "modern-hd";

        [DataMember(Name = "fillerLibraryName")]
        public string FillerLibraryName { get; set; } = "Filler";

        [DataMember(Name = "fillerClipCount")]
        public int FillerClipCount { get; set; }

        [DataMember(Name = "videoLibraryCount")]
        public int VideoLibraryCount { get; set; }

        [DataMember(Name = "existingChannelCount")]
        public int ExistingChannelCount { get; set; }

        [DataMember(Name = "includeClassicCablePresets")]
        public bool IncludeClassicCablePresets { get; set; } = true;

        [DataMember(Name = "includeLocalStations")]
        public bool IncludeLocalStations { get; set; } = true;

        [DataMember(Name = "includeLocalWeather")]
        public bool IncludeLocalWeather { get; set; }

        [DataMember(Name = "includeTvGuideChannel")]
        public bool IncludeTvGuideChannel { get; set; } = true;

        [DataMember(Name = "hasCompletedSetupWizard")]
        public bool HasCompletedSetupWizard { get; set; }

        /// <summary>
        /// Holiday channel ids to add. Null = the catalog <c>defaultSelected</c> ids.
        /// An empty list adds none. Selection does not force-enable a channel that lacks media.
        /// </summary>
        [DataMember(Name = "selectedHolidayIds")]
        public List<string> SelectedHolidayIds { get; set; }

        /// <summary>Library items used to count holiday media. Hosts fill this; tests may pass a stub list.</summary>
        public List<LiveTvContentItem> LibraryItems { get; set; }

        /// <summary>
        /// Themed holiday sub-channel preset ids to add. Null or empty adds none.
        /// Every themed preset is <c>defaultSelected</c> false.
        /// </summary>
        [DataMember(Name = "selectedHolidayPresetIds")]
        public List<string> SelectedHolidayPresetIds { get; set; }

        /// <summary>Optional duplicate-cut policy override for themed presets.</summary>
        [DataMember(Name = "duplicateCutPolicy")]
        public string DuplicateCutPolicy { get; set; }

        /// <summary>Optional seasonal commercial / bumper pool tag, for example "christmas".</summary>
        [DataMember(Name = "seasonalAdPool")]
        public string SeasonalAdPool { get; set; }

        /// <summary>Optional first channel number for themed holiday presets. Default 401.</summary>
        [DataMember(Name = "startingChannelNumber")]
        public int? StartingChannelNumber { get; set; }

        /// <summary>Existing saved channels, used so themed presets get conflict-free numbers.</summary>
        public List<VirtualChannelDefinition> ExistingChannels { get; set; }

        /// <summary>English-only quick toggle for proxy channels. Null keeps the saved / default value.</summary>
        [DataMember(Name = "englishOnly")]
        public bool? EnglishOnly { get; set; }

        /// <summary>Custom allowed proxy languages (ISO 639-1/2 or display names). Null keeps the saved / default value.</summary>
        [DataMember(Name = "allowedLanguages")]
        public string AllowedLanguages { get; set; }

        /// <summary>Keep Unknown-language proxy channels enabled. Null keeps the default true.</summary>
        [DataMember(Name = "includeUnknown")]
        public bool? IncludeUnknown { get; set; }

        /// <summary>Currently saved language filter, used when the wizard skips the language step.</summary>
        public ChannelLanguageFilterSettings ExistingLanguageFilter { get; set; }

        /// <summary>Auto-detect and tag proxy channels missing language metadata. Null keeps the default true.</summary>
        [DataMember(Name = "autoTagLanguages")]
        public bool? AutoTagLanguages { get; set; }
    }

    /// <summary>Ready-to-apply plan produced by <see cref="SetupWizardPlanner"/>.</summary>
    [DataContract]
    public sealed class SetupWizardRecommendation
    {
        [DataMember(Name = "zipCode")]
        public string ZipCode { get; set; }

        [DataMember(Name = "dmaCode")]
        public int? DmaCode { get; set; }

        [DataMember(Name = "marketName")]
        public string MarketName { get; set; }

        [DataMember(Name = "displayProfile")]
        public string DisplayProfile { get; set; }

        [DataMember(Name = "recommendedStreamProfile")]
        public string RecommendedStreamProfile { get; set; }

        [DataMember(Name = "hdCrtResolutionMode")]
        public string HdCrtResolutionMode { get; set; } = HdCrtProfile.ModeAuto1080i;

        [DataMember(Name = "hdCrtAvoidUpscalingSd")]
        public bool HdCrtAvoidUpscalingSd { get; set; }

        [DataMember(Name = "enableFillerLoudnessNormalization")]
        public bool EnableFillerLoudnessNormalization { get; set; } = true;

        [DataMember(Name = "enableLiveTvChannels")]
        public bool EnableLiveTvChannels { get; set; } = true;

        [DataMember(Name = "enableClosedCaptions608")]
        public bool EnableClosedCaptions608 { get; set; }

        [DataMember(Name = "overnightScanHour")]
        public int OvernightScanHour { get; set; } = 3;

        [DataMember(Name = "fillerConvertHour")]
        public int FillerConvertHour { get; set; } = 4;

        [DataMember(Name = "enableLocalWeather")]
        public bool EnableLocalWeather { get; set; }

        [DataMember(Name = "enableWeatherChannel")]
        public bool EnableWeatherChannel { get; set; }

        [DataMember(Name = "enableTvGuideChannel")]
        public bool EnableTvGuideChannel { get; set; }

        [DataMember(Name = "localStationCount")]
        public int LocalStationCount { get; set; }

        [DataMember(Name = "cableChannelCount")]
        public int CableChannelCount { get; set; }

        [DataMember(Name = "recommendedChannelCount")]
        public int RecommendedChannelCount { get; set; }

        [DataMember(Name = "recommendedChannels")]
        public List<VirtualChannelDefinition> RecommendedChannels { get; set; } = new List<VirtualChannelDefinition>();

        [DataMember(Name = "holidayChannels")]
        public List<HolidayChannelStatus> HolidayChannels { get; set; } = new List<HolidayChannelStatus>();

        [DataMember(Name = "selectedHolidayIds")]
        public List<string> SelectedHolidayIds { get; set; } = new List<string>();

        [DataMember(Name = "holidayChannelCount")]
        public int HolidayChannelCount { get; set; }

        [DataMember(Name = "holidayPresets")]
        public List<HolidaySubChannelStatus> HolidayPresets { get; set; } = new List<HolidaySubChannelStatus>();

        [DataMember(Name = "selectedHolidayPresetIds")]
        public List<string> SelectedHolidayPresetIds { get; set; } = new List<string>();

        [DataMember(Name = "holidayPresetChannelCount")]
        public int HolidayPresetChannelCount { get; set; }

        [DataMember(Name = "holidayPresetPreview")]
        public HolidayPresetSetupPreview HolidayPresetPreview { get; set; }

        [DataMember(Name = "warnings")]
        public List<string> Warnings { get; set; } = new List<string>();

        [DataMember(Name = "summarySteps")]
        public List<string> SummarySteps { get; set; } = new List<string>();

        [DataMember(Name = "englishOnly")]
        public bool EnglishOnly { get; set; }

        [DataMember(Name = "allowedLanguages")]
        public string AllowedLanguages { get; set; } = string.Empty;

        [DataMember(Name = "includeUnknown")]
        public bool IncludeUnknown { get; set; } = true;

        [DataMember(Name = "languageFilterSummary")]
        public string LanguageFilterSummary { get; set; }

        [DataMember(Name = "autoTagLanguages")]
        public bool AutoTagLanguages { get; set; } = true;
    }

    /// <summary>
    /// Host-free First-Run Setup Wizard planner (v1.9.0). Takes ZIP/market info, display profile, and library/filler
    /// health and produces a safe, ready-to-apply configuration and starter channel lineup.
    /// </summary>
    public static class SetupWizardPlanner
    {
        public static SetupDisplayProfile ParseDisplayProfile(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant().Replace("_", "-").Replace(" ", "-");
            switch (v)
            {
                case "sd-crt":
                case "crt":
                case "ntsc":
                    return SetupDisplayProfile.SdCrt;
                case "hd-crt":
                case "crt-hd":
                case "1080i":
                    return SetupDisplayProfile.HdCrt;
                case "mixed":
                case "both":
                case "all":
                    return SetupDisplayProfile.Mixed;
                default:
                    return SetupDisplayProfile.ModernHd;
            }
        }

        public static string FormatDisplayProfile(SetupDisplayProfile profile)
        {
            switch (profile)
            {
                case SetupDisplayProfile.SdCrt: return "sd-crt";
                case SetupDisplayProfile.HdCrt: return "hd-crt";
                case SetupDisplayProfile.Mixed: return "mixed";
                default: return "modern-hd";
            }
        }

        public static SetupWizardRecommendation BuildRecommendation(SetupWizardInput input, ZipToDmaTable table = null)
        {
            input = input ?? new SetupWizardInput();
            var profile = ParseDisplayProfile(input.DisplayProfile);
            var rec = new SetupWizardRecommendation
            {
                DisplayProfile = FormatDisplayProfile(profile),
                HdCrtResolutionMode = HdCrtProfile.ModeAuto1080i,
                HdCrtAvoidUpscalingSd = false,
                EnableFillerLoudnessNormalization = true,
                EnableLiveTvChannels = true,
                OvernightScanHour = 3,
                FillerConvertHour = 4,
                EnableLocalWeather = input.IncludeLocalWeather,
                EnableWeatherChannel = input.IncludeLocalWeather,
                EnableTvGuideChannel = input.IncludeTvGuideChannel
            };

            switch (profile)
            {
                case SetupDisplayProfile.SdCrt:
                    rec.RecommendedStreamProfile = LiveTvFfmpegArgs.CrtProfileQueryValue;
                    rec.EnableClosedCaptions608 = false;
                    break;
                case SetupDisplayProfile.HdCrt:
                    rec.RecommendedStreamProfile = HdCrtProfile.QueryValue;
                    rec.EnableClosedCaptions608 = true;
                    break;
                case SetupDisplayProfile.Mixed:
                    rec.RecommendedStreamProfile = "default";
                    rec.EnableClosedCaptions608 = false;
                    break;
                default:
                    rec.RecommendedStreamProfile = "default";
                    rec.EnableClosedCaptions608 = false;
                    break;
            }

            var resolver = new LineupResolver(table);
            var normalizedZip = ZipToDmaTable.NormalizeZip(input.ZipCode);
            rec.ZipCode = normalizedZip;

            var usedNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(normalizedZip) || input.DmaOverride.HasValue)
            {
                var lineup = resolver.Resolve(normalizedZip, input.DmaOverride);
                rec.DmaCode = lineup.DmaCode;
                rec.MarketName = lineup.MarketName;
                if (input.IncludeLocalStations && lineup.Stations != null && lineup.Stations.Count > 0)
                {
                    foreach (var s in lineup.Stations)
                    {
                        var id = VirtualChannelStore.Slug(string.IsNullOrWhiteSpace(s.CallSign) ? s.Network : s.CallSign);
                        if (string.IsNullOrEmpty(id) || !usedIds.Add(id))
                        {
                            continue;
                        }
                        var num = string.IsNullOrWhiteSpace(s.ChannelNumber) ? NextFreeNumber(usedNumbers, 2) : s.ChannelNumber.Trim();
                        if (!usedNumbers.Add(num))
                        {
                            num = NextFreeNumber(usedNumbers, 2);
                            usedNumbers.Add(num);
                        }
                        rec.RecommendedChannels.Add(new VirtualChannelDefinition
                        {
                            Id = id,
                            Number = num,
                            Name = string.IsNullOrWhiteSpace(s.CallSign) ? s.Network : s.CallSign + " (" + s.Network + ")",
                            ContentType = "Episode",
                            StationAlias = s.FillerChannelKey,
                            Tier = "local",
                            BreakTargetSeconds = 90,
                            FallbackToAllWhenEmpty = true,
                            Enabled = true
                        });
                        rec.LocalStationCount++;
                    }
                }
                else if (input.IncludeLocalStations && lineup.Notes != null)
                {
                    foreach (var n in lineup.Notes)
                    {
                        if (!string.IsNullOrWhiteSpace(n))
                        {
                            rec.Warnings.Add(n);
                        }
                    }
                }
            }
            else
            {
                if (input.IncludeLocalWeather)
                {
                    rec.Warnings.Add("Enter a 5-digit US ZIP code to enable local NOAA/NWS weather forecasts.");
                }
            }

            if (input.IncludeClassicCablePresets)
            {
                bool preferClassicNumbers = profile == SetupDisplayProfile.SdCrt || profile == SetupDisplayProfile.HdCrt;
                foreach (var preset in CableChannelCatalog.All)
                {
                    if (!usedIds.Add(preset.Id))
                    {
                        continue;
                    }
                    int startNum = preferClassicNumbers ? preset.DefaultClassicCableNumber : preset.DefaultDigitalNumber;
                    var numStr = startNum.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!usedNumbers.Add(numStr))
                    {
                        numStr = NextFreeNumber(usedNumbers, startNum);
                        usedNumbers.Add(numStr);
                    }
                    rec.RecommendedChannels.Add(new VirtualChannelDefinition
                    {
                        Id = preset.Id,
                        Number = numStr,
                        Name = preset.Name,
                        ContentType = preset.ContentType,
                        StationAlias = preset.StationAlias,
                        Decade = preset.DefaultDecade,
                        BreakTargetSeconds = preset.BreakTargetSeconds,
                        Tier = "cable",
                        IncludeGenres = new List<string>(preset.IncludeGenres),
                        FallbackToAllWhenEmpty = true,
                        Dayparts = preset.Dayparts != null ? new List<DaypartRule>(preset.Dayparts) : null,
                        Enabled = true
                    });
                    rec.CableChannelCount++;
                }
            }

            rec.HolidayChannels = HolidayChannelCatalog.Measure(input.LibraryItems);
            var selectedHolidays = input.SelectedHolidayIds ?? HolidayChannelCatalog.DefaultSelectedIds();
            rec.SelectedHolidayIds = new List<string>(selectedHolidays);
            foreach (var ch in rec.RecommendedChannels)
            {
                if (ch == null)
                {
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(ch.Id)) usedIds.Add(ch.Id);
                if (!string.IsNullOrWhiteSpace(ch.Number)) usedNumbers.Add(ch.Number);
            }
            var holidayChannels = HolidayChannelCatalog.CreateSelectedChannels(selectedHolidays, rec.RecommendedChannels);
            foreach (var holiday in holidayChannels)
            {
                rec.RecommendedChannels.Add(holiday);
                rec.HolidayChannelCount++;
            }

            rec.HolidayPresets = HolidaySubChannelCatalog.Measure(input.LibraryItems, input.DuplicateCutPolicy);
            var selectedPresets = input.SelectedHolidayPresetIds ?? new List<string>();
            rec.SelectedHolidayPresetIds = new List<string>(selectedPresets);
            var numberingBase = new List<VirtualChannelDefinition>(rec.RecommendedChannels);
            if (input.ExistingChannels != null)
            {
                numberingBase.AddRange(input.ExistingChannels);
            }
            rec.HolidayPresetPreview = HolidayPresetSetupPlanner.Preview(new HolidayPresetSetupRequest
            {
                SelectedPresetIds = selectedPresets,
                DuplicateCutPolicy = input.DuplicateCutPolicy,
                SeasonalAdPool = input.SeasonalAdPool,
                StartingChannelNumber = input.StartingChannelNumber,
                LibraryItems = input.LibraryItems,
                ExistingChannels = numberingBase
            });
            foreach (var presetChannel in rec.HolidayPresetPreview.ProposedChannels)
            {
                rec.RecommendedChannels.Add(presetChannel);
                rec.HolidayPresetChannelCount++;
            }

            rec.RecommendedChannelCount = rec.RecommendedChannels.Count;

            var language = ChannelLanguageFilter.ResolveWizardSettings(
                input.EnglishOnly,
                input.AllowedLanguages,
                input.IncludeUnknown,
                input.ExistingLanguageFilter);
            rec.EnglishOnly = language.EnglishOnly;
            rec.AllowedLanguages = language.AllowedLanguages ?? string.Empty;
            rec.IncludeUnknown = language.IncludeUnknown;
            rec.LanguageFilterSummary = language.Describe();
            rec.AutoTagLanguages = input.AutoTagLanguages ?? true;

            if (input.FillerClipCount <= 0)
            {
                var libName = string.IsNullOrWhiteSpace(input.FillerLibraryName) ? "Filler" : input.FillerLibraryName.Trim();
                rec.Warnings.Add("No filler clips detected in the '" + libName + "' library yet. Commercial breaks will be skipped until you add clips.");
            }
            if (input.VideoLibraryCount <= 0)
            {
                rec.Warnings.Add("No TV or Movie libraries detected yet. Add at least one media library in Emby so channels have shows to schedule.");
            }

            rec.SummarySteps.Add("Lineup: " + (string.IsNullOrEmpty(rec.MarketName) ? "No local market selected" : rec.MarketName + " (ZIP " + rec.ZipCode + ")")
                + " -> " + rec.LocalStationCount + " local + " + rec.CableChannelCount + " classic cable + " + rec.HolidayChannelCount + " holiday channels.");
            rec.SummarySteps.Add("Holiday channels play a stand-by screen until matching media reaches 8 items and 240 minutes. defaultSelected only sets the wizard checkbox.");
            rec.SummarySteps.Add("Themed holiday sub-channel presets stay off by default. Selected presets use conflict-free channel numbers and the same 8-item / 240-minute auto-hide gate.");
            rec.SummarySteps.Add("Display profile: " + rec.DisplayProfile
                + " (recommended stream query: ?profile=" + rec.RecommendedStreamProfile + ", filler loudness normalization enabled).");
            rec.SummarySteps.Add("Overnight schedule: Break scanner at 3:00 AM, Filler converter at 4:00 AM.");
            rec.SummarySteps.Add("Proxy channel language filter: " + rec.LanguageFilterSummary
                + " Detection order: user override, playlist tag, EPG, script/text, name hint, otherwise Unknown. Per-channel enable/disable still wins.");
            rec.SummarySteps.Add(rec.AutoTagLanguages
                ? "Auto-detect and tag proxy channels that lack language metadata."
                : "Skip auto-tagging proxy channels that lack language metadata.");
            if (rec.EnableTvGuideChannel)
            {
                rec.SummarySteps.Add("Rolling TV Guide channel enabled (default slot 99, auto-shifted if taken).");
            }
            if (rec.EnableLocalWeather)
            {
                rec.SummarySteps.Add("Free NOAA/NWS Local Weather enabled for ZIP " + (rec.ZipCode ?? "(pending)") + " (Weather Channel slot 36, 30-min cache).");
            }

            return rec;
        }

        /// <summary>
        /// Safely merges wizard channels into an existing channel list without overwriting channels the user already
        /// customized (matched by Id or Number). Returns the combined list and count of newly added channels.
        /// </summary>
        public static List<VirtualChannelDefinition> MergeChannels(
            IEnumerable<VirtualChannelDefinition> existing,
            IEnumerable<VirtualChannelDefinition> recommended,
            bool replaceExisting,
            out int addedCount)
        {
            addedCount = 0;
            var result = new List<VirtualChannelDefinition>();
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedNums = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!replaceExisting && existing != null)
            {
                foreach (var ch in existing)
                {
                    if (ch == null) continue;
                    result.Add(ch);
                    if (!string.IsNullOrWhiteSpace(ch.Id)) usedIds.Add(ch.Id.Trim());
                    if (!string.IsNullOrWhiteSpace(ch.Number)) usedNums.Add(ch.Number.Trim());
                }
            }

            if (recommended != null)
            {
                foreach (var ch in recommended)
                {
                    if (ch == null || string.IsNullOrWhiteSpace(ch.Id)) continue;
                    if (!usedIds.Add(ch.Id.Trim()))
                    {
                        continue;
                    }
                    var copy = ch.ShallowCopy();
                    if (string.IsNullOrWhiteSpace(copy.Number) || !usedNums.Add(copy.Number.Trim()))
                    {
                        int parsed;
                        int start = int.TryParse(copy.Number, out parsed) ? parsed : 200;
                        copy.Number = NextFreeNumber(usedNums, start);
                        usedNums.Add(copy.Number);
                    }
                    result.Add(copy);
                    addedCount++;
                }
            }

            return result;
        }

        private static string NextFreeNumber(HashSet<string> used, int start)
        {
            int n = Math.Max(2, start);
            while (used.Contains(n.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            {
                n++;
            }
            return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
