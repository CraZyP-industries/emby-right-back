using System;
using System.IO;
using System.Text;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/ChannelPack/Export", "GET", Summary = "Export virtual channels, dayparts, holiday presets, and break/loudness settings as a portable JSON Channel Pack (no secrets or API keys).")]
    [Authenticated]
    public class GetRightBackChannelPackExport
    {
    }

    [Route("/RightBack/ChannelPack/Import", "POST", Summary = "Validate or apply a portable JSON Channel Pack (admin). Supports mode=merge (default) or mode=replace, and dryRun=true (default) preview.")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackChannelPackImport
    {
        /// <summary>merge (default) or replace.</summary>
        public string Mode { get; set; }

        /// <summary>Default true (preview counts and collision warnings without saving). Send false to apply.</summary>
        public bool? DryRun { get; set; }

        /// <summary>Optional Channel Pack JSON payload as a string. Alternatively POST the Channel Pack JSON directly as the request body.</summary>
        public string PackJson { get; set; }

        /// <summary>When true (default), also applies breakSettings from the pack if present.</summary>
        public bool? ApplyBreakSettings { get; set; }
    }

    /// <summary>v1.8.0: Portable Channel Pack export and safe import/merge endpoints.</summary>
    public class ChannelPackService : IService, IRequiresRequest
    {
        public IRequest Request { get; set; }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(GetRightBackChannelPackExport request)
        {
            var config = Config;
            var channels = LiveTvScheduleSource.Channels(config);
            var holidays = HolidayOverrideStore.Parse(config.HolidayOverridesJson);
            var breakSettings = new ChannelPackBreakSettings
            {
                DefaultBreakSeconds = config.DefaultBreakSeconds,
                LiveTvDefaultBreakSeconds = config.LiveTvDefaultBreakSeconds,
                MarathonBlockSize = config.MarathonBlockSize,
                ClockAlignMinutes = config.ClockAlignMinutes,
                ClockAlignMaxPadMinutes = config.ClockAlignMaxPadMinutes,
                FillerCooldownCount = config.FillerCooldownCount,
                FillerCooldownMinutes = config.FillerCooldownMinutes,
                FillerEraWeight = config.FillerEraWeight,
                UnscannedFallbackBreakIntervalMinutes = config.UnscannedFallbackBreakIntervalMinutes,
                UnscannedFallbackMinDurationMinutes = config.UnscannedFallbackMinDurationMinutes,
                KeepMultiPartEpisodesTogether = config.KeepMultiPartEpisodesTogether,
                EnableHolidayOverrides = config.EnableHolidayOverrides,
                EnableFillerLoudnessNormalization = config.EnableFillerLoudnessNormalization,
                FillerLevelingMode = config.FillerLevelingMode,
                FillerMaxJumpDb = config.FillerMaxJumpDb,
                FillerTargetLufs = config.FillerTargetLufs,
                FillerVolumeDb = config.FillerVolumeDb,
                OsdTheme = config.OsdTheme,
                WeatherThemeMode = config.WeatherThemeMode
            };
            var version = typeof(Plugin).Assembly.GetName().Version.ToString(3);
            var pack = ChannelPackExchange.Export(channels, holidays, breakSettings, version, DateTime.UtcNow);
            var json = ChannelPackExchange.Serialize(pack);
            var res = new StreamingHttpResult(json, "application/json; charset=utf-8");
            res.Headers["Content-Disposition"] = "attachment; filename=\"wbrb-channel-pack.json\"";
            return res;
        }

        public object Post(PostRightBackChannelPackImport request)
        {
            var config = Config;
            bool dryRun = request.DryRun != false;
            string mode = ChannelPackExchange.NormalizeMode(request.Mode);
            string json = request.PackJson;

            if (string.IsNullOrWhiteSpace(json) && Request?.InputStream != null)
            {
                try
                {
                    if (Request.InputStream.CanSeek)
                    {
                        Request.InputStream.Position = 0;
                    }
                    using (var reader = new StreamReader(Request.InputStream, System.Text.Encoding.UTF8, true, 4096, leaveOpen: true))
                    {
                        json = reader.ReadToEnd();
                    }
                }
                catch (Exception)
                {
                }
            }

            ChannelPackDocument pack;
            string parseError;
            if (!ChannelPackExchange.TryDeserialize(json, out pack, out parseError))
            {
                var fail = new ChannelPackImportResult
                {
                    Success = false,
                    DryRun = dryRun,
                    Mode = mode,
                    Error = parseError
                };
                return new StreamingHttpResult(ChannelPackExchange.SerializeResult(fail), "application/json; charset=utf-8", 400);
            }

            var existingChannels = LiveTvScheduleSource.Channels(config);
            var existingHolidays = HolidayOverrideStore.Parse(config.HolidayOverridesJson);
            var result = ChannelPackExchange.Import(pack, existingChannels, existingHolidays, mode, dryRun);

            if (!dryRun && result.Success && Plugin.Instance != null)
            {
                config.LiveTvChannelsJson = VirtualChannelStore.ToJson(result.ResultingChannels);
                config.HolidayOverridesJson = HolidayOverrideStore.ToJson(result.ResultingHolidays);
                if (request.ApplyBreakSettings != false && result.ResultingBreakSettings != null)
                {
                    var bs = result.ResultingBreakSettings;
                    if (bs.DefaultBreakSeconds > 0) config.DefaultBreakSeconds = bs.DefaultBreakSeconds;
                    if (bs.LiveTvDefaultBreakSeconds > 0) config.LiveTvDefaultBreakSeconds = bs.LiveTvDefaultBreakSeconds;
                    config.MarathonBlockSize = bs.MarathonBlockSize;
                    config.ClockAlignMinutes = bs.ClockAlignMinutes;
                    config.ClockAlignMaxPadMinutes = bs.ClockAlignMaxPadMinutes;
                    config.FillerCooldownCount = bs.FillerCooldownCount;
                    config.FillerCooldownMinutes = bs.FillerCooldownMinutes;
                    config.FillerEraWeight = bs.FillerEraWeight;
                    config.UnscannedFallbackBreakIntervalMinutes = bs.UnscannedFallbackBreakIntervalMinutes;
                    config.UnscannedFallbackMinDurationMinutes = bs.UnscannedFallbackMinDurationMinutes;
                    config.KeepMultiPartEpisodesTogether = bs.KeepMultiPartEpisodesTogether;
                    config.EnableHolidayOverrides = bs.EnableHolidayOverrides;
                    config.EnableFillerLoudnessNormalization = bs.EnableFillerLoudnessNormalization;
                    if (!string.IsNullOrWhiteSpace(bs.FillerLevelingMode)) config.FillerLevelingMode = bs.FillerLevelingMode;
                    if (bs.FillerMaxJumpDb.HasValue) config.FillerMaxJumpDb = bs.FillerMaxJumpDb.Value;
                    config.FillerTargetLufs = bs.FillerTargetLufs;
                    config.FillerVolumeDb = bs.FillerVolumeDb;
                    if (!string.IsNullOrWhiteSpace(bs.OsdTheme)) config.OsdTheme = bs.OsdTheme;
                    if (!string.IsNullOrWhiteSpace(bs.WeatherThemeMode)) config.WeatherThemeMode = bs.WeatherThemeMode;
                }
                Plugin.Instance.SaveConfiguration();
                CombinedLiveTvService.ClientCache.InvalidateAll();
                RightBack.Emby.LiveTv.EmbyGuideSync.SettingsChanged();
                Plugin.Instance.DebugLog.Info("channel-pack", "Imported channel pack (mode=" + mode + ", added=" + result.Added + ", updated=" + result.Updated + ", skipped=" + result.Skipped + ", total=" + result.ChannelsTotal + ")");
            }

            return new StreamingHttpResult(ChannelPackExchange.SerializeResult(result), "application/json; charset=utf-8", result.Success ? 200 : 400);
        }
    }
}
