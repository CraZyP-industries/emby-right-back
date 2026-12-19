using System.Collections.Generic;
using RightBack.Core.Models;

namespace RightBack.Core.Abstractions
{
    /// <summary>
    /// Reads and writes chapters in the host server's database. Implementations must never
    /// modify media files. Save replaces the item's full chapter list.
    /// </summary>
    public interface IChapterStore
    {
        IReadOnlyList<ChapterEntry> GetChapters(string itemId);

        void SaveChapters(string itemId, IReadOnlyList<ChapterEntry> chapters);
    }
}
