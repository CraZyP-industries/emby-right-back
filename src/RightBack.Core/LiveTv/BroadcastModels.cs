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

        /// <summary>v1.5: id of the series (Emby series item id) for multi-part grouping and marathons. Blank = group by series name.</summary>
        public string SeriesId { get; set; }

        /// <summary>v1.5: season number (Emby ParentIndexNumber), or null.</summary>
        public int? SeasonNumber { get; set; }

        /// <summary>v1.5: episode number (Emby IndexNumber), or null.</summary>
        public int? EpisodeNumber { get; set; }

        /// <summary>v1.5: last episode number when one file covers several episodes (Emby IndexNumberEnd), or null.</summary>
        public int? EpisodeNumberEnd { get; set; }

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

        /// <summary>v1.5: 1-based position of this program inside its marathon block (0 = not part of a marathon).</summary>
        public int MarathonIndex { get; set; }

        /// <summary>v1.5: number of programs in the marathon block (0 or 1 = normal single program).</summary>
        public int MarathonSize { get; set; }

        /// <summary>v1.5: true when this program is one of several back-to-back episodes of the same series.</summary>
        public bool IsMarathon => MarathonSize > 1;

        /// <summary>v1.5: "Marathon 2 of 3" while a marathon block is on, otherwise null.</summary>
        public string MarathonLabel => IsMarathon ? "Marathon " + MarathonIndex + " of " + MarathonSize : null;

        /// <summary>v1.5: 1-based part number when this program is a linked multi-part episode (0 = not multi-part).</summary>
        public int PartNumber { get; set; }

        /// <summary>v1.5: total linked parts (0 = not multi-part).</summary>
        public int PartCount { get; set; }

        public bool IsMultiPart => PartCount > 1;

        /// <summary>v1.5: "Part 1 of 2" for linked multi-part episodes, otherwise null.</summary>
        public string MultiPartLabel => IsMultiPart ? "Part " + PartNumber + " of " + PartCount : null;

        /// <summary>v1.5: true when one file covers several episodes (IndexNumberEnd).</summary>
        public bool IsMultiEpisodeFile { get; set; }

        /// <summary>v1.5: name of the holiday / seasonal override that was active when this program was scheduled, or null.</summary>
        public string ActiveHoliday { get; set; }

        public bool IsHoliday => !string.IsNullOrWhiteSpace(ActiveHoliday);

        /// <summary>v1.5: seconds of filler added after the program so the next one starts on the clock grid (0 = none).</summary>
        public double PadSeconds { get; set; }

        /// <summary>v1.5: true when the mid-roll breaks were placed at fixed intervals because the episode has no scanned break marks.</summary>
        public bool UsedFallbackBreaks { get; set; }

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
