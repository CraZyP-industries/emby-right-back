using System.Collections.Generic;

namespace RightBack.Core.Snapshots
{
    /// <summary>Per-item snapshot storage. Implementations never touch media files.</summary>
    public interface IChapterSnapshotStore
    {
        bool Exists(string itemId);

        ChapterSnapshot Load(string itemId);

        /// <summary>
        /// Saves the original chapters only if no snapshot exists for the item yet.
        /// Returns true when a new snapshot was created, false when one already existed.
        /// </summary>
        bool SaveOriginalIfMissing(string itemId, IReadOnlyList<Models.ChapterEntry> originalChapters);

        /// <summary>Updates only the plugin-owned applied marks; OriginalChapters stay as first saved.</summary>
        void SaveAppliedMarks(string itemId, IReadOnlyList<AppliedBreakMark> marks, bool undone);

        IReadOnlyList<string> ListItemIds();

        /// <summary>
        /// Records the item's media path and duration on an existing snapshot.
        /// Does nothing when no snapshot exists. Null values leave the stored value unchanged.
        /// </summary>
        void SaveItemIdentity(string itemId, string mediaPath, double? durationSeconds);
    }
}
