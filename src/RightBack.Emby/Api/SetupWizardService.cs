using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Services;
using RightBack.Emby.LiveTv;
using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;
using RightBack.Core.Onboarding;
using RightBack.Emby.Filler;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/SetupWizard/Status", "GET", Summary = "First-run setup wizard status, detected libraries, filler pool health, and recommended starter plan")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackSetupWizardStatus : IReturn<SetupWizardStatusDto>
    {
        public string ZipCode { get; set; }
        public int? DmaOverride { get; set; }
        public string DisplayProfile { get; set; }
        public bool? IncludeLocalWeather { get; set; }
        public bool? IncludeTvGuideChannel { get; set; }
        public string SelectedHolidayIds { get; set; }
        public string SelectedHolidayPresetIds { get; set; }
        public string DuplicateCutPolicy { get; set; }
        public string SeasonalAdPool { get; set; }
        public int? StartingChannelNumber { get; set; }
        public bool? EnglishOnly { get; set; }
        public string AllowedLanguages { get; set; }
        public bool? IncludeUnknown { get; set; }
        public bool? AutoTagLanguages { get; set; }
    }

    [Route("/RightBack/SetupWizard/Apply", "POST", Summary = "Apply First-Run Setup Wizard selections and mark setup complete")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackSetupWizardApply : IReturn<SetupWizardApplyResultDto>
    {
        public string ZipCode { get; set; }
        public int? DmaOverride { get; set; }
        public string DisplayProfile { get; set; }
        public string FillerLibraryName { get; set; }
        public bool? IncludeClassicCablePresets { get; set; }
        public bool? IncludeLocalStations { get; set; }
        public bool? EnableLocalWeather { get; set; }
        public bool? EnableWeatherChannel { get; set; }
        public bool? EnableWeatherBumpers { get; set; }
        public bool? EnableTvGuideChannel { get; set; }
        public bool? EnableClosedCaptions608 { get; set; }
        public bool? EnableFillerLoudnessNormalization { get; set; }
        public bool? EnableFillerFormatConverter { get; set; }
        public int? OvernightScanHour { get; set; }
        public bool? ReplaceExistingChannels { get; set; }
        public bool? MarkCompleted { get; set; }
        public List<string> SelectedHolidayIds { get; set; }
        public List<string> SelectedHolidayPresetIds { get; set; }
        public string DuplicateCutPolicy { get; set; }
        public string SeasonalAdPool { get; set; }
        public int? StartingChannelNumber { get; set; }
        public bool? EnglishOnly { get; set; }
        public string AllowedLanguages { get; set; }
        public bool? IncludeUnknown { get; set; }
        public bool? AutoTagLanguages { get; set; }
    }

    public sealed class SetupWizardStatusDto
    {
        public bool HasCompletedSetupWizard { get; set; }
        public string ConfiguredZipCode { get; set; }
        public string ConfiguredDisplayProfile { get; set; }
        public string FillerLibraryName { get; set; }
        public int FillerClipCount { get; set; }
        public int VideoLibraryCount { get; set; }
        public int ExistingChannelCount { get; set; }
        public List<string> DetectedLibraries { get; set; } = new List<string>();
        public SetupWizardRecommendation Recommendation { get; set; }
        public List<HolidayChannelStatus> HolidayChannels { get; set; } = new List<HolidayChannelStatus>();
        public List<HolidaySubChannelStatus> HolidayPresets { get; set; } = new List<HolidaySubChannelStatus>();
        public HolidayPresetSetupPreview HolidayPresetPreview { get; set; }
    }

    public sealed class SetupWizardApplyResultDto
    {
        public bool Applied { get; set; }
        public bool HasCompletedSetupWizard { get; set; }
        public int ChannelsAdded { get; set; }
        public int TotalChannels { get; set; }
        public string MarketName { get; set; }
        public string DisplayProfile { get; set; }
        public List<string> SummarySteps { get; set; } = new List<string>();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    public class SetupWizardService : IService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;

        public SetupWizardService(ILibraryManager libraryManager, IItemRepository itemRepository)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(GetRightBackSetupWizardStatus request)
        {
            var config = Config;
            var libs = DetectLibraries();
            int fillerCount = CountFillerClips(config);
            var existingChannels = VirtualChannelStore.Parse(config.LiveTvChannelsJson);

            var zip = !string.IsNullOrWhiteSpace(request.ZipCode) ? request.ZipCode.Trim() : config.DefaultZipCode;
            int? dmaOverride = request.DmaOverride;
            if (!dmaOverride.HasValue && !string.IsNullOrWhiteSpace(config.DefaultDmaOverride))
            {
                int parsedDma;
                if (int.TryParse(config.DefaultDmaOverride.Trim(), out parsedDma)) dmaOverride = parsedDma;
            }

            var displayProfile = !string.IsNullOrWhiteSpace(request.DisplayProfile)
                ? request.DisplayProfile
                : config.SetupWizardDisplayProfile;

            var table = LoadZipTable(config);
            var libraryItems = LoadHolidayLibrary(config);
            var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
            {
                ZipCode = zip,
                DmaOverride = dmaOverride,
                DisplayProfile = displayProfile,
                FillerLibraryName = config.FillerLibraryName,
                FillerClipCount = fillerCount,
                VideoLibraryCount = libs.Count,
                ExistingChannelCount = existingChannels.Count,
                IncludeClassicCablePresets = true,
                IncludeLocalStations = true,
                IncludeLocalWeather = request.IncludeLocalWeather ?? config.EnableLocalWeather,
                IncludeTvGuideChannel = request.IncludeTvGuideChannel ?? config.EnableTvGuideChannel,
                HasCompletedSetupWizard = config.HasCompletedSetupWizard,
                SelectedHolidayIds = ParseHolidayIds(request.SelectedHolidayIds),
                SelectedHolidayPresetIds = ParseHolidayIds(request.SelectedHolidayPresetIds) ?? new List<string>(),
                DuplicateCutPolicy = request.DuplicateCutPolicy,
                SeasonalAdPool = request.SeasonalAdPool,
                StartingChannelNumber = request.StartingChannelNumber,
                LibraryItems = libraryItems,
                ExistingChannels = existingChannels,
                EnglishOnly = request.EnglishOnly,
                AllowedLanguages = request.AllowedLanguages,
                IncludeUnknown = request.IncludeUnknown,
                AutoTagLanguages = request.AutoTagLanguages,
                ExistingLanguageFilter = ChannelLanguageFilterSettings.From(
                    config.ProxyLanguageEnglishOnly,
                    config.ProxyLanguageAllowedLanguages,
                    config.ProxyLanguageIncludeUnknown)
            }, table);

            return new SetupWizardStatusDto
            {
                HasCompletedSetupWizard = config.HasCompletedSetupWizard,
                ConfiguredZipCode = config.DefaultZipCode ?? string.Empty,
                ConfiguredDisplayProfile = config.SetupWizardDisplayProfile ?? "modern-hd",
                FillerLibraryName = config.FillerLibraryName ?? "Filler",
                FillerClipCount = fillerCount,
                VideoLibraryCount = libs.Count,
                ExistingChannelCount = existingChannels.Count,
                DetectedLibraries = libs,
                Recommendation = rec,
                HolidayChannels = rec.HolidayChannels,
                HolidayPresets = rec.HolidayPresets,
                HolidayPresetPreview = rec.HolidayPresetPreview
            };
        }

        public object Post(PostRightBackSetupWizardApply request)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var libs = DetectLibraries();
            int fillerCount = CountFillerClips(config);
            var existingChannels = VirtualChannelStore.Parse(config.LiveTvChannelsJson);

            var zip = request.ZipCode != null ? request.ZipCode.Trim() : config.DefaultZipCode;
            var displayProfile = !string.IsNullOrWhiteSpace(request.DisplayProfile)
                ? request.DisplayProfile
                : config.SetupWizardDisplayProfile;

            if (!string.IsNullOrWhiteSpace(request.FillerLibraryName))
            {
                config.FillerLibraryName = request.FillerLibraryName.Trim();
            }

            var table = LoadZipTable(config);
            var libraryItems = LoadHolidayLibrary(config);
            var rec = SetupWizardPlanner.BuildRecommendation(new SetupWizardInput
            {
                ZipCode = zip,
                DmaOverride = request.DmaOverride,
                DisplayProfile = displayProfile,
                FillerLibraryName = config.FillerLibraryName,
                FillerClipCount = fillerCount,
                VideoLibraryCount = libs.Count,
                ExistingChannelCount = existingChannels.Count,
                IncludeClassicCablePresets = request.IncludeClassicCablePresets ?? true,
                IncludeLocalStations = request.IncludeLocalStations ?? true,
                IncludeLocalWeather = request.EnableLocalWeather ?? false,
                IncludeTvGuideChannel = request.EnableTvGuideChannel ?? false,
                HasCompletedSetupWizard = true,
                SelectedHolidayIds = request.SelectedHolidayIds,
                SelectedHolidayPresetIds = request.SelectedHolidayPresetIds ?? new List<string>(),
                DuplicateCutPolicy = request.DuplicateCutPolicy,
                SeasonalAdPool = request.SeasonalAdPool,
                StartingChannelNumber = request.StartingChannelNumber,
                LibraryItems = libraryItems,
                ExistingChannels = existingChannels,
                EnglishOnly = request.EnglishOnly,
                AllowedLanguages = request.AllowedLanguages,
                IncludeUnknown = request.IncludeUnknown,
                AutoTagLanguages = request.AutoTagLanguages,
                ExistingLanguageFilter = ChannelLanguageFilterSettings.From(
                    config.ProxyLanguageEnglishOnly,
                    config.ProxyLanguageAllowedLanguages,
                    config.ProxyLanguageIncludeUnknown)
            }, table);

            if (!string.IsNullOrWhiteSpace(rec.ZipCode))
            {
                config.DefaultZipCode = rec.ZipCode;
            }
            if (request.DmaOverride.HasValue)
            {
                config.DefaultDmaOverride = request.DmaOverride.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            config.SetupWizardDisplayProfile = rec.DisplayProfile;
            config.EnableLiveTvChannels = true;
            config.HdCrtResolutionMode = rec.HdCrtResolutionMode;
            config.HdCrtAvoidUpscalingSd = rec.HdCrtAvoidUpscalingSd;
            config.EnableFillerLoudnessNormalization = request.EnableFillerLoudnessNormalization ?? rec.EnableFillerLoudnessNormalization;
            config.EnableClosedCaptions608 = request.EnableClosedCaptions608 ?? rec.EnableClosedCaptions608;
            if (request.OvernightScanHour.HasValue)
            {
                config.OvernightScanHour = request.OvernightScanHour.Value;
            }
            if (request.EnableFillerFormatConverter.HasValue)
            {
                config.EnableOvernightFillerConvert = request.EnableFillerFormatConverter.Value;
            }
            if (request.EnableLocalWeather.HasValue)
            {
                config.EnableLocalWeather = request.EnableLocalWeather.Value;
            }
            if (request.EnableWeatherChannel.HasValue)
            {
                config.EnableWeatherChannel = request.EnableWeatherChannel.Value;
            }
            else if (request.EnableLocalWeather == true)
            {
                config.EnableWeatherChannel = true;
            }
            if (request.EnableWeatherBumpers.HasValue)
            {
                config.EnableWeatherBumpers = request.EnableWeatherBumpers.Value;
            }
            if (request.EnableTvGuideChannel.HasValue)
            {
                config.EnableTvGuideChannel = request.EnableTvGuideChannel.Value;
            }

            config.ProxyLanguageEnglishOnly = rec.EnglishOnly;
            config.ProxyLanguageAllowedLanguages = rec.AllowedLanguages ?? string.Empty;
            config.ProxyLanguageIncludeUnknown = rec.IncludeUnknown;
            config.ProxyLanguageAutoTagUntagged = rec.AutoTagLanguages;

            int addedCount;
            var merged = SetupWizardPlanner.MergeChannels(
                existingChannels,
                rec.RecommendedChannels,
                request.ReplaceExistingChannels == true,
                out addedCount);

            config.LiveTvChannelsJson = VirtualChannelStore.ToJson(merged);
            config.HasCompletedSetupWizard = request.MarkCompleted ?? true;
            plugin?.SaveConfiguration();
            if (rec.AutoTagLanguages)
            {
                M3uProxyService.DetectAndTagAll(null);
            }
            CombinedLiveTvService.ClientCache.InvalidateAll();
            RightBack.Emby.LiveTv.EmbyGuideSync.SettingsChanged();
            Plugin.Instance?.DebugLog.Info("wizard", "Setup wizard applied: profile=" + rec.DisplayProfile + ", zip=" + (rec.ZipCode ?? "") + ", added=" + addedCount + ", total=" + merged.Count);

            return new SetupWizardApplyResultDto
            {
                Applied = true,
                HasCompletedSetupWizard = config.HasCompletedSetupWizard,
                ChannelsAdded = addedCount,
                TotalChannels = merged.Count,
                MarketName = rec.MarketName,
                DisplayProfile = rec.DisplayProfile,
                SummarySteps = rec.SummarySteps,
                Warnings = rec.Warnings
            };
        }

        private List<LiveTvContentItem> LoadHolidayLibrary(PluginConfiguration config)
        {
            try
            {
                return new LiveTvScheduleSource(_libraryManager, _itemRepository).LoadHolidayLibraryItems(config);
            }
            catch (Exception ex)
            {
                Plugin.Instance?.DebugLog.Error("wizard", "Holiday library load failed");
                Plugin.Instance?.DebugLog.Error("wizard", ex);
                throw;
            }
        }

        private static List<string> ParseHolidayIds(string raw)
        {
            if (raw == null)
            {
                return null;
            }
            var ids = new List<string>();
            foreach (var part in raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                ids.Add(part.Trim());
            }
            return ids;
        }

        private List<string> DetectLibraries()
        {
            var names = new List<string>();
            try
            {
                var folders = _libraryManager.GetVirtualFolders();
                if (folders != null)
                {
                    foreach (var f in folders)
                    {
                        if (f != null && !string.IsNullOrWhiteSpace(f.Name))
                        {
                            names.Add(f.Name.Trim());
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return names;
        }

        private int CountFillerClips(PluginConfiguration config)
        {
            try
            {
                var index = EmbyFillerIndexService.Instance.GetIndex(_libraryManager, false);
                return index?.Count ?? 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static ZipToDmaTable LoadZipTable(PluginConfiguration config)
        {
            try
            {
                var starter = ZipToDmaTable.CreateDefault();
                if (!string.IsNullOrWhiteSpace(config?.ZipDmaTablePath) && System.IO.File.Exists(config.ZipDmaTablePath))
                {
                    starter.LoadFile(config.ZipDmaTablePath, true);
                }
                return starter;
            }
            catch (Exception)
            {
                return ZipToDmaTable.CreateDefault();
            }
        }
    }
}
