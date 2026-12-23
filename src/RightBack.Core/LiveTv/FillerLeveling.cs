using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using RightBack.Core.Encoding;

namespace RightBack.Core.LiveTv
{
    /// <summary>How Live TV filler audio is leveled when <see cref="FillerLoudnessSettings.EnableFillerLoudnessNormalization"/> is on.</summary>
    public enum FillerLevelingMode
    {
        /// <summary>Clips keep their own loudness. Only a clip too far from the show or from the clip before it is moved, and only as far as needed.</summary>
        CapJumps = 0,

        /// <summary>Every clip is brought to the same loudness (the v1.8.0 behavior).</summary>
        Match = 1
    }

    /// <summary>A stretch of a media file whose loudness is measured.</summary>
    public sealed class LoudnessWindow
    {
        public LoudnessWindow(string mediaPath, double startSeconds, double durationSeconds, SegmentKind kind)
        {
            MediaPath = mediaPath;
            StartSeconds = startSeconds;
            DurationSeconds = durationSeconds;
            Kind = kind;
        }

        public string MediaPath { get; }

        public double StartSeconds { get; }

        public double DurationSeconds { get; }

        public SegmentKind Kind { get; }

        /// <summary>ffmpeg arguments that decode only the audio, mixed to stereo like the live encoder does, and print an EBU R128 summary on stderr.</summary>
        public string BuildArguments(LiveTvTrackOptions trackOptions)
        {
            var ci = CultureInfo.InvariantCulture;
            return "-hide_banner -nostdin -nostats -loglevel info"
                + (StartSeconds > 0.05 ? " -ss " + StartSeconds.ToString("0.###", ci) : string.Empty)
                + " -t " + DurationSeconds.ToString("0.###", ci)
                + " -i " + FillerFormatAuditor.Quote(MediaPath)
                + " " + ClosedCaptionArgs.BuildAudioMapArguments(trackOptions, Kind)
                + " -vn -sn -dn -af \"aformat=channel_layouts=stereo,ebur128=peak=true:framelog=verbose\" -f null -";
        }
    }

    public sealed class LoudnessMeasurement
    {
        /// <summary>Quieter than this counts as silence: there is no level to compare.</summary>
        public const double SilenceLufs = -60;

        private static readonly Regex Summary = new Regex(
            @"Summary:.*?\bI:\s*(?<i>\S+)\s+LUFS.*?\bPeak:\s*(?<p>\S+)\s+dBFS",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        public double Lufs { get; set; }

        public double PeakDb { get; set; }

        public bool IsSilent => Lufs < SilenceLufs;

        /// <summary>Reads the ebur128 summary, or returns null when there is none (no audio track, unreadable file).</summary>
        public static LoudnessMeasurement Parse(string ffmpegStderr)
        {
            var m = Summary.Match(ffmpegStderr ?? string.Empty);
            if (!m.Success)
            {
                return null;
            }
            return new LoudnessMeasurement { Lufs = Number(m.Groups["i"].Value), PeakDb = Number(m.Groups["p"].Value) };
        }

        private static double Number(string text)
        {
            double v;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : -120;
        }
    }

    /// <summary>The level chosen for one filler clip.</summary>
    public sealed class FillerLevel
    {
        /// <summary>Fixed gain for the whole clip, or null when the clip was not measured and loudnorm has to bring it to <see cref="OutputLufs"/>.</summary>
        public double? GainDb { get; set; }

        /// <summary>Loudness the clip airs at, or null for a silent clip.</summary>
        public double? OutputLufs { get; set; }
    }

    /// <summary>
    /// Keeps the loudness step at every join of a break within <see cref="FillerLoudnessSettings.FillerMaxJumpDb"/>, and leaves smaller
    /// steps alone, so a commercial that was made louder than the show still is. A clip gets one fixed gain, so its own dynamics stay.
    /// </summary>
    public static class FillerLevelPlanner
    {
        /// <summary>How much of the show next to the break is measured.</summary>
        public const double ShowWindowSeconds = 60;

        public const double MaxClipWindowSeconds = 300;

        /// <summary>A show that ends its act on a near-silent scene must not make the whole break inaudible.</summary>
        public const double MinShowLufs = -35;

        /// <param name="settings">Loudness settings.</param>
        /// <param name="clip">Loudness of the clip, or null when it is not known.</param>
        /// <param name="show">Loudness of the show around the break, or null when it is not known.</param>
        /// <param name="previousLufs">Level the previous clip of the same break aired at, or null after a show.</param>
        public static FillerLevel Plan(FillerLoudnessSettings settings, LoudnessMeasurement clip, LoudnessMeasurement show, double? previousLufs)
        {
            if (clip != null && clip.IsSilent)
            {
                return new FillerLevel { GainDb = 0 };
            }
            double reference = show == null || show.IsSilent ? settings.FillerTargetLufs : Math.Max(MinShowLufs, show.Lufs);
            double jump = settings.FillerMaxJumpDb;
            double wanted = (clip != null ? clip.Lufs : reference) + settings.FillerVolumeDb;
            if (previousLufs.HasValue)
            {
                wanted = Clamp(wanted, previousLufs.Value - jump, previousLufs.Value + jump);
            }
            // Last, so the step back into the show is within the limit too.
            wanted = Clamp(wanted, reference - jump, reference + jump);
            if (clip == null)
            {
                return new FillerLevel { OutputLufs = FillerLoudnessFilter.ClampTargetLufs(wanted) };
            }
            double gain = wanted - clip.Lufs;
            if (gain > 0)
            {
                gain = Math.Min(gain, Math.Max(0, FillerLoudnessSettings.TruePeakDb - clip.PeakDb));
            }
            gain = Math.Round(gain, 1);
            return new FillerLevel { GainDb = gain, OutputLufs = clip.Lufs + gain };
        }

        public static LoudnessWindow ClipWindow(BroadcastSegment filler)
        {
            // Always from the start of the clip, so a trimmed airing gets the same level as a full one.
            return new LoudnessWindow(filler.MediaPath, 0, Math.Min(MaxClipWindowSeconds, filler.StartOffsetSeconds + filler.DurationSeconds), SegmentKind.Filler);
        }

        /// <summary>The end of the show before the filler at <paramref name="index"/>, else the start of the show after it, else null.</summary>
        public static LoudnessWindow ShowWindow(IList<BroadcastSegment> queue, int index)
        {
            for (int i = Math.Min(index, queue.Count - 1); i >= 0; i--)
            {
                if (IsShow(queue[i]))
                {
                    double length = Math.Min(ShowWindowSeconds, queue[i].DurationSeconds);
                    return new LoudnessWindow(queue[i].MediaPath, queue[i].StartOffsetSeconds + queue[i].DurationSeconds - length, length, SegmentKind.Content);
                }
            }
            for (int i = index + 1; i < queue.Count; i++)
            {
                if (IsShow(queue[i]))
                {
                    return new LoudnessWindow(queue[i].MediaPath, queue[i].StartOffsetSeconds, Math.Min(ShowWindowSeconds, queue[i].DurationSeconds), SegmentKind.Content);
                }
            }
            return null;
        }

        /// <summary>What to measure while the segment at <paramref name="index"/> plays: the next few clips and the show they are compared with, in air order.</summary>
        public static List<LoudnessWindow> Upcoming(IList<BroadcastSegment> queue, int index, int maxClips = 6)
        {
            var windows = new List<LoudnessWindow>();
            LoudnessWindow lastShow = null;
            int clips = 0;
            for (int i = index + 1; i < queue.Count && clips < maxClips; i++)
            {
                var seg = queue[i];
                if (seg == null || seg.IsSynthetic || seg.Kind != SegmentKind.Filler || string.IsNullOrEmpty(seg.MediaPath))
                {
                    continue;
                }
                var show = ShowWindow(queue, i);
                if (show != null && (lastShow == null || show.MediaPath != lastShow.MediaPath || show.StartSeconds != lastShow.StartSeconds))
                {
                    windows.Add(show);
                    lastShow = show;
                }
                windows.Add(ClipWindow(seg));
                clips++;
            }
            return windows;
        }

        private static bool IsShow(BroadcastSegment seg)
        {
            return seg != null && seg.Kind == SegmentKind.Content && !seg.IsSynthetic && !string.IsNullOrEmpty(seg.MediaPath) && seg.DurationSeconds > 0;
        }

        private static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
    }
}
