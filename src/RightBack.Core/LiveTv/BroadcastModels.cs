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
