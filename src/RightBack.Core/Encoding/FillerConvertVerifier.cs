using System;
using System.IO;

namespace RightBack.Core.Encoding
{
    public sealed class FillerConvertVerification
    {
        public bool Ok { get; set; }

        public string Reason { get; set; }

        public static FillerConvertVerification Fail(string reason) => new FillerConvertVerification { Ok = false, Reason = reason };

        public static FillerConvertVerification Pass(string reason) => new FillerConvertVerification { Ok = true, Reason = reason };
    }

    /// <summary>
    /// Checks a newly converted temp .mp4 before it may replace the original.
    /// Pure decision logic; the caller supplies file existence/size and the temp file's probe.
    /// </summary>
    public static class FillerConvertVerifier
    {
        public const double MinDurationToleranceSeconds = 2.0;

        public const double DurationToleranceFraction = 0.05;

        public static double DurationTolerance(double originalSeconds)
        {
            return Math.Max(MinDurationToleranceSeconds, originalSeconds * DurationToleranceFraction);
        }

        public static FillerConvertVerification Verify(bool tempExists, long tempSizeBytes, MediaProbeInfo temp, MediaProbeInfo original)
        {
            if (!tempExists)
            {
                return FillerConvertVerification.Fail("Temp file does not exist.");
            }
            if (tempSizeBytes <= 0)
            {
                return FillerConvertVerification.Fail("Temp file is empty.");
            }
            if (temp == null || temp.ProbeFailed || !temp.HasStreamMetadata)
            {
                return FillerConvertVerification.Fail("Temp file could not be probed.");
            }
            if (!FillerFormatAuditor.IsMp4(temp))
            {
                return FillerConvertVerification.Fail("Temp file is not an MP4 container.");
            }
            if (!temp.HasVideo || !Eq(temp.VideoCodec, "h264"))
            {
                return FillerConvertVerification.Fail("Temp video is " + (temp.VideoCodec ?? "missing") + ", not H.264.");
            }
            if (!Eq(temp.PixelFormat, "yuv420p"))
            {
                return FillerConvertVerification.Fail("Temp pixel format is " + (temp.PixelFormat ?? "unknown") + ", not yuv420p.");
            }
            if (temp.IsInterlaced)
            {
                return FillerConvertVerification.Fail("Temp video is interlaced.");
            }
            if (temp.HasAudio && !Eq(temp.AudioCodec, "aac"))
            {
                return FillerConvertVerification.Fail("Temp audio is " + (temp.AudioCodec ?? "unknown") + ", not AAC.");
            }
            if (temp.HasFastStart == false)
            {
                return FillerConvertVerification.Fail("Temp MP4 is missing +faststart (moov after mdat).");
            }
            if (temp.DurationSeconds <= 0)
            {
                return FillerConvertVerification.Fail("Temp duration is not positive.");
            }
            if (original != null && original.DurationSeconds > 0)
            {
                double tol = DurationTolerance(original.DurationSeconds);
                if (Math.Abs(temp.DurationSeconds - original.DurationSeconds) > tol + 1e-6)
                {
                    return FillerConvertVerification.Fail("Temp duration " + temp.DurationSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                        + "s differs from original " + original.DurationSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                        + "s by more than " + tol.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "s.");
                }
            }
            if (original != null && original.Width > 0 && original.Height > 0)
            {
                if (temp.Width <= 0 || temp.Height <= 0)
                {
                    return FillerConvertVerification.Fail("Temp video size is unknown.");
                }
                if (temp.Width > original.Width || temp.Height > original.Height)
                {
                    return FillerConvertVerification.Fail("Temp resolution " + temp.Width + "x" + temp.Height
                        + " is larger than original " + original.Width + "x" + original.Height + " (upscaling is not allowed).");
                }
            }
            return FillerConvertVerification.Pass("Temp MP4 verified: H.264 yuv420p progressive, AAC or no audio, duration and size OK.");
        }

        private static bool Eq(string a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);
    }
}
