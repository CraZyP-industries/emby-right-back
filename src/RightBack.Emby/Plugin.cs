using System;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using System.IO;
using System.Collections.Generic;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using RightBack.Core.Diagnostics;
using RightBack.Core.Filler;

namespace RightBack.Emby
{
    public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
    {
        public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
            : base(applicationPaths, xmlSerializer)
        {
            Instance = this;
        }

        public static Plugin Instance { get; private set; }

        public override string Name => "We'll Be Right Back";

        public override string Description => "TV-style commercial break marks stored in Emby's database, plus filler endpoints.";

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
