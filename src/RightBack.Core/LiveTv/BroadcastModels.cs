using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    public enum SegmentKind
    {
        Content = 0,
        Filler = 1
    }

    /// <summary>A candidate program from the library.</summary>
    public sealed class LiveTvContentItem
    {
        public string ItemId { get; set; }

        public string Title { get; set; }

        public string SeriesName { get; set; }

        public string EpisodeTitle { get; set; }

        public string Overview { get; set; }

        public string MediaPath { get; set; }

        public double DurationSeconds { get; set; }

        /// <summary>Genres of the item itself (Emby metadata). Used by <see cref="ChannelContentFilter"/>.</summary>
        public List<string> Genres { get; set; } = new List<string>();

        /// <summary>Tags of the item itself.</summary>
        public List<string> Tags { get; set; } = new List<string>();

        /// <summary>Studios / networks of the item itself.</summary>
        public List<string> Studios { get; set; } = new List<string>();

        /// <summary>For episodes: genres of the series. Matched in addition to <see cref="Genres"/>.</summary>
        public List<string> SeriesGenres { get; set; } = new List<string>();

        /// <summary>For episodes: tags of the series.</summary>
        public List<string> SeriesTags { get; set; } = new List<string>();

        /// <summary>For episodes: studios / networks of the series.</summary>
        public List<string> SeriesStudios { get; set; } = new List<string>();

        /// <summary>v1.3: true for a movie, false for an episode. Used by daypart content-type overrides.</summary>
        public bool IsMovie { get; set; }

        /// <summary>Saved WBRB Break chapter timestamps, in seconds from the start of the file.</summary>
        public List<double> BreakSeconds { get; set; } = new List<double>();
    }

    /// <summary>One piece of a scheduled program: an act slice or a filler clip.</summary>
    public sealed class BroadcastSegment
    {
        public SegmentKind Kind { get; set; }

        public string ItemId { get; set; }

        public string MediaPath { get; set; }

        /// <summary>Slice start inside the media file, in seconds.</summary>
        public double StartOffsetSeconds { get; set; }

        public double DurationSeconds { get; set; }

        /// <summary>Offset from the program start, in seconds.</summary>
        public double ChannelStartOffsetSeconds { get; set; }

        public string Title { get; set; }
    }

    public sealed class BroadcastProgram
    {
        public string ProgramItemId { get; set; }

        public string Title { get; set; }

        public string SeriesName { get; set; }

        public string EpisodeTitle { get; set; }

        public string Overview { get; set; }

        public DateTime StartUtc { get; set; }

        public DateTime EndUtc { get; set; }

        /// <summary>v1.3: name of the daypart that chose this program (e.g. "Prime Time"), or null when no daypart applied.</summary>
        public string DaypartName { get; set; }

        /// <summary>v1.3: guide label of that daypart (its BlockLabel, else its name), or null.</summary>
        public string BlockLabel { get; set; }

        /// <summary>Total on-air duration including inserted breaks.</summary>
        public double TotalDurationSeconds { get; set; }

        public List<BroadcastSegment> Segments { get; set; } = new List<BroadcastSegment>();
    }

    /// <summary>What to play when tuning in at a given time.</summary>
    public sealed class LivePlaybackPlan
    {
        public string ChannelId { get; set; }

        public DateTime TunedAtUtc { get; set; }

        public BroadcastProgram CurrentProgram { get; set; }

        public BroadcastSegment CurrentSegment { get; set; }

        /// <summary>Seek position inside the current segment's media file, in seconds.</summary>
        public double SeekSeconds { get; set; }

        /// <summary>Seconds left in the current segment after the seek point.</summary>
        public double CurrentSegmentRemainingSeconds { get; set; }

        /// <summary>Ordered queue: the current segment first, then the rest of the program, breaks and following programs.</summary>
        public List<BroadcastSegment> Queue { get; set; } = new List<BroadcastSegment>();
    }
}
