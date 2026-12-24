using System;
using System.Globalization;
using System.Text.RegularExpressions;
using RightBack.Core.Encoding;

namespace RightBack.Core.Filler
{
    /// <summary>ffmpeg volumedetect helpers for staging silence checks. Uses SilenceNoiseDb, default -50.</summary>
    public static class FillerStagingSilence
    {
        private static readonly Regex MeanVolume = new Regex(
            @"mean_volume:\s*(?<v>[-+0-9.]+)\s*dB",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string BuildArguments(string mediaPath)
        {
            return "-hide_banner -nostdin -nostats -i " + FillerFormatAuditor.Quote(mediaPath)
                + " -vn -sn -dn -af volumedetect -f null -";
        }

        /// <summary>Reads mean_volume from ffmpeg stderr. Null when the line is missing.</summary>
        public static double? ParseMeanVolumeDb(string ffmpegStderr)
        {
            var m = MeanVolume.Match(ffmpegStderr ?? string.Empty);
            if (!m.Success)
            {
                return null;
            }
            double v;
            if (!double.TryParse(m.Groups["v"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                || double.IsNaN(v) || double.IsInfinity(v))
            {
                return null;
            }
            return v;
        }

        public static bool IsSilent(bool hasAudio, double? meanVolumeDb, double silenceNoiseDb)
        {
            if (!hasAudio)
            {
                return true;
            }
            if (!meanVolumeDb.HasValue)
            {
                return false;
            }
            return meanVolumeDb.Value <= silenceNoiseDb;
        }
    }
}
