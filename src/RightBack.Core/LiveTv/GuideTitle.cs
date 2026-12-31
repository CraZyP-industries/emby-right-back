using System;
using System.IO;
using System.Text.RegularExpressions;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Picks a guide title when the library name is technical media text such as
    /// "MPEG-2 / 8222 kbps / 480i / 29.970 fps".
    /// </summary>
    public static class GuideTitle
    {
        private static readonly Regex Technical = new Regex(
            @"\b(mpeg-?2|mpeg-?4|h\.?264|h\.?265|hevc|avc|vc-?1|aac|ac-?3|eac-?3|dts)\b.*\b(\d+\s*kbps|\d{3,4}[ip]|fps)\b|\b\d+\s*kbps\b.*\b(fps|\d{3,4}[ip])\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static bool LooksTechnical(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return false;
            }
            var trimmed = title.Trim();
            if (trimmed.IndexOf("kbps", StringComparison.OrdinalIgnoreCase) < 0
                && trimmed.IndexOf("fps", StringComparison.OrdinalIgnoreCase) < 0
                && trimmed.IndexOf("mpeg", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }
            return Technical.IsMatch(trimmed);
        }

        public static string Choose(string title, string originalTitle, string seriesName, string episodeTitle, string mediaPath)
        {
            if (!LooksTechnical(title))
            {
                return title;
            }
            if (!string.IsNullOrWhiteSpace(seriesName) && !LooksTechnical(seriesName))
            {
                return seriesName.Trim();
            }
            if (!string.IsNullOrWhiteSpace(originalTitle) && !LooksTechnical(originalTitle))
            {
                return originalTitle.Trim();
            }
            if (!string.IsNullOrWhiteSpace(episodeTitle) && !LooksTechnical(episodeTitle))
            {
                return episodeTitle.Trim();
            }
            var fileTitle = FileTitle(mediaPath);
            if (!string.IsNullOrWhiteSpace(fileTitle) && !LooksTechnical(fileTitle))
            {
                return fileTitle;
            }
            return title;
        }

        public static string FileTitle(string mediaPath)
        {
            if (string.IsNullOrWhiteSpace(mediaPath))
            {
                return null;
            }
            try
            {
                var name = Path.GetFileNameWithoutExtension(mediaPath.Trim());
                if (string.IsNullOrWhiteSpace(name))
                {
                    return null;
                }
                return name.Replace('_', ' ').Replace('.', ' ').Trim();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
