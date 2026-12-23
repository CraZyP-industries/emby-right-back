using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Tasks;
using RightBack.Emby.Encoding;

namespace RightBack.Emby.Tasks
{
    /// <summary>
    /// Optional scheduled task for the Library Optimizer. Off by default (EnableLibraryOptimizerTask).
    /// Runs a read-only audit of admin-selected libraries (skipping Filler), and when
    /// LibraryOptimizerEnableConvert is also enabled (and LibraryOptimizerDryRun is false),
    /// converts a small number of flagged files per night at low priority while pausing for playback.
    /// </summary>
    public sealed class LibraryOptimizerTask : IScheduledTask
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaSourceManager _mediaSources;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISessionManager _sessionManager;

        public LibraryOptimizerTask(
            ILibraryManager libraryManager,
            IMediaSourceManager mediaSources,
            IMediaEncoder mediaEncoder,
            ISessionManager sessionManager)
        {
            _libraryManager = libraryManager;
            _mediaSources = mediaSources;
            _mediaEncoder = mediaEncoder;
            _sessionManager = sessionManager;
        }

        public string Name => "We'll Be Right Back: library optimizer";

        public string Key => "RightBackLibraryOptimizer";

        public string Description => "Audits selected libraries for legacy codecs and bloated H.264, and optionally converts flagged files overnight at low priority. Off by default.";

        public string Category => "We'll Be Right Back";

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            var hour = Plugin.Instance?.Configuration?.LibraryOptimizerHour ?? 3;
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

            if (!config.EnableLibraryOptimizerTask)
            {
                log.Info("library-optimizer", "Library Optimizer skipped: EnableLibraryOptimizerTask is off.");
                progress?.Report(100);
                return;
            }

            if (!await Plugin.LibraryOptimizerLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                log.Warn("library-optimizer", "Library Optimizer skipped: another run is already active.");
                return;
            }
            try
            {
                var optimizer = new EmbyLibraryOptimizer(_libraryManager, _mediaSources, _mediaEncoder, _sessionManager);
                await optimizer.RunAsync(cancellationToken, progress).ConfigureAwait(false);
            }
            finally
            {
                Plugin.LibraryOptimizerLock.Release();
            }
        }
    }
}
