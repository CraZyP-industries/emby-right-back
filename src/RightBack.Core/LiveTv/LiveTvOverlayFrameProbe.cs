using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace RightBack.Core.LiveTv
{
    /// <summary>Reads a media file's video size so GPU overlay banners land on the real frame.</summary>
    public static class LiveTvOverlayFrameProbe
    {
        public static bool TryProbe(string ffmpegPath, string mediaPath, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (string.IsNullOrWhiteSpace(mediaPath) || !File.Exists(mediaPath))
            {
                return false;
            }

            var ffprobe = ResolveFfprobe(ffmpegPath);
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = ffprobe,
                    Arguments = "-v error -select_streams v:0 -show_entries stream=width,height -of csv=p=0 " + RightBack.Core.Encoding.FillerFormatAuditor.Quote(mediaPath),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var process = Process.Start(psi))
                {
                    if (process == null)
                    {
                        return false;
                    }
                    var stdout = process.StandardOutput.ReadToEnd();
                    if (!process.WaitForExit(4000))
                    {
                        try { process.Kill(); } catch (Exception) { }
                        return false;
                    }
                    return TryParse(stdout, out width, out height);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool TryParse(string csv, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (string.IsNullOrWhiteSpace(csv))
            {
                return false;
            }
            var line = csv.Trim().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
            var parts = line.Split(',');
            if (parts.Length < 2)
            {
                return false;
            }
            int w, h;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out w)
                || !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out h))
            {
                return false;
            }
            if (w < 16 || h < 16)
            {
                return false;
            }
            width = w;
            height = h;
            return true;
        }

        public static string ResolveFfprobe(string ffmpegPath)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(ffmpegPath))
                {
                    var dir = Path.GetDirectoryName(ffmpegPath);
                    var name = Path.GetFileName(ffmpegPath) ?? string.Empty;
                    var probeName = name.IndexOf("ffmpeg", StringComparison.OrdinalIgnoreCase) >= 0
                        ? ReplaceIgnoreCase(name, "ffmpeg", "ffprobe")
                        : "ffprobe";
                    if (!string.IsNullOrEmpty(dir))
                    {
                        var candidate = Path.Combine(dir, probeName);
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            if (File.Exists("/usr/bin/ffprobe"))
            {
                return "/usr/bin/ffprobe";
            }
            return "ffprobe";
        }

        private static string ReplaceIgnoreCase(string text, string find, string replace)
        {
            int i = text.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            return i < 0 ? text : text.Substring(0, i) + replace + text.Substring(i + find.Length);
        }
    }
}
