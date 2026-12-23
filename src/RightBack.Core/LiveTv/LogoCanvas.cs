using System;

namespace RightBack.Core.LiveTv
{
    /// <summary>Tiny software rasterizer for broadcast-style channel badges.</summary>
    public sealed class LogoCanvas
    {
        public readonly int Width;
        public readonly int Height;
        public readonly byte[] Rgba;

        public LogoCanvas(int width, int height)
        {
            Width = width;
            Height = height;
            Rgba = new byte[width * height * 4];
        }

        public void Clear(byte r, byte g, byte b, byte a)
        {
            for (int i = 0; i < Rgba.Length; i += 4)
            {
                Rgba[i] = r;
                Rgba[i + 1] = g;
                Rgba[i + 2] = b;
                Rgba[i + 3] = a;
            }
        }

        public void FillRect(int x, int y, int w, int h, byte r, byte g, byte b, byte a = 255)
        {
            int x0 = Math.Max(0, x);
            int y0 = Math.Max(0, y);
            int x1 = Math.Min(Width, x + w);
            int y1 = Math.Min(Height, y + h);
            for (int yy = y0; yy < y1; yy++)
            {
                int row = yy * Width * 4;
                for (int xx = x0; xx < x1; xx++)
                {
                    Blend(row + xx * 4, r, g, b, a);
                }
            }
        }

        public void FillRoundRect(int x, int y, int w, int h, int radius, byte r, byte g, byte b, byte a = 255)
        {
            int rad = Math.Max(0, Math.Min(radius, Math.Min(w, h) / 2));
            int x0 = Math.Max(0, x);
            int y0 = Math.Max(0, y);
            int x1 = Math.Min(Width, x + w);
            int y1 = Math.Min(Height, y + h);
            int r2 = rad * rad;
            for (int yy = y0; yy < y1; yy++)
            {
                int row = yy * Width * 4;
                for (int xx = x0; xx < x1; xx++)
                {
                    int dx = 0;
                    int dy = 0;
                    if (xx < x + rad) dx = (x + rad) - xx;
                    else if (xx >= x + w - rad) dx = xx - (x + w - rad - 1);
                    if (yy < y + rad) dy = (y + rad) - yy;
                    else if (yy >= y + h - rad) dy = yy - (y + h - rad - 1);
                    if (dx > 0 && dy > 0 && (dx * dx + dy * dy) > r2)
                    {
                        continue;
                    }
                    Blend(row + xx * 4, r, g, b, a);
                }
            }
        }

        public void FillCircle(int cx, int cy, int radius, byte r, byte g, byte b, byte a = 255)
        {
            int r2 = radius * radius;
            int x0 = Math.Max(0, cx - radius);
            int y0 = Math.Max(0, cy - radius);
            int x1 = Math.Min(Width - 1, cx + radius);
            int y1 = Math.Min(Height - 1, cy + radius);
            for (int yy = y0; yy <= y1; yy++)
            {
                int dy = yy - cy;
                int row = yy * Width * 4;
                for (int xx = x0; xx <= x1; xx++)
                {
                    int dx = xx - cx;
                    if (dx * dx + dy * dy <= r2)
                    {
                        Blend(row + xx * 4, r, g, b, a);
                    }
                }
            }
        }

        public void FillEllipse(int cx, int cy, int rx, int ry, byte r, byte g, byte b, byte a = 255)
        {
            if (rx <= 0 || ry <= 0)
            {
                return;
            }
            int x0 = Math.Max(0, cx - rx);
            int y0 = Math.Max(0, cy - ry);
            int x1 = Math.Min(Width - 1, cx + rx);
            int y1 = Math.Min(Height - 1, cy + ry);
            long rx2 = (long)rx * rx;
            long ry2 = (long)ry * ry;
            long rr = rx2 * ry2;
            for (int yy = y0; yy <= y1; yy++)
            {
                long dy = yy - cy;
                int row = yy * Width * 4;
                for (int xx = x0; xx <= x1; xx++)
                {
                    long dx = xx - cx;
                    if (dx * dx * ry2 + dy * dy * rx2 <= rr)
                    {
                        Blend(row + xx * 4, r, g, b, a);
                    }
                }
            }
        }

        public void DrawText(string text, int x, int y, int scale, byte r, byte g, byte b, byte a = 255)
        {
            if (string.IsNullOrEmpty(text) || scale < 1)
            {
                return;
            }
            int cx = x;
            foreach (char raw in text)
            {
                char ch = char.ToUpperInvariant(raw);
                byte[] glyph = BitmapFont.Glyph(ch);
                for (int col = 0; col < 5; col++)
                {
                    byte bits = glyph[col];
                    for (int row = 0; row < 7; row++)
                    {
                        if ((bits & (1 << row)) != 0)
                        {
                            FillRect(cx + col * scale, y + row * scale, scale, scale, r, g, b, a);
                        }
                    }
                }
                cx += 6 * scale;
            }
        }

        public int MeasureText(string text, int scale)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }
            return text.Length * 6 * scale - scale;
        }

        public void DrawTextCentered(string text, int cx, int y, int scale, byte r, byte g, byte b, byte a = 255)
        {
            int w = MeasureText(text, scale);
            DrawText(text, cx - w / 2, y, scale, r, g, b, a);
        }

        private void Blend(int o, byte r, byte g, byte b, byte a)
        {
            if (a == 255)
            {
                Rgba[o] = r;
                Rgba[o + 1] = g;
                Rgba[o + 2] = b;
                Rgba[o + 3] = 255;
                return;
            }
            if (a == 0)
            {
                return;
            }
            int ia = 255 - a;
            Rgba[o] = (byte)((r * a + Rgba[o] * ia) / 255);
            Rgba[o + 1] = (byte)((g * a + Rgba[o + 1] * ia) / 255);
            Rgba[o + 2] = (byte)((b * a + Rgba[o + 2] * ia) / 255);
            Rgba[o + 3] = (byte)Math.Min(255, Rgba[o + 3] + a);
        }
    }

    /// <summary>5x7 uppercase bitmap font used on channel badges.</summary>
    internal static class BitmapFont
    {
        public static byte[] Glyph(char ch)
        {
            switch (ch)
            {
                case '0': return G(0x3E, 0x51, 0x49, 0x45, 0x3E);
                case '1': return G(0x00, 0x42, 0x7F, 0x40, 0x00);
                case '2': return G(0x42, 0x61, 0x51, 0x49, 0x46);
                case '3': return G(0x21, 0x41, 0x45, 0x4B, 0x31);
                case '4': return G(0x18, 0x14, 0x12, 0x7F, 0x10);
                case '5': return G(0x27, 0x45, 0x45, 0x45, 0x39);
                case '6': return G(0x3C, 0x4A, 0x49, 0x49, 0x30);
                case '7': return G(0x01, 0x71, 0x09, 0x05, 0x03);
                case '8': return G(0x36, 0x49, 0x49, 0x49, 0x36);
                case '9': return G(0x06, 0x49, 0x49, 0x29, 0x1E);
                case 'A': return G(0x7E, 0x11, 0x11, 0x11, 0x7E);
                case 'B': return G(0x7F, 0x49, 0x49, 0x49, 0x36);
                case 'C': return G(0x3E, 0x41, 0x41, 0x41, 0x22);
                case 'D': return G(0x7F, 0x41, 0x41, 0x22, 0x1C);
                case 'E': return G(0x7F, 0x49, 0x49, 0x49, 0x41);
                case 'F': return G(0x7F, 0x09, 0x09, 0x09, 0x01);
                case 'G': return G(0x3E, 0x41, 0x49, 0x49, 0x7A);
                case 'H': return G(0x7F, 0x08, 0x08, 0x08, 0x7F);
                case 'I': return G(0x00, 0x41, 0x7F, 0x41, 0x00);
                case 'J': return G(0x20, 0x40, 0x41, 0x3F, 0x01);
                case 'K': return G(0x7F, 0x08, 0x14, 0x22, 0x41);
                case 'L': return G(0x7F, 0x40, 0x40, 0x40, 0x40);
                case 'M': return G(0x7F, 0x02, 0x0C, 0x02, 0x7F);
                case 'N': return G(0x7F, 0x04, 0x08, 0x10, 0x7F);
                case 'O': return G(0x3E, 0x41, 0x41, 0x41, 0x3E);
                case 'P': return G(0x7F, 0x09, 0x09, 0x09, 0x06);
                case 'Q': return G(0x3E, 0x41, 0x51, 0x21, 0x5E);
                case 'R': return G(0x7F, 0x09, 0x19, 0x29, 0x46);
                case 'S': return G(0x46, 0x49, 0x49, 0x49, 0x31);
                case 'T': return G(0x01, 0x01, 0x7F, 0x01, 0x01);
                case 'U': return G(0x3F, 0x40, 0x40, 0x40, 0x3F);
                case 'V': return G(0x1F, 0x20, 0x40, 0x20, 0x1F);
                case 'W': return G(0x3F, 0x40, 0x38, 0x40, 0x3F);
                case 'X': return G(0x63, 0x14, 0x08, 0x14, 0x63);
                case 'Y': return G(0x07, 0x08, 0x70, 0x08, 0x07);
                case 'Z': return G(0x61, 0x51, 0x49, 0x45, 0x43);
                case '-': return G(0x08, 0x08, 0x08, 0x08, 0x08);
                case '.': return G(0x00, 0x60, 0x60, 0x00, 0x00);
                case '/': return G(0x20, 0x10, 0x08, 0x04, 0x02);
                case ' ': return G(0x00, 0x00, 0x00, 0x00, 0x00);
                default: return G(0x00, 0x00, 0x00, 0x00, 0x00);
            }
        }

        private static byte[] G(byte a, byte b, byte c, byte d, byte e)
        {
            return new[] { a, b, c, d, e };
        }
    }
}
