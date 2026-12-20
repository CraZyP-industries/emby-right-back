using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Tasks;
using RightBack.Emby.Encoding;
using RightBack.Emby.Filler;

namespace RightBack.Emby.Tasks
{
    /// <summary>
    /// Overnight, low-priority filler compatibility converter. Off by default (EnableOvernightFillerConvert),
    /// dry run by default (FillerConvertDryRun). Converts flagged filler clips to universal MP4 only after
    /// the converted temp file passes verification.
    /// </summary>
    public sealed class OvernightFillerCompatTask : IScheduledTask
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaSourceManager _mediaSources;
        private readonly IMediaEncoder _mediaEncoder;

        public OvernightFillerCompatTask(ILibraryManager libraryManager, IMediaSourceManager mediaSources, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _mediaSources = mediaSources;
            _mediaEncoder = mediaEncoder;
        }

        public string Name => "We'll Be Right Back: overnight filler compatibility";

        public string Key => "RightBackOvernightFillerCompat";

        public string Description => "Audits filler clips and, when enabled and not in dry run, converts flagged clips to universal MP4 at low priority. Off by default.";

        public string Category => "We'll Be Right Back";

        /// <summary>
        /// Daily at FillerConvertHour (default 4 AM). Emby reads this only when the task is first registered;
        /// change the time later in Dashboard > Scheduled Tasks.
        /// </summary>
        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            var hour = Plugin.Instance?.Configuration?.FillerConvertHour ?? 4;
            hour = Math.Max(0, Math.Min(23, hour));
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfo.TriggerDaily,
                    TimeOfDayTicks = TimeSpan.FromHours(hour).Ticks
                }
            };
        }

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;
            var log = plugin.DebugLog;
            if (!config.EnableOvernightFillerConvert)
            {
                log.Info("filler-compat", "Overnight filler compatibility skipped: EnableOvernightFillerConvert is off.");
                progress?.Report(100);
                return;
            }

            if (!await Plugin.ConvertLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                log.Warn("filler-compat", "Overnight filler compatibility skipped: another convert run is active.");
                return;
            }
            try
            {
                await Plugin.ScanLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var converter = new EmbyFillerConverter(_libraryManager, _mediaSources, _mediaEncoder);
                    int max = config.FillerConvertMaxItemsPerRun <= 0 ? 500 : config.FillerConvertMaxItemsPerRun;
                    var run = await converter.ConvertAsync(null, config.FillerConvertProfile, max, config.FillerConvertDryRun, config.FillerQuarantineCorruptFiles, cancellationToken).ConfigureAwait(false);
                    if (!config.FillerConvertDryRun && (run.ConvertedAndReplaced > 0 || run.Quarantined > 0))
                    {
                        EmbyFillerIndexService.Instance.Refresh(_libraryManager);
                        log.Info("filler-compat", "Filler index refreshed after conversion. Emby's next library scan will pick up renamed .mp4 files.");
                    }
                    progress?.Report(100);
                }
                finally
                {
                    Plugin.ScanLock.Release();
                }
            }
            finally
            {
                Plugin.ConvertLock.Release();
            }
        }
    }
}
