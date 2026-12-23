using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Model.Entities;
using RightBack.Core.Abstractions;
using RightBack.Core.Diagnostics;
using RightBack.Core.Models;

namespace RightBack.Emby
{
    /// <summary>
    /// Chapter access through Emby's library database.
    /// Read:  IItemRepository.GetChapters(BaseItem item)
    /// Write: IItemRepository.SaveChapters(long itemId, List&lt;ChapterInfo&gt; chapters)  (replaces the item's chapter list)
    /// Both signatures exist unchanged in MediaBrowser.Server.Core 4.8.11 and 4.9.1.90.
    /// All ChapterInfo fields (MarkerType, ImageTag, ImagePath, ImageDateModified, ChapterIndex) round-trip,
    /// so intro/credits markers and chapter images are not lost. Media files are never touched.
    /// </summary>
    public sealed class EmbyChapterStore : IChapterStore
    {
        private readonly IItemRepository _itemRepository;
        private readonly ILibraryManager _libraryManager;
        private readonly RollingDebugLog _debugLog;

        public EmbyChapterStore(IItemRepository itemRepository, ILibraryManager libraryManager, RollingDebugLog debugLog = null)
        {
            _debugLog = debugLog;
            _itemRepository = itemRepository ?? throw new ArgumentNullException(nameof(itemRepository));
            _libraryManager = libraryManager ?? throw new ArgumentNullException(nameof(libraryManager));
        }

        public IReadOnlyList<ChapterEntry> GetChapters(string itemId)
        {
            var item = ResolveItem(itemId);
            var chapters = _itemRepository.GetChapters(item) ?? new List<ChapterInfo>();
            var result = new List<ChapterEntry>(chapters.Count);
            foreach (var c in chapters)
            {
                result.Add(FromEmby(c));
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
                list.Add(ToEmby(c));
            }
            list.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            try
            {
                _itemRepository.SaveChapters(item.InternalId, list);
                LiveTv.EmbyGuideSync.BreakMarksChanged();
                _debugLog?.Info("chapters", "Saved " + list.Count + " chapter(s) to Emby's database", itemId);
            }
            catch (Exception ex)
            {
                _debugLog?.Error("chapters", ex, itemId);
                throw;
            }
        }

        public static ChapterEntry FromEmby(ChapterInfo c)
        {
            return new ChapterEntry
            {
                StartPositionTicks = c.StartPositionTicks,
                Name = c.Name,
                MarkerKind = ToKind(c.MarkerType),
                ImageTag = c.ImageTag,
                ImagePath = c.ImagePath,
                ImageDateModified = c.ImageDateModified,
                ChapterIndex = c.ChapterIndex
            };
        }

        public static ChapterInfo ToEmby(ChapterEntry c)
        {
            return new ChapterInfo
            {
                StartPositionTicks = c.StartPositionTicks,
                Name = c.Name,
                MarkerType = ToMarkerType(c.MarkerKind),
                ImageTag = c.ImageTag,
                ImagePath = c.ImagePath,
                ImageDateModified = c.ImageDateModified,
                ChapterIndex = c.ChapterIndex
            };
        }

        private BaseItem ResolveItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                throw new ArgumentException("Item ID is required.", nameof(itemId));
            }

            BaseItem item = null;
            if (long.TryParse(itemId, out var internalId))
            {
                item = _libraryManager.GetItemById(internalId);
            }
            else if (Guid.TryParse(itemId, out var guid))
            {
                item = _libraryManager.GetItemById(guid);
            }

            if (item == null)
            {
                throw new KeyNotFoundException("Emby item not found: " + itemId);
            }
            return item;
        }

        internal static ChapterMarkerKind ToKind(MarkerType markerType)
        {
            switch (markerType)
            {
                case MarkerType.IntroStart: return ChapterMarkerKind.IntroStart;
                case MarkerType.IntroEnd: return ChapterMarkerKind.IntroEnd;
                case MarkerType.CreditsStart: return ChapterMarkerKind.CreditsStart;
                default: return ChapterMarkerKind.Chapter;
            }
        }

        internal static MarkerType ToMarkerType(ChapterMarkerKind kind)
        {
            switch (kind)
            {
                case ChapterMarkerKind.IntroStart: return MarkerType.IntroStart;
                case ChapterMarkerKind.IntroEnd: return MarkerType.IntroEnd;
                case ChapterMarkerKind.CreditsStart: return MarkerType.CreditsStart;
                default: return MarkerType.Chapter;
            }
        }
    }
}
