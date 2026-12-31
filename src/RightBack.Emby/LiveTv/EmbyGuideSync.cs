using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Events;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Model.Tasks;
using RightBack.Core.LiveTv;
using RightBack.Emby.Api;

namespace RightBack.Emby.LiveTv
{
    /// <summary>
    /// Keeps Emby's own listings of the virtual channels the same as the live schedule. It waits for something that can change the schedule
    /// (settings saved, library or break marks changed), compares, and only when the listings Emby imported are out of date queues Emby's
    /// normal Refresh Guide task. An hourly comparison catches anything that raised no event. See <see cref="GuideSyncPlanner"/>.
    /// </summary>
    public sealed class EmbyGuideSync : IServerEntryPoint
    {
        private const string RefreshGuideKey = "RefreshGuide";
        private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan SettingsQuiet = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan LibraryQuiet = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan PeriodicCheck = TimeSpan.FromHours(1);

        private static volatile EmbyGuideSync _instance;

        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;
        private readonly ITaskManager _taskManager;
        private readonly ILiveTvManager _liveTvManager;
        private readonly IConfigurationManager _configurationManager;
        private readonly IJsonSerializer _jsonSerializer;
        private readonly GuideSyncPlanner _planner = new GuideSyncPlanner();
        private readonly object _sync = new object();
        private Timer _timer;
        private DateTime _dueUtc;
        private bool _checking;
        private bool _disposed;

        public EmbyGuideSync(ILibraryManager libraryManager, IItemRepository itemRepository, ITaskManager taskManager, ILiveTvManager liveTvManager, IConfigurationManager configurationManager, IJsonSerializer jsonSerializer)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
            _taskManager = taskManager;
            _liveTvManager = liveTvManager;
            _configurationManager = configurationManager;
            _jsonSerializer = jsonSerializer;
        }

        public void Run()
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
            Plugin.Instance?.DebugLog.Info("guide-sync", "Guide sync started; comparing the live schedule with Emby's imported listings after startup.");
            Task.Run(() =>
            {
                try { new CombinedLiveTvService(_libraryManager, _itemRepository, _jsonSerializer).WarmClientCaches(); }
                catch (Exception) { /* best-effort startup warmup */ }
            });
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

        /// <summary>Break marks were saved. Emby raises no library event for them, but they move commercial breaks and so later start times.</summary>
        public static void BreakMarksChanged()
        {
            // The scan task calls this again when it ends. Until then the hourly check picks up its new marks.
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

        /// <summary>The TV Guide and weather channels are left out: their fixed half-hour blocks never change, and only one of the two guides lists them.</summary>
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
            if (item is Video || item is Folder) // folders: series, collections and playlists feed the channel filters
            {
                LiveTvScheduleSource.MarkSchedulesChanged();
                CombinedLiveTvService.InvalidateClientCache();
                Request(LibraryQuiet);
            }
        }

        private void OnTaskExecuting(object sender, GenericEventArgs<IScheduledTaskWorker> e)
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
            // Reading the library for every channel can take a while, so it stays off the shared thread pool and below normal priority.
            new Thread(() =>
            {
                try
                {
                    Check();
                }
                catch (Exception ex)
                {
                    DiagnosticsHost.Record("guide-sync", ex, "EmbyGuideSync");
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
            var providerTypes = PluginGuideProviderTypes();
            if (providerTypes.Count == 0)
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

            // The guide endpoints answer from this build too, so the import that may follow gets it at once.
            var schedules = new LiveTvScheduleSource(_libraryManager, _itemRepository).RebuildGuideSchedules();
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
            // Emby's XMLTV provider keeps its own copy of the file. Without this the refresh would import the old guide again.
            foreach (var provider in _liveTvManager.ListingProviders)
            {
                if (providerTypes.Contains(provider.Type))
                {
                    (provider as IHasProgramCaches)?.ClearProgramCaches();
                }
            }
            Plugin.Instance?.DebugLog.Info("guide-sync", "Queued Emby's Refresh Guide task: " + decision.Reason + ".");
            _taskManager.QueueScheduledTask(refreshGuide.ScheduledTask, new TaskOptions());
        }

        /// <summary>Types of the Live TV guide providers that read this plugin's XMLTV address. Empty when Emby does not use it.</summary>
        private HashSet<string> PluginGuideProviderTypes()
        {
            var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var options = _configurationManager.GetConfiguration("livetv") as LiveTvOptions;
            foreach (var provider in options?.ListingProviders ?? new ListingsProviderInfo[0])
            {
                if (provider != null && !string.IsNullOrEmpty(provider.Type) && GuideSyncPlanner.IsPluginGuidePath(provider.Path))
                {
                    types.Add(provider.Type);
                }
            }
            return types;
        }
    }
}
