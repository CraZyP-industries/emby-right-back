using System;
using RightBack.Core.Models;

namespace RightBack.Core.Encoding
{
    /// <summary>
    /// Picks square-pixel output dimensions that fit inside the target box and never exceed the
    /// source display size (min(target, source)), keeping the display aspect ratio and even
    /// dimensions for ffmpeg. Anamorphic sources (SAR != 1:1, e.g. 720x480 DVD) are measured by
    /// their display width, so the output is meant to be encoded with square pixels (setsar=1).
    /// </summary>
    public static class NoUpscaleCalculator
    {
        public static ScaledDimensions Calculate(VideoDimensions source, EncodingProfile profile)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }
            return Calculate(source, profile.MaxWidth, profile.MaxHeight);
        }

        public static ScaledDimensions Calculate(VideoDimensions source, int maxWidth, int maxHeight)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }
            if (source.Width <= 0 || source.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(source), "Source dimensions must be positive.");
            }
            if (maxWidth <= 0 || maxHeight <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxWidth), "Target dimensions must be positive.");
            }

            double displayWidth = source.DisplayWidth;
            double displayHeight = source.Height;

            double scale = Math.Min(1.0, Math.Min(maxWidth / displayWidth, maxHeight / displayHeight));

            double outW = displayWidth * scale;
            double outH = displayHeight * scale;

            int w = EvenFloor(outW);
            int h = EvenFloor(outH);

            // Keep even sizes inside the target box too.
            int boxW = EvenFloor(maxWidth);
            int boxH = EvenFloor(maxHeight);
            if (w > boxW || h > boxH)
            {
                double fix = Math.Min(boxW / (double)w, boxH / (double)h);
                w = EvenFloor(w * fix);
                h = EvenFloor(h * fix);
            }

            bool scaled = scale < 1.0 - 1e-9 || source.IsAnamorphic || w != source.Width || h != source.Height;
            return new ScaledDimensions(w, h, scaled);
        }

        private static int EvenFloor(double value)
        {
            int v = (int)Math.Floor(value + 1e-6);
            if (v % 2 != 0)
            {
                v--;
            }
            return Math.Max(2, v);
        }
    }
}
