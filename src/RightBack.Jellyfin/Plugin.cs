using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using RightBack.Core.Diagnostics;
using RightBack.Core.Filler;

[assembly: Guid(RightBack.Jellyfin.Plugin.PluginId)]

namespace RightBack.Jellyfin
{
    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
    {
        /// <summary>Permanent Jellyfin plugin ID. Distinct from the Emby plugin ID. Do not change after release.</summary>
        public const string PluginId = "7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15";

        public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
            : base(applicationPaths, xmlSerializer)
        {
            Instance = this;
            RightBack.Core.LiveTv.DrawtextFontProvider.PreferredDirectory = DataFolderPath;
            try
            {
                LiveTv.LiveTvScheduleSource.Channels(Configuration);
            }
            catch (Exception)
            {
            }
        }

        public static Plugin Instance { get; private set; }

        public override void UpdateConfiguration(BasePluginConfiguration configuration)
        {
            base.UpdateConfiguration(configuration);
            Api.CombinedLiveTvService.ClientCache.InvalidateAll();
            LiveTv.JellyfinGuideSync.SettingsChanged();
        }

        public override string Name => "We'll Be Right Back";

        public const string CatalogDescription = "Turn your Jellyfin library into live, TV-style channels: commercial break marks stored in Jellyfin's database, "
            + "Commercial Media Segments, era-matched commercials, bumpers and idents, dayparts, marathons, holiday schedules, multi-clip sign-offs, and ready-made feeds for "
            + "FieldStation42 (CRT TVs), Nostalgex and RightBack TV, or straight through Jellyfin Live TV.";

        public const string Author = "CraZyP Productions";

        public const string License = "MIT";

        public const string ProjectUrl = "https://github.com/CraZyP-industries/emby-right-back";

        public override string Description => CatalogDescription;

        public override Guid Id => new Guid(PluginId);

        private readonly object _logSync = new object();
        private RollingDebugLog _debugLog;

        /// <summary>Shared rolling debug log. File: &lt;plugin data folder&gt;/logs/rightback-debug.log.</summary>
        public RollingDebugLog DebugLog
        {
            get
            {
                lock (_logSync)
                {
                    if (_debugLog == null)
                    {
                        _debugLog = new RollingDebugLog(RollingDebugLog.DefaultCapacity, () =>
                            string.IsNullOrEmpty(DataFolderPath) ? null : Path.Combine(DataFolderPath, "logs", "rightback-debug.log"));
                    }
                    return _debugLog;
                }
            }
        }

        /// <summary>Shared commercial cooldown, so consecutive /Filler/Break calls avoid repeats.</summary>
        public InMemoryRecentClipTracker RecentClips { get; } = new InMemoryRecentClipTracker(60);

        /// <summary>Short summary of the last scan (overnight or single-item).</summary>
        public string LastScanSummary { get; set; }

        public DateTime? LastScanUtc { get; set; }

        public string SnapshotDirectoryResolved
        {
            get
            {
                var configured = Configuration.SnapshotDirectory;
                return string.IsNullOrWhiteSpace(configured)
                    ? RightBack.Core.Snapshots.FileChapterSnapshotStore.DefaultDirectory(DataFolderPath ?? string.Empty)
                    : configured;
            }
        }

        /// <summary>Shared by manual single-item scans and the overnight scan so they never overlap.</summary>
        public static readonly SemaphoreSlim ScanLock = new SemaphoreSlim(1, 1);

        /// <summary>Held by the overnight filler checks (cards, promos, loudness), so only one of them runs at a time.</summary>
        public static readonly SemaphoreSlim FillerJobsLock = new SemaphoreSlim(1, 1);

        /// <summary>Held by filler staging scan/apply so two movers never touch one file.</summary>
        public static readonly SemaphoreSlim StagingLock = new SemaphoreSlim(1, 1);

        private readonly object _fillerLoudnessSync = new object();
        private FillerJobLedger _fillerLoudness;

        public string FillerLoudnessPath => string.IsNullOrEmpty(DataFolderPath) ? null : Path.Combine(DataFolderPath, "filler-loudness.json");

        /// <summary>Loudness measured overnight. Shared by the task that writes it and the streams that read it.</summary>
        public FillerJobLedger FillerLoudness
        {
            get
            {
                lock (_fillerLoudnessSync)
                {
                    if (_fillerLoudness == null)
                    {
                        try
                        {
                            _fillerLoudness = FillerJobLedger.Load(FillerLoudnessPath);
                        }
                        catch (Exception ex)
                        {
                            DebugLog?.Warn("filler-jobs", "Could not read the stored loudness, clips are measured again: " + ex.Message);
                            _fillerLoudness = new FillerJobLedger();
                        }
                    }
                    return _fillerLoudness;
                }
            }
        }

        public static readonly SemaphoreSlim StreamHealthLock = new SemaphoreSlim(1, 1);

        /// <summary>Summary of the last periodic stream health verification run.</summary>
        public string LastStreamHealthSummary { get; set; }

        public DateTime? LastStreamHealthUtc { get; set; }

        private readonly object _streamHealthSync = new object();
        private RightBack.Core.LiveTv.StreamHealthTracker _streamHealthTracker;
        private string _streamHealthPath;

        /// <summary>Shared persisted stream health tracker (&lt;plugin data folder&gt;/stream-health.json).</summary>
        public RightBack.Core.LiveTv.StreamHealthTracker GetStreamHealthTracker()
        {
            var path = RightBack.Core.LiveTv.StreamHealthStore.DefaultFilePath(DataFolderPath ?? string.Empty);
            lock (_streamHealthSync)
            {
                if (_streamHealthTracker == null || !string.Equals(_streamHealthPath, path, StringComparison.Ordinal))
                {
                    _streamHealthTracker = RightBack.Core.LiveTv.StreamHealthStore.Load(path);
                    _streamHealthPath = path;
                }
                return _streamHealthTracker;
            }
        }

        /// <summary>Persists the current stream health tracker state to disk.</summary>
        public void SaveStreamHealthTracker()
        {
            RightBack.Core.LiveTv.StreamHealthTracker tracker;
            string path;
            lock (_streamHealthSync)
            {
                tracker = _streamHealthTracker;
                path = _streamHealthPath;
            }
            if (tracker != null && !string.IsNullOrWhiteSpace(path))
            {
                RightBack.Core.LiveTv.StreamHealthStore.Save(path, tracker);
            }
        }

        private readonly object _snapshotStoreSync = new object();
        private RightBack.Core.Snapshots.FileChapterSnapshotStore _snapshotStore;
        private string _snapshotStoreDir;

        /// <summary>One shared snapshot store, re-created if the configured snapshot folder changes.</summary>
        public RightBack.Core.Snapshots.FileChapterSnapshotStore GetSnapshotStore()
        {
            var dir = System.IO.Path.GetFullPath(SnapshotDirectoryResolved);
            lock (_snapshotStoreSync)
            {
                if (_snapshotStore == null || !string.Equals(_snapshotStoreDir, dir, StringComparison.Ordinal))
                {
                    _snapshotStore = new RightBack.Core.Snapshots.FileChapterSnapshotStore(dir);
                    _snapshotStoreDir = dir;
                }
                return _snapshotStore;
            }
        }

        public IEnumerable<PluginPageInfo> GetPages()
        {
            return new[]
            {
                new PluginPageInfo
                {
                    Name = "rightbackconfig",
                    DisplayName = "We'll Be Right Back",
                    EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.html",
                    EnableInMainMenu = true
                },
                new PluginPageInfo
                {
                    Name = "rightbackconfig.js",
                    EmbeddedResourcePath = GetType().Namespace + ".Configuration.configPage.js"
                }
            };
        }
    }
}
