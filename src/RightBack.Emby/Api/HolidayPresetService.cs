using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Core.Onboarding;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/HolidayPresets/Preview", "GET", Summary = "Dry-run preview of themed holiday sub-channel presets, numbering, duplicate cuts, and optional seasonal ad-pool pairing")]
    [Route("/RightBack/HolidayPresets/Preview", "POST", Summary = "Dry-run preview of themed holiday sub-channel presets, numbering, duplicate cuts, and optional seasonal ad-pool pairing")]
    [Authenticated]
    public class GetRightBackHolidayPresetsPreview : IReturn<HolidayPresetSetupPreview>
    {
        public string SelectedPresetIds { get; set; }
        public List<string> SelectedIds { get; set; }
        public string DuplicateCutPolicy { get; set; }
        public string SeasonalAdPool { get; set; }
        public int? StartingChannelNumber { get; set; }
    }

    [Route("/RightBack/HolidayPresets/Apply", "POST", Summary = "Apply themed holiday sub-channel presets. DryRun defaults to true.")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackHolidayPresetsApply : IReturn<HolidayPresetApplyResultDto>
    {
        public List<string> SelectedPresetIds { get; set; }
        public string DuplicateCutPolicy { get; set; }
        public string SeasonalAdPool { get; set; }
        public int? StartingChannelNumber { get; set; }
        public bool? DryRun { get; set; }
    }

    public sealed class HolidayPresetApplyResultDto
    {
        public bool Applied { get; set; }
        public bool DryRun { get; set; }
        public int ChannelsAdded { get; set; }
        public int TotalChannels { get; set; }
        public HolidayPresetSetupPreview Preview { get; set; }
        public string LiveTvChannelsJson { get; set; }
    }

    public class HolidayPresetService : IService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;

        public HolidayPresetService(ILibraryManager libraryManager, IItemRepository itemRepository)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(GetRightBackHolidayPresetsPreview request)
        {
            return PreviewOrError(request);
        }

        public object Post(GetRightBackHolidayPresetsPreview request)
        {
            return PreviewOrError(request);
        }

        public object Post(PostRightBackHolidayPresetsApply request)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var preview = BuildPreview(new GetRightBackHolidayPresetsPreview
            {
                SelectedIds = request.SelectedPresetIds,
                DuplicateCutPolicy = request.DuplicateCutPolicy,
                SeasonalAdPool = request.SeasonalAdPool,
                StartingChannelNumber = request.StartingChannelNumber
            });
            bool dryRun = request.DryRun ?? true;
            if (dryRun)
            {
                return new HolidayPresetApplyResultDto
                {
                    Applied = false,
                    DryRun = true,
                    ChannelsAdded = 0,
                    TotalChannels = VirtualChannelStore.Parse(config.LiveTvChannelsJson).Count,
                    Preview = preview,
                    LiveTvChannelsJson = config.LiveTvChannelsJson
                };
            }

            var existing = VirtualChannelStore.Parse(config.LiveTvChannelsJson);
            int added;
            var merged = HolidayPresetSetupPlanner.Apply(existing, preview, out added);
            config.LiveTvChannelsJson = VirtualChannelStore.ToJson(merged);
            plugin?.SaveConfiguration();
            CombinedLiveTvService.ClientCache.InvalidateAll();
            EmbyGuideSync.SettingsChanged();
            ChannelLogoCache.Clear();
            Plugin.Instance?.DebugLog.Info("wizard", "Holiday presets applied: added=" + added + ", total=" + merged.Count);

            return new HolidayPresetApplyResultDto
            {
                Applied = true,
                DryRun = false,
                ChannelsAdded = added,
                TotalChannels = merged.Count,
                Preview = preview,
                LiveTvChannelsJson = config.LiveTvChannelsJson
            };
        }

        private object PreviewOrError(GetRightBackHolidayPresetsPreview request)
        {
            try
            {
                return BuildPreview(request);
            }
            catch (Exception ex)
            {
                Plugin.Instance?.DebugLog.Error("wizard", "Holiday preset preview could not load the library");
                Plugin.Instance?.DebugLog.Error("wizard", ex);
                return new StreamingHttpResult(
                    "{\"error\":\"Holiday preset preview could not load the library.\"}",
                    "application/json; charset=utf-8",
                    500);
            }
        }

        private HolidayPresetSetupPreview BuildPreview(GetRightBackHolidayPresetsPreview request)
        {
            var config = Config;
            var existing = VirtualChannelStore.Parse(config.LiveTvChannelsJson);
            return HolidayPresetSetupPlanner.Preview(new HolidayPresetSetupRequest
            {
                SelectedPresetIds = MergeIds(request),
                DuplicateCutPolicy = request != null ? request.DuplicateCutPolicy : null,
                SeasonalAdPool = request != null ? request.SeasonalAdPool : null,
                StartingChannelNumber = request != null ? request.StartingChannelNumber : null,
                LibraryItems = LoadHolidayLibrary(config),
                ExistingChannels = existing
            });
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

        private static List<string> MergeIds(GetRightBackHolidayPresetsPreview request)
        {
            var ids = new List<string>();
            if (request == null)
            {
                return ids;
            }
            if (request.SelectedIds != null)
            {
                ids.AddRange(request.SelectedIds);
            }
            if (!string.IsNullOrWhiteSpace(request.SelectedPresetIds))
            {
                foreach (var part in request.SelectedPresetIds.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    ids.Add(part.Trim());
                }
            }
            return ids;
        }
    }
}
