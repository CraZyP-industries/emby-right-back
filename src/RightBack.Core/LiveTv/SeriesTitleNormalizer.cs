using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Normalizes series and episode titles so catalog lookups ignore punctuation and small wording differences.
    /// "Xena: Warrior Princess" and "Xena Warrior Princess" become the same key.
    /// </summary>
    public static class SeriesTitleNormalizer
    {
        public static string Normalize(string title)
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return string.Empty;
            }
            var sb = new StringBuilder(title.Length);
            bool pendingSpace = false;
            foreach (var raw in title.Trim().ToLowerInvariant())
            {
                char ch = raw;
                if (ch == '&')
                {
                    if (sb.Length > 0)
                    {
                        sb.Append(" and ");
                    }
                    pendingSpace = false;
                    continue;
                }
                if (char.IsLetterOrDigit(ch))
                {
                    if (pendingSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                    }
                    sb.Append(ch);
                    pendingSpace = false;
                }
                else
                {
                    pendingSpace = true;
                }
            }
            var normalized = sb.ToString().Trim();
            if (normalized.StartsWith("the ", System.StringComparison.Ordinal))
            {
                normalized = normalized.Substring(4);
            }
            return normalized;
        }
    }
}
