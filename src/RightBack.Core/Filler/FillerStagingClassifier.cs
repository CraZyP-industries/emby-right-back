using System;
using System.Collections.Generic;
using RightBack.Core.Encoding;

namespace RightBack.Core.Filler
{
    public sealed class FillerStagingClassification
    {
        public string Path { get; set; }

        public bool Accepted { get; set; }

        /// <summary>too-long, reels, silent, or noncompliant. Empty when accepted.</summary>
        public string Bucket { get; set; }

        public List<string> Reasons { get; set; } = new List<string>();

        public double DurationSeconds { get; set; }

        public string AuditStatus { get; set; }
    }

    /// <summary>
    /// Flags oversized, silent, and non-compliant clips. First match wins for the _review bucket;
    /// the report lists every reason.
    /// </summary>
    public static class FillerStagingClassifier
    {
        public const string BucketTooLong = "too-long";

        public const string BucketReels = "reels";

        public const string BucketSilent = "silent";

        public const string BucketNoncompliant = "noncompliant";

        public static FillerStagingClassification Classify(string path, MediaProbeInfo probe, double? meanVolumeDb, FillerStagingSettings settings)
        {
            settings = settings ?? new FillerStagingSettings();
            var result = new FillerStagingClassification { Path = path };
            probe = probe ?? new MediaProbeInfo { Path = path, FileExists = false };
            result.DurationSeconds = probe.DurationSeconds;

            var profile = FillerCompatProfiles.Resolve(settings.ConvertProfile);
            var audit = FillerFormatAuditor.Audit(probe, profile);
            result.AuditStatus = audit.Status.ToString();

            int maxClip = settings.ClampedMaxClipSeconds;
            int reelSplit = settings.ClampedReelSplitSeconds;
            bool unknownDuration = probe.DurationSeconds <= 0;
            bool tooLong = probe.DurationSeconds > maxClip;
            bool reel = probe.DurationSeconds > reelSplit;
            bool silent = FillerStagingSilence.IsSilent(probe.HasAudio, meanVolumeDb, settings.SilenceNoiseDb);
            bool noncompliant = unknownDuration
                || audit.Status == FillerAuditStatus.NeedsReencode
                || audit.Status == FillerAuditStatus.Corrupt
                || audit.Status == FillerAuditStatus.Unprobed
                || audit.Status == FillerAuditStatus.NeedsRemux;

            if (unknownDuration)
            {
                result.Reasons.Add("Duration is unknown or not positive; the clip is not treated as within MaxClipSeconds (" + maxClip + ").");
            }
            else if (reel)
            {
                result.Reasons.Add("Duration " + probe.DurationSeconds.ToString("0.###") + " s is longer than the " + reelSplit + " s reel split.");
            }
            else if (tooLong)
            {
                result.Reasons.Add("Duration " + probe.DurationSeconds.ToString("0.###") + " s is longer than MaxClipSeconds (" + maxClip + ").");
            }
            if (silent)
            {
                result.Reasons.Add(probe.HasAudio
                    ? "Mean volume is at or below SilenceNoiseDb (" + settings.SilenceNoiseDb.ToString("0.#") + " dB)."
                    : "Clip has no audio stream.");
            }
            if (noncompliant)
            {
                foreach (var reason in audit.Reasons)
                {
                    result.Reasons.Add(reason);
                }
                if (audit.Reasons.Count == 0)
                {
                    result.Reasons.Add("Clip is not compliant with " + profile.Name + ".");
                }
            }

            if (reel)
            {
                result.Bucket = BucketReels;
            }
            else if (tooLong)
            {
                result.Bucket = BucketTooLong;
            }
            else if (silent)
            {
                result.Bucket = BucketSilent;
            }
            else if (noncompliant)
            {
                result.Bucket = BucketNoncompliant;
            }

            result.Accepted = string.IsNullOrEmpty(result.Bucket);
            return result;
        }
    }
}
