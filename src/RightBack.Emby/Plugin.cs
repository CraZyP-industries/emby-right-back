using System;
using System.Threading;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using System.IO;
using System.Collections.Generic;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using RightBack.Core.Diagnostics;
using RightBack.Core.Filler;
using RightBack.Core.Xtream;

namespace RightBack.Emby
{
    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages, IHasThumbImage
    {
        public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
            : base(applicationPaths, xmlSerializer)
        {
            Instance = this;
            RightBack.Core.LiveTv.DrawtextFontProvider.PreferredDirectory = DataFolderPath;
            ApplyDiagnosticsSettings();
            try
            {
                LiveTv.LiveTvScheduleSource.Channels(Configuration);
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("config", ex, "LetteredChannelNumbers");
            }
        }

        public static Plugin Instance { get; private set; }

        /// <summary>v1.9.1: invalidate cached /RightBack/Client/* responses whenever plugin configuration is updated.</summary>
        public override void UpdateConfiguration(BasePluginConfiguration configuration)
        {
            var config = configuration as PluginConfiguration;
            if (config != null)
            {
                config.XtreamUsername = (config.XtreamUsername ?? string.Empty).Trim();
                if (config.XtreamUsername.Length > 0 && !XtreamCredentials.IsValidUsername(config.XtreamUsername))
                {
                    throw new ArgumentException("The Xtream username must be " + XtreamCredentials.MinUsernameLength + " to " + XtreamCredentials.MaxLength + " characters: letters, digits and . _ ~ - only, starting with a letter or digit.");
                }
                if (!string.IsNullOrEmpty(config.XtreamNewPassword))
                {
                    var password = config.XtreamNewPassword;
                    config.XtreamNewPassword = null;
                    config.XtreamPasswordHash = XtreamCredentials.Hash(password);
                }
                else
                {
                    config.XtreamNewPassword = null;
                }
            }
            base.UpdateConfiguration(configuration);
            Api.CombinedLiveTvService.ClientCache.InvalidateAll();
            LiveTv.EmbyGuideSync.SettingsChanged();
            ApplyDiagnosticsSettings();
        }

        /// <summary>Applies opt-in diagnostics settings to the shared crash ring buffer. Turning reporting off clears captured crashes.</summary>
        public void ApplyDiagnosticsSettings()
        {
            try
            {
                var config = Configuration ?? new PluginConfiguration();
                RightBack.Core.Diagnostics.DiagnosticsCollector.Shared.Configure(
                    config.EnableDiagnosticsReporting,
                    config.DiagnosticsMaxCrashEntries,
                    config.DiagnosticsIncludeZipRegion,
                    config.DefaultZipCode);
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("config", ex, "UpdateConfiguration");
            }
        }

        public override string Name => "We'll Be Right Back";

        /// <summary>Plugin catalog metadata. Keep in sync with meta/emby-catalog-entry.json.</summary>
        public const string CatalogDescription = "Turn your Emby library into live, TV-style channels: commercial break marks stored in Emby's database, "
            + "era-matched commercials, bumpers and idents, dayparts, marathons, holiday schedules, multi-clip sign-offs, and ready-made feeds for "
            + "FieldStation42 (CRT TVs), Nostalgex and RightBack TV, or straight through Emby Live TV.";

        public const string Author = "CraZyP Productions";

        public const string License = "MIT";

        public const string ProjectUrl = "https://github.com/CraZyP-industries/emby-right-back";

        public override string Description => CatalogDescription;

        /// <summary>Embedded resource name of the 16:9 catalog thumbnail (PNG).</summary>
        public const string ThumbResourceName = "RightBack.Emby.thumb.png";

        /// <summary>Plugin thumbnail shown in Emby's plugin list and catalog.</summary>
        public Stream GetThumbImage()
        {
            return typeof(Plugin).Assembly.GetManifestResourceStream(ThumbResourceName);
        }

        public ImageFormat ThumbImageFormat => ImageFormat.Png;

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

        /// <summary>Short summary of the last scan (overnight or single-item), for the debug status endpoint.</summary>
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

        /// <summary>Held by the filler converter (task or endpoint). It also takes ScanLock, so converting never overlaps break scanning.</summary>
        public static readonly SemaphoreSlim ConvertLock = new SemaphoreSlim(1, 1);

        /// <summary>Held by filler staging scan/apply so two movers never touch one file. Also taken with ConvertLock.</summary>
        public static readonly SemaphoreSlim StagingLock = new SemaphoreSlim(1, 1);

        /// <summary>Held by the overnight filler checks (cards, promos, loudness), so only one of them runs at a time.</summary>
        public static readonly SemaphoreSlim FillerJobsLock = new SemaphoreSlim(1, 1);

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

        /// <summary>Summary of the last filler audit/convert run.</summary>
        public string LastFillerConvertSummary { get; set; }

        /// <summary>Held by the Library Optimizer scheduled task and on-demand audit/convert so runs never overlap.</summary>
        public static readonly SemaphoreSlim LibraryOptimizerLock = new SemaphoreSlim(1, 1);

        /// <summary>Held by the baked-in bars task and by undoing a crop.</summary>
        public static readonly SemaphoreSlim BakedBarsLock = new SemaphoreSlim(1, 1);

        /// <summary>Held for each library file that is being converted or cropped, so two jobs never replace the same file.</summary>
        public static readonly SemaphoreSlim FileReplaceLock = new SemaphoreSlim(1, 1);

        /// <summary>Summary of the last Library Optimizer run.</summary>
        public string LastLibraryOptimizerSummary { get; set; }

        private readonly object _libraryOptimizerReportSync = new object();
        private RightBack.Core.Encoding.LibraryAuditReport _lastLibraryOptimizerReport;

        public string LibraryOptimizerReportPath => string.IsNullOrEmpty(DataFolderPath)
            ? null
            : Path.Combine(DataFolderPath, "library-optimizer-report.json");

        public RightBack.Core.Encoding.LibraryAuditReport GetLibraryOptimizerReport()
        {
            lock (_libraryOptimizerReportSync)
            {
                if (_lastLibraryOptimizerReport != null)
                {
                    return _lastLibraryOptimizerReport;
                }
                var path = LibraryOptimizerReportPath;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    try
                    {
                        _lastLibraryOptimizerReport = RightBack.Core.Encoding.LibraryAuditReport.DeserializeJson(File.ReadAllText(path));
                    }
                    catch (Exception)
                    {
                    }
                }
                return _lastLibraryOptimizerReport;
            }
        }

        private string LibraryOptimizerFailuresPath => string.IsNullOrEmpty(DataFolderPath)
            ? null
            : Path.Combine(DataFolderPath, "library-optimizer-failures.json");

        /// <summary>Files that could not be converted on earlier nights. Empty when nothing was saved or it cannot be read.</summary>
        public RightBack.Core.Encoding.LibraryOptimizerFailureHistory LoadLibraryOptimizerFailures()
        {
            var path = LibraryOptimizerFailuresPath;
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    return RightBack.Core.Encoding.LibraryOptimizerFailureHistory.DeserializeJson(File.ReadAllText(path));
                }
            }
            catch (Exception ex)
            {
                DebugLog?.Warn("library-optimizer", "Could not read the list of failed files: " + ex.Message);
            }
            return new RightBack.Core.Encoding.LibraryOptimizerFailureHistory();
        }

        public void SaveLibraryOptimizerFailures(RightBack.Core.Encoding.LibraryOptimizerFailureHistory history)
        {
            var path = LibraryOptimizerFailuresPath;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, RightBack.Core.Encoding.LibraryOptimizerFailureHistory.SerializeJson(history));
            }
            catch (Exception ex)
            {
                DebugLog?.Warn("library-optimizer", "Could not save the list of failed files: " + ex.Message);
            }
        }

        public void SaveLibraryOptimizerReport(RightBack.Core.Encoding.LibraryAuditReport report)
        {
            lock (_libraryOptimizerReportSync)
            {
                _lastLibraryOptimizerReport = report;
                var path = LibraryOptimizerReportPath;
                if (report != null && !string.IsNullOrEmpty(path))
                {
                    try
                    {
                        var dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir))
                        {
                            Directory.CreateDirectory(dir);
                        }
                        File.WriteAllText(path, RightBack.Core.Encoding.LibraryAuditReport.SerializeJson(report));
                    }
                    catch (Exception ex)
                    {
                        DebugLog?.Warn("library-optimizer", "Could not save library optimizer report: " + ex.Message);
                    }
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

        /// <summary>Permanent plugin ID. Do not change after release.</summary>
        public override Guid Id => new Guid("b7d484d4-4e2a-45b2-af81-be8376a07cee");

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
