using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Original bitmap lettering for stand-by cards. No font file is required,
    /// so a host with no installed fonts still gets a readable card.
    /// </summary>
    internal static class OffAirLettering
    {
        public enum Face
        {
            Period,
            Seventies,
            Pixel,
            CondensedItalic,
            Banner,
            Rounded
        }

        public static int Measure(string text, int pixel, Face face)
        {
            if (string.IsNullOrEmpty(text) || pixel < 1)
            {
                return 0;
            }
            int width = 0;
            string shown = Normalize(text);
            for (int i = 0; i < shown.Length; i++)
            {
                width += Advance(shown[i], pixel, face);
            }
            if (face == Face.CondensedItalic && shown.Length > 0)
            {
                width += Math.Max(2, pixel);
            }
            return width;
        }

        public static int Height(int pixel, Face face)
        {
            int rows = face == Face.Pixel ? 7 : 8;
            int extra = 0;
            if (face == Face.Seventies || face == Face.Rounded)
            {
                extra = Math.Max(1, pixel / 2);
            }
            return rows * Math.Max(1, pixel) + extra;
        }

        public static int FitPixel(string text, int startPixel, int maxWidth, int minPixel, Face face)
        {
            int pixel = Math.Max(1, startPixel);
            int floor = Math.Max(1, minPixel);
            while (pixel > floor && Measure(text, pixel, face) > maxWidth)
            {
                pixel--;
            }
            return pixel;
        }

        private static int FitBox(string text, int startPixel, int maxWidth, int maxHeight, Face face, int minPixel)
        {
            int pixel = FitPixel(text, startPixel, maxWidth, minPixel, face);
            while (pixel > minPixel && Height(pixel, face) > maxHeight)
            {
                pixel--;
            }
            return pixel;
        }

        /// <summary>Draws one line, or two lines when a single line would fall below the readable size.</summary>
        public static int DrawInBox(byte[] rgba, int width, int height, string text, int boxX, int boxY, int boxW, int boxH, int maxPixel, int minPixel, Face face, uint color, uint shadow, int shadowOffset)
        {
            string shown = Normalize(text);
            if (shown.Length == 0 || boxW < 8 || boxH < 8)
            {
                return 0;
            }
            int shadowPad = Math.Max(0, shadowOffset);
            int fitW = Math.Max(4, boxW - shadowPad);
            int fitH = Math.Max(4, boxH - shadowPad);
            int pixel = FitBox(shown, maxPixel, fitW, fitH, face, 1);
            string line2 = null;
            if (pixel < minPixel)
            {
                string left;
                string right;
                if (TrySplit(shown, out left, out right))
                {
                    int half = Math.Max(4, (fitH - Math.Max(2, minPixel)) / 2);
                    int p1 = FitBox(left, maxPixel, fitW, half, face, 1);
                    int p2 = FitBox(right, maxPixel, fitW, half, face, 1);
                    int splitPixel = Math.Min(p1, p2);
                    int splitGap = Math.Max(2, splitPixel);
                    int splitBlock = Height(splitPixel, face) * 2 + splitGap;
                    if (splitPixel > pixel && splitBlock <= fitH)
                    {
                        pixel = splitPixel;
                        line2 = right;
                        shown = left;
                    }
                }
            }
            pixel = Math.Max(1, pixel);
            int lineH = Height(pixel, face);
            int gap = line2 == null ? 0 : Math.Max(2, pixel);
            int block = line2 == null ? lineH : lineH * 2 + gap;
            int top = boxY + Math.Max(0, (boxH - block) / 2);
            int center = boxX + boxW / 2;
            DrawCentered(rgba, width, height, shown, center, top, pixel, face, color, shadow, shadowOffset);
            if (line2 != null)
            {
                DrawCentered(rgba, width, height, line2, center, top + lineH + gap, pixel, face, color, shadow, shadowOffset);
            }
            return block;
        }

        public static void DrawCentered(byte[] rgba, int width, int height, string text, int centerX, int top, int pixel, Face face, uint color, uint shadow, int shadowOffset)
        {
            string shown = Normalize(text);
            int textWidth = Measure(shown, pixel, face);
            int x = centerX - textWidth / 2;
            if (shadowOffset > 0)
            {
                Draw(rgba, width, height, shown, x + shadowOffset, top + shadowOffset, pixel, face, shadow);
            }
            Draw(rgba, width, height, shown, x, top, pixel, face, color);
        }

        public static void Draw(byte[] rgba, int width, int height, string text, int x, int y, int pixel, Face face, uint color)
        {
            if (rgba == null || string.IsNullOrEmpty(text) || pixel < 1)
            {
                return;
            }
            string shown = Normalize(text);
            int cursor = x;
            for (int i = 0; i < shown.Length; i++)
            {
                DrawGlyph(rgba, width, height, shown[i], cursor, y, pixel, face, color);
                cursor += Advance(shown[i], pixel, face);
            }
        }

        private static bool TrySplit(string text, out string left, out string right)
        {
            left = text;
            right = null;
            int best = -1;
            int mid = text.Length / 2;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != ' ')
                {
                    continue;
                }
                if (best < 0 || Math.Abs(i - mid) < Math.Abs(best - mid))
                {
                    best = i;
                }
            }
            if (best <= 0 || best >= text.Length - 1)
            {
                return false;
            }
            left = text.Substring(0, best).Trim();
            right = text.Substring(best + 1).Trim();
            return left.Length > 0 && right.Length > 0;
        }

        private static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }
            char[] chars = text.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char ch = chars[i];
                if (ch >= 'a' && ch <= 'z')
                {
                    chars[i] = (char)(ch - 32);
                }
            }
            return new string(chars);
        }

        private static int Advance(char ch, int pixel, Face face)
        {
            int cols;
            if (face == Face.Pixel)
            {
                cols = ch == ' ' ? 4 : 6;
            }
            else if (face == Face.CondensedItalic)
            {
                cols = ch == ' ' ? 4 : 8;
            }
            else
            {
                cols = ch == ' ' ? 4 : 8;
            }
            return cols * pixel;
        }

        private static void DrawGlyph(byte[] rgba, int width, int height, char ch, int x, int y, int pixel, Face face, uint color)
        {
            string[] rows = Glyph(ch, face);
            if (rows == null)
            {
                return;
            }
            int shear = face == Face.CondensedItalic ? Math.Max(2, pixel) : 0;
            for (int row = 0; row < rows.Length; row++)
            {
                string line = rows[row];
                int rowShift = face == Face.CondensedItalic ? ((rows.Length - 1 - row) * shear) / Math.Max(1, rows.Length - 1) : 0;
                for (int col = 0; col < line.Length; col++)
                {
                    if (line[col] != '#')
                    {
                        continue;
                    }
                    int px = x + col * pixel + rowShift;
                    int py = y + row * pixel;
                    Stamp(rgba, width, height, px, py, pixel, face, color);
                }
            }
        }

        private static void Stamp(byte[] rgba, int width, int height, int x, int y, int pixel, Face face, uint color)
        {
            if (face == Face.Seventies || face == Face.Rounded)
            {
                // Solid stroke first, then a small round so joins stay filled.
                FillRect(rgba, width, height, x, y, pixel, pixel, color);
                int radius = Math.Max(1, pixel / 2);
                FillCircle(rgba, width, height, x + pixel / 2, y + pixel / 2, radius, color);
                return;
            }
            FillRect(rgba, width, height, x, y, pixel, pixel, color);
        }

        private static void FillRect(byte[] rgba, int width, int height, int x, int y, int w, int h, uint color)
        {
            int x2 = Math.Min(width, x + w);
            int y2 = Math.Min(height, y + h);
            int x1 = Math.Max(0, x);
            int y1 = Math.Max(0, y);
            byte r = (byte)((color >> 16) & 0xFF);
            byte g = (byte)((color >> 8) & 0xFF);
            byte b = (byte)(color & 0xFF);
            for (int py = y1; py < y2; py++)
            {
                int row = py * width * 4;
                for (int px = x1; px < x2; px++)
                {
                    int i = row + px * 4;
                    rgba[i] = r;
                    rgba[i + 1] = g;
                    rgba[i + 2] = b;
                    rgba[i + 3] = 255;
                }
            }
        }

        private static void FillCircle(byte[] rgba, int width, int height, int cx, int cy, int radius, uint color)
        {
            int r2 = radius * radius;
            byte r = (byte)((color >> 16) & 0xFF);
            byte g = (byte)((color >> 8) & 0xFF);
            byte b = (byte)(color & 0xFF);
            for (int py = cy - radius; py <= cy + radius; py++)
            {
                if (py < 0 || py >= height) continue;
                for (int px = cx - radius; px <= cx + radius; px++)
                {
                    if (px < 0 || px >= width) continue;
                    int dx = px - cx;
                    int dy = py - cy;
                    if (dx * dx + dy * dy > r2) continue;
                    int i = (py * width + px) * 4;
                    rgba[i] = r;
                    rgba[i + 1] = g;
                    rgba[i + 2] = b;
                    rgba[i + 3] = 255;
                }
            }
        }

        private static void FillRound(byte[] rgba, int width, int height, int x, int y, int w, int h, int radius, uint color)
        {
            int r = Math.Max(1, Math.Min(radius, Math.Min(w, h) / 2));
            byte cr = (byte)((color >> 16) & 0xFF);
            byte cg = (byte)((color >> 8) & 0xFF);
            byte cb = (byte)(color & 0xFF);
            for (int py = y; py < y + h; py++)
            {
                if (py < 0 || py >= height)
                {
                    continue;
                }
                for (int px = x; px < x + w; px++)
                {
                    if (px < 0 || px >= width)
                    {
                        continue;
                    }
                    int dx = 0;
                    int dy = 0;
                    if (px < x + r) dx = x + r - px;
                    else if (px >= x + w - r) dx = px - (x + w - r - 1);
                    if (py < y + r) dy = y + r - py;
                    else if (py >= y + h - r) dy = py - (y + h - r - 1);
                    if (dx > 0 && dy > 0 && dx * dx + dy * dy > r * r)
                    {
                        continue;
                    }
                    int i = (py * width + px) * 4;
                    rgba[i] = cr;
                    rgba[i + 1] = cg;
                    rgba[i + 2] = cb;
                    rgba[i + 3] = 255;
                }
            }
        }

        private static string[] Glyph(char ch, Face face)
        {
            string[] rows;
            var table = face == Face.Pixel ? PixelGlyphs : face == Face.Period ? PeriodGlyphs : BoldGlyphs;
            if (!table.TryGetValue(ch, out rows))
            {
                rows = table['?'];
            }
            return rows;
        }

        private static readonly Dictionary<char, string[]> BoldGlyphs = BuildBold();
        private static readonly Dictionary<char, string[]> PixelGlyphs = BuildPixel();
        private static readonly Dictionary<char, string[]> PeriodGlyphs = BuildPeriod();

        private static Dictionary<char, string[]> BuildBold()
        {
            var map = new Dictionary<char, string[]>();
            map[' '] = Rows(".......", ".......", ".......", ".......", ".......", ".......", ".......", ".......");
            map['?'] = Rows("..###..", ".##.##.", "....##.", "...##..", "...##..", ".......", "...##..", ".......");
            map['+'] = Rows(".......", "...#...", "...#...", ".#####.", ".#####.", "...#...", "...#...", ".......");
            map['-'] = Rows(".......", ".......", ".......", ".#####.", ".#####.", ".......", ".......", ".......");
            map['.'] = Rows(".......", ".......", ".......", ".......", ".......", "..##...", "..##...", ".......");
            map['\''] = Rows("..##...", "..##...", "...#...", ".......", ".......", ".......", ".......", ".......");
            map['&'] = Rows("..##...", ".##.##.", ".##.#..", "..##...", ".##.##.", ".##..#.", "..####.", ".......");
            map['('] = Rows("...##..", "..##...", ".##....", ".##....", ".##....", ".##....", "..##...", "...##..");
            map[')'] = Rows("..##...", "...##..", "....##.", "....##.", "....##.", "....##.", "...##..", "..##...");
            map['0'] = Rows("..###..", ".##.##.", "##...##", "##..###", "##.#.##", "###..##", ".##.##.", "..###..");
            map['1'] = Rows("...##..", "..###..", ".####..", "...##..", "...##..", "...##..", "...##..", ".######");
            map['2'] = Rows(".#####.", "##...##", ".....##", "....##.", "...##..", "..##...", ".##....", "#######");
            map['3'] = Rows(".#####.", "##...##", ".....##", "..####.", ".....##", ".....##", "##...##", ".#####.");
            map['4'] = Rows("....##.", "...###.", "..####.", ".##.##.", "##..##.", "#######", "....##.", "....##.");
            map['5'] = Rows("#######", "##.....", "##.....", "######.", ".....##", ".....##", "##...##", ".#####.");
            map['6'] = Rows("..####.", ".##....", "##.....", "######.", "##...##", "##...##", "##...##", ".#####.");
            map['7'] = Rows("#######", ".....##", "....##.", "...##..", "..##...", "..##...", "..##...", "..##...");
            map['8'] = Rows(".#####.", "##...##", "##...##", ".#####.", "##...##", "##...##", "##...##", ".#####.");
            map['9'] = Rows(".#####.", "##...##", "##...##", ".######", ".....##", "....##.", "...##..", ".####..");
            map['A'] = Rows("..###..", ".##.##.", "##...##", "##...##", "#######", "##...##", "##...##", "##...##");
            map['B'] = Rows("######.", "##...##", "##...##", "######.", "##...##", "##...##", "##...##", "######.");
            map['C'] = Rows(".#####.", "##...##", "##.....", "##.....", "##.....", "##.....", "##...##", ".#####.");
            map['D'] = Rows("######.", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "######.");
            map['E'] = Rows("#######", "##.....", "##.....", "######.", "##.....", "##.....", "##.....", "#######");
            map['F'] = Rows("#######", "##.....", "##.....", "######.", "##.....", "##.....", "##.....", "##.....");
            map['G'] = Rows(".#####.", "##...##", "##.....", "##.....", "##.####", "##...##", "##...##", ".#####.");
            map['H'] = Rows("##...##", "##...##", "##...##", "#######", "##...##", "##...##", "##...##", "##...##");
            map['I'] = Rows(".#####.", "..###..", "..###..", "..###..", "..###..", "..###..", "..###..", ".#####.");
            map['J'] = Rows("..#####", "....##.", "....##.", "....##.", "....##.", "##..##.", "##..##.", ".####..");
            map['K'] = Rows("##...##", "##..##.", "##.##..", "####...", "####...", "##.##..", "##..##.", "##...##");
            map['L'] = Rows("##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "#######");
            map['M'] = Rows("##...##", "###.###", "#######", "##.#.##", "##...##", "##...##", "##...##", "##...##");
            map['N'] = Rows("##...##", "###..##", "####.##", "##.####", "##..###", "##...##", "##...##", "##...##");
            map['O'] = Rows(".#####.", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", ".#####.");
            map['P'] = Rows("######.", "##...##", "##...##", "######.", "##.....", "##.....", "##.....", "##.....");
            map['Q'] = Rows(".#####.", "##...##", "##...##", "##...##", "##...##", "##.#.##", "##..##.", ".###.##");
            map['R'] = Rows("######.", "##...##", "##...##", "######.", "##.##..", "##..##.", "##...##", "##...##");
            map['S'] = Rows(".#####.", "##...##", "##.....", ".#####.", ".....##", ".....##", "##...##", ".#####.");
            map['T'] = Rows("#######", "..###..", "..###..", "..###..", "..###..", "..###..", "..###..", "..###..");
            map['U'] = Rows("##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", ".#####.");
            map['V'] = Rows("##...##", "##...##", "##...##", "##...##", ".##.##.", ".##.##.", "..###..", "...#...");
            map['W'] = Rows("##...##", "##...##", "##...##", "##.#.##", "##.#.##", "#######", "###.###", "##...##");
            map['X'] = Rows("##...##", "##...##", ".##.##.", "..###..", "..###..", ".##.##.", "##...##", "##...##");
            map['Y'] = Rows("##...##", "##...##", ".##.##.", "..###..", "..###..", "..###..", "..###..", "..###..");
            map['Z'] = Rows("#######", ".....##", "....##.", "...##..", "..##...", ".##....", "##.....", "#######");
            return map;
        }

        private static Dictionary<char, string[]> BuildPeriod()
        {
            var map = new Dictionary<char, string[]>();
            map[' '] = Rows(".......", ".......", ".......", ".......", ".......", ".......", ".......", ".......");
            map['?'] = Rows(".###...", "##.##..", "....##.", "...##..", "...##..", ".......", "...##..", "..####.");
            map['+'] = Rows(".......", "...#...", "...#...", ".#####.", ".#####.", "...#...", "...#...", ".......");
            map['-'] = Rows(".......", ".......", ".......", ".#####.", ".#####.", ".......", ".......", ".......");
            map['.'] = Rows(".......", ".......", ".......", ".......", ".......", "..##...", "..##...", ".####..");
            map['\''] = Rows("..##...", "..##...", "...#...", ".......", ".......", ".......", ".......", ".......");
            map['&'] = Rows("..##...", ".##.##.", ".##.#..", "..##...", ".##.##.", ".##..#.", "..####.", ".######");
            map['('] = Rows("...##..", "..##...", ".##....", ".##....", ".##....", ".##....", "..##...", "...##..");
            map[')'] = Rows("..##...", "...##..", "....##.", "....##.", "....##.", "....##.", "...##..", "..##...");
            map['0'] = Rows(".#####.", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", ".#####.");
            map['1'] = Rows("...##..", "..###..", ".####..", "...##..", "...##..", "...##..", "...##..", ".######");
            map['2'] = Rows(".#####.", "##...##", ".....##", "....##.", "...##..", "..##...", ".##....", "#######");
            map['3'] = Rows(".#####.", "##...##", ".....##", "..####.", ".....##", ".....##", "##...##", ".#####.");
            map['4'] = Rows("....##.", "...###.", "..#.##.", ".##.##.", "##..##.", "#######", "....##.", "...####");
            map['5'] = Rows("#######", "##.....", "##.....", "######.", ".....##", ".....##", "##...##", ".#####.");
            map['6'] = Rows("..####.", ".##....", "##.....", "######.", "##...##", "##...##", "##...##", ".#####.");
            map['7'] = Rows("#######", ".....##", "....##.", "...##..", "..##...", "..##...", "..##...", ".####..");
            map['8'] = Rows(".#####.", "##...##", "##...##", ".#####.", "##...##", "##...##", "##...##", ".#####.");
            map['9'] = Rows(".#####.", "##...##", "##...##", ".######", ".....##", "....##.", "...##..", ".####..");
            map['A'] = Rows("..###..", ".##.##.", "##...##", "##...##", "#######", "##...##", "##...##", "###.###");
            map['B'] = Rows("######.", "##...##", "##...##", "######.", "##...##", "##...##", "##...##", "#######");
            map['C'] = Rows(".#####.", "##...##", "##.....", "##.....", "##.....", "##.....", "##...##", ".#####.");
            map['D'] = Rows("######.", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", "######.");
            map['E'] = Rows("#######", "##.....", "##.....", "######.", "##.....", "##.....", "##.....", "#######");
            map['F'] = Rows("#######", "##.....", "##.....", "######.", "##.....", "##.....", "##.....", "####...");
            map['G'] = Rows(".#####.", "##...##", "##.....", "##.....", "##.####", "##...##", "##...##", ".#####.");
            map['H'] = Rows("###.###", "##...##", "##...##", "#######", "##...##", "##...##", "##...##", "###.###");
            map['I'] = Rows(".#####.", "..###..", "..###..", "..###..", "..###..", "..###..", "..###..", ".#####.");
            map['J'] = Rows("..#####", "....##.", "....##.", "....##.", "....##.", "##..##.", "##..##.", ".####..");
            map['K'] = Rows("###..##", "##..##.", "##.##..", "####...", "####...", "##.##..", "##..##.", "###..##");
            map['L'] = Rows("####...", "##.....", "##.....", "##.....", "##.....", "##.....", "##.....", "#######");
            map['M'] = Rows("##...##", "###.###", "#######", "##.#.##", "##...##", "##...##", "##...##", "###.###");
            map['N'] = Rows("###..##", "###..##", "####.##", "##.####", "##..###", "##...##", "##...##", "###.###");
            map['O'] = Rows(".#####.", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", ".#####.");
            map['P'] = Rows("######.", "##...##", "##...##", "######.", "##.....", "##.....", "##.....", "####...");
            map['Q'] = Rows(".#####.", "##...##", "##...##", "##...##", "##...##", "##.#.##", "##..##.", ".###.##");
            map['R'] = Rows("######.", "##...##", "##...##", "######.", "##.##..", "##..##.", "##...##", "###..##");
            map['S'] = Rows(".#####.", "##...##", "##.....", ".#####.", ".....##", ".....##", "##...##", ".#####.");
            map['T'] = Rows("#######", "..###..", "..###..", "..###..", "..###..", "..###..", "..###..", ".#####.");
            map['U'] = Rows("###.###", "##...##", "##...##", "##...##", "##...##", "##...##", "##...##", ".#####.");
            map['V'] = Rows("###.###", "##...##", "##...##", "##...##", ".##.##.", ".##.##.", "..###..", "...#...");
            map['W'] = Rows("###.###", "##...##", "##...##", "##.#.##", "##.#.##", "#######", "###.###", "##...##");
            map['X'] = Rows("###.###", ".##.##.", ".##.##.", "..###..", "..###..", ".##.##.", ".##.##.", "###.###");
            map['Y'] = Rows("###.###", "##...##", ".##.##.", "..###..", "..###..", "..###..", "..###..", ".#####.");
            map['Z'] = Rows("#######", ".....##", "....##.", "...##..", "..##...", ".##....", "##.....", "#######");
            return map;
        }

        private static Dictionary<char, string[]> BuildPixel()
        {
            var map = new Dictionary<char, string[]>();
            map[' '] = Rows(".....", ".....", ".....", ".....", ".....", ".....", ".....");
            map['?'] = Rows(".###.", "#...#", "....#", "...#.", "..#..", ".....", "..#..");
            map['+'] = Rows(".....", "..#..", "..#..", "#####", "..#..", "..#..", ".....");
            map['-'] = Rows(".....", ".....", ".....", "#####", ".....", ".....", ".....");
            map['.'] = Rows(".....", ".....", ".....", ".....", ".....", ".##..", ".##..");
            map['\''] = Rows(".##..", ".##..", "..#..", ".....", ".....", ".....", ".....");
            map['&'] = Rows(".##..", "#..#.", "#.#..", ".#...", "#.#.#", "#..#.", ".##.#");
            map['('] = Rows("..#..", ".#...", "#....", "#....", "#....", ".#...", "..#..");
            map[')'] = Rows("..#..", "...#.", "....#", "....#", "....#", "...#.", "..#..");
            map['0'] = Rows(".###.", "#...#", "#..##", "#.#.#", "##..#", "#...#", ".###.");
            map['1'] = Rows("..#..", ".##..", "..#..", "..#..", "..#..", "..#..", ".###.");
            map['2'] = Rows(".###.", "#...#", "....#", "...#.", "..#..", ".#...", "#####");
            map['3'] = Rows(".###.", "#...#", "....#", "..##.", "....#", "#...#", ".###.");
            map['4'] = Rows("...#.", "..##.", ".#.#.", "#..#.", "#####", "...#.", "...#.");
            map['5'] = Rows("#####", "#....", "####.", "....#", "....#", "#...#", ".###.");
            map['6'] = Rows(".###.", "#....", "#....", "####.", "#...#", "#...#", ".###.");
            map['7'] = Rows("#####", "....#", "...#.", "..#..", ".#...", ".#...", ".#...");
            map['8'] = Rows(".###.", "#...#", "#...#", ".###.", "#...#", "#...#", ".###.");
            map['9'] = Rows(".###.", "#...#", "#...#", ".####", "....#", "....#", ".###.");
            map['A'] = Rows(".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
            map['B'] = Rows("####.", "#...#", "#...#", "####.", "#...#", "#...#", "####.");
            map['C'] = Rows(".###.", "#...#", "#....", "#....", "#....", "#...#", ".###.");
            map['D'] = Rows("####.", "#...#", "#...#", "#...#", "#...#", "#...#", "####.");
            map['E'] = Rows("#####", "#....", "#....", "####.", "#....", "#....", "#####");
            map['F'] = Rows("#####", "#....", "#....", "####.", "#....", "#....", "#....");
            map['G'] = Rows(".###.", "#...#", "#....", "#.###", "#...#", "#...#", ".###.");
            map['H'] = Rows("#...#", "#...#", "#...#", "#####", "#...#", "#...#", "#...#");
            map['I'] = Rows("#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####");
            map['J'] = Rows("..###", "...#.", "...#.", "...#.", "...#.", "#..#.", ".##..");
            map['K'] = Rows("#...#", "#..#.", "#.#..", "##...", "#.#..", "#..#.", "#...#");
            map['L'] = Rows("#....", "#....", "#....", "#....", "#....", "#....", "#####");
            map['M'] = Rows("#...#", "##.##", "#.#.#", "#...#", "#...#", "#...#", "#...#");
            map['N'] = Rows("#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#");
            map['O'] = Rows(".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
            map['P'] = Rows("####.", "#...#", "#...#", "####.", "#....", "#....", "#....");
            map['Q'] = Rows(".###.", "#...#", "#...#", "#...#", "#.#.#", "#..#.", ".##.#");
            map['R'] = Rows("####.", "#...#", "#...#", "####.", "#.#..", "#..#.", "#...#");
            map['S'] = Rows(".###.", "#...#", "#....", ".###.", "....#", "#...#", ".###.");
            map['T'] = Rows("#####", "..#..", "..#..", "..#..", "..#..", "..#..", "..#..");
            map['U'] = Rows("#...#", "#...#", "#...#", "#...#", "#...#", "#...#", ".###.");
            map['V'] = Rows("#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#..");
            map['W'] = Rows("#...#", "#...#", "#...#", "#.#.#", "#.#.#", "#.#.#", ".#.#.");
            map['X'] = Rows("#...#", "#...#", ".#.#.", "..#..", ".#.#.", "#...#", "#...#");
            map['Y'] = Rows("#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#..");
            map['Z'] = Rows("#####", "....#", "...#.", "..#..", ".#...", "#....", "#####");
            return map;
        }

        private static string[] Rows(params string[] rows)
        {
            return rows;
        }
    }
}
