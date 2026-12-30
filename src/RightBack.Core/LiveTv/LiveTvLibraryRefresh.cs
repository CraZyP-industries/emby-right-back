using System;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Shared library-change wiring for both hosts. While the snapshot is still the old one,
    /// channel lists stay put. A stored snapshot with a new version reloads each used channel once
    /// and marks the guide and now caches changed once. Callers still read the snapshot so its
    /// delayed refresh can start even when every channel list is served from cache.
    /// </summary>
    public sealed class LiveTvLibraryRefresh<TSnapshot> where TSnapshot : class
    {
        private readonly object _sync = new object();
        private long _seenVersion;

        public LiveTvLibraryRefresh(
            LibrarySnapshotCache<TSnapshot> snapshots,
            ChannelContentCache channels,
            RefreshingCache<LineupSchedules> guide,
            RefreshingCache<LineupSchedules> now)
        {
            Snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
            Channels = channels ?? throw new ArgumentNullException(nameof(channels));
            Guide = guide ?? throw new ArgumentNullException(nameof(guide));
            Now = now ?? throw new ArgumentNullException(nameof(now));
        }

        public LibrarySnapshotCache<TSnapshot> Snapshots { get; }

        public ChannelContentCache Channels { get; }

        public RefreshingCache<LineupSchedules> Guide { get; }

        public RefreshingCache<LineupSchedules> Now { get; }

        /// <summary>Library items changed. Snapshot, guide, and now data stay usable and refresh after their delays.</summary>
        public void MarkLibraryChanged()
        {
            Guide.MarkChanged();
            Now.MarkChanged();
            Snapshots.MarkChanged();
        }

        /// <summary>Settings were saved. Drop every cached list.</summary>
        public void Invalidate()
        {
            Guide.Invalidate();
            Now.Invalidate();
            Snapshots.Invalidate();
            Channels.Clear();
            lock (_sync)
            {
                _seenVersion = 0;
            }
        }

        /// <summary>
        /// Returns the snapshot, starting its delayed refresh when a change is pending.
        /// A newly stored version marks channels, guide, and now data to refresh once.
        /// </summary>
        public TSnapshot GetSnapshot(string key, Func<TSnapshot> loader, out LibrarySnapshotCacheStatus status)
        {
            var snapshot = Snapshots.Get(key, loader, out status);
            NoteSnapshotVersion();
            return snapshot;
        }

        /// <summary>
        /// Starts a snapshot refresh when one is needed and returns without waiting.
        /// When a newer snapshot is already stored, channels, guide, and now data are marked once.
        /// </summary>
        public System.Threading.Tasks.Task<TSnapshot> BeginSnapshotRefresh(string key, Func<TSnapshot> loader)
        {
            var task = Snapshots.BeginRefresh(key, loader);
            if (Snapshots.HasValue)
            {
                NoteSnapshotVersion();
            }
            task.ContinueWith(finished =>
            {
                if (finished.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && Snapshots.HasValue)
                {
                    NoteSnapshotVersion();
                }
            }, System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously);
            return task;
        }

        /// <summary>Channel list for one tune. Touches the snapshot first so a pending refresh can start.</summary>
        public System.Collections.Generic.List<LiveTvContentItem> GetChannel(
            string key,
            string snapshotKey,
            Func<TSnapshot> snapshotLoader,
            Func<TSnapshot, System.Collections.Generic.List<LiveTvContentItem>> channelLoader)
        {
            GetSnapshot(snapshotKey, snapshotLoader, out _);
            long version = Snapshots.Version;
            bool hold = Snapshots.ChangePending;
            return Channels.GetOrLoad(key, () => channelLoader(GetSnapshot(snapshotKey, snapshotLoader, out _)), version, hold);
        }

        /// <summary>Stores a channel list built from the snapshot version that is current now.</summary>
        public void StoreChannel(string key, System.Collections.Generic.List<LiveTvContentItem> items)
        {
            Channels.Store(key, items, Snapshots.Version);
        }

        private void NoteSnapshotVersion()
        {
            long version = Snapshots.Version;
            lock (_sync)
            {
                if (_seenVersion == 0)
                {
                    _seenVersion = version;
                    return;
                }
                if (version == _seenVersion)
                {
                    return;
                }
                _seenVersion = version;
            }
            Channels.MarkSnapshotReplaced();
            Guide.MarkChanged();
            Now.MarkChanged();
        }
    }
}
