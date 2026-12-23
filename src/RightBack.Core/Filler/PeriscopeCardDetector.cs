using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RightBack.Core.Encoding;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// Recognizes the still Periscope Film title cards (one opening card, one ending card) in small gray frames of a clip.
    /// The logo and text lines are compared by normalized correlation, so brightness, tint, film grain and the burned-in
    /// time code do not matter. Black side bars are removed first, and small differences in size and position are allowed.
    /// </summary>
    public static class PeriscopeCardDetector
    {
        /// <summary>Emby tag of a flagged clip. The clip stays in rotation.</summary>
        public const string Tag = "PeriscopeFilmCard";

        /// <summary>Change when the detection changes, so every clip is looked at again.</summary>
        public const string Rules = "card-1";

        /// <summary>How much of the start and of the end of a clip is looked at.</summary>
        public const int WindowSeconds = 20;

        public const int FramesPerSecond = 2;

        public const int FrameWidth = 320;
        public const int FrameHeight = 240;

        /// <summary>Correlation from which a frame counts as the card.</summary>
        public const double MatchScore = 0.7;

        /// <summary>The card is a still image, so it must be there in at least this many frames in a row.</summary>
        public const int MinFrames = 2;

        /// <summary>The search for the position compares every fifth pixel only.</summary>
        private const int CoarseStep = 5;

        private const int W = 160;
        private const int H = 120;

        private static readonly Lazy<Card[]> Cards = new Lazy<Card[]>(() => new[]
        {
            // Logo and text lines only. The time code below them is different in every film.
            new Card(Load("periscope-open.pgm"), 20, 40, 118, 46),
            new Card(Load("periscope-end.pgm"), 14, 14, 131, 82)
        });

        private sealed class Card
        {
            public readonly int[] X;
            public readonly int[] Y;
            public readonly double[] Value;

            public Card(byte[] image, int left, int top, int width, int height)
            {
                X = new int[width * height];
                Y = new int[width * height];
                Value = new double[width * height];
                double mean = 0;
                for (int i = 0; i < Value.Length; i++)
                {
                    X[i] = left + i % width;
                    Y[i] = top + i / width;
                    Value[i] = image[Y[i] * W + X[i]];
                    mean += Value[i] / Value.Length;
                }
                double sum = 0;
                for (int i = 0; i < Value.Length; i++)
                {
                    Value[i] -= mean;
                    sum += Value[i] * Value[i];
                }
                double norm = Math.Sqrt(sum);
                for (int i = 0; i < Value.Length; i++)
                {
                    Value[i] /= norm;
                }
            }
        }

        /// <summary>ffmpeg arguments that write the first (or last) seconds of a clip as raw gray frames. The clip is only read.</summary>
        public static string BuildArguments(string mediaPath, bool fromEnd, string outputPath)
        {
            var ci = CultureInfo.InvariantCulture;
            return "-hide_banner -nostdin -nostats -loglevel error -threads 1"
                + (fromEnd ? " -sseof -" + WindowSeconds.ToString(ci) : string.Empty)
                + " -t " + WindowSeconds.ToString(ci)
                + " -i " + FillerFormatAuditor.Quote(mediaPath)
                + " -map 0:v:0 -an -sn -dn -vf \"fps=" + FramesPerSecond.ToString(ci) + ",scale=" + FrameWidth.ToString(ci) + ":" + FrameHeight.ToString(ci)
                + ":flags=area,format=gray\" -f rawvideo -y " + FillerFormatAuditor.Quote(outputPath);
        }

        /// <summary>True when enough consecutive raw frames, as written by <see cref="BuildArguments"/>, show a card.</summary>
        public static bool ContainsCard(byte[] frames)
        {
            int size = FrameWidth * FrameHeight, run = 0;
            for (int at = 0; at + size <= frames.Length; at += size)
            {
                run = Score(frames, at, FrameWidth, FrameHeight) >= MatchScore ? run + 1 : 0;
                if (run >= MinFrames)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Best correlation of one gray frame with either card, -1 to 1.</summary>
        public static double Score(byte[] gray, int offset, int width, int height)
        {
            var picture = Normalize(gray, offset, width, height);
            if (picture == null)
            {
                return 0;
            }
            double best = 0;
            foreach (var card in Cards.Value)
            {
                foreach (var stretch in new[] { 1.0, 1.15, 4.0 / 3.0 })
                {
                    // 4/3: a 4:3 film that was cut to fill a 16:9 picture. 1.15: cut halfway, with narrow side bars left.
                    foreach (var scale in new[] { 0.92, 1.0, 1.08 })
                    {
                        double sx = scale, sy = scale * stretch, top = 0;
                        int bx = 0, by = 0;
                        for (int dy = -8; dy <= 8; dy += 2)
                        {
                            for (int dx = -8; dx <= 8; dx += 2)
                            {
                                var s = Correlate(card, picture, sx, sy, dx, dy, CoarseStep);
                                if (s > top)
                                {
                                    top = s;
                                    bx = dx;
                                    by = dy;
                                }
                            }
                        }
                        if (top < 0.35)
                        {
                            continue;
                        }
                        for (int dy = by - 1; dy <= by + 1; dy++)
                        {
                            for (int dx = bx - 1; dx <= bx + 1; dx++)
                            {
                                best = Math.Max(best, Correlate(card, picture, sx, sy, dx, dy, 1));
                            }
                        }
                    }
                }
            }
            return best;
        }

        private static double Correlate(Card card, byte[] picture, double sx, double sy, int dx, int dy, int step)
        {
            double sum = 0, squares = 0, dot = 0;
            int n = (card.Value.Length + step - 1) / step;
            for (int i = 0; i < card.Value.Length; i += step)
            {
                int x = (int)(W / 2.0 + (card.X[i] - W / 2.0) * sx + dx + 0.5);
                int y = (int)(H / 2.0 + (card.Y[i] - H / 2.0) * sy + dy + 0.5);
                double v = x >= 0 && y >= 0 && x < W && y < H ? picture[y * W + x] : 0;
                sum += v;
                squares += v * v;
                dot += v * card.Value[i];
            }
            double spread = squares - sum * sum / n;
            // A flat area has no picture to compare.
            return spread < 25.0 * n ? 0 : dot * Math.Sqrt(step) / Math.Sqrt(spread);
        }

        /// <summary>The picture without black bars, at the size of the card images. Null when the frame is black.</summary>
        private static byte[] Normalize(byte[] gray, int offset, int width, int height)
        {
            const double dark = 28;
            int left = 0, right = width - 1, top = 0, bottom = height - 1;
            Func<int, double> column = x =>
            {
                double s = 0;
                for (int y = 0; y < height; y++) s += gray[offset + y * width + x];
                return s / height;
            };
            Func<int, double> row = y =>
            {
                double s = 0;
                for (int x = 0; x < width; x++) s += gray[offset + y * width + x];
                return s / width;
            };
            while (left < right && column(left) < dark) left++;
            while (right > left && column(right) < dark) right--;
            while (top < bottom && row(top) < dark) top++;
            while (bottom > top && row(bottom) < dark) bottom--;
            int pw = right - left + 1, ph = bottom - top + 1;
            if (pw < width / 3 || ph < height / 3)
            {
                return null;
            }
            var result = new byte[W * H];
            for (int y = 0; y < H; y++)
            {
                int y0 = top + y * ph / H, y1 = Math.Max(y0 + 1, top + (y + 1) * ph / H);
                for (int x = 0; x < W; x++)
                {
                    int x0 = left + x * pw / W, x1 = Math.Max(x0 + 1, left + (x + 1) * pw / W), sum = 0;
                    for (int yy = y0; yy < y1; yy++)
                    {
                        for (int xx = x0; xx < x1; xx++)
                        {
                            sum += gray[offset + yy * width + xx];
                        }
                    }
                    result[y * W + x] = (byte)(sum / ((y1 - y0) * (x1 - x0)));
                }
            }
            return result;
        }

        private static byte[] Load(string name)
        {
            using (var stream = typeof(PeriscopeCardDetector).Assembly.GetManifestResourceStream("RightBack.Core.Cards." + name))
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                var file = copy.ToArray();
                var image = new byte[W * H];
                // Binary PGM: the pixels are the last W * H bytes.
                Array.Copy(file, file.Length - image.Length, image, 0, image.Length);
                return image;
            }
        }
    }
}
