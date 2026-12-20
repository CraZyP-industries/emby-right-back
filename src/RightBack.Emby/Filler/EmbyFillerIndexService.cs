using System;
using System.Collections.Generic;
using System.Globalization;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using RightBack.Core.Diagnostics;
using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Emby.Filler
{
    /// <summary>
    /// Builds and caches the filler index from the configured Emby library (default "Filler").
    /// Item IDs are BaseItem.GetClientId(): the standard Emby API item ID, which is
    /// InternalId as a decimal string when EnableInternalIdsExternally is true (the default).
    /// </summary>
    public sealed class EmbyFillerIndexService
    {
        private static readonly Lazy<EmbyFillerIndexService> Shared =
            new Lazy<EmbyFillerIndexService>(() => new EmbyFillerIndexService());

        private readonly object _refreshSync = new object();
        private readonly InMemoryFillerIndex _index = new InMemoryFillerIndex();
        private DateTime _lastRefreshUtc = DateTime.MinValue;
        private string _lastStatus = "not built yet";

        public static EmbyFillerIndexService Instance => Shared.Value;

        public InMemoryFillerIndex Index => _index;

        public DateTime LastRefreshUtc => _lastRefreshUtc;

        public string LastStatus => _lastStatus;

        public InMemoryFillerIndex GetIndex(ILibraryManager libraryManager, bool forceRefresh = false)
        {
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            var maxAge = TimeSpan.FromMinutes(Math.Max(0, config.FillerIndexCacheMinutes));
            if (forceRefresh || _lastRefreshUtc == DateTime.MinValue || DateTime.UtcNow - _lastRefreshUtc > maxAge)
            {
                Refresh(libraryManager);
            }
            return _index;
        }

        public void Refresh(ILibraryManager libraryManager)
        {
            lock (_refreshSync)
            {
                var plugin = Plugin.Instance;
                var config = plugin?.Configuration ?? new PluginConfiguration();
                var log = plugin?.DebugLog;
                var libraryName = string.IsNullOrWhiteSpace(config.FillerLibraryName) ? "Filler" : config.FillerLibraryName.Trim();

                try
                {
                    long? folderId = FindLibraryId(libraryManager, libraryName);
                    if (!folderId.HasValue)
                    {
                        _index.ReplaceAll(new List<FillerClip>());
                        _lastRefreshUtc = DateTime.UtcNow;
                        _lastStatus = "library '" + libraryName + "' not found";
                        log?.Warn("filler", "Filler index: " + _lastStatus);
                        return;
                    }

                    var items = libraryManager.GetItemList(new InternalItemsQuery
                    {
                        Recursive = true,
                        AncestorIds = new[] { folderId.Value },
                        MediaTypes = new[] { MediaType.Video },
                        IsVirtualItem = false
                    });

                    var clips = new List<FillerClip>();
                    foreach (var item in items)
                    {
                        if (item == null || item.IsFolder || string.IsNullOrEmpty(item.Path))
                        {
                            continue;
                        }
                        clips.Add(ToClip(item));
                    }

                    _index.ReplaceAll(clips);
                    _lastRefreshUtc = DateTime.UtcNow;
                    var summary = _index.GetSummary();
                    _lastStatus = "indexed " + summary.Total + " clip(s) from '" + libraryName + "'";
                    log?.Info("filler", "Filler index refreshed: " + _lastStatus + "; by type " + Join(summary.ByType) + "; by channel " + Join(summary.ByChannel));
                }
                catch (Exception ex)
                {
                    _lastStatus = "refresh failed: " + ex.Message;
                    log?.Error("filler", ex);
                }
            }
        }

        internal static FillerClip ToClip(BaseItem item)
        {
            var info = FillerPathParser.Parse(item.Path);
            return new FillerClip
            {
                ItemId = item.GetClientId(),
                Name = item.Name,
                FilePath = item.Path,
                Type = info.Type,
                Channel = info.Channel,
                Decade = info.Decade,
                Market = info.Market,
                DurationSeconds = Math.Round((item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond, 3)
            };
        }

        private static long? FindLibraryId(ILibraryManager libraryManager, string libraryName)
        {
            foreach (var vf in libraryManager.GetVirtualFolders() ?? new List<VirtualFolderInfo>())
            {
                if (vf == null || !string.Equals(vf.Name?.Trim(), libraryName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var idText = !string.IsNullOrEmpty(vf.ItemId) ? vf.ItemId : vf.Id;
                if (long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                {
                    return id;
                }
                if (Guid.TryParse(idText, out var guid))
                {
                    var folder = libraryManager.GetItemById(guid);
                    if (folder != null)
                    {
                        return folder.InternalId;
                    }
                }
            }

            // Fallback: top-level folder with that name.
            foreach (var child in libraryManager.GetItemList(new InternalItemsQuery { Recursive = false, ParentIds = new[] { libraryManager.RootFolder.InternalId } }))
            {
                if (child != null && string.Equals(child.Name?.Trim(), libraryName, StringComparison.OrdinalIgnoreCase))
                {
                    return child.InternalId;
                }
            }
            return null;
        }

        private static string Join(Dictionary<string, int> d)
        {
            var parts = new List<string>();
            foreach (var kv in d)
            {
                parts.Add(kv.Key + "=" + kv.Value);
            }
            return string.Join(", ", parts);
        }
    }
}
