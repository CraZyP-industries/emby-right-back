using RightBack.Core.LiveTv;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Api
{
    public class GetRightBackEraChannels
    {
        public int? MarketCode { get; set; }
    }

    public class PostRightBackEraChannelsApply
    {
        public int? MarketCode { get; set; }
        public bool? DryRun { get; set; }
    }

    public sealed class StationEraApplyResultDto
    {
        public bool Applied { get; set; }
        public bool DryRun { get; set; }
        public int ChannelsAdded { get; set; }
        public bool Renamed { get; set; }
        public int TotalChannels { get; set; }
        public StationEraOfferPreview Preview { get; set; }
        public string LiveTvChannelsJson { get; set; }
    }

    public class StationEraService
    {
        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(GetRightBackEraChannels request)
        {
            var existing = VirtualChannelStore.Parse(Config.LiveTvChannelsJson);
            return StationEraOffer.Preview(existing, request != null ? request.MarketCode : null);
        }

        public object Post(PostRightBackEraChannelsApply request)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var existing = VirtualChannelStore.Parse(config.LiveTvChannelsJson);
            var preview = StationEraOffer.Preview(existing, request != null ? request.MarketCode : null);
            bool dryRun = request == null || (request.DryRun ?? true);
            if (dryRun)
            {
                return new StationEraApplyResultDto
                {
                    Applied = false,
                    DryRun = true,
                    Preview = preview,
                    TotalChannels = existing.Count,
                    LiveTvChannelsJson = config.LiveTvChannelsJson
                };
            }

            int added;
            bool renamed;
            var merged = StationEraOffer.Apply(existing, preview, out added, out renamed);
            config.LiveTvChannelsJson = VirtualChannelStore.ToJson(merged);
            plugin?.SaveConfiguration();
            CombinedLiveTvService.ClientCache.InvalidateAll();
            JellyfinGuideSync.SettingsChanged();
            ChannelLogoCache.Clear();
            return new StationEraApplyResultDto
            {
                Applied = true,
                DryRun = false,
                ChannelsAdded = added,
                Renamed = renamed,
                TotalChannels = merged.Count,
                Preview = preview,
                LiveTvChannelsJson = config.LiveTvChannelsJson
            };
        }
    }
}
