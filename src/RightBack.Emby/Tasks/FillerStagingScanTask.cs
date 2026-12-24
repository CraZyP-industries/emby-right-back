using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Tasks;
using RightBack.Emby.Filler;

namespace RightBack.Emby.Tasks
{
    /// <summary>Overnight filler staging scan. Off until EnableFillerStagingScan. Dry-run by default.</summary>
    public sealed class FillerStagingScanTask : IScheduledTask
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaEncoder _mediaEncoder;

        public FillerStagingScanTask(ILibraryManager libraryManager, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _mediaEncoder = mediaEncoder;
        }

        public string Name => "We'll Be Right Back: filler staging scan";

        public string Key => "RightBackFillerStagingScan";

        public string Description => "Scans the filler staging inbox, flags oversized, silent, and non-compliant clips, and writes a preview. Off by default. Dry-run by default.";

        public string Category => "We'll Be Right Back";

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            var hour = Plugin.Instance?.Configuration?.FillerStagingHour ?? 5;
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
            if (!config.EnableFillerStagingScan)
            {
                plugin.DebugLog.Info("filler-staging", "Filler staging scan skipped: EnableFillerStagingScan is off.");
                progress?.Report(100);
                return;
            }
            if (!await Plugin.StagingLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                plugin.DebugLog.Warn("filler-staging", "Filler staging scan skipped: another staging run is active.");
                return;
            }
            try
            {
                await Plugin.ConvertLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    await Plugin.ScanLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        bool apply = !config.FillerStagingDryRun;
                        await new EmbyFillerStaging(_libraryManager, _mediaEncoder)
                            .ScanAsync(config.FillerStagingDryRun, apply, cancellationToken)
                            .ConfigureAwait(false);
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
            finally
            {
                Plugin.StagingLock.Release();
            }
        }
    }
}
