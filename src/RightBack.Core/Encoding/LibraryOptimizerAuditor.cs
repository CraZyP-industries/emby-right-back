using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Core.Encoding
{
    public enum LibraryOptimizeFlag
    {
        None = 0,
        LegacyVideo = 1,
        BloatedH264 = 2,
        Unprobed = 3,
        Corrupt = 4
    }

    public enum LibraryOptimizerVideoCodec
    {
        Hevc = 0,
        H264 = 1
    }

    public enum LibraryOptimizerAudioCodec
    {
        Aac = 0,
        Ac3 = 1
    }

    [DataContract]
    public sealed class LibraryAuditItem
    {
        [DataMember]
        public string ItemId { get; set; }

        [DataMember]
        public string LibraryName { get; set; }

        [DataMember]
        public string Title { get; set; }

        [DataMember]
        public string Path { get; set; }

        [DataMember]
        public string Container { get; set; }

        [DataMember]
        public string VideoCodec { get; set; }

        [DataMember]
        public string AudioCodec { get; set; }

        [DataMember]
        public List<string> AudioCodecs { get; set; } = new List<string>();

        [DataMember]
        public int Width { get; set; }

        [DataMember]
        public int Height { get; set; }

        [DataMember]
        public long BitrateBps { get; set; }

        [DataMember]
        public long FileSizeBytes { get; set; }

        [DataMember]
        public double DurationSeconds { get; set; }

        [DataMember]
        public int AudioStreamCount { get; set; }

        [DataMember]
        public int SubtitleStreamCount { get; set; }

        [DataMember]
        public int ChapterCount { get; set; }

        [DataMember]
        public string Flag { get; set; }

        [DataMember]
        public string Reason { get; set; }

        [DataMember]
        public long EstimatedOutputBytes { get; set; }

        [DataMember]
        public long EstimatedSavingsBytes { get; set; }

        public bool IsFlaggedForConversion =>
            string.Equals(Flag, LibraryOptimizeFlag.LegacyVideo.ToString(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(Flag, LibraryOptimizeFlag.BloatedH264.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [DataContract]
    public sealed class LibraryAuditReport
    {
        [DataMember]
        public DateTime GeneratedAtUtc { get; set; }

        [DataMember]
        public List<string> LibrariesAudited { get; set; } = new List<string>();

        [DataMember]
        public string TargetVideoCodec { get; set; } = "hevc";

        [DataMember]
        public int TotalFiles { get; set; }

        [DataMember]
        public int FlaggedFiles { get; set; }

        [DataMember]
        public int LegacyVideoCount { get; set; }

        [DataMember]
        public int BloatedH264Count { get; set; }

        [DataMember]
        public int UnprobedCount { get; set; }

        [DataMember]
        public int CorruptCount { get; set; }

        [DataMember]
        public long TotalBytes { get; set; }

        [DataMember]
        public long FlaggedBytes { get; set; }

        [DataMember]
        public long EstimatedSavingsBytes { get; set; }

        [DataMember]
        public Dictionary<string, int> ByVideoCodec { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        [DataMember]
        public Dictionary<string, int> ByAudioCodec { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        [DataMember]
        public Dictionary<string, int> ByContainer { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        [DataMember]
        public List<LibraryAuditItem> Items { get; set; } = new List<LibraryAuditItem>();

        [DataMember]
        public double ElapsedSeconds { get; set; }

        [DataMember]
        public string Message { get; set; }

        public void AddItem(LibraryAuditItem item, LibraryOptimizeFlag flag)
        {
            if (item == null)
            {
                return;
            }
            TotalFiles++;
            if (item.FileSizeBytes > 0)
            {
                TotalBytes += item.FileSizeBytes;
            }
            switch (flag)
            {
                case LibraryOptimizeFlag.LegacyVideo:
                    FlaggedFiles++;
                    LegacyVideoCount++;
                    if (item.FileSizeBytes > 0) FlaggedBytes += item.FileSizeBytes;
                    if (item.EstimatedSavingsBytes > 0) EstimatedSavingsBytes += item.EstimatedSavingsBytes;
                    break;
                case LibraryOptimizeFlag.BloatedH264:
                    FlaggedFiles++;
                    BloatedH264Count++;
                    if (item.FileSizeBytes > 0) FlaggedBytes += item.FileSizeBytes;
                    if (item.EstimatedSavingsBytes > 0) EstimatedSavingsBytes += item.EstimatedSavingsBytes;
                    break;
                case LibraryOptimizeFlag.Unprobed:
                    UnprobedCount++;
                    break;
                case LibraryOptimizeFlag.Corrupt:
                    CorruptCount++;
                    break;
            }
            Bump(ByVideoCodec, string.IsNullOrWhiteSpace(item.VideoCodec) ? "unknown" : item.VideoCodec.Trim().ToLowerInvariant());
            Bump(ByAudioCodec, string.IsNullOrWhiteSpace(item.AudioCodec) ? "none" : item.AudioCodec.Trim().ToLowerInvariant());
            Bump(ByContainer, string.IsNullOrWhiteSpace(item.Container) ? "unknown" : item.Container.Trim().ToLowerInvariant());
            Items.Add(item);
        }

        private static void Bump(Dictionary<string, int> map, string key)
        {
            int n;
            map.TryGetValue(key, out n);
            map[key] = n + 1;
        }

        /// <summary>
        /// A copy for the API. Administrators get the libraries and items (flagged first). Everyone else gets totals only,
        /// because items hold server file paths and titles from libraries that the user may not be allowed to see.
        /// </summary>
        public LibraryAuditReport ForApi(bool isAdmin, int limit, bool flaggedOnly)
        {
            var copy = (LibraryAuditReport)MemberwiseClone();
            copy.Items = new List<LibraryAuditItem>();
            if (!isAdmin)
            {
                copy.LibrariesAudited = new List<string>();
                return copy;
            }
            var all = Items ?? new List<LibraryAuditItem>();
            copy.Items.AddRange(all.FindAll(i => i != null && i.IsFlaggedForConversion));
            if (!flaggedOnly)
            {
                copy.Items.AddRange(all.FindAll(i => i != null && !i.IsFlaggedForConversion));
            }
            if (copy.Items.Count > limit)
            {
                copy.Items.RemoveRange(limit, copy.Items.Count - limit);
            }
            return copy;
        }

        public static string SerializeJson(LibraryAuditReport report)
        {
            if (report == null)
            {
                return "{}";
            }
            var serializer = new DataContractJsonSerializer(typeof(LibraryAuditReport), new DataContractJsonSerializerSettings
            {
                UseSimpleDictionaryFormat = true
            });
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, report);
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static LibraryAuditReport DeserializeJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }
            var serializer = new DataContractJsonSerializer(typeof(LibraryAuditReport), new DataContractJsonSerializerSettings
            {
                UseSimpleDictionaryFormat = true
            });
            using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
            {
                return (LibraryAuditReport)serializer.ReadObject(ms);
            }
        }
    }

    /// <summary>
    /// Pure read-only audit and classification logic for the Library Optimizer.
    /// Flags legacy video codecs (MPEG-2, VC-1, DivX/Xvid) and bloated H.264 files whose bitrate
    /// exceeds a sensible resolution-based budget, with estimated space savings. Never touches files.
    /// </summary>
    public static class LibraryOptimizerAuditor
    {
        // H.264 bloat thresholds (bits per second) by resolution tier.
        public const long H264BloatThresholdSdBps = 4_500_000;      // <= 576p (480p/576p)
        public const long H264BloatThreshold720pBps = 8_000_000;    // <= 720p
        public const long H264BloatThreshold1080pBps = 15_000_000;  // <= 1080p
        public const long H264BloatThreshold4kBps = 35_000_000;     // > 1080p (4K/UHD)

        // Estimated target bitrates (bps) for savings estimation.
        public const long TargetHevcSdBps = 1_500_000;
        public const long TargetHevc720pBps = 3_000_000;
        public const long TargetHevc1080pBps = 5_500_000;
        public const long TargetHevc4kBps = 15_000_000;

        public const long TargetH264SdBps = 2_500_000;
        public const long TargetH264720pBps = 5_000_000;
        public const long TargetH2641080pBps = 9_000_000;
        public const long TargetH2644kBps = 22_000_000;

        private static readonly HashSet<string> LegacyVideoCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mpeg2video",
            "mpeg2",
            "mpeg1video",
            "vc1",
            "wmv3",
            "mpeg4",
            "msmpeg4",
            "msmpeg4v1",
            "msmpeg4v2",
            "msmpeg4v3",
            "divx",
            "dx50",
            "xvid"
        };

        public static bool IsLegacyVideoCodec(string codec)
        {
            return !string.IsNullOrWhiteSpace(codec) && LegacyVideoCodecs.Contains(codec.Trim());
        }

        public static bool IsH264Codec(string codec)
        {
            var c = (codec ?? string.Empty).Trim();
            return string.Equals(c, "h264", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "avc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "avc1", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsHevcCodec(string codec)
        {
            var c = (codec ?? string.Empty).Trim();
            return string.Equals(c, "hevc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "h265", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "hvc1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "hev1", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsFillerLibrary(string libraryName, string configuredFillerLibraryName)
        {
            if (string.IsNullOrWhiteSpace(libraryName))
            {
                return false;
            }
            var filler = string.IsNullOrWhiteSpace(configuredFillerLibraryName) ? "Filler" : configuredFillerLibraryName.Trim();
            return string.Equals(libraryName.Trim(), filler, StringComparison.OrdinalIgnoreCase);
        }

        public static LibraryOptimizerVideoCodec ParseVideoCodec(string value)
        {
            var v = (value ?? string.Empty).Trim();
            if (string.Equals(v, "h264", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "x264", StringComparison.OrdinalIgnoreCase))
            {
                return LibraryOptimizerVideoCodec.H264;
            }
            return LibraryOptimizerVideoCodec.Hevc;
        }

        public static string FormatVideoCodec(LibraryOptimizerVideoCodec codec)
        {
            return codec == LibraryOptimizerVideoCodec.H264 ? "h264" : "hevc";
        }

        public static LibraryOptimizerAudioCodec ParseAudioCodec(string value)
        {
            var v = (value ?? string.Empty).Trim();
            if (string.Equals(v, "ac3", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "ac-3", StringComparison.OrdinalIgnoreCase))
            {
                return LibraryOptimizerAudioCodec.Ac3;
            }
            return LibraryOptimizerAudioCodec.Aac;
        }

        public static string FormatAudioCodec(LibraryOptimizerAudioCodec codec)
        {
            return codec == LibraryOptimizerAudioCodec.Ac3 ? "ac3" : "aac";
        }

        /// <summary>Returns the H.264 bloat threshold in bps for the given video dimensions.</summary>
        public static long GetH264BloatThresholdBps(int width, int height)
        {
            int tier = ResolutionTier(width, height);
            switch (tier)
            {
                case 0: return H264BloatThresholdSdBps;
                case 1: return H264BloatThreshold720pBps;
                case 2: return H264BloatThreshold1080pBps;
                default: return H264BloatThreshold4kBps;
            }
        }

        /// <summary>Returns the estimated output bitrate (bps) for savings estimation.</summary>
        public static long GetTargetBitrateBps(int width, int height, LibraryOptimizerVideoCodec targetCodec)
        {
            int tier = ResolutionTier(width, height);
            if (targetCodec == LibraryOptimizerVideoCodec.H264)
            {
                switch (tier)
                {
                    case 0: return TargetH264SdBps;
                    case 1: return TargetH264720pBps;
                    case 2: return TargetH2641080pBps;
                    default: return TargetH2644kBps;
                }
            }
            switch (tier)
            {
                case 0: return TargetHevcSdBps;
                case 1: return TargetHevc720pBps;
                case 2: return TargetHevc1080pBps;
                default: return TargetHevc4kBps;
            }
        }

        /// <summary>0 = SD (<=576p), 1 = 720p, 2 = 1080p, 3 = 4K/UHD.</summary>
        private static int ResolutionTier(int width, int height)
        {
            // Use both height and width so ultrawide 1920x800 is still classified as 1080p tier.
            if (height > 1200 || width > 2048) return 3;
            if (height > 760 || width > 1366) return 2;
            if (height > 576 || width > 960) return 1;
            return 0;
        }

        public static long EffectiveBitrateBps(MediaProbeInfo probe)
        {
            if (probe == null)
            {
                return 0;
            }
            if (probe.BitrateBps > 0)
            {
                return probe.BitrateBps;
            }
            if (probe.VideoBitrateBps > 0)
            {
                return probe.VideoBitrateBps;
            }
            if (probe.FileSizeBytes > 0 && probe.DurationSeconds > 0)
            {
                return (long)(probe.FileSizeBytes * 8.0 / probe.DurationSeconds);
            }
            return 0;
        }

        public static LibraryAuditItem Audit(
            MediaProbeInfo probe,
            LibraryOptimizerVideoCodec targetCodec,
            string itemId,
            string libraryName,
            string title,
            out LibraryOptimizeFlag flag)
        {
            var item = new LibraryAuditItem
            {
                ItemId = itemId,
                LibraryName = libraryName,
                Title = title,
                Path = probe?.Path
            };

            if (probe == null)
            {
                flag = LibraryOptimizeFlag.Unprobed;
                item.Flag = flag.ToString();
                item.Reason = "No probe information.";
                return item;
            }

            item.Container = FillerFormatAuditor.ContainerLabel(probe);
            item.VideoCodec = probe.VideoCodec;
            item.AudioCodec = probe.HasAudio ? probe.AudioCodec : null;
            if (probe.AudioCodecs != null && probe.AudioCodecs.Count > 0)
            {
                item.AudioCodecs = new List<string>(probe.AudioCodecs);
            }
            else if (probe.HasAudio && !string.IsNullOrWhiteSpace(probe.AudioCodec))
            {
                item.AudioCodecs.Add(probe.AudioCodec);
            }
            item.Width = probe.Width;
            item.Height = probe.Height;
            item.FileSizeBytes = probe.FileSizeBytes > 0 ? probe.FileSizeBytes : 0;
            item.DurationSeconds = Math.Round(probe.DurationSeconds, 3);
            item.BitrateBps = EffectiveBitrateBps(probe);
            item.AudioStreamCount = probe.AudioStreamCount > 0 ? probe.AudioStreamCount : (probe.HasAudio ? 1 : 0);
            item.SubtitleStreamCount = probe.SubtitleStreamCount;
            item.ChapterCount = probe.ChapterCount;

            if (!probe.FileExists || probe.FileSizeBytes == 0 || probe.ProbeFailed)
            {
                flag = LibraryOptimizeFlag.Corrupt;
                item.Flag = flag.ToString();
                item.Reason = !probe.FileExists
                    ? "File is missing."
                    : probe.FileSizeBytes == 0
                        ? "File is 0 bytes."
                        : "ffprobe failed" + (string.IsNullOrEmpty(probe.ProbeError) ? "." : ": " + probe.ProbeError);
                return item;
            }

            if (!probe.HasStreamMetadata || !probe.HasVideo || string.IsNullOrWhiteSpace(probe.VideoCodec))
            {
                flag = LibraryOptimizeFlag.Unprobed;
                item.Flag = flag.ToString();
                item.Reason = "No video stream metadata available.";
                return item;
            }

            if (IsLegacyVideoCodec(probe.VideoCodec))
            {
                flag = LibraryOptimizeFlag.LegacyVideo;
                item.Flag = flag.ToString();
                EstimateSavings(item, targetCodec);
                item.Reason = "Legacy video codec (" + probe.VideoCodec + "); recommend converting to " + FormatVideoCodec(targetCodec).ToUpperInvariant() + ".";
                return item;
            }

            if (IsH264Codec(probe.VideoCodec) && item.BitrateBps > 0 && item.Width > 0 && item.Height > 0)
            {
                long threshold = GetH264BloatThresholdBps(item.Width, item.Height);
                if (item.BitrateBps > threshold)
                {
                    flag = LibraryOptimizeFlag.BloatedH264;
                    item.Flag = flag.ToString();
                    EstimateSavings(item, targetCodec);
                    item.Reason = "Bloated H.264 (" + FormatMbps(item.BitrateBps) + " Mbps exceeds " + FormatMbps(threshold) + " Mbps budget for " + item.Width + "x" + item.Height + ").";
                    return item;
                }
            }

            flag = LibraryOptimizeFlag.None;
            item.Flag = flag.ToString();
            item.EstimatedOutputBytes = item.FileSizeBytes;
            item.EstimatedSavingsBytes = 0;
            item.Reason = "OK";
            return item;
        }

        private static void EstimateSavings(LibraryAuditItem item, LibraryOptimizerVideoCodec targetCodec)
        {
            if (item.FileSizeBytes <= 0 || item.DurationSeconds <= 0)
            {
                item.EstimatedOutputBytes = item.FileSizeBytes;
                item.EstimatedSavingsBytes = 0;
                return;
            }
            long targetBps = GetTargetBitrateBps(item.Width, item.Height, targetCodec);
            long estimated = (long)(targetBps * item.DurationSeconds / 8.0);
            if (estimated >= item.FileSizeBytes)
            {
                item.EstimatedOutputBytes = item.FileSizeBytes;
                item.EstimatedSavingsBytes = 0;
            }
            else
            {
                item.EstimatedOutputBytes = estimated;
                item.EstimatedSavingsBytes = item.FileSizeBytes - estimated;
            }
        }

        private static string FormatMbps(long bps)
        {
            return (bps / 1_000_000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
