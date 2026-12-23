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
    /// Overnight, low priority. Tags videos with confirmed baked-in bars and, when BakedBarsEnableCrop is on and
    /// BakedBarsDryRun is off, crops a few tagged videos per night. Off by default (EnableBakedBarsTask).
    /// </summary>
    public sealed class BakedBarsTask : IScheduledTask
    {
        private readonly ILibraryManager _libraryManager;
        private readonly ILibraryMonitor _libraryMonitor;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISessionManager _sessionManager;

        public BakedBarsTask(ILibraryManager libraryManager, ILibraryMonitor libraryMonitor, IMediaEncoder mediaEncoder, ISessionManager sessionManager)
        {
            _libraryManager = libraryManager;
            _libraryMonitor = libraryMonitor;
            _mediaEncoder = mediaEncoder;
            _sessionManager = sessionManager;
        }

        public string Name => "We'll Be Right Back: baked-in bars";

        public string Key => "RightBackBakedBars";

        public string Description => "Finds videos with letterbox or pillarbox bars in the picture itself, tags them BakedBars, and optionally crops tagged videos overnight at low priority. After a verified crop the original is removed. Off by default.";

        public string Category => "We'll Be Right Back";

        /// <summary>Emby reads this only when the task is first registered. Later changes are made in Scheduled Tasks.</summary>
        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfo.TriggerDaily,
                    TimeOfDayTicks = TimeSpan.FromHours(Plugin.Instance?.Configuration?.BakedBarsHour ?? 2).Ticks
                }
            };
        }

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            if (!plugin.Configuration.EnableBakedBarsTask)
            {
                plugin.DebugLog.Info("baked-bars", "Skipped: EnableBakedBarsTask is off.");
                progress?.Report(100);
                return;
            }
            await Plugin.BakedBarsLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await new EmbyBakedBars(_libraryManager, _libraryMonitor, _mediaEncoder, _sessionManager).RunAsync(cancellationToken, progress).ConfigureAwait(false);
            }
            finally
            {
                Plugin.BakedBarsLock.Release();
            }
        }
    }
}
