using System;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>Picture shape of one video file, from its metadata. Null values are unknown.</summary>
    public sealed class PictureFormat
    {
        /// <summary>Display aspect ratio label: "4:3", "16:9", or "2.40:1" style for anything else.</summary>
        public string AspectRatio { get; set; }

        /// <summary>Display width divided by height, for example 1.333 or 1.778.</summary>
        public double? AspectRatioValue { get; set; }

        /// <summary>True when the video is stored as interlaced fields.</summary>
        public bool? IsInterlaced { get; set; }

        /// <summary>True from 1280 pixels wide or 720 lines high. Null when the frame size is unknown.</summary>
        public bool? IsHd { get; set; }

        private const double FourByThree = 4.0 / 3.0;
        private const double SixteenByNine = 16.0 / 9.0;
        private const double SnapTolerance = 0.045;

        /// <summary>
        /// Works out the display shape. The container's own display aspect ratio wins, because SD video has non-square pixels
        /// (a 720x480 DVD frame can be 4:3 or 16:9). Without one, the frame size decides, and standard SD frames count as 4:3.
        /// Returns null when nothing is known.
        /// </summary>
        public static PictureFormat Resolve(string aspectRatio, int? width, int? height, bool? isInterlaced)
        {
            var ratio = ParseRatio(aspectRatio) ?? RatioFromFrame(width, height);
            if (ratio == null && isInterlaced == null)
            {
                return null;
            }
            var format = new PictureFormat { IsInterlaced = isInterlaced };
            if (width > 0 && height > 0)
            {
                format.IsHd = width >= 1280 || height >= 720;
            }
            if (ratio != null)
            {
                double r = ratio.Value;
                if (Math.Abs(r - FourByThree) <= SnapTolerance)
                {
                    format.AspectRatio = "4:3";
                    r = FourByThree;
                }
                else if (Math.Abs(r - SixteenByNine) <= SnapTolerance)
                {
                    format.AspectRatio = "16:9";
                    r = SixteenByNine;
                }
                else
                {
                    format.AspectRatio = r.ToString("0.00", CultureInfo.InvariantCulture) + ":1";
                }
                format.AspectRatioValue = Math.Round(r, 3);
            }
            return format;
        }

        private static double? ParseRatio(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }
            var parts = text.Trim().Split(':', '/');
            double w;
            double h = 1;
            if (parts.Length > 2
                || !double.TryParse(parts[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out w)
                || (parts.Length == 2 && !double.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out h)))
            {
                return null;
            }
            return Plausible(w, h);
        }

        private static double? RatioFromFrame(int? width, int? height)
        {
            if (!width.HasValue || !height.HasValue || width.Value <= 0 || height.Value <= 0)
            {
                return null;
            }
            bool sdWidth = width.Value == 720 || width.Value == 704 || width.Value == 544 || width.Value == 528 || width.Value == 480 || width.Value == 352;
            bool sdHeight = height.Value == 480 || height.Value == 486 || height.Value == 576;
            return sdWidth && sdHeight ? FourByThree : Plausible(width.Value, height.Value);
        }

        private static double? Plausible(double w, double h)
        {
            if (w <= 0 || h <= 0)
            {
                return null;
            }
            double r = w / h;
            return r >= 0.2 && r <= 5 ? r : (double?)null;
        }
    }
}
