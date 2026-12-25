using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>Draws a 320x180 transparent PNG badge for a built-in or generic channel logo key.</summary>
    public static class ChannelLogoRenderer
    {
        public static byte[] RenderPng(string key)
        {
            var style = ChannelLogoCatalog.ResolveStyle(key);
            var canvas = new LogoCanvas(ChannelLogoCatalog.LogoWidth, ChannelLogoCatalog.LogoHeight);
            canvas.Clear(0, 0, 0, 0);

            // Drop shadow
            canvas.FillRoundRect(14, 16, 296, 156, 22, 0, 0, 0, 90);
            canvas.FillRoundRect(10, 10, 300, 160, 22, style.BgR, style.BgG, style.BgB, 255);
            canvas.FillRoundRect(18, 18, 284, 144, 16, Dark(style.BgR), Dark(style.BgG), Dark(style.BgB), 255);
            canvas.FillRect(18, 18, 10, 144, style.AccentR, style.AccentG, style.AccentB, 255);

            if (style.IsLocal)
            {
                DrawLocal(canvas, style);
            }
            else
            {
                DrawCable(canvas, style);
            }

            return PngCodec.EncodeRgba(canvas.Width, canvas.Height, canvas.Rgba);
        }

        private static void DrawLocal(LogoCanvas canvas, ChannelLogoStyle style)
        {
            DrawNetworkMark(canvas, style, 78, 90);

            canvas.DrawText(style.CallSign ?? style.Title, 128, 42, 4, style.FgR, style.FgG, style.FgB);
            canvas.DrawText(style.Subtitle ?? string.Empty, 128, 82, 2, style.AccentR, style.AccentG, style.AccentB);

            var number = string.IsNullOrWhiteSpace(style.ChannelNumber) ? "" : style.ChannelNumber.Trim();
            if (number.Length > 0)
            {
                int scale = number.Length >= 3 ? 5 : 7;
                int w = canvas.MeasureText(number, scale);
                canvas.DrawText(number, 292 - w, 108, scale, style.FgR, style.FgG, style.FgB);
            }
        }

        private static void DrawCable(LogoCanvas canvas, ChannelLogoStyle style)
        {
            DrawNetworkMark(canvas, style, 78, 90);
            DrawFittedTitle(canvas, style.Title ?? string.Empty, style.FgR, style.FgG, style.FgB);
            canvas.DrawText(style.Subtitle ?? string.Empty, 128, 96, 2, style.AccentR, style.AccentG, style.AccentB);
        }

        /// <summary>
        /// Draws the cable title so every glyph stays inside x at most 292, clear of the inner pill edge at x=302.
        /// Shrinks scale, then wraps on spaces (and long tokens) when a single line still will not fit.
        /// </summary>
        private static void DrawFittedTitle(LogoCanvas canvas, string title, byte r, byte g, byte b)
        {
            const int titleX = 128;
            const int maxRight = 292;
            const int subtitleY = 96;
            int maxWidth = maxRight - titleX + 1;
            if (string.IsNullOrEmpty(title) || maxWidth <= 0)
            {
                return;
            }

            int preferred = title.Length > 8 ? 3 : 4;
            for (int scale = preferred; scale >= 1; scale--)
            {
                if (canvas.MeasureText(title, scale) <= maxWidth)
                {
                    canvas.DrawText(title, titleX, 48, scale, r, g, b);
                    return;
                }
            }

            for (int scale = Math.Min(preferred, 3); scale >= 1; scale--)
            {
                var lines = WrapTitle(canvas, title, scale, maxWidth);
                if (lines.Count == 0)
                {
                    return;
                }
                int lineHeight = 7 * scale + Math.Max(1, scale);
                int blockHeight = lines.Count * 7 * scale + (lines.Count - 1) * Math.Max(1, scale);
                int y = lines.Count == 1 ? 48 : Math.Max(36, 48 - (blockHeight - 7 * scale) / 2);
                if (y + blockHeight > subtitleY - 2)
                {
                    continue;
                }
                bool fits = true;
                foreach (var line in lines)
                {
                    if (canvas.MeasureText(line, scale) > maxWidth)
                    {
                        fits = false;
                        break;
                    }
                }
                if (!fits)
                {
                    continue;
                }
                foreach (var line in lines)
                {
                    canvas.DrawText(line, titleX, y, scale, r, g, b);
                    y += lineHeight;
                }
                return;
            }

            // Last resort: scale 1, width-fitted lines, only as many as fit above the subtitle.
            var fallback = WrapTitle(canvas, title, 1, maxWidth);
            int fy = 36;
            foreach (var line in fallback)
            {
                if (fy + 7 > subtitleY - 2)
                {
                    break;
                }
                canvas.DrawText(line, titleX, fy, 1, r, g, b);
                fy += 8;
            }
        }

        private static List<string> WrapTitle(LogoCanvas canvas, string title, int scale, int maxWidth)
        {
            var lines = new List<string>();
            var words = title.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                lines.Add(title);
                return lines;
            }

            string current = string.Empty;
            foreach (var word in words)
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (canvas.MeasureText(candidate, scale) <= maxWidth)
                {
                    current = candidate;
                    continue;
                }
                if (current.Length > 0)
                {
                    lines.Add(current);
                    current = string.Empty;
                }
                var piece = word;
                while (piece.Length > 0 && canvas.MeasureText(piece, scale) > maxWidth)
                {
                    int take = piece.Length - 1;
                    while (take > 1 && canvas.MeasureText(piece.Substring(0, take), scale) > maxWidth)
                    {
                        take--;
                    }
                    if (take < 1)
                    {
                        take = 1;
                    }
                    lines.Add(piece.Substring(0, take));
                    piece = piece.Substring(take);
                }
                current = piece;
            }
            if (current.Length > 0)
            {
                lines.Add(current);
            }
            return lines;
        }

        private static void DrawNetworkMark(LogoCanvas canvas, ChannelLogoStyle style, int cx, int cy)
        {
            var mark = (style.Mark ?? style.Network ?? "TV").ToUpperInvariant();
            canvas.FillCircle(cx, cy, 40, style.AccentR, style.AccentG, style.AccentB, 255);
            canvas.FillCircle(cx, cy, 34, Dark(style.BgR), Dark(style.BgG), Dark(style.BgB), 255);

            var network = (style.Network ?? mark).ToUpperInvariant();
            if (style.IsLocal && network == "CBS")
            {
                canvas.FillEllipse(cx, cy, 22, 14, 230, 240, 255, 255);
                canvas.FillCircle(cx, cy, 7, 10, 28, 72, 255);
                return;
            }
            if (style.IsLocal && network == "NBC")
            {
                byte[][] feathers =
                {
                    new byte[] { 240, 200, 40 },
                    new byte[] { 240, 120, 30 },
                    new byte[] { 220, 40, 50 },
                    new byte[] { 140, 50, 180 },
                    new byte[] { 40, 90, 210 },
                    new byte[] { 40, 170, 80 }
                };
                for (int i = 0; i < feathers.Length; i++)
                {
                    double ang = (Math.PI * 2 * i) / feathers.Length - Math.PI / 2;
                    int fx = cx + (int)Math.Round(Math.Cos(ang) * 12);
                    int fy = cy + (int)Math.Round(Math.Sin(ang) * 12);
                    canvas.FillEllipse(fx, fy, 8, 12, feathers[i][0], feathers[i][1], feathers[i][2], 255);
                }
                canvas.FillCircle(cx, cy, 5, 255, 255, 255, 255);
                return;
            }
            if (style.IsLocal && network == "ABC")
            {
                canvas.FillCircle(cx, cy, 22, 240, 240, 240, 255);
                canvas.DrawTextCentered("ABC", cx, cy - 7, 2, 18, 18, 18);
                return;
            }
            if (style.IsLocal && network == "PBS")
            {
                canvas.FillCircle(cx - 12, cy, 10, 80, 170, 230, 255);
                canvas.FillCircle(cx, cy, 10, 240, 240, 240, 255);
                canvas.FillCircle(cx + 12, cy, 10, 40, 90, 180, 255);
                return;
            }

            int scale = mark.Length >= 4 ? 2 : 3;
            canvas.DrawTextCentered(mark.Length > 4 ? mark.Substring(0, 4) : mark, cx, cy - (scale == 2 ? 7 : 10), scale, style.FgR, style.FgG, style.FgB);
        }

        private static byte Dark(byte v)
        {
            return (byte)(v / 2);
        }
    }
}
