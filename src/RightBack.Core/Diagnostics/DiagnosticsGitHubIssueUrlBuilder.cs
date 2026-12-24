using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RightBack.Core.Diagnostics
{
    /// <summary>
    /// Builds a pre-filled GitHub "new issue" URL. The administrator still has to open it.
    /// The body stays short enough for typical browser URL limits and asks them to attach the JSON bundle.
    /// </summary>
    public static class DiagnosticsGitHubIssueUrlBuilder
    {
        public const string NewIssueUrl = "https://github.com/CraZyP-industries/emby-right-back/issues/new";

        public const int MaxUrlLength = 1800;

        public static string Build(DiagnosticsBundleInput input, string downloadFileName = null)
        {
            input = input ?? new DiagnosticsBundleInput();
            string version = string.IsNullOrWhiteSpace(input.PluginVersion) ? "unknown" : input.PluginVersion.Trim();
            string title = "Bug report: We'll Be Right Back " + version;
            string file = string.IsNullOrWhiteSpace(downloadFileName)
                ? DiagnosticsBundleBuilder.DownloadFileName(input.GeneratedUtc == default(DateTime) ? DateTime.UtcNow : input.GeneratedUtc)
                : downloadFileName.Trim();

            var body = new StringBuilder();
            body.AppendLine("## We'll Be Right Back diagnostics");
            body.AppendLine();
            body.Append("Plugin: ").AppendLine(version);
            body.Append("Host: ").Append(NullToUnknown(input.HostPlatform)).Append(' ').AppendLine(NullToUnknown(input.ServerVersion));
            body.Append("OS: ").Append(NullToUnknown(input.OsDescription)).Append(" / ").AppendLine(NullToUnknown(input.Architecture));
            body.Append("Runtime: ").AppendLine(NullToUnknown(input.Runtime));
            body.Append("FFmpeg: ").Append(input.FfmpegAvailable ? "available" : "not found");
            if (!string.IsNullOrWhiteSpace(input.FfmpegVersion))
            {
                body.Append(" (").Append(DiagnosticsBundleBuilder.StripPathFromVersion(input.FfmpegVersion)).Append(')');
            }
            body.AppendLine();
            int crashCount = input.Crashes == null ? 0 : input.Crashes.Count;
            body.Append("Captured crashes/errors: ").AppendLine(crashCount.ToString(CultureInfo.InvariantCulture));
            body.AppendLine();
            body.AppendLine("Recent errors (redacted):");
            AppendCrashLines(body, input.Crashes, input.IncludeZipRegion, input.ZipRegion);
            body.AppendLine();
            body.Append("Please attach the downloaded `").Append(file).AppendLine("` JSON bundle to this issue.");
            body.AppendLine("Nothing was sent automatically. Review the preview before submitting.");

            string redactedBody = DiagnosticsRedactor.Redact(body.ToString(), input.IncludeZipRegion, input.IncludeZipRegion ? null : input.ZipRegion);
            return FitUrl(title, redactedBody);
        }

        private static void AppendCrashLines(StringBuilder body, IReadOnlyList<DiagnosticsCrashEntry> crashes, bool includeZipRegion, string zipRegion)
        {
            if (crashes == null || crashes.Count == 0)
            {
                body.AppendLine("- none captured");
                return;
            }
            int start = Math.Max(0, crashes.Count - 8);
            for (int i = start; i < crashes.Count; i++)
            {
                var c = crashes[i];
                if (c == null)
                {
                    continue;
                }
                body.Append("- ");
                body.Append(c.TimestampUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
                body.Append(' ');
                body.Append(c.Component ?? string.Empty);
                body.Append(' ');
                body.Append(c.ExceptionType ?? "Exception");
                body.Append(": ");
                body.AppendLine(DiagnosticsRedactor.RedactAndTrim(c.Message, 120, includeZipRegion, includeZipRegion ? null : zipRegion));
            }
        }

        private static string FitUrl(string title, string body)
        {
            string url = Compose(title, body);
            if (url.Length <= MaxUrlLength)
            {
                return url;
            }
            string trimmed = body ?? string.Empty;
            while (trimmed.Length > 80 && Compose(title, trimmed + "\n…").Length > MaxUrlLength)
            {
                trimmed = trimmed.Substring(0, Math.Max(80, trimmed.Length - 80));
            }
            url = Compose(title, trimmed + "\n…");
            if (url.Length > MaxUrlLength)
            {
                url = Compose(title, "Please attach the downloaded diagnostics JSON. The preview was too long for a pre-filled URL.");
            }
            return url;
        }

        private static string Compose(string title, string body)
        {
            return NewIssueUrl + "?title=" + Uri.EscapeDataString(title ?? string.Empty) + "&body=" + Uri.EscapeDataString(body ?? string.Empty);
        }

        private static string NullToUnknown(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "unknown" : value.Trim();
        }
    }
}
