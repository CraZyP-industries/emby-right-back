using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Items tagged <see cref="Tag"/> already contain their original commercials.
    /// Live TV and on-demand play the file as aired and never insert plugin filler.
    /// The tag matches the whole string, ignoring case and surrounding spaces.
    /// It applies on the item, its series, or its season.
    /// </summary>
    public static class OriginalFillerPolicy
    {
        public const string Tag = "wbrb-original-filler";

        public const string SkipReason = "Skipped: tagged wbrb-original-filler";

        public static bool HasTag(IList<string> tags)
        {
            if (tags == null)
            {
                return false;
            }
            for (int i = 0; i < tags.Count; i++)
            {
                if (IsTag(tags[i]))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsTag(string value)
        {
            return !string.IsNullOrWhiteSpace(value)
                && string.Equals(value.Trim(), Tag, StringComparison.OrdinalIgnoreCase);
        }

        public static bool Applies(LiveTvContentItem item)
        {
            if (item == null)
            {
                return false;
            }
            return item.OriginalFiller
                || HasTag(item.Tags)
                || HasTag(item.SeriesTags)
                || HasTag(item.SeasonTags);
        }

        public static bool Applies(IList<string> itemTags, IList<string> seriesTags, IList<string> seasonTags)
        {
            return HasTag(itemTags) || HasTag(seriesTags) || HasTag(seasonTags);
        }

        /// <summary>Sets <see cref="LiveTvContentItem.OriginalFiller"/> from the item, series, and season tags.</summary>
        public static void Stamp(LiveTvContentItem item)
        {
            if (item == null)
            {
                return;
            }
            item.OriginalFiller = HasTag(item.Tags) || HasTag(item.SeriesTags) || HasTag(item.SeasonTags);
        }

        public static bool ShouldSkipScan(LiveTvContentItem item)
        {
            return Applies(item);
        }

        public static bool ShouldSkipRepair(LiveTvContentItem item)
        {
            return Applies(item);
        }

        /// <summary>An explicit user Undo still restores original chapters on a tagged item.</summary>
        public static bool ShouldSkipUndo()
        {
            return false;
        }
    }
}
