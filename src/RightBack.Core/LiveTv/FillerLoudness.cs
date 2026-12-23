using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// v1.8.0: Loudness normalization and relative volume trim for commercial/bumper/ident/sign-off filler.
    /// Keeps loud 80s/90s commercials from blasting louder than main programs without altering main show audio.
    /// </summary>
    public sealed class FillerLoudnessSettings
    {
        public const double DefaultTargetLufs = -16.0;
        public const double MinTargetLufs = -30.0;
        public const double MaxTargetLufs = -10.0;

        public const double DefaultVolumeDb = -2.0;
        public const double MinVolumeDb = -12.0;
        public const double MaxVolumeDb = 6.0;

        public const double DefaultMaxJumpDb = 6.0;
        public const double MinMaxJumpDb = 0.0;
        public const double MaxMaxJumpDb = 20.0;

        public const double TruePeakDb = -1.5;
        public const double LoudnessRangeLra = 11.0;

        /// <summary>Level Live TV filler audio, in the way <see cref="LevelingMode"/> says. Default true.</summary>
        public bool EnableFillerLoudnessNormalization { get; set; } = true;

        public FillerLevelingMode LevelingMode { get; set; } = FillerLevelingMode.CapJumps;

        private double _fillerMaxJumpDb = DefaultMaxJumpDb;

        /// <summary>Largest loudness step at a join in <see cref="FillerLevelingMode.CapJumps"/> mode, in dB, clamped to 0..20 (default 6).</summary>
        public double FillerMaxJumpDb
        {
            get { return _fillerMaxJumpDb; }
            set { _fillerMaxJumpDb = FillerLoudnessFilter.ClampMaxJumpDb(value); }
        }

        private double _fillerTargetLufs = DefaultTargetLufs;

        /// <summary>
        /// Loudness of every clip in <see cref="FillerLevelingMode.Match"/> mode; the assumed show loudness in
        /// <see cref="FillerLevelingMode.CapJumps"/> mode when the show could not be measured. In LUFS, clamped to -30.0..-10.0 (default -16.0).
        /// </summary>
        public double FillerTargetLufs
        {
            get { return _fillerTargetLufs; }
            set { _fillerTargetLufs = FillerLoudnessFilter.ClampTargetLufs(value); }
        }

        private double _fillerVolumeDb = DefaultVolumeDb;

        /// <summary>Extra relative gain trim in dB for Live TV filler segments, clamped to -12.0..+6.0 (default -2.0).</summary>
        public double FillerVolumeDb
        {
            get { return _fillerVolumeDb; }
            set { _fillerVolumeDb = FillerLoudnessFilter.ClampVolumeDb(value); }
        }

        /// <summary>Apply loudnorm when the overnight Filler converter re-encodes audio. Never forces remux-only clips to re-encode. Default true.</summary>
        public bool FillerConvertNormalizeAudio { get; set; } = true;

        public static FillerLoudnessSettings Default => new FillerLoudnessSettings();

        public static FillerLoudnessSettings Disabled => new FillerLoudnessSettings
        {
            EnableFillerLoudnessNormalization = false,
            FillerVolumeDb = 0.0,
            FillerConvertNormalizeAudio = false
        };
    }

    /// <summary>Pure ffmpeg audio filter builders for filler loudness normalization and trim (v1.8.0).</summary>
    public static class FillerLoudnessFilter
    {
        public static double ClampTargetLufs(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return FillerLoudnessSettings.DefaultTargetLufs;
            }
            if (value < FillerLoudnessSettings.MinTargetLufs) return FillerLoudnessSettings.MinTargetLufs;
            if (value > FillerLoudnessSettings.MaxTargetLufs) return FillerLoudnessSettings.MaxTargetLufs;
            return Math.Round(value, 1);
        }

        public static double ClampVolumeDb(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return FillerLoudnessSettings.DefaultVolumeDb;
            }
            if (value < FillerLoudnessSettings.MinVolumeDb) return FillerLoudnessSettings.MinVolumeDb;
            if (value > FillerLoudnessSettings.MaxVolumeDb) return FillerLoudnessSettings.MaxVolumeDb;
            return Math.Round(value, 1);
        }

        public static double ClampMaxJumpDb(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return FillerLoudnessSettings.DefaultMaxJumpDb;
            }
            return Math.Round(Math.Max(FillerLoudnessSettings.MinMaxJumpDb, Math.Min(FillerLoudnessSettings.MaxMaxJumpDb, value)), 1);
        }

        /// <summary>Maps the setting value to a mode. "match" keeps the old behavior; anything else is the default, "cap".</summary>
        public static FillerLevelingMode ParseMode(string value)
        {
            return string.Equals((value ?? string.Empty).Trim(), "match", StringComparison.OrdinalIgnoreCase)
                ? FillerLevelingMode.Match
                : FillerLevelingMode.CapJumps;
        }

        public static string FormatMode(FillerLevelingMode mode) => mode == FillerLevelingMode.Match ? "match" : "cap";

        /// <summary>Builds ffmpeg loudnorm filter string, e.g. "loudnorm=I=-16:TP=-1.5:LRA=11".</summary>
        public static string BuildLoudnormFilter(double targetLufs)
        {
            var ci = CultureInfo.InvariantCulture;
            var target = ClampTargetLufs(targetLufs);
            return "loudnorm=I=" + target.ToString("0.#", ci)
                + ":TP=" + FillerLoudnessSettings.TruePeakDb.ToString("0.#", ci)
                + ":LRA=" + FillerLoudnessSettings.LoudnessRangeLra.ToString("0.#", ci);
        }

        /// <summary>Builds ffmpeg volume filter string (e.g. "volume=-2dB"), or empty when gain is 0 dB.</summary>
        public static string BuildVolumeFilter(double volumeDb)
        {
            var clamped = ClampVolumeDb(volumeDb);
            if (Math.Abs(clamped) < 0.05)
            {
                return string.Empty;
            }
            return "volume=" + clamped.ToString("0.#", CultureInfo.InvariantCulture) + "dB";
        }

        /// <summary>
        /// Builds the -af filter string for a Live TV segment. Only applies to <see cref="SegmentKind.Filler"/>;
        /// main program content (<see cref="SegmentKind.Content"/>) always returns empty so show audio is untouched.
        /// <paramref name="level"/> is the planned level in <see cref="FillerLevelingMode.CapJumps"/> mode; without one the clip is matched to the target.
        /// </summary>
        public static string BuildLiveTvAudioFilter(FillerLoudnessSettings settings, SegmentKind segmentKind, FillerLevel level = null)
        {
            if (settings == null || segmentKind != SegmentKind.Filler)
            {
                return string.Empty;
            }
            if (level != null && settings.EnableFillerLoudnessNormalization)
            {
                if (!level.GainDb.HasValue)
                {
                    return BuildLoudnormFilter(level.OutputLufs ?? settings.FillerTargetLufs);
                }
                return Math.Abs(level.GainDb.Value) < 0.05
                    ? string.Empty
                    : "volume=" + level.GainDb.Value.ToString("0.#", CultureInfo.InvariantCulture) + "dB";
            }
            var parts = new List<string>(2);
            if (settings.EnableFillerLoudnessNormalization)
            {
                parts.Add(BuildLoudnormFilter(settings.FillerTargetLufs));
            }
            var vol = BuildVolumeFilter(settings.FillerVolumeDb);
            if (!string.IsNullOrEmpty(vol))
            {
                parts.Add(vol);
            }
            return parts.Count == 0 ? string.Empty : string.Join(",", parts);
        }

        /// <summary>
        /// Builds the -af filter string for the overnight Filler converter when it is already re-encoding audio.
        /// Returns empty when <see cref="FillerLoudnessSettings.FillerConvertNormalizeAudio"/> is false.
        /// </summary>
        public static string BuildFillerConvertAudioFilter(FillerLoudnessSettings settings)
        {
            if (settings == null || !settings.FillerConvertNormalizeAudio)
            {
                return string.Empty;
            }
            return BuildLoudnormFilter(settings.FillerTargetLufs);
        }
    }
}
