using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using RightBack.Core.LiveTv;
using RightBack.Jellyfin.Api;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>
    /// Keeps Jellyfin's own listings of the virtual channels the same as the live schedule. It waits for something that can change the schedule
    /// (settings saved, library or break marks changed), compares, and only when the listings Jellyfin imported are out of date queues Jellyfin's
    /// normal Refresh Guide task. An hourly comparison catches anything that raised no event.
    /// </summary>
    public sealed class JellyfinGuideSync : IHostedService, IDisposable
    {
        private const string RefreshGuideKey = "RefreshGuide";
        private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan SettingsQuiet = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan LibraryQuiet = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan PeriodicCheck = TimeSpan.FromHours(1);

        private static volatile JellyfinGuideSync _instance;

        private readonly ILibraryManager _libraryManager;
        private readonly IChapterManager _chapters;
        private readonly ITaskManager _taskManager;
        private readonly IConfigurationManager _configurationManager;
        private readonly HostJson _json;
        private readonly GuideSyncPlanner _planner = new GuideSyncPlanner();
        private readonly object _sync = new object();
        private Timer _timer;
        private DateTime _dueUtc;
        private bool _checking;
        private bool _disposed;

        public JellyfinGuideSync(ILibraryManager libraryManager, IChapterManager chapters, ITaskManager taskManager, IConfigurationManager configurationManager, HostJson json)
        {
            _libraryManager = libraryManager;
            _chapters = chapters;
            _taskManager = taskManager;
            _configurationManager = configurationManager;
            _json = json;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                _timer = new Timer(_ => StartCheck(), null, Timeout.Infinite, Timeout.Infinite);
                SetDue(DateTime.UtcNow + StartupDelay);
            }
            _taskManager.TaskExecuting += OnTaskExecuting;
            _taskManager.TaskCompleted += OnTaskCompleted;
            _libraryManager.ItemAdded += OnLibraryChanged;
            _libraryManager.ItemUpdated += OnLibraryChanged;
            _libraryManager.ItemRemoved += OnLibraryChanged;
            _instance = this;
            Plugin.Instance?.DebugLog.Info("guide-sync", "Guide sync started; comparing the live schedule with Jellyfin's imported listings after startup.");
            Task.Run(() =>
            {
                try { new CombinedLiveTvService(_libraryManager, _chapters, _json).WarmClientCaches(); }
                catch (Exception) { /* best-effort startup warmup */ }
            });
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Dispose();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            _instance = null;
            _taskManager.TaskExecuting -= OnTaskExecuting;
            _taskManager.TaskCompleted -= OnTaskCompleted;
            _libraryManager.ItemAdded -= OnLibraryChanged;
            _libraryManager.ItemUpdated -= OnLibraryChanged;
            _libraryManager.ItemRemoved -= OnLibraryChanged;
            lock (_sync)
            {
                _disposed = true;
                _timer?.Dispose();
            }
        }

        /// <summary>Plugin settings were saved: the schedule may be different now.</summary>
        public static void SettingsChanged()
        {
            LiveTvScheduleSource.InvalidateSchedules();
            _instance?.Request(SettingsQuiet);
        }

        /// <summary>Break marks were saved. They move commercial breaks and so later start times.</summary>
        public static void BreakMarksChanged()
        {
            if (!Tasks.OvernightBreakScanTask.IsRunning)
            {
                LiveTvScheduleSource.MarkSchedulesChanged();
                CombinedLiveTvService.InvalidateClientCache();
                _instance?.Request(LibraryQuiet);
            }
        }

        /// <summary>One of the XMLTV endpoints is answering with these listings.</summary>
        public static void NoteGuideServed(IEnumerable<VirtualChannelDefinition> channels, IDictionary<string, List<BroadcastProgram>> programs, DateTime fromUtc, DateTime untilUtc)
        {
            var self = _instance;
            if (self == null)
            {
                return;
            }
            var snapshot = Snapshot(channels, programs, fromUtc, untilUtc);
            lock (self._sync)
            {
                self._planner.GuideServed(snapshot);
            }
        }

        private static GuideSnapshot Snapshot(IEnumerable<VirtualChannelDefinition> channels, IDictionary<string, List<BroadcastProgram>> programs, DateTime fromUtc, DateTime untilUtc)
        {
            var scheduled = new List<VirtualChannelDefinition>();
            foreach (var c in channels)
            {
                if (!LiveTvScheduleSource.IsSyntheticChannel(c.Id))
                {
                    scheduled.Add(c);
                }
            }
            return GuideSnapshot.From(scheduled, programs, fromUtc, untilUtc);
        }

        private void OnLibraryChanged(object sender, ItemChangeEventArgs e)
        {
            var item = e?.Item;
            if (item is Video || item is Folder)
            {
                LiveTvScheduleSource.MarkSchedulesChanged();
                CombinedLiveTvService.InvalidateClientCache();
                Request(LibraryQuiet);
            }
        }

        private void OnTaskExecuting(object sender, global::Jellyfin.Data.Events.GenericEventArgs<IScheduledTaskWorker> e)
        {
            if (IsRefreshGuide(e?.Argument))
            {
                lock (_sync)
                {
                    _planner.ImportStarted();
                }
            }
        }

        private void OnTaskCompleted(object sender, TaskCompletionEventArgs e)
        {
            if (IsRefreshGuide(e?.Task))
            {
                lock (_sync)
                {
                    _planner.ImportCompleted(e.Result == null || e.Result.Status == TaskCompletionStatus.Completed, DateTime.UtcNow);
                }
                Request(LibraryQuiet);
            }
        }

        private static bool IsRefreshGuide(IScheduledTaskWorker worker)
        {
            return string.Equals(worker?.ScheduledTask?.Key, RefreshGuideKey, StringComparison.OrdinalIgnoreCase);
        }

        private void Request(TimeSpan quiet)
        {
            lock (_sync)
            {
                SetDue(_planner.RequestCheck(DateTime.UtcNow, quiet));
            }
        }

        private void SetDue(DateTime dueUtc)
        {
            if (_disposed || _timer == null)
            {
                return;
            }
            _dueUtc = dueUtc;
            var wait = dueUtc - DateTime.UtcNow;
            _timer.Change(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }

        private void StartCheck()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                if (_checking)
                {
                    SetDue(DateTime.UtcNow + SettingsQuiet);
                    return;
                }
                _checking = true;
                _planner.CheckStarted();
                SetDue(DateTime.UtcNow + PeriodicCheck);
            }
            new Thread(() =>
            {
                try
                {
                    Check();
                }
                catch (Exception ex)
                {
                    Plugin.Instance?.DebugLog.Warn("guide-sync", "Guide check failed: " + ex.Message);
                }
                finally
                {
                    lock (_sync)
                    {
                        _checking = false;
                    }
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "wbrb-guide-sync" }.Start();
        }

        private void Check()
        {
            var config = Plugin.Instance?.Configuration;
            if (config == null || !config.EnableLiveTvChannels || !config.LiveTvGuideAutoRefresh)
            {
                return;
            }
            if (!PluginGuideConfigured())
            {
                return;
            }
            IScheduledTaskWorker refreshGuide = null;
            foreach (var worker in _taskManager.ScheduledTasks)
            {
                if (IsRefreshGuide(worker))
                {
                    refreshGuide = worker;
                }
            }
            if (refreshGuide == null)
            {
                return;
            }
            if (refreshGuide.State != TaskState.Idle || _libraryManager.IsScanRunning)
            {
                Request(LibraryQuiet);
                return;
            }

            var schedules = new LiveTvScheduleSource(_libraryManager, _chapters).RebuildGuideSchedules();
            var current = Snapshot(schedules.Channels, schedules.Programs, schedules.FromUtc, schedules.UntilUtc);
            var now = DateTime.UtcNow;

            GuideSyncDecision decision;
            lock (_sync)
            {
                decision = _planner.Decide(current, now, Tasks.OvernightBreakScanTask.IsRunning);
                if (decision.Reason == "the live schedule changed")
                {
                    decision.Reason += " (channels: " + _planner.ChangedChannels(current, now) + ")";
                }
                if (decision.RetryAtUtc.HasValue && decision.RetryAtUtc.Value < _dueUtc)
                {
                    SetDue(decision.RetryAtUtc.Value);
                }
            }
            if (!string.IsNullOrEmpty(decision.Reason))
            {
                Plugin.Instance?.DebugLog.Info("guide-sync", "Live schedule differs from the last synced guide: " + decision.Reason + ".");
            }
            if (!decision.Refresh)
            {
                return;
            }
            Plugin.Instance?.DebugLog.Info("guide-sync", "Queued Jellyfin's Refresh Guide task: " + decision.Reason + ".");
            _taskManager.QueueScheduledTask(refreshGuide.ScheduledTask, new TaskOptions());
        }

        /// <summary>True when a Live TV guide provider reads this plugin's XMLTV address.</summary>
        private bool PluginGuideConfigured()
        {
            var options = _configurationManager.GetConfiguration("livetv") as LiveTvOptions;
            foreach (var provider in options?.ListingProviders ?? Array.Empty<ListingsProviderInfo>())
            {
                if (provider != null && GuideSyncPlanner.IsPluginGuidePath(provider.Path))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
