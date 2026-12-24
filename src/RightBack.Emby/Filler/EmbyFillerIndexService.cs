using System;
using System.Collections.Generic;
using System.Globalization;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using RightBack.Core.Diagnostics;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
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
        private volatile List<FillerClip> _outsideClips = new List<FillerClip>();
        private volatile string _poolChannelsJson;
        private volatile string _poolKey = new FillerPoolLookup().Key;
        private DateTime _lastRefreshUtc = DateTime.MinValue;
        private string _lastStatus = "not built yet";

        public static EmbyFillerIndexService Instance => Shared.Value;

        public InMemoryFillerIndex Index => _index;

        public DateTime LastRefreshUtc => _lastRefreshUtc;

        public string LastStatus => _lastStatus;

        /// <summary>Minimum time between forced rebuilds requested by non-admin callers.</summary>
        public static readonly TimeSpan NonAdminRefreshInterval = TimeSpan.FromSeconds(60);

        public InMemoryFillerIndex GetIndex(ILibraryManager libraryManager, bool forceRefresh = false)
        {
            return GetIndex(libraryManager, forceRefresh, allowForcedRefresh: true);
        }

        /// <param name="allowForcedRefresh">
        /// False for non-admin callers: Refresh=true is then honored only when at least
        /// NonAdminRefreshInterval has passed since the last rebuild.
        /// </param>
        public InMemoryFillerIndex GetIndex(ILibraryManager libraryManager, bool forceRefresh, bool allowForcedRefresh)
        {
            if (forceRefresh && !allowForcedRefresh && !ForcedRefreshAllowedForNonAdmin())
            {
                forceRefresh = false;
            }
            // Double-checked: decide again inside the lock so callers that queued behind a rebuild
            // see the fresh index instead of rebuilding it again.
            if (NeedsRefresh(forceRefresh))
            {
                lock (_refreshSync)
                {
                    if (NeedsRefresh(forceRefresh, queuedForce: forceRefresh ? DateTime.UtcNow : (DateTime?)null))
                    {
                        RefreshLocked(libraryManager);
                    }
                }
            }
            return _index;
        }

        /// <summary>The filler each channel picks from: its own pools (tags and collections), or the Filler library.</summary>
        public ChannelFillerPools GetPools(ILibraryManager libraryManager)
        {
            return new ChannelFillerPools(GetIndex(libraryManager, false, false), _outsideClips);
        }

        private bool ForcedRefreshAllowedForNonAdmin()
        {
            lock (_refreshSync)
            {
                return _lastRefreshUtc == DateTime.MinValue || DateTime.UtcNow - _lastRefreshUtc >= NonAdminRefreshInterval;
            }
        }

        private bool NeedsRefresh(bool forceRefresh, DateTime? queuedForce = null)
        {
            var last = _lastRefreshUtc;
            if (last == DateTime.MinValue)
            {
                return true;
            }
            if (forceRefresh)
            {
                // A forced rebuild that finished after this request started waiting already satisfies it.
                return !queuedForce.HasValue || last < queuedForce.Value;
            }
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            if (PoolLookupChanged(config))
            {
                return true;
            }
            var maxAge = TimeSpan.FromMinutes(Math.Max(0, config.FillerIndexCacheMinutes));
            return DateTime.UtcNow - last > maxAge;
        }

        /// <summary>True when the saved channels name filler tags or collections that the cached index was not built for.</summary>
        private bool PoolLookupChanged(PluginConfiguration config)
        {
            var json = config.LiveTvChannelsJson ?? string.Empty;
            if (json == _poolChannelsJson)
            {
                return false;
            }
            if (FillerPoolLookup.From(VirtualChannelStore.Parse(json)).Key != _poolKey)
            {
                return true;
            }
            _poolChannelsJson = json;
            return false;
        }

        public void Refresh(ILibraryManager libraryManager)
        {
            lock (_refreshSync)
            {
                RefreshLocked(libraryManager);
            }
        }

        private void RefreshLocked(ILibraryManager libraryManager)
        {
                var plugin = Plugin.Instance;
                var config = plugin?.Configuration ?? new PluginConfiguration();
                var log = plugin?.DebugLog;
                var libraryName = LibraryName(config);

                try
                {
                    long? folderId = FindLibraryId(libraryManager, libraryName);
                    if (!folderId.HasValue)
                    {
                        LoadPools(libraryManager, config, new List<FillerClip>());
                        _index.ReplaceAll(new List<FillerClip>());
                        _lastRefreshUtc = DateTime.UtcNow;
                        _lastStatus = "library '" + libraryName + "' not found";
                        log?.Warn("filler", "Filler index: " + _lastStatus);
                        return;
                    }

                    var clips = new List<FillerClip>();
                    foreach (var item in FindClips(libraryManager, folderId.Value))
                    {
                        clips.Add(ToClip(item));
                    }

                    LoadPools(libraryManager, config, clips);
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

        private void LoadPools(ILibraryManager libraryManager, PluginConfiguration config, List<FillerClip> fillerClips)
        {
            var json = config.LiveTvChannelsJson ?? string.Empty;
            var channels = VirtualChannelStore.Parse(json);
            var lookup = FillerPoolLookup.From(channels);
            var outside = new List<FillerClip>();
            var log = Plugin.Instance?.DebugLog;
            try
            {
                outside = EmbyFillerPoolLoader.Load(libraryManager, lookup, fillerClips);
            }
            catch (Exception ex)
            {
                log?.Warn("filler", "Filler pool lookup failed, so channels may play the normal filler: " + ex.Message);
            }
            _outsideClips = outside;
            _poolKey = lookup.Key;
            _poolChannelsJson = json;

            var index = new InMemoryFillerIndex();
            index.ReplaceAll(fillerClips);
            var pools = new ChannelFillerPools(index, outside);
            foreach (var c in channels)
            {
                var empty = c.Enabled ? pools.EmptyPools(c) : new List<string>();
                if (empty.Count > 0)
                {
                    log?.Warn("filler", c.Id + ": no usable clips in its filler pool for " + string.Join(", ", empty) + "; playing the normal filler.");
                }
            }
        }

        internal static string LibraryName(PluginConfiguration config)
        {
            return string.IsNullOrWhiteSpace(config.FillerLibraryName) ? "Filler" : config.FillerLibraryName.Trim();
        }

        /// <summary>Every clip of the Filler library with this folder ID.</summary>
        internal static List<BaseItem> FindClips(ILibraryManager libraryManager, long folderId)
        {
            var clips = new List<BaseItem>();
            foreach (var item in libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                AncestorIds = new[] { folderId },
                MediaTypes = new[] { MediaType.Video },
                IsVirtualItem = false
            }))
            {
                if (item != null && !item.IsFolder && !string.IsNullOrEmpty(item.Path)
                    && FillerStagingPaths.ShouldIndexClip(item.Path, Math.Round((item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond, 3), (Plugin.Instance?.Configuration ?? new PluginConfiguration()).MaxClipSeconds))
                {
                    clips.Add(item);
                }
            }
            return clips;
        }

        internal static FillerClip ToClip(BaseItem item)
        {
            var info = FillerPathParser.Parse(item.Path);
            var type = info.Type;
            if (type == FillerClipType.Unknown)
            {
                // v1.3: a clip outside the bumpers / idents / signoffs folders can still be named or tagged "bumper", "ident",
                // "station_id", "wbrb", "right_back" or "signoff".
                type = FillerPathParser.ClassifyNameOrTags(item.Name, item.Tags);
            }
            return new FillerClip
            {
                ItemId = item.GetClientId(),
                Name = item.Name,
                FilePath = item.Path,
                Type = type,
                Channel = info.Channel,
                Decade = info.Decade,
                Market = info.Market,
                Tags = new List<string>(item.Tags ?? new string[0]),
                Weight = FillerWeightParser.Parse(item.Tags, item.Name),
                PromotedTitle = ShowPromoCatalog.Resolve(item.Path, item.Tags),
                DurationSeconds = Math.Round((item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond, 3)
            };
        }

        internal static long? FindLibraryId(ILibraryManager libraryManager, string libraryName)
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
