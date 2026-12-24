using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>Resolved Live TV timeshift settings. Disabled settings keep the short live playlist.</summary>
    public sealed class LiveTvTimeshiftSettings
    {
        public bool Enabled { get; set; }

        public int WindowMinutes { get; set; } = LiveTvTimeshift.DefaultWindowMinutes;

        public int MaxDiskMb { get; set; } = LiveTvTimeshift.DefaultMaxDiskMb;

        public static LiveTvTimeshiftSettings Disabled()
        {
            return LiveTvTimeshift.Resolve(false, LiveTvTimeshift.DefaultWindowMinutes, LiveTvTimeshift.DefaultMaxDiskMb);
        }
    }

    /// <summary>One HLS media segment kept for live playback or rewind.</summary>
    public sealed class HlsTimeshiftSegment
    {
        public int Number { get; set; }

        public string FileName { get; set; }

        public double DurationSeconds { get; set; }

        public string ProgramDateTime { get; set; }

        public bool DiscontinuityBefore { get; set; }

        public long SizeBytes { get; set; }
    }

    /// <summary>
    /// Rolling timeshift / live-rewind helpers for native HLS sessions. Pure window, disk-budget and
    /// playlist logic lives here so Emby only stores files and serves the rewritten playlist.
    /// Timeshift is off unless <see cref="LiveTvTimeshiftSettings.Enabled"/> is true.
    /// </summary>
    public static class LiveTvTimeshift
    {
        public const int DefaultWindowMinutes = 30;
        public const int MinWindowMinutes = 5;
        public const int MaxWindowMinutes = 120;

        public const int DefaultMaxDiskMb = 512;
        public const int MinMaxDiskMb = 32;
        public const int MaxMaxDiskMb = 4096;

        /// <summary>Idle HLS sessions stay up this long when timeshift is on, so a short pause does not drop the rewind window.</summary>
        public static readonly TimeSpan TimeshiftIdleTimeout = TimeSpan.FromSeconds(90);

        public const double LiveStartOffsetSeconds = -6.0;

        public static int ClampWindowMinutes(int minutes)
        {
            if (minutes < MinWindowMinutes)
            {
                return MinWindowMinutes;
            }
            if (minutes > MaxWindowMinutes)
            {
                return MaxWindowMinutes;
            }
            return minutes;
        }

        public static int ClampMaxDiskMb(int megabytes)
        {
            if (megabytes < MinMaxDiskMb)
            {
                return MinMaxDiskMb;
            }
            if (megabytes > MaxMaxDiskMb)
            {
                return MaxMaxDiskMb;
            }
            return megabytes;
        }

        public static LiveTvTimeshiftSettings Resolve(bool enabled, int windowMinutes, int maxDiskMb)
        {
            return new LiveTvTimeshiftSettings
            {
                Enabled = enabled,
                WindowMinutes = ClampWindowMinutes(windowMinutes),
                MaxDiskMb = ClampMaxDiskMb(maxDiskMb)
            };
        }

        public static long MaxDiskBytes(int maxDiskMb)
        {
            return (long)ClampMaxDiskMb(maxDiskMb) * 1024L * 1024L;
        }

        /// <summary>How many 2-second segments fit in the rewind window.</summary>
        public static int WindowSegmentCount(int windowMinutes, int segmentSeconds = LiveTvFfmpegArgs.DefaultHlsSegmentSeconds)
        {
            int seconds = Math.Max(1, segmentSeconds);
            int minutes = ClampWindowMinutes(windowMinutes);
            return Math.Max(LiveTvFfmpegArgs.DefaultHlsListSize, (minutes * 60 + seconds - 1) / seconds);
        }

        public static int PlaylistListSize(LiveTvTimeshiftSettings settings)
        {
            if (settings == null || !settings.Enabled)
            {
                return LiveTvFfmpegArgs.DefaultHlsListSize;
            }
            return WindowSegmentCount(settings.WindowMinutes);
        }

        public static TimeSpan IdleTimeout(LiveTvTimeshiftSettings settings, TimeSpan defaultTimeout)
        {
            if (settings != null && settings.Enabled && TimeshiftIdleTimeout > defaultTimeout)
            {
                return TimeshiftIdleTimeout;
            }
            return defaultTimeout;
        }

        public static bool TryParseSegmentNumber(string fileName, out int number)
        {
            number = -1;
            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }
            var name = Path.GetFileNameWithoutExtension(fileName);
            if (name == null || name.Length <= 4 || !name.StartsWith("seg_", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return int.TryParse(name.Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number >= 0;
        }

        public static string SegmentFileName(int number)
        {
            return "seg_" + number.ToString("00000", CultureInfo.InvariantCulture) + ".ts";
        }

        /// <summary>Reads #EXTINF / URI pairs from a media playlist. Unknown tags are ignored.</summary>
        public static List<HlsTimeshiftSegment> ParsePlaylistSegments(string playlist)
        {
            var result = new List<HlsTimeshiftSegment>();
            if (string.IsNullOrEmpty(playlist))
            {
                return result;
            }
            var lines = playlist.Replace("\r\n", "\n").Split('\n');
            double pendingDuration = LiveTvFfmpegArgs.DefaultHlsSegmentSeconds;
            string pendingPdt = null;
            bool pendingDiscontinuity = false;
            bool sawInf = false;
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }
                if (trimmed.StartsWith("#EXTINF:", StringComparison.Ordinal))
                {
                    sawInf = true;
                    pendingDuration = ParseExtInfDuration(trimmed);
                    continue;
                }
                if (trimmed.StartsWith(LiveTvHls.ProgramDateTimeTag, StringComparison.Ordinal))
                {
                    pendingPdt = trimmed.Substring(LiveTvHls.ProgramDateTimeTag.Length).Trim();
                    continue;
                }
                if (string.Equals(trimmed, "#EXT-X-DISCONTINUITY", StringComparison.Ordinal))
                {
                    pendingDiscontinuity = true;
                    continue;
                }
                if (trimmed[0] == '#')
                {
                    continue;
                }
                var fileName = StripQuery(trimmed);
                int number;
                if (!TryParseSegmentNumber(fileName, out number))
                {
                    sawInf = false;
                    pendingPdt = null;
                    pendingDiscontinuity = false;
                    continue;
                }
                result.Add(new HlsTimeshiftSegment
                {
                    Number = number,
                    FileName = SegmentFileName(number),
                    DurationSeconds = sawInf ? pendingDuration : LiveTvFfmpegArgs.DefaultHlsSegmentSeconds,
                    ProgramDateTime = pendingPdt,
                    DiscontinuityBefore = pendingDiscontinuity
                });
                sawInf = false;
                pendingPdt = null;
                pendingDiscontinuity = false;
                pendingDuration = LiveTvFfmpegArgs.DefaultHlsSegmentSeconds;
            }
            return result;
        }

        /// <summary>
        /// Chooses which segments to keep. Disabled timeshift keeps only the newest live-list segments.
        /// Enabled timeshift keeps the newest window, then drops the oldest until the disk cap is met,
        /// always leaving at least the live list so playback can continue.
        /// </summary>
        public static List<HlsTimeshiftSegment> SelectRetained(IList<HlsTimeshiftSegment> segments, LiveTvTimeshiftSettings settings)
        {
            var ordered = CopySorted(segments);
            if (ordered.Count == 0)
            {
                return ordered;
            }
            int keepNewest = (settings != null && settings.Enabled)
                ? WindowSegmentCount(settings.WindowMinutes)
                : LiveTvFfmpegArgs.DefaultHlsListSize;
            if (ordered.Count > keepNewest)
            {
                ordered.RemoveRange(0, ordered.Count - keepNewest);
            }
            if (settings == null || !settings.Enabled)
            {
                return ordered;
            }
            long cap = MaxDiskBytes(settings.MaxDiskMb);
            int minKeep = Math.Min(LiveTvFfmpegArgs.DefaultHlsListSize, ordered.Count);
            while (ordered.Count > minKeep && TotalBytes(ordered) > cap)
            {
                ordered.RemoveAt(0);
            }
            return ordered;
        }

        /// <summary>Highest segment number ffmpeg has already listed in the media playlist, or -1 when none.</summary>
        public static int HighestPublishedNumber(IList<HlsTimeshiftSegment> published)
        {
            int best = -1;
            if (published == null)
            {
                return best;
            }
            for (int i = 0; i < published.Count; i++)
            {
                if (published[i] != null && published[i].Number > best)
                {
                    best = published[i].Number;
                }
            }
            return best;
        }

        /// <summary>
        /// Disk segments ffmpeg has already published. A newer <c>seg_*.ts</c> file is still being written
        /// and must not appear in the served playlist or count toward cold-start readiness.
        /// Older files that have left ffmpeg's short list stay eligible for the timeshift window.
        /// </summary>
        public static List<HlsTimeshiftSegment> PublishedOnDisk(IList<HlsTimeshiftSegment> onDisk, int highestPublished)
        {
            var result = new List<HlsTimeshiftSegment>();
            if (onDisk == null || highestPublished < 0)
            {
                return result;
            }
            for (int i = 0; i < onDisk.Count; i++)
            {
                var segment = onDisk[i];
                if (segment != null && segment.Number <= highestPublished)
                {
                    result.Add(segment);
                }
            }
            result.Sort(CompareByNumber);
            return result;
        }

        public static List<string> FilesToDelete(IList<HlsTimeshiftSegment> allOnDisk, IList<HlsTimeshiftSegment> retained)
        {
            return FilesToDelete(allOnDisk, retained, int.MaxValue);
        }

        /// <summary>
        /// Segment files that fell out of the retained window. Files newer than
        /// <paramref name="highestPublished"/> are still being written and are left alone.
        /// </summary>
        public static List<string> FilesToDelete(IList<HlsTimeshiftSegment> allOnDisk, IList<HlsTimeshiftSegment> retained, int highestPublished)
        {
            var keep = new HashSet<int>();
            if (retained != null)
            {
                for (int i = 0; i < retained.Count; i++)
                {
                    if (retained[i] != null)
                    {
                        keep.Add(retained[i].Number);
                    }
                }
            }
            var delete = new List<string>();
            if (allOnDisk == null)
            {
                return delete;
            }
            for (int i = 0; i < allOnDisk.Count; i++)
            {
                var segment = allOnDisk[i];
                if (segment == null || string.IsNullOrEmpty(segment.FileName))
                {
                    continue;
                }
                if (segment.Number > highestPublished)
                {
                    continue;
                }
                if (!keep.Contains(segment.Number))
                {
                    delete.Add(segment.FileName);
                }
            }
            return delete;
        }

        /// <summary>
        /// Sliding live playlist covering the retained window. No ENDLIST, so AVPlayer and Emby stay live.
        /// EXT-X-START keeps a new viewer near the live edge even when the window is long.
        /// </summary>
        public static string BuildPlaylist(IList<HlsTimeshiftSegment> retained, bool discontinuityAtStart = false)
        {
            return BuildPlaylist(retained, discontinuityAtStart, -1);
        }

        /// <summary>
        /// Sliding live playlist covering the retained window. No ENDLIST, so AVPlayer and Emby stay live.
        /// EXT-X-START keeps a new viewer near the live edge even when the window is long.
        /// A restart discontinuity stays on <paramref name="discontinuitySegmentNumber"/> after the window slides.
        /// </summary>
        public static string BuildPlaylist(IList<HlsTimeshiftSegment> retained, bool discontinuityAtStart, int discontinuitySegmentNumber)
        {
            var ordered = CopySorted(retained);
            var sb = new StringBuilder();
            sb.Append("#EXTM3U\n");
            sb.Append("#EXT-X-VERSION:3\n");
            int target = TargetDuration(ordered);
            sb.Append("#EXT-X-TARGETDURATION:").Append(target.ToString(CultureInfo.InvariantCulture)).Append('\n');
            int mediaSequence = ordered.Count == 0 ? 0 : ordered[0].Number;
            sb.Append("#EXT-X-MEDIA-SEQUENCE:").Append(mediaSequence.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("#EXT-X-INDEPENDENT-SEGMENTS\n");
            if (ordered.Count > LiveTvFfmpegArgs.DefaultHlsListSize)
            {
                sb.Append("#EXT-X-START:TIME-OFFSET=")
                    .Append(LiveStartOffsetSeconds.ToString("0.000", CultureInfo.InvariantCulture))
                    .Append(",PRECISE=NO\n");
            }
            for (int i = 0; i < ordered.Count; i++)
            {
                var segment = ordered[i];
                bool restartHere = discontinuityAtStart
                    && discontinuitySegmentNumber >= 0
                    && segment.Number == discontinuitySegmentNumber;
                if (segment.DiscontinuityBefore || restartHere)
                {
                    sb.Append("#EXT-X-DISCONTINUITY\n");
                }
                if (!string.IsNullOrEmpty(segment.ProgramDateTime))
                {
                    sb.Append(LiveTvHls.ProgramDateTimeTag).Append(segment.ProgramDateTime).Append('\n');
                }
                sb.Append("#EXTINF:")
                    .Append(segment.DurationSeconds.ToString("0.000", CultureInfo.InvariantCulture))
                    .Append(",\n");
                sb.Append(string.IsNullOrEmpty(segment.FileName) ? SegmentFileName(segment.Number) : segment.FileName)
                    .Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// When timeshift is off, returns <paramref name="ffmpegPlaylist"/> unchanged.
        /// When it is on, returns a rewritten sliding playlist for the retained window.
        /// </summary>
        public static string RewritePlaylist(string ffmpegPlaylist, IList<HlsTimeshiftSegment> retained, LiveTvTimeshiftSettings settings, bool discontinuityAtStart = false)
        {
            if (settings == null || !settings.Enabled)
            {
                return ffmpegPlaylist;
            }
            return BuildPlaylist(retained, discontinuityAtStart);
        }

        public static List<HlsTimeshiftSegment> ListSegmentFiles(string workDirectory)
        {
            var result = new List<HlsTimeshiftSegment>();
            if (string.IsNullOrEmpty(workDirectory) || !Directory.Exists(workDirectory))
            {
                return result;
            }
            string[] files;
            try
            {
                files = Directory.GetFiles(workDirectory, "seg_*.ts");
            }
            catch (Exception)
            {
                return result;
            }
            for (int i = 0; i < files.Length; i++)
            {
                var fileName = Path.GetFileName(files[i]);
                int number;
                if (!TryParseSegmentNumber(fileName, out number))
                {
                    continue;
                }
                long size = 0;
                try { size = new FileInfo(files[i]).Length; } catch (Exception) { }
                result.Add(new HlsTimeshiftSegment
                {
                    Number = number,
                    FileName = fileName,
                    DurationSeconds = LiveTvFfmpegArgs.DefaultHlsSegmentSeconds,
                    SizeBytes = size
                });
            }
            result.Sort(CompareByNumber);
            return result;
        }

        public static List<HlsTimeshiftSegment> MergePlaylistMetadata(IList<HlsTimeshiftSegment> onDisk, IList<HlsTimeshiftSegment> fromPlaylist)
        {
            var meta = new Dictionary<int, HlsTimeshiftSegment>();
            if (fromPlaylist != null)
            {
                for (int i = 0; i < fromPlaylist.Count; i++)
                {
                    var item = fromPlaylist[i];
                    if (item != null)
                    {
                        meta[item.Number] = item;
                    }
                }
            }
            var merged = new List<HlsTimeshiftSegment>();
            if (onDisk == null)
            {
                return merged;
            }
            for (int i = 0; i < onDisk.Count; i++)
            {
                var disk = onDisk[i];
                if (disk == null)
                {
                    continue;
                }
                HlsTimeshiftSegment known;
                if (meta.TryGetValue(disk.Number, out known) && known != null)
                {
                    merged.Add(new HlsTimeshiftSegment
                    {
                        Number = disk.Number,
                        FileName = disk.FileName,
                        DurationSeconds = known.DurationSeconds > 0 ? known.DurationSeconds : disk.DurationSeconds,
                        ProgramDateTime = known.ProgramDateTime,
                        DiscontinuityBefore = known.DiscontinuityBefore,
                        SizeBytes = disk.SizeBytes
                    });
                }
                else
                {
                    merged.Add(disk);
                }
            }
            merged.Sort(CompareByNumber);
            FillMissingProgramDateTimes(merged);
            return merged;
        }

        /// <summary>
        /// Prunes a session folder to the retained window and disk cap. Returns the playlist to serve.
        /// When timeshift is disabled this does not delete ffmpeg's live segments; it only reads the playlist.
        /// </summary>
        public static string ApplyAndBuildPlaylist(string workDirectory, string ffmpegPlaylist, LiveTvTimeshiftSettings settings, bool discontinuityAtStart = false)
        {
            if (settings == null || !settings.Enabled)
            {
                return ffmpegPlaylist;
            }
            var parsed = ParsePlaylistSegments(ffmpegPlaylist);
            int highestPublished = HighestPublishedNumber(parsed);
            var onDisk = PublishedOnDisk(ListSegmentFiles(workDirectory), highestPublished);
            var merged = MergePlaylistMetadata(onDisk, parsed);
            var retained = SelectRetained(merged, settings);
            var doomed = FilesToDelete(ListSegmentFiles(workDirectory), retained, highestPublished);
            for (int i = 0; i < doomed.Count; i++)
            {
                TryDeleteFile(Path.Combine(workDirectory, doomed[i]));
            }
            return BuildPlaylist(retained, discontinuityAtStart);
        }

        /// <summary>Deletes every file in a session folder, then the folder itself. Missing folders succeed.</summary>
        public static bool DeleteWorkDirectory(string workDirectory)
        {
            if (string.IsNullOrEmpty(workDirectory))
            {
                return true;
            }
            try
            {
                if (!Directory.Exists(workDirectory))
                {
                    return true;
                }
                foreach (var file in Directory.GetFiles(workDirectory))
                {
                    TryDeleteFile(file);
                }
                foreach (var dir in Directory.GetDirectories(workDirectory))
                {
                    DeleteWorkDirectory(dir);
                }
                Directory.Delete(workDirectory, true);
                return !Directory.Exists(workDirectory);
            }
            catch (Exception)
            {
                try
                {
                    return !Directory.Exists(workDirectory);
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        public static bool DirectoryHasNoSegmentFiles(string workDirectory)
        {
            if (string.IsNullOrEmpty(workDirectory) || !Directory.Exists(workDirectory))
            {
                return true;
            }
            try
            {
                return Directory.GetFiles(workDirectory, "seg_*.ts").Length == 0
                    && Directory.GetFiles(workDirectory).Length == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void FillMissingProgramDateTimes(List<HlsTimeshiftSegment> segments)
        {
            DateTimeOffset? cursor = null;
            for (int i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                DateTimeOffset parsed;
                if (!string.IsNullOrEmpty(segment.ProgramDateTime)
                    && DateTimeOffset.TryParse(segment.ProgramDateTime, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed))
                {
                    cursor = parsed;
                    continue;
                }
                if (cursor.HasValue)
                {
                    double previousDuration = i > 0 ? Math.Max(0.001, segments[i - 1].DurationSeconds) : LiveTvFfmpegArgs.DefaultHlsSegmentSeconds;
                    cursor = cursor.Value.AddSeconds(previousDuration);
                    segment.ProgramDateTime = cursor.Value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
                }
            }
        }

        private static List<HlsTimeshiftSegment> CopySorted(IList<HlsTimeshiftSegment> segments)
        {
            var ordered = new List<HlsTimeshiftSegment>();
            if (segments == null)
            {
                return ordered;
            }
            for (int i = 0; i < segments.Count; i++)
            {
                if (segments[i] != null)
                {
                    ordered.Add(segments[i]);
                }
            }
            ordered.Sort(CompareByNumber);
            return ordered;
        }

        private static int CompareByNumber(HlsTimeshiftSegment a, HlsTimeshiftSegment b)
        {
            return a.Number.CompareTo(b.Number);
        }

        private static long TotalBytes(IList<HlsTimeshiftSegment> segments)
        {
            long total = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                if (segments[i] != null && segments[i].SizeBytes > 0)
                {
                    total += segments[i].SizeBytes;
                }
            }
            return total;
        }

        private static int TargetDuration(IList<HlsTimeshiftSegment> segments)
        {
            double max = LiveTvFfmpegArgs.DefaultHlsSegmentSeconds;
            if (segments != null)
            {
                for (int i = 0; i < segments.Count; i++)
                {
                    if (segments[i] != null && segments[i].DurationSeconds > max)
                    {
                        max = segments[i].DurationSeconds;
                    }
                }
            }
            int rounded = (int)Math.Ceiling(max);
            return Math.Max(1, rounded);
        }

        private static double ParseExtInfDuration(string line)
        {
            var value = line.Substring(8);
            int comma = value.IndexOf(',');
            if (comma >= 0)
            {
                value = value.Substring(0, comma);
            }
            double duration;
            if (double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration) && duration > 0)
            {
                return duration;
            }
            return LiveTvFfmpegArgs.DefaultHlsSegmentSeconds;
        }

        private static string StripQuery(string uri)
        {
            int q = uri.IndexOf('?');
            var path = q >= 0 ? uri.Substring(0, q) : uri;
            int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
            return slash >= 0 ? path.Substring(slash + 1) : path;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
