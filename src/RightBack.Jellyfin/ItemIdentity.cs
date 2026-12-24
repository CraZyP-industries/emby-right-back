using System;
using MediaBrowser.Controller.Library;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Jellyfin
{
    internal static class ItemIdentity
    {
        internal static ChapterItemIdentity IdentityOf(ILibraryManager libraryManager, string itemId)
        {
            if (libraryManager == null || !Guid.TryParse(itemId, out var id))
            {
                return null;
            }
            var item = libraryManager.GetItemById(id);
            if (item == null)
            {
                return null;
            }
            var seconds = (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond;
            return new ChapterItemIdentity { MediaPath = item.Path, DurationSeconds = seconds > 0 ? seconds : (double?)null };
        }
    }
}
