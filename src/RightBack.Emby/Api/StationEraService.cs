using System.Collections.Generic;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/EraChannels", "GET", Summary = "Preview old-branding and streaming channels that can be added without rewriting saved channels")]
    [Authenticated]
    public class GetRightBackEraChannels : IReturn<StationEraOfferPreview>
    {
        public int? MarketCode { get; set; }
    }

    [Route("/RightBack/LiveTv/EraChannels/Apply", "POST", Summary = "Add offered old-branding and streaming channels. DryRun defaults to true.")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackEraChannelsApply : IReturn<StationEraApplyResultDto>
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

    public class StationEraService : IService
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
            EmbyGuideSync.SettingsChanged();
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
