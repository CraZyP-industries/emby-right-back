using System;
using System.Text;
using System.Text.RegularExpressions;

namespace RightBack.Core.Diagnostics
{
    /// <summary>
    /// Scrubs secrets, local paths, addresses, emails, media-looking titles, IPTV URLs and
    /// (unless opted in) ZIP codes from diagnostics text. Never throws: a failed pass returns
    /// a generic placeholder so a crash report cannot leak the original string.
    /// </summary>
    public static class DiagnosticsRedactor
    {
        public const string RedactedSecret = "<redacted-secret>";
        public const string RedactedPath = "<redacted-path>";
        public const string RedactedIp = "<redacted-ip>";
        public const string RedactedUrl = "<redacted-url>";
        public const string RedactedEmail = "<redacted-email>";
        public const string RedactedZip = "<redacted-zip>";
        public const string RedactedUser = "<redacted-user>";
        public const string RedactedTitle = "<redacted-title>";

        private static readonly Regex UrlRegex = new Regex(
            @"\b(?:https?|rtsp|rtsps|rtmp|rtmps|mms|udp|rtp)://[^\s""'<>]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex WwwHostRegex = new Regex(
            @"\bwww\.[A-Za-z0-9.-]+\.[A-Za-z]{2,}(?:/[^\s""'<>]*)?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex CredentialUrlRegex = new Regex(
            @"\b[A-Za-z][A-Za-z0-9+.-]*://[^/\s""']+:[^/\s""']+@[^\s""'<>]+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex PrivateHostRegex = new Regex(
            @"\b(?:localhost|(?:[A-Za-z0-9-]+\.)+(?:local|lan|internal|localhost|home|corp))\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex EmailRegex = new Regex(
            @"\b[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex AuthHeaderRegex = new Regex(
            @"(?i)\b(?:Authorization\s*[:=]\s*(?:Bearer|Basic|Digest)\s+\S+|X-Emby-Token\s*[:=]\s*\S+|X-MediaBrowser-Token\s*[:=]\s*\S+|X-Api-Key\s*[:=]\s*\S+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex SecretAssignmentRegex = new Regex(
            @"(?i)(?<key>(?:[""'])?(?:api[_-]?key|access[_-]?token|auth[_-]?token|token|password|passwd|pass|pwd|secret|client[_-]?secret|fs42ApiKey|X-Emby-Token)(?:[""'])?)\s*[=:]\s*(?<val>""[^""]*""|'[^']*'|[^\s&;,'""]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex BearerRegex = new Regex(
            @"(?i)\bBearer\s+[A-Za-z0-9._\-+/=]+",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex HashRegex = new Regex(
            @"\b(?:[A-Fa-f0-9]{32}|[A-Fa-f0-9]{40}|[A-Fa-f0-9]{64}|[A-Fa-f0-9]{128})\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex FileExtensionRegex = new Regex(
            @"\.[A-Za-z0-9]{1,8}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly string[] PathStopWords =
        {
            "failed", "error", "missing", "denied", "not", "is", "was", "at", "in", "from",
            "to", "for", "and", "or", "the", "with", "while", "after", "before", "could", "cannot"
        };

        private static readonly Regex Ipv4Regex = new Regex(
            @"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex Ipv6Regex = new Regex(
            @"\b(?:[0-9A-Fa-f]{1,4}:){7}[0-9A-Fa-f]{1,4}\b|\b(?:[0-9A-Fa-f]{1,4}:){1,7}:\b|\b(?:[0-9A-Fa-f]{1,4}:){1,6}:[0-9A-Fa-f]{1,4}\b|\b(?:[0-9A-Fa-f]{1,4}:){1,5}(?::[0-9A-Fa-f]{1,4}){1,2}\b|\b(?:[0-9A-Fa-f]{1,4}:){1,4}(?::[0-9A-Fa-f]{1,4}){1,3}\b|\b(?:[0-9A-Fa-f]{1,4}:){1,3}(?::[0-9A-Fa-f]{1,4}){1,4}\b|\b(?:[0-9A-Fa-f]{1,4}:){1,2}(?::[0-9A-Fa-f]{1,4}){1,5}\b|\b[0-9A-Fa-f]{1,4}:(?::[0-9A-Fa-f]{1,4}){1,6}\b|\b::(?:[0-9A-Fa-f]{1,4}:){0,6}[0-9A-Fa-f]{1,4}\b|\b::1\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex UserAssignmentRegex = new Regex(
            @"(?i)\b(?:user(?:name)?|login|account|email)\s*[=:]\s*([^\s&;,'""]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex TitleAssignmentRegex = new Regex(
            @"(?i)\b(?:title|series(?:name)?|episode(?:title)?|item(?:name)?|media(?:title)?|channel(?:name)?)\s*[=:]\s*(""[^""]+""|'[^']+'|[^\s,;]+)",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex QuotedTitleRegex = new Regex(
            @"(?i)(?:scan failed for|failed for|now playing|playing)\s+(""[^""]+""|'[^']+')",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex M3uHintRegex = new Regex(
            @"(?i)\b(?:[\w.-]+\.(?:m3u8?|m3u)|mpegurl)\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex LabeledZipRegex = new Regex(
            @"(?i)\b(?:zip(?:[\s_-]*code)?|postal(?:[\s_-]*code)?)\s*[=:#]?\s*(\d{5}(?:-\d{4})?)\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex ZipPlus4Regex = new Regex(
            @"\b\d{5}-\d{4}\b",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Redacts a diagnostics string. <paramref name="includeZipRegion"/> keeps ZIP codes when the administrator opted in.</summary>
        public static string Redact(string text, bool includeZipRegion = false, string zipToScrub = null)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text ?? string.Empty;
            }
            try
            {
                string s = text;
                s = CredentialUrlRegex.Replace(s, RedactedUrl);
                s = UrlRegex.Replace(s, RedactedUrl);
                s = WwwHostRegex.Replace(s, RedactedUrl);
                s = AuthHeaderRegex.Replace(s, RedactedSecret);
                s = BearerRegex.Replace(s, "Bearer " + RedactedSecret);
                s = SecretAssignmentRegex.Replace(s, m => ReplaceKeepKey(m, RedactedSecret));
                s = EmailRegex.Replace(s, RedactedEmail);
                s = UserAssignmentRegex.Replace(s, m => ReplaceKeepKey(m, RedactedUser));
                s = TitleAssignmentRegex.Replace(s, m => ReplaceKeepKey(m, RedactedTitle));
                s = QuotedTitleRegex.Replace(s, m => m.Value.Replace(m.Groups[1].Value, RedactedTitle));
                s = RedactWindowsPaths(s);
                s = RedactUnixPaths(s);
                s = Ipv6Regex.Replace(s, RedactedIp);
                s = Ipv4Regex.Replace(s, ReplaceIpv4);
                s = PrivateHostRegex.Replace(s, RedactedUrl);
                s = HashRegex.Replace(s, RedactedSecret);
                s = M3uHintRegex.Replace(s, RedactedUrl);
                if (!includeZipRegion)
                {
                    s = LabeledZipRegex.Replace(s, m => m.Value.Replace(m.Groups[1].Value, RedactedZip));
                    s = ZipPlus4Regex.Replace(s, RedactedZip);
                    if (!string.IsNullOrWhiteSpace(zipToScrub))
                    {
                        string zip = zipToScrub.Trim();
                        if (zip.Length >= 5)
                        {
                            s = ReplaceOrdinal(s, zip, RedactedZip);
                        }
                    }
                }
                return s;
            }
            catch (Exception)
            {
                return "<redacted>";
            }
        }

        /// <summary>Truncates after redaction so a long stack cannot blow the bundle or GitHub URL.</summary>
        public static string RedactAndTrim(string text, int maxChars, bool includeZipRegion = false, string zipToScrub = null)
        {
            string redacted = Redact(text, includeZipRegion, zipToScrub);
            if (maxChars <= 0 || redacted.Length <= maxChars)
            {
                return redacted;
            }
            return redacted.Substring(0, maxChars) + "…";
        }

        /// <summary>Safe component / route token: letters, digits, slash, dash, underscore, dot.</summary>
        public static string SanitizeToken(string value, int maxChars = 80)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }
            var sb = new StringBuilder(Math.Min(value.Length, maxChars));
            foreach (char ch in value.Trim())
            {
                if (sb.Length >= maxChars)
                {
                    break;
                }
                if (char.IsLetterOrDigit(ch) || ch == '/' || ch == '-' || ch == '_' || ch == '.' || ch == '{' || ch == '}')
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Four-part plugin/server versions such as 1.12.0.0 look like IPv4. Keep those when the
        /// first number is a small major version and the last number is 0.
        /// </summary>
        private static string ReplaceIpv4(Match m)
        {
            string[] parts = m.Value.Split('.');
            int first;
            int last;
            if (parts.Length == 4
                && int.TryParse(parts[0], out first)
                && int.TryParse(parts[3], out last)
                && first >= 0 && first <= 9
                && last == 0)
            {
                return m.Value;
            }
            return RedactedIp;
        }

        private static string ReplaceKeepKey(Match m, string replacement)
        {
            if (m.Groups["key"].Success)
            {
                string key = m.Groups["key"].Value;
                string sep = m.Value.IndexOf('=') >= 0 && (m.Value.IndexOf(':') < 0 || m.Value.IndexOf('=') < m.Value.IndexOf(':')) ? "=" : ":";
                return key + sep + replacement;
            }
            string value = m.Value;
            int eq = value.IndexOf('=');
            int colon = value.IndexOf(':');
            int sepAt = eq < 0 ? colon : (colon < 0 ? eq : Math.Min(eq, colon));
            if (sepAt < 0)
            {
                return replacement;
            }
            return value.Substring(0, sepAt + 1) + replacement;
        }

        private static string RedactWindowsPaths(string text)
        {
            return RedactPaths(text, FindWindowsPathStart, ConsumePath);
        }

        private static string RedactUnixPaths(string text)
        {
            return RedactPaths(text, FindUnixPathStart, ConsumePath);
        }

        private static string RedactPaths(string text, Func<string, int, int> findStart, Func<string, int, int> consume)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                int start = findStart(text, i);
                if (start < 0)
                {
                    sb.Append(text, i, text.Length - i);
                    break;
                }
                sb.Append(text, i, start - i);
                int end = consume(text, start);
                if (end <= start)
                {
                    sb.Append(text[start]);
                    i = start + 1;
                    continue;
                }
                sb.Append(RedactedPath);
                i = end;
            }
            return sb.ToString();
        }

        private static int FindWindowsPathStart(string text, int from)
        {
            for (int i = from; i < text.Length; i++)
            {
                if (i + 2 < text.Length && char.IsLetter(text[i]) && text[i + 1] == ':' && (text[i + 2] == '\\' || text[i + 2] == '/'))
                {
                    return i;
                }
                if (i + 1 < text.Length && text[i] == '\\' && text[i + 1] == '\\' && (i == 0 || !char.IsLetterOrDigit(text[i - 1])))
                {
                    return i;
                }
            }
            return -1;
        }

        private static int FindUnixPathStart(string text, int from)
        {
            for (int i = from; i < text.Length; i++)
            {
                if (text[i] != '/')
                {
                    continue;
                }
                if (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_'))
                {
                    continue;
                }
                if (IsPluginRoute(text, i))
                {
                    continue;
                }
                int nextSlash = text.IndexOf('/', i + 1);
                if (nextSlash > i + 1)
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool IsPluginRoute(string text, int slash)
        {
            return StartsWithAt(text, slash, "/RightBack")
                || StartsWithAt(text, slash, "/Filler")
                || StartsWithAt(text, slash, "/emby");
        }

        private static bool StartsWithAt(string text, int index, string prefix)
        {
            if (index + prefix.Length > text.Length)
            {
                return false;
            }
            if (string.Compare(text, index, prefix, 0, prefix.Length, StringComparison.OrdinalIgnoreCase) != 0)
            {
                return false;
            }
            int after = index + prefix.Length;
            return after == text.Length || text[after] == '/' || char.IsWhiteSpace(text[after]) || text[after] == '?' || text[after] == '"' || text[after] == '\'';
        }

        private static int ConsumePath(string text, int start)
        {
            int i = start;
            int lastNonSpace = start;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\r' || c == '\n' || c == '"' || c == '\'' || c == '<' || c == '>' || c == '|' || c == '*' || c == '?')
                {
                    break;
                }
                if (c == ' ')
                {
                    if (EndsWithFileExtension(text, start, i) || NextWordIsPathStop(text, i + 1))
                    {
                        break;
                    }
                    i++;
                    continue;
                }
                i++;
                lastNonSpace = i;
            }
            int end = lastNonSpace;
            while (end > start && (text[end - 1] == '.' || text[end - 1] == ',' || text[end - 1] == ';' || text[end - 1] == ':' || text[end - 1] == ')' || text[end - 1] == ']'))
            {
                if (text[end - 1] == '.' && EndsWithFileExtension(text, start, end))
                {
                    break;
                }
                end--;
            }
            return end;
        }

        private static bool EndsWithFileExtension(string text, int start, int end)
        {
            if (end - start < 3)
            {
                return false;
            }
            return FileExtensionRegex.IsMatch(text.Substring(start, end - start));
        }

        private static bool NextWordIsPathStop(string text, int from)
        {
            while (from < text.Length && text[from] == ' ')
            {
                from++;
            }
            if (from >= text.Length)
            {
                return true;
            }
            int end = from;
            while (end < text.Length && char.IsLetter(text[end]))
            {
                end++;
            }
            if (end == from)
            {
                return false;
            }
            string word = text.Substring(from, end - from);
            foreach (var stop in PathStopWords)
            {
                if (string.Equals(word, stop, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string ReplaceOrdinal(string text, string find, string replacement)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(find))
            {
                return text;
            }
            int start = 0;
            var sb = new StringBuilder();
            while (start < text.Length)
            {
                int at = text.IndexOf(find, start, StringComparison.Ordinal);
                if (at < 0)
                {
                    sb.Append(text, start, text.Length - start);
                    break;
                }
                sb.Append(text, start, at - start);
                sb.Append(replacement);
                start = at + find.Length;
            }
            return sb.ToString();
        }
    }
}
