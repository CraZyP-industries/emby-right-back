using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RightBack.Core.Encoding
{
    /// <summary>One decoded video frame, 3 bytes per pixel (RGB).</summary>
    public sealed class RgbFrame
    {
        public RgbFrame(byte[] pixels, int width, int height)
        {
            if (pixels == null) throw new ArgumentNullException(nameof(pixels));
            if (width <= 0 || height <= 0 || pixels.Length < (long)width * height * 3)
            {
                throw new ArgumentException("The frame is smaller than " + width + "x" + height + ".");
            }
            Pixels = pixels;
            Width = width;
            Height = height;
        }

        public byte[] Pixels { get; }

        public int Width { get; }

        public int Height { get; }
    }

    /// <summary>Part of a frame that holds the real picture, as fractions of the frame.</summary>
    public struct PictureRect
    {
        public PictureRect(double left, double top, double right, double bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public double Left { get; set; }

        public double Top { get; set; }

        public double Right { get; set; }

        public double Bottom { get; set; }

        public static PictureRect Full => new PictureRect(0, 0, 1, 1);

        public double Width => Right - Left;

        public double Height => Bottom - Top;

        public bool IsFull => Left <= 0 && Top <= 0 && Right >= 1 && Bottom >= 1;

        public bool IsClose(PictureRect o, double tolerance)
        {
            return Math.Abs(Left - o.Left) <= tolerance && Math.Abs(Top - o.Top) <= tolerance
                && Math.Abs(Right - o.Right) <= tolerance && Math.Abs(Bottom - o.Bottom) <= tolerance;
        }

        public PictureRect Union(PictureRect o)
        {
            return new PictureRect(Math.Min(Left, o.Left), Math.Min(Top, o.Top), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));
        }

        /// <summary>
        /// Whole pixels inside the picture, with even position and size as 4:2:0 video needs. Leaves out the few rows or
        /// columns next to each bar, where compression blends the bar into the picture.
        /// </summary>
        public CropArea ToPixels(int width, int height)
        {
            int x, y, w, h;
            Span(Left, Right, width, out x, out w);
            Span(Top, Bottom, height, out y, out h);
            return new CropArea { X = x, Y = y, Width = w, Height = h };
        }

        private static void Span(double low, double high, int size, out int start, out int length)
        {
            int guard = Math.Max(2, size / 270);
            start = low > 0 ? (int)Math.Ceiling(low * size) + guard : 0;
            start += start % 2;
            int end = high < 1 ? (int)Math.Floor(high * size) - guard : size;
            length = (end - start) / 2 * 2;
        }
    }

    public sealed class CropArea
    {
        public int X { get; set; }

        public int Y { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        public string ToFilter() => string.Format(CultureInfo.InvariantCulture, "crop={0}:{1}:{2}:{3}", Width, Height, X, Y);
    }

    public sealed class BakedBars
    {
        public PictureRect Picture { get; set; }

        /// <summary>Brightness of the bars, 0-255. Encoded black is near 0; the gray bars of tape transfers are well above it.</summary>
        public int Luma { get; set; }
    }

    /// <summary>
    /// Finds letterbox and pillarbox bars, black or gray, in single frames. Uses the same rules as BakedBarDetector in the
    /// RightBack TV app (rightback-tv PR #8), so the plugin and the player agree on what a bar is: both opposite edges carry
    /// a strip that is flat, neutral, dark and about equally bright, and that ends in a straight line across the picture.
    /// </summary>
    public static class BakedBarDetector
    {
        /// <summary>Smallest bar the app reacts to, as a fraction of the frame.</summary>
        public const double DefaultMinBar = 0.025;

        public const double PositionTolerance = 0.01;

        private const int MaxLuma = 72;
        private const int MaxChroma = 28;
        private const int Flatness = 18;
        private const int LevelDrift = 10;
        private const double MaxBothBars = 0.5;
        private const double MaxImbalance = 0.06;
        private const int MaxLevelDifference = 24;
        private const int EdgeContrast = 14;
        private const double EdgeShare = 0.45;

        /// <summary>Bars visible in this frame alone, or null when there are none or the frame cannot tell.</summary>
        public static BakedBars Measure(RgbFrame frame, double minBar = DefaultMinBar)
        {
            if (frame.Width < 160 || frame.Height < 120)
            {
                return null;
            }
            var picture = PictureRect.Full;
            int luma = 0;
            // Twice, because the top and bottom bars of a picture boxed on all sides are only flat between its side bars.
            for (int pass = 0; pass < 2; pass++)
            {
                double low, high;
                int level;
                if (picture.Top <= 0 && picture.Bottom >= 1 && TryPair(new Strips(frame, true, picture.Left, picture.Right), minBar, out low, out high, out level))
                {
                    picture.Top = low;
                    picture.Bottom = high;
                    luma = Math.Max(luma, level);
                }
                if (picture.Left <= 0 && picture.Right >= 1 && TryPair(new Strips(frame, false, picture.Top, picture.Bottom), minBar, out low, out high, out level))
                {
                    picture.Left = low;
                    picture.Right = high;
                    luma = Math.Max(luma, level);
                }
            }
            return picture.IsFull ? null : new BakedBars { Picture = picture, Luma = luma };
        }

        /// <summary>True while everything outside <paramref name="picture"/> still looks like a bar. Also true for a black frame.</summary>
        public static bool BarsAreIntact(PictureRect picture, RgbFrame frame)
        {
            return Intact(new Strips(frame, true, picture.Left, picture.Right), picture.Top, 1 - picture.Bottom)
                && Intact(new Strips(frame, false, picture.Top, picture.Bottom), picture.Left, 1 - picture.Right);
        }

        /// <summary>Coarse brightness thumbnail, to tell a moving picture from a still one.</summary>
        public static int[] Look(PictureRect picture, RgbFrame frame)
        {
            var look = new int[96];
            int i = 0;
            for (int row = 0; row < 8; row++)
            {
                int y = (int)((picture.Top + picture.Height * (row + 0.5) / 8) * frame.Height);
                for (int column = 0; column < 12; column++)
                {
                    int x = (int)((picture.Left + picture.Width * (column + 0.5) / 12) * frame.Width);
                    look[i++] = new Spot(frame, x, y, true).Luma;
                }
            }
            return look;
        }

        public static bool LooksDifferent(int[] a, int[] b) => a.Where((v, i) => Math.Abs(v - b[i]) > 14).Any();

        private static bool TryPair(Strips strips, double minBar, out double low, out double high, out int luma)
        {
            low = 0;
            high = 1;
            luma = 0;
            int firstDepth, firstLuma, lastDepth, lastLuma;
            if (!strips.TryBar(false, out firstDepth, out firstLuma) || !strips.TryBar(true, out lastDepth, out lastLuma))
            {
                return false;
            }
            double first = (double)firstDepth / strips.Count, last = (double)lastDepth / strips.Count;
            if (first < minBar || last < minBar || first + last > MaxBothBars || Math.Abs(first - last) > MaxImbalance
                || Math.Abs(firstLuma - lastLuma) > MaxLevelDifference
                || !strips.HasStraightEdge(firstDepth, firstLuma, false) || !strips.HasStraightEdge(lastDepth, lastLuma, true))
            {
                return false;
            }
            low = first;
            high = 1 - last;
            luma = Math.Max(firstLuma, lastLuma);
            return true;
        }

        private static bool Intact(Strips strips, double low, double high)
        {
            return EndIntact(strips, low, false) && EndIntact(strips, high, true);
        }

        private static bool EndIntact(Strips strips, double expected, bool fromEnd)
        {
            int depth, luma;
            return expected <= 0
                || (strips.TryBar(fromEnd, out depth, out luma) && (double)depth / strips.Count >= expected - PositionTolerance);
        }

        /// <summary>Average of four neighboring pixels, which evens out film grain and tape noise.</summary>
        private struct Spot
        {
            public readonly int Luma;
            public readonly int Chroma;

            public Spot(RgbFrame frame, int x, int y, bool alongRow)
            {
                int stride = frame.Width * 3;
                int step = alongRow ? 3 : stride;
                x = Math.Min(Math.Max(x, 0), frame.Width - (alongRow ? 4 : 1));
                y = Math.Min(Math.Max(y, 0), frame.Height - (alongRow ? 1 : 4));
                int at = y * stride + x * 3;
                int r = 0, g = 0, b = 0;
                for (int i = 0; i < 4; i++, at += step)
                {
                    r += frame.Pixels[at];
                    g += frame.Pixels[at + 1];
                    b += frame.Pixels[at + 2];
                }
                Luma = (77 * r + 150 * g + 29 * b) >> 10;
                Chroma = (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 4;
            }
        }

        /// <summary>The frame cut into rows or columns, each read at 64 spots.</summary>
        private sealed class Strips
        {
            private const int Spots = 64;

            /// <summary>Specks and tape dropouts; a subtitle or logo covers more.</summary>
            private const int AllowedSpecks = 3;

            /// <summary>Tape head-switching noise and stray caption lines sit at the very edge of the frame.</summary>
            private const double NoisyEdge = 0.03;

            private const double LongestGlitch = 0.01;

            private readonly RgbFrame _frame;
            private readonly bool _rows;
            private readonly double _from;
            private readonly double _to;
            private readonly int _step;

            public Strips(RgbFrame frame, bool rows, double from, double to)
            {
                _frame = frame;
                _rows = rows;
                _from = from;
                _to = to;
                int size = rows ? frame.Height : frame.Width;
                _step = Math.Max(1, size / 540);
                Count = size / _step;
            }

            public int Count { get; }

            private Spot[] Read(int index)
            {
                const double Inset = 0.01;
                int line = index * _step;
                double size = _rows ? _frame.Width : _frame.Height;
                double start = _from + Inset, length = _to - _from - 2 * Inset;
                var spots = new Spot[Spots];
                for (int i = 0; i < Spots; i++)
                {
                    int position = (int)((start + length * (i + 0.5) / Spots) * size);
                    spots[i] = _rows ? new Spot(_frame, position, line, true) : new Spot(_frame, line, position, false);
                }
                return spots;
            }

            private int At(int depth, bool fromEnd) => fromEnd ? Count - 1 - depth : depth;

            /// <summary>Brightness of a line that is flat, neutral and dark; null for any other line.</summary>
            private int? FlatLevel(int index)
            {
                var line = Read(index);
                int level = line.Select(s => s.Luma).OrderBy(v => v).ElementAt(Spots / 2);
                if (level > MaxLuma)
                {
                    return null;
                }
                int specks = line.Count(s => Math.Abs(s.Luma - level) > Flatness || s.Chroma > MaxChroma);
                return specks <= AllowedSpecks ? level : (int?)null;
            }

            /// <summary>The bar that starts at one end of the frame. In a dark scene it can reach far into the picture.</summary>
            public bool TryBar(bool fromEnd, out int depth, out int luma)
            {
                depth = 0;
                luma = 0;
                int edge = (int)(NoisyEdge * Count), glitch = Math.Max(1, (int)(LongestGlitch * Count));
                // The very first lines may be blank or noise, so the level comes from the lines behind them.
                var levels = new List<int>();
                for (int i = edge / 3; i <= edge; i++)
                {
                    var level = FlatLevel(At(i, fromEnd));
                    if (level.HasValue) levels.Add(level.Value);
                }
                if (levels.Count == 0)
                {
                    return false;
                }
                levels.Sort();
                luma = levels[levels.Count / 2];
                // Past the middle it is a dark scene, whatever follows.
                for (int i = 0; i <= Count / 2; i++)
                {
                    var level = FlatLevel(At(i, fromEnd));
                    if (level.HasValue && Math.Abs(level.Value - luma) <= LevelDrift)
                    {
                        depth = i + 1;
                    }
                    else if (i >= edge && i >= depth + glitch)
                    {
                        break;
                    }
                }
                return true;
            }

            /// <summary>True when the picture starts along the whole line where the bar ends, unlike the outline of a dark scene.</summary>
            public bool HasStraightEdge(int depth, int luma, bool fromEnd)
            {
                int inside = depth + Math.Max(2, Count / 80);
                if (inside >= Count)
                {
                    return false;
                }
                int different = Read(At(inside, fromEnd)).Count(s => Math.Abs(s.Luma - luma) > EdgeContrast || s.Chroma > MaxChroma);
                return different >= EdgeShare * Spots;
            }
        }
    }
}
