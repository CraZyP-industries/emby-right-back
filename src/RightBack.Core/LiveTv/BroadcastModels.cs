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

        /// <summary>For episodes: tags of the season. Used by <see cref="OriginalFillerPolicy"/>.</summary>
        public List<string> SeasonTags { get; set; } = new List<string>();

        /// <summary>True when the item, its series, or its season has the wbrb-original-filler tag.</summary>
        public bool OriginalFiller { get; set; }

        /// <summary>For episodes: studios / networks of the series.</summary>
        public List<string> SeriesStudios { get; set; } = new List<string>();

        /// <summary>
        /// For episodes: genres of the series, for the guide only. Unlike <see cref="SeriesGenres"/> they are always filled and never
        /// affect what gets scheduled.
        /// </summary>
        public List<string> GuideSeriesGenres { get; set; } = new List<string>();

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

        /// <summary>Host date-modified stamp used to cache chapter reads. Default when the host did not supply one.</summary>
        public DateTime DateModifiedUtc { get; set; }

        // ---- v1.6 ----

        /// <summary>v1.6: names of the Emby Collections (BoxSets) that contain this item or its series. Used by the channel collection source.</summary>
        public List<string> CollectionNames { get; set; } = new List<string>();

        /// <summary>v1.6: Emby ids of those Collections.</summary>
        public List<string> CollectionIds { get; set; } = new List<string>();

        /// <summary>v1.6: names of the Emby Playlists that contain this item or its series.</summary>
        public List<string> PlaylistNames { get; set; } = new List<string>();

        /// <summary>v1.6: Emby ids of those Playlists.</summary>
        public List<string> PlaylistIds { get; set; } = new List<string>();

        /// <summary>v1.6: production / first-air year for the guide (XMLTV date), or null.</summary>
        public int? ProductionYear { get; set; }

        /// <summary>Episode or movie premiere / air date from the host library, when the host supplied one.</summary>
        public DateTime? PremiereDate { get; set; }

        /// <summary>Host provider ids such as Tvdb or Imdb. Used only as a local match key.</summary>
        public Dictionary<string, string> ProviderIds { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>v1.6: official content rating for the guide, e.g. "TV-PG" or "PG-13". Blank = none.</summary>
        public string OfficialRating { get; set; }

        /// <summary>v1.6: guide thumbnail: an absolute http(s) URL, or a path that starts with / on the Emby server (for example /Items/12/Images/Primary).</summary>
        public string ImagePath { get; set; }

        /// <summary>Copy used when a shared library snapshot is tagged for one channel's collections / playlists.</summary>
        public LiveTvContentItem Clone()
        {
            return new LiveTvContentItem
            {
                ItemId = ItemId,
                Title = Title,
                SeriesName = SeriesName,
                EpisodeTitle = EpisodeTitle,
                Overview = Overview,
                MediaPath = MediaPath,
                DurationSeconds = DurationSeconds,
                Genres = Copy(Genres),
                Tags = Copy(Tags),
                Studios = Copy(Studios),
                SeriesGenres = Copy(SeriesGenres),
                SeriesTags = Copy(SeriesTags),
                SeasonTags = Copy(SeasonTags),
                OriginalFiller = OriginalFiller,
                SeriesStudios = Copy(SeriesStudios),
                GuideSeriesGenres = Copy(GuideSeriesGenres),
                IsMovie = IsMovie,
                SeriesId = SeriesId,
                SeasonNumber = SeasonNumber,
                EpisodeNumber = EpisodeNumber,
                EpisodeNumberEnd = EpisodeNumberEnd,
                BreakSeconds = BreakSeconds == null ? new List<double>() : new List<double>(BreakSeconds),
                DateModifiedUtc = DateModifiedUtc,
                CollectionNames = Copy(CollectionNames),
                CollectionIds = Copy(CollectionIds),
                PlaylistNames = Copy(PlaylistNames),
                PlaylistIds = Copy(PlaylistIds),
                ProductionYear = ProductionYear,
                PremiereDate = PremiereDate,
                ProviderIds = CopyMap(ProviderIds),
                OfficialRating = OfficialRating,
                ImagePath = ImagePath
            };
        }

        private static List<string> Copy(List<string> values)
        {
            return values == null ? new List<string>() : new List<string>(values);
        }

        private static Dictionary<string, string> CopyMap(Dictionary<string, string> values)
        {
            var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (values == null)
            {
                return copy;
            }
            foreach (var kv in values)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                {
                    copy[kv.Key] = kv.Value;
                }
            }
            return copy;
        }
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

        /// <summary>v1.6: role of a filler clip (Commercial, BumperOut, BumperIn, Ident, SignOff, ...). Unknown for content.</summary>
        public Models.FillerKind Role { get; set; }

        /// <summary>v1.6: 0-based step of the multi-clip sign-off sequence this segment plays, or -1 when it is not part of one.</summary>
        public int SignOffStep { get; set; } = -1;

        /// <summary>v1.6: true for the repeats of the final sign-off step (the off-air loop).</summary>
        public bool IsSignOffLoop { get; set; }

        /// <summary>v1.9.0: when set, this segment is rendered synthetically by ffmpeg (e.g. TV Guide or Local Weather) using these arguments instead of a media file.</summary>
        public string SyntheticFfmpegArgs { get; set; }

        /// <summary>v1.9.0: true when this segment is a synthetic lavfi stream.</summary>
        public bool IsSynthetic => !string.IsNullOrEmpty(SyntheticFfmpegArgs);
    }

    public sealed class BroadcastProgram
    {
        public string ProgramItemId { get; set; }

        public string Title { get; set; }

        public string SeriesName { get; set; }

        public string EpisodeTitle { get; set; }

        public string Overview { get; set; }

        /// <summary>Genres of the program and, for an episode, its series. Written as XMLTV categories.</summary>
        public List<string> Genres { get; set; } = new List<string>();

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

        /// <summary>v1.6: true for a sign-off sequence block (the intro clips and the off-air loop), which has no media item.</summary>
        public bool IsSignOff { get; set; }

        /// <summary>v1.6: season number when known (for XMLTV episode-num).</summary>
        public int? SeasonNumber { get; set; }

        /// <summary>v1.6: episode number when known.</summary>
        public int? EpisodeNumber { get; set; }

        /// <summary>v1.6: last episode number when one file covers several episodes.</summary>
        public int? EpisodeNumberEnd { get; set; }

        /// <summary>v1.6: production / first-air year, or null.</summary>
        public int? ProductionYear { get; set; }

        /// <summary>v1.6: official rating such as TV-PG, or blank.</summary>
        public string OfficialRating { get; set; }

        /// <summary>v1.6: guide thumbnail path or URL (see <see cref="LiveTvContentItem.ImagePath"/>).</summary>
        public string ImagePath { get; set; }

        /// <summary>Total on-air duration including inserted breaks.</summary>
        public double TotalDurationSeconds { get; set; }

        public List<BroadcastSegment> Segments { get; set; } = new List<BroadcastSegment>();

        /// <summary>The act slice or filler clip on the air at a UTC instant, or null when the program is not on then.</summary>
        public BroadcastSegment SegmentAt(DateTime utc)
        {
            double into = (utc - StartUtc).TotalSeconds;
            if (into < 0 || utc >= EndUtc)
            {
                return null;
            }
            return Segments.FindLast(s => s.ChannelStartOffsetSeconds <= into + 1e-6);
        }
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

        /// <summary>End UTC of the last scheduled program included in <see cref="Queue"/>, preserving schedule gaps.</summary>
        public DateTime HorizonEndUtc { get; set; }

        /// <summary>Ordered queue: the current segment first, then the rest of the program, breaks and following programs.</summary>
        public List<BroadcastSegment> Queue { get; set; } = new List<BroadcastSegment>();
    }
}
