using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using RightBack.Core.Abstractions;
using RightBack.Core.Diagnostics;
using RightBack.Core.Models;

namespace RightBack.Jellyfin
{
    /// <summary>
    /// Chapter access through Jellyfin's library database.
    /// Read: IChapterManager.GetChapters(Guid). Write: IChapterManager.SaveChapters(BaseItem, chapters).
    /// Jellyfin chapters have no MarkerType, so intro and credits markers are stored as ordinary chapters
    /// and image fields round-trip. Media files are never touched.
    /// </summary>
    public sealed class JellyfinChapterStore : IChapterStore
    {
        private readonly IChapterManager _chapters;
        private readonly ILibraryManager _libraryManager;
        private readonly RollingDebugLog _debugLog;

        public JellyfinChapterStore(IChapterManager chapters, ILibraryManager libraryManager, RollingDebugLog debugLog = null)
        {
            _debugLog = debugLog;
            _chapters = chapters ?? throw new ArgumentNullException(nameof(chapters));
            _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        }

        public IReadOnlyList<ChapterEntry> GetChapters(string itemId)
        {
            var item = ResolveItem(itemId);
            var chapters = _chapters.GetChapters(item.Id) ?? Array.Empty<ChapterInfo>();
            var result = new List<ChapterEntry>(chapters.Count);
            foreach (var c in chapters)
            {
                result.Add(FromJellyfin(c));
            }
            result.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            _debugLog?.Debug("chapters", "Read " + result.Count + " chapter(s)", itemId);
            return result;
        }

        public void SaveChapters(string itemId, IReadOnlyList<ChapterEntry> chapters)
        {
            if (chapters == null)
            {
                throw new ArgumentNullException(nameof(chapters));
            }
            var item = ResolveItem(itemId);
            var list = new List<ChapterInfo>(chapters.Count);
            foreach (var c in chapters)
            {
                list.Add(ToJellyfin(c));
            }
            list.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            try
            {
                _chapters.SaveChapters(item, list);
                LiveTv.JellyfinGuideSync.BreakMarksChanged();
                _debugLog?.Info("chapters", "Saved " + list.Count + " chapter(s) to Jellyfin's database", itemId);
            }
            catch (Exception ex)
            {
                _debugLog?.Error("chapters", ex, itemId);
                throw;
            }
        }

        public static ChapterEntry FromJellyfin(ChapterInfo c)
        {
            return new ChapterEntry
            {
                StartPositionTicks = c.StartPositionTicks,
                Name = c.Name,
                MarkerKind = ChapterMarkerKind.Chapter,
                ImageTag = c.ImageTag,
                ImagePath = c.ImagePath,
                ImageDateModified = new DateTimeOffset(DateTime.SpecifyKind(c.ImageDateModified, DateTimeKind.Utc))
            };
        }

        public static ChapterInfo ToJellyfin(ChapterEntry c)
        {
            return new ChapterInfo
            {
                StartPositionTicks = c.StartPositionTicks,
                Name = c.Name,
                ImageTag = c.ImageTag,
                ImagePath = c.ImagePath,
                ImageDateModified = c.ImageDateModified.UtcDateTime
            };
        }

        private BaseItem ResolveItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                throw new ArgumentException("Item ID is required.", nameof(itemId));
            }

            BaseItem item = null;
            if (Guid.TryParse(itemId, out var guid))
            {
                item = _libraryManager.GetItemById(guid);
            }

            if (item == null)
            {
                throw new KeyNotFoundException("Jellyfin item not found: " + itemId);
            }
            return item;
        }
    }
}
