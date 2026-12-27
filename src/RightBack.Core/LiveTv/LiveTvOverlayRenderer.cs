using System;
using System.IO;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Draws Now/Next lower-thirds and weather tickers as RGBA PNGs with the built-in bitmap font.
    /// No CRT scanlines or other display effects are drawn here.
    /// </summary>
    public static class LiveTvOverlayRenderer
    {
        public static byte[] RenderNowNextPng(string nowTitle, string nextTitle, int frameWidth, int frameHeight)
        {
            int w = Math.Max(320, frameWidth);
            int h = LiveTvOverlayLayout.LowerThirdHeight(frameHeight);
            var canvas = new LogoCanvas(w, h);
            canvas.Clear(0, 0, 0, 0);
            canvas.FillRect(0, 0, w, h, 8, 16, 36, 210);
            canvas.FillRect(0, 0, 10, h, 245, 197, 24, 255);
            int scale = Math.Max(2, h / 28);
            int x = 24;
            canvas.DrawText("NOW", x, 8, Math.Max(1, scale - 1), 245, 197, 24);
            canvas.DrawText(Sanitize(nowTitle, 36), x, 8 + 10 * scale, scale, 255, 255, 255);
            canvas.DrawText("NEXT  " + Sanitize(nextTitle, 32), x, h - 8 - 7 * Math.Max(1, scale - 1), Math.Max(1, scale - 1), 184, 212, 255);
            return PngCodec.EncodeRgba(w, h, canvas.Rgba);
        }

        public static byte[] RenderWeatherTickerPng(string text, bool alert, int frameWidth, int frameHeight)
        {
            int w = Math.Max(320, frameWidth);
            int h = LiveTvOverlayLayout.TickerHeight(frameHeight);
            var canvas = new LogoCanvas(w, h);
            canvas.Clear(0, 0, 0, 0);
            if (alert)
            {
                canvas.FillRect(0, 0, w, h, 140, 16, 16, 230);
                canvas.FillRect(0, h - 4, w, 4, 255, 196, 0, 255);
            }
            else
            {
                canvas.FillRect(0, 0, w, h, 11, 45, 107, 220);
                canvas.FillRect(0, h - 3, w, 3, 245, 197, 24, 255);
            }
            int scale = Math.Max(2, h / 16);
            canvas.DrawText(Sanitize(text, 48), 16, Math.Max(4, (h - 7 * scale) / 2), scale, 255, 255, 255);
            return PngCodec.EncodeRgba(w, h, canvas.Rgba);
        }

        public static string WritePng(string directory, string fileName, byte[] png)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentException("Overlay directory is required.", nameof(directory));
            }
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, fileName);
            File.WriteAllBytes(path, png ?? new byte[0]);
            return path;
        }

        private static string Sanitize(string text, int max)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }
            var chars = text.Trim().ToUpperInvariant().ToCharArray();
            var sb = new System.Text.StringBuilder(chars.Length);
            foreach (var c in chars)
            {
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == ' ' || c == '-' || c == '.' || c == '/')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append(' ');
                }
                if (sb.Length >= max)
                {
                    break;
                }
            }
            return sb.ToString().Trim();
        }
    }
}
