using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Tasks;
using RightBack.Core.Filler;
using RightBack.Jellyfin.Filler;

namespace RightBack.Jellyfin.Tasks
{
    /// <summary>What the three overnight filler checks share: one start hour, one stop hour, and only one of them at a time.</summary>
    public abstract class FillerJobTask : IScheduledTask
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISessionManager _sessionManager;

        protected FillerJobTask(ILibraryManager libraryManager, IMediaEncoder mediaEncoder, ISessionManager sessionManager)
        {
            _libraryManager = libraryManager;
            _mediaEncoder = mediaEncoder;
            _sessionManager = sessionManager;
        }

        public abstract string Name { get; }

        public abstract string Key { get; }

        public abstract string Description { get; }

        public string Category => "We'll Be Right Back";

        protected abstract bool IsEnabled(PluginConfiguration config);

        internal abstract Task RunAsync(JellyfinFillerJobs jobs, CancellationToken cancellationToken, IProgress<double> progress);

        /// <summary>Emby reads this only when the task is first registered. Later changes are made in Scheduled Tasks.</summary>
        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfoType.DailyTrigger,
                    TimeOfDayTicks = TimeSpan.FromHours(Plugin.Instance?.Configuration?.FillerJobsHour ?? 1).Ticks
                }
            };
        }

        public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;
            if (!IsEnabled(config))
            {
                plugin.DebugLog.Info("filler-jobs", Name + ": skipped, it is off in the plugin settings.");
                progress?.Report(100);
                return;
            }
            // Before the wait, so a night spent waiting for the other checks does not run on into the next day.
            var stopAt = FillerJobLedger.StopTime(DateTime.Now, config.FillerJobsStopHour);
            await Plugin.FillerJobsLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await RunAsync(new JellyfinFillerJobs(_libraryManager, _mediaEncoder, _sessionManager, stopAt), cancellationToken, progress).ConfigureAwait(false);
            }
            finally
            {
                Plugin.FillerJobsLock.Release();
            }
        }
    }

    public sealed class FillerCardCheckTask : FillerJobTask
    {
        public FillerCardCheckTask(ILibraryManager libraryManager, IMediaEncoder mediaEncoder, ISessionManager sessionManager)
            : base(libraryManager, mediaEncoder, sessionManager)
        {
        }

        public override string Name => "We'll Be Right Back: Periscope Film card check";

        public override string Key => "RightBackFillerCardCheck";

        public override string Description => "Finds filler clips that begin or end with a still Periscope Film title card and tags them " + PeriscopeCardDetector.Tag
            + ". The clips stay in rotation and the files are not changed. Off by default.";

        protected override bool IsEnabled(PluginConfiguration config) => config.EnableFillerCardCheck;

        internal override Task RunAsync(JellyfinFillerJobs jobs, CancellationToken cancellationToken, IProgress<double> progress) => jobs.CheckCardsAsync(cancellationToken, progress);
    }

    public sealed class FillerPromoTagTask : FillerJobTask
    {
        public FillerPromoTagTask(ILibraryManager libraryManager, IMediaEncoder mediaEncoder, ISessionManager sessionManager)
            : base(libraryManager, mediaEncoder, sessionManager)
        {
        }

        public override string Name => "We'll Be Right Back: show promo tagging";

        public override string Key => "RightBackFillerPromoTagging";

        public override string Description => "Finds filler clips that promote one show or movie and tags them promo-for:<title>, so they only play right before that program. "
            + "Existing tags are kept. Off by default.";

        protected override bool IsEnabled(PluginConfiguration config) => config.EnableFillerPromoTagging;

        internal override Task RunAsync(JellyfinFillerJobs jobs, CancellationToken cancellationToken, IProgress<double> progress) => jobs.TagPromosAsync(cancellationToken, progress);
    }

    public sealed class FillerLoudnessTask : FillerJobTask
    {
        public FillerLoudnessTask(ILibraryManager libraryManager, IMediaEncoder mediaEncoder, ISessionManager sessionManager)
            : base(libraryManager, mediaEncoder, sessionManager)
        {
        }

        public override string Name => "We'll Be Right Back: filler loudness measurement";

        public override string Key => "RightBackFillerLoudness";

        public override string Description => "Measures how loud each filler clip is and stores it, so Live TV can limit large volume jumps without measuring during playback. "
            + "The files are not changed. Off by default.";

        protected override bool IsEnabled(PluginConfiguration config) => config.EnableFillerLoudnessScan;

        internal override Task RunAsync(JellyfinFillerJobs jobs, CancellationToken cancellationToken, IProgress<double> progress) => jobs.MeasureLoudnessAsync(cancellationToken, progress);
    }
}
