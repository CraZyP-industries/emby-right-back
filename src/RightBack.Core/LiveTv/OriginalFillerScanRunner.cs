using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>One library item the break scanner may look at.</summary>
    public sealed class OriginalFillerScanItem
    {
        public string ItemId { get; set; }

        public List<string> Tags { get; set; } = new List<string>();

        public List<string> SeriesTags { get; set; } = new List<string>();

        public List<string> SeasonTags { get; set; } = new List<string>();

        public bool OriginalFiller
        {
            get { return OriginalFillerPolicy.Applies(Tags, SeriesTags, SeasonTags); }
        }
    }

    /// <summary>Skip decisions the Emby and Jellyfin scan hosts call before ffmpeg or a repair write.</summary>
    public static class OriginalFillerScanRunner
    {
        public static bool ShouldSkipScan(OriginalFillerScanItem item)
        {
            return item != null && item.OriginalFiller;
        }

        public static bool ShouldSkipRepair(OriginalFillerScanItem item)
        {
            return item != null && item.OriginalFiller;
        }
    }
}
