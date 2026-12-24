using System;
using System.Collections.Generic;

namespace RightBack.Core.Filler
{
    /// <summary>Phase 1 filler staging settings. Dry-run stays on unless the admin turns it off.</summary>
    public sealed class FillerStagingSettings
    {
        public const int DefaultMaxClipSeconds = 120;

        public const int DefaultReelSplitSeconds = 300;

        public const double DefaultSilenceNoiseDb = -50.0;

        public const int DefaultSettleSeconds = 15;

        public const string DefaultReadOnlyRoots = "/fieldstation42";

        /// <summary>Clips longer than this many seconds stay out of rotation. Default 120.</summary>
        public int MaxClipSeconds { get; set; } = DefaultMaxClipSeconds;

        /// <summary>Clips longer than this many seconds are treated as reels. Default 300.</summary>
        public int ReelSplitSeconds { get; set; } = DefaultReelSplitSeconds;

        /// <summary>Mean volume at or below this dB counts as silent. Reuses scanner SilenceNoiseDb (default -50).</summary>
        public double SilenceNoiseDb { get; set; } = DefaultSilenceNoiseDb;

        /// <summary>Skip inbox files whose last write is newer than this many seconds. Default 15.</summary>
        public int SettleSeconds { get; set; } = DefaultSettleSeconds;

        /// <summary>When true (default), scan writes a preview report and moves or copies nothing.</summary>
        public bool DryRun { get; set; } = true;

        /// <summary>
        /// Default false: read-only mounts stay report-only. When true, copy clips from a read-only
        /// mount into the writable sibling inbox. Never write, move, or delete on the read-only mount.
        /// </summary>
        public bool AllowCopyFromReadOnly { get; set; }

        /// <summary>Drop folder. Blank uses the sibling _inbox default.</summary>
        public string InboxPath { get; set; } = string.Empty;

        /// <summary>Writable Filler library root, when known.</summary>
        public string FillerLibraryRoot { get; set; } = string.Empty;

        /// <summary>Comma-separated read-only roots. Default /fieldstation42. Blank clears the list.</summary>
        public string ReadOnlyRoots { get; set; } = DefaultReadOnlyRoots;

        /// <summary>Format profile used to flag non-compliant clips. Default UniversalMp4.</summary>
        public string ConvertProfile { get; set; } = "UniversalMp4";

        /// <summary>Plugin data folder for preview reports. Blank skips writing a report file.</summary>
        public string ReportDirectory { get; set; } = string.Empty;

        public int ClampedMaxClipSeconds => ClampMaxClipSeconds(MaxClipSeconds);

        public int ClampedReelSplitSeconds => Math.Max(ClampedMaxClipSeconds, ReelSplitSeconds <= 0 ? DefaultReelSplitSeconds : ReelSplitSeconds);

        public int ClampedSettleSeconds => Math.Max(0, Math.Min(3600, SettleSeconds));

        public static int ClampMaxClipSeconds(int value)
        {
            if (value <= 0)
            {
                return DefaultMaxClipSeconds;
            }
            return Math.Max(1, Math.Min(3600, value));
        }

        public IList<string> ParsedReadOnlyRoots()
        {
            var list = new List<string>();
            var raw = ReadOnlyRoots;
            if (raw == null)
            {
                raw = DefaultReadOnlyRoots;
            }
            foreach (var part in raw.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = part.Trim();
                if (t.Length > 0)
                {
                    list.Add(t);
                }
            }
            return list;
        }
    }
}
