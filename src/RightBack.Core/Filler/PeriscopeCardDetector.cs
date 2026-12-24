using System;
using System.Globalization;
using RightBack.Core.Encoding;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// Recognizes the still Periscope Film title cards (one opening card, one ending card) in small gray frames of a clip.
    /// Each card is stored only as 256-bit dHash and aHash fingerprints of the logo and text lines, so brightness, tint,
    /// film grain and the burned-in time code do not matter. Black side bars are removed first, and small differences in
    /// size and position are allowed. No title-card picture is kept in the assembly.
    /// </summary>
    public static class PeriscopeCardDetector
    {
        /// <summary>Emby tag of a flagged clip. The clip stays in rotation.</summary>
        public const string Tag = "PeriscopeFilmCard";

        /// <summary>Change when the detection changes, so every clip is looked at again.</summary>
        public const string Rules = "card-2";

        /// <summary>How much of the start and of the end of a clip is looked at.</summary>
        public const int WindowSeconds = 20;

        public const int FramesPerSecond = 2;

        public const int FrameWidth = 320;
        public const int FrameHeight = 240;

        /// <summary>Fingerprint bits in each dHash and aHash.</summary>
        public const int HashBits = 256;

        /// <summary>Largest dHash Hamming distance that still counts as the card.</summary>
        public const int MaxDHashDistance = 72;

        /// <summary>Largest aHash Hamming distance that still counts as the card.</summary>
        public const int MaxAHashDistance = 40;

        /// <summary>Score from which a frame counts as the card. Equals 1 - <see cref="MaxDHashDistance"/> / <see cref="HashBits"/>.</summary>
        public const double MatchScore = 1.0 - MaxDHashDistance / (double)HashBits;

        /// <summary>The card is a still image, so it must be there in at least this many frames in a row.</summary>
        public const int MinFrames = 2;

        /// <summary>256-bit dHash of the opening-card logo and text, computed from the original 160x120 pixels.</summary>
        public const string OpenDHash = "6deea1729bf25aa2993269f26462b4e67596bedb9324ab34edb62916b733be62";

        /// <summary>256-bit aHash of the opening-card logo and text, computed from the original 160x120 pixels.</summary>
        public const string OpenAHash = "ffffffef0000004000404004fdadfffdffffffff84c18001fffffffff0afffff";

        /// <summary>256-bit dHash of the ending-card logo and text, computed from the original 160x120 pixels.</summary>
        public const string EndDHash = "f48ff4aaa5525ab251226c72f4a6d78bee9176b3bf8e58a9f5d9d5baa99bba53";

        /// <summary>256-bit aHash of the ending-card logo and text, computed from the original 160x120 pixels.</summary>
        public const string EndAHash = "fffffdff0080000000004084fffdffffe007fb47f81fdb7fc007fffffffffdaf";

        private const int W = 160;
        private const int H = 120;
        private const int HashWidth = 16;
        private const int HashHeight = 16;

        // Logo and text lines only. The time code below them is different in every film.
        private static readonly Card[] Cards =
        {
            new Card(OpenDHash, OpenAHash, 20, 40, 118, 46),
            new Card(EndDHash, EndAHash, 14, 14, 131, 82)
        };

        private sealed class Card
        {
            public readonly ulong[] DHash;
            public readonly ulong[] AHash;
            public readonly int Left;
            public readonly int Top;
            public readonly int Width;
            public readonly int Height;

            public Card(string dHash, string aHash, int left, int top, int width, int height)
            {
                DHash = ParseHash(dHash);
                AHash = ParseHash(aHash);
                Left = left;
                Top = top;
                Width = width;
                Height = height;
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

        /// <summary>Best fingerprint match of one gray frame with either card, 0 to 1.</summary>
        public static double Score(byte[] gray, int offset, int width, int height)
        {
            var picture = Normalize(gray, offset, width, height);
            if (picture == null)
            {
                return 0;
            }
            double best = 0;
            foreach (var card in Cards)
            {
                best = Math.Max(best, ScoreCard(card, picture));
            }
            return best;
        }

        /// <summary>Hamming distance of two 256-bit fingerprints written as 64 hex characters.</summary>
        public static int HammingDistance(string left, string right)
        {
            return Distance(ParseHash(left), ParseHash(right));
        }

        private static double ScoreCard(Card card, byte[] picture)
        {
            int bestD = HashBits;
            int matchD = HashBits;
            bool matched = false;
            foreach (var stretch in new[] { 1.0, 1.15, 4.0 / 3.0 })
            {
                // 4/3: a 4:3 film that was cut to fill a 16:9 picture. 1.15: cut halfway, with narrow side bars left.
                foreach (var scale in new[] { 0.92, 1.0, 1.08 })
                {
                    double sx = scale, sy = scale * stretch;
                    int topD = HashBits, topA = HashBits, bx = 0, by = 0;
                    for (int dy = -8; dy <= 8; dy += 2)
                    {
                        for (int dx = -8; dx <= 8; dx += 2)
                        {
                            Consider(card, picture, sx, sy, dx, dy, ref bestD, ref matchD, ref matched, ref topD, ref topA, ref bx, ref by);
                        }
                    }
                    if (topD > MaxDHashDistance + 16)
                    {
                        continue;
                    }
                    int rx = bx, ry = by;
                    for (int dy = ry - 1; dy <= ry + 1; dy++)
                    {
                        for (int dx = rx - 1; dx <= rx + 1; dx++)
                        {
                            Consider(card, picture, sx, sy, dx, dy, ref bestD, ref matchD, ref matched, ref topD, ref topA, ref bx, ref by);
                        }
                    }
                }
            }
            if (matched)
            {
                return 1.0 - matchD / (double)HashBits;
            }
            if (bestD == HashBits)
            {
                return 0;
            }
            // aHash must agree at the same pose; otherwise a structured look-alike can share brightness only.
            return Math.Min(1.0 - bestD / (double)HashBits, MatchScore - 0.01);
        }

        private static void Consider(Card card, byte[] picture, double sx, double sy, int dx, int dy,
            ref int bestD, ref int matchD, ref bool matched, ref int topD, ref int topA, ref int bx, ref int by)
        {
            int d, a;
            if (!TryDistance(card, picture, sx, sy, dx, dy, out d, out a))
            {
                return;
            }
            if (d < topD || (d == topD && a < topA))
            {
                topD = d;
                topA = a;
                bx = dx;
                by = dy;
            }
            if (d < bestD)
            {
                bestD = d;
            }
            if (d <= MaxDHashDistance && a <= MaxAHashDistance && d < matchD)
            {
                matched = true;
                matchD = d;
            }
        }

        private static bool TryDistance(Card card, byte[] picture, double sx, double sy, int dx, int dy, out int dHashDistance, out int aHashDistance)
        {
            dHashDistance = HashBits;
            aHashDistance = HashBits;
            var patch = Extract(card, picture, sx, sy, dx, dy);
            if (patch == null)
            {
                return false;
            }
            dHashDistance = Distance(card.DHash, DHash(patch, card.Width, card.Height));
            aHashDistance = Distance(card.AHash, AHash(patch, card.Width, card.Height));
            return true;
        }

        private static byte[] Extract(Card card, byte[] picture, double sx, double sy, int dx, int dy)
        {
            var patch = new byte[card.Width * card.Height];
            double sum = 0, squares = 0;
            for (int i = 0; i < patch.Length; i++)
            {
                int cx = card.Left + i % card.Width;
                int cy = card.Top + i / card.Width;
                int x = (int)(W / 2.0 + (cx - W / 2.0) * sx + dx + 0.5);
                int y = (int)(H / 2.0 + (cy - H / 2.0) * sy + dy + 0.5);
                byte v = x >= 0 && y >= 0 && x < W && y < H ? picture[y * W + x] : (byte)0;
                patch[i] = v;
                sum += v;
                squares += v * v;
            }
            double spread = squares - sum * sum / patch.Length;
            // A flat area has no picture to compare.
            return spread < 25.0 * patch.Length ? null : patch;
        }

        private static ulong[] DHash(byte[] patch, int width, int height)
        {
            var pix = Box(patch, width, height, HashWidth + 1, HashHeight);
            var bits = new bool[HashBits];
            for (int y = 0; y < HashHeight; y++)
            {
                for (int x = 0; x < HashWidth; x++)
                {
                    bits[y * HashWidth + x] = pix[y * (HashWidth + 1) + x] > pix[y * (HashWidth + 1) + x + 1];
                }
            }
            return Pack(bits);
        }

        private static ulong[] AHash(byte[] patch, int width, int height)
        {
            var pix = Box(patch, width, height, HashWidth, HashHeight);
            double mean = 0;
            for (int i = 0; i < pix.Length; i++)
            {
                mean += pix[i];
            }
            mean /= pix.Length;
            var bits = new bool[HashBits];
            for (int i = 0; i < pix.Length; i++)
            {
                bits[i] = pix[i] >= mean;
            }
            return Pack(bits);
        }

        private static double[] Box(byte[] patch, int width, int height, int ow, int oh)
        {
            var pix = new double[ow * oh];
            for (int y = 0; y < oh; y++)
            {
                int y0 = y * height / oh, y1 = Math.Max(y0 + 1, (y + 1) * height / oh);
                for (int x = 0; x < ow; x++)
                {
                    int x0 = x * width / ow, x1 = Math.Max(x0 + 1, (x + 1) * width / ow);
                    int sum = 0;
                    for (int yy = y0; yy < y1; yy++)
                    {
                        for (int xx = x0; xx < x1; xx++)
                        {
                            sum += patch[yy * width + xx];
                        }
                    }
                    pix[y * ow + x] = sum / (double)((y1 - y0) * (x1 - x0));
                }
            }
            return pix;
        }

        /// <summary>The picture without black bars, at the size of the card fingerprints. Null when the frame is black.</summary>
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

        private static ulong[] ParseHash(string hex)
        {
            if (hex == null || hex.Length != HashBits / 4)
            {
                throw new ArgumentException("Fingerprint must be 64 hex characters.", "hex");
            }
            var words = new ulong[HashBits / 64];
            for (int i = 0; i < words.Length; i++)
            {
                words[i] = Convert.ToUInt64(hex.Substring(i * 16, 16), 16);
            }
            return words;
        }

        private static ulong[] Pack(bool[] bits)
        {
            var words = new ulong[HashBits / 64];
            for (int i = 0; i < bits.Length; i++)
            {
                if (bits[i])
                {
                    words[i / 64] |= 1UL << (63 - (i % 64));
                }
            }
            return words;
        }

        private static int Distance(ulong[] left, ulong[] right)
        {
            int n = 0;
            for (int i = 0; i < left.Length; i++)
            {
                n += PopCount(left[i] ^ right[i]);
            }
            return n;
        }

        private static int PopCount(ulong value)
        {
            int n = 0;
            while (value != 0)
            {
                value &= value - 1;
                n++;
            }
            return n;
        }
    }
}
