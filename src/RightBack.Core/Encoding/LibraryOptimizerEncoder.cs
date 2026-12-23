using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Encoding
{
    public sealed class LibraryOptimizerOptions
    {
        public LibraryOptimizerVideoCodec VideoCodec { get; set; } = LibraryOptimizerVideoCodec.Hevc;

        public LibraryOptimizerAudioCodec AudioCodec { get; set; } = LibraryOptimizerAudioCodec.Aac;

        public int KeyframeIntervalSeconds { get; set; } = 2;

        public int HevcCrf { get; set; } = 22;

        public int H264Crf { get; set; } = 20;

        public HardwareAccelResolution HardwareAccel { get; set; }
    }

    /// <summary>
    /// Builds ffmpeg conversion commands and verifies converted temp files for the Library Optimizer.
    /// - Outputs HEVC by default (H.264 optional), AAC or AC-3 audio.
    /// - Keeps audio tracks that are already compatible (AAC or AC-3).
    /// - Keeps all subtitles and chapters.
    /// - Forces keyframes every 2 seconds.
    /// - Never upscales resolution.
    /// </summary>
    public static class LibraryOptimizerEncoder
    {
        public static bool IsCompatibleAudioCodec(string codec)
        {
            var c = (codec ?? string.Empty).Trim();
            return string.Equals(c, "aac", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "ac3", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c, "ac-3", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when every audio stream in the source is already AAC or AC-3 (or there is no audio).</summary>
        public static bool ShouldCopyAudio(MediaProbeInfo probe)
        {
            if (probe == null || !probe.HasAudio)
            {
                return true;
            }
            if (probe.AudioCodecs != null && probe.AudioCodecs.Count > 0)
            {
                foreach (var c in probe.AudioCodecs)
                {
                    if (!IsCompatibleAudioCodec(c))
                    {
                        return false;
                    }
                }
                return true;
            }
            return IsCompatibleAudioCodec(probe.AudioCodec);
        }

        public static string BuildConvertArguments(MediaProbeInfo probe, LibraryOptimizerOptions options, string outputPath)
        {
            if (probe == null) throw new ArgumentNullException(nameof(probe));
            options = options ?? new LibraryOptimizerOptions();
            int kf = Math.Max(1, options.KeyframeIntervalSeconds);
            var q = (char)34;
            var sb = new StringBuilder();

            var hw = options.HardwareAccel != null ? options.HardwareAccel.EffectiveMode : HardwareAccelMode.Software;
            if (hw == HardwareAccelMode.Auto)
            {
                hw = HardwareAccelMode.Software;
            }
            var device = HardwareAccelPlanner.NormalizeVaapiDevicePath(options.HardwareAccel?.VaapiDevicePath);

            sb.Append("-hide_banner -nostdin -y -threads 2");
            if (hw == HardwareAccelMode.Vaapi)
            {
                sb.Append(" -vaapi_device ").Append(FillerFormatAuditor.Quote(device));
            }
            else if (hw == HardwareAccelMode.Qsv)
            {
                sb.Append(" -init_hw_device vaapi=va:").Append(FillerFormatAuditor.Quote(device));
                sb.Append(" -init_hw_device qsv=hw@va -filter_hw_device hw");
            }

            sb.Append(" -i ").Append(FillerFormatAuditor.Quote(probe.Path));
            // Map primary video, all audio streams, all subtitle streams, and all chapters.
            sb.Append(" -map 0:v:0 -map 0:a? -map 0:s? -map_chapters 0");

            var filters = new List<string>();
            if (probe.IsInterlaced)
            {
                filters.Add("yadif=0");
            }
            bool anamorphic = probe.SarNum > 0 && probe.SarDen > 0 && probe.SarNum != probe.SarDen;
            if (anamorphic && probe.Width > 0 && probe.Height > 0)
            {
                var target = NoUpscaleCalculator.Calculate(new VideoDimensions(probe.Width, probe.Height, probe.SarNum, probe.SarDen), probe.Width, probe.Height);
                int w = Math.Min(target.Width, probe.Width);
                int h = Math.Min(target.Height, probe.Height);
                filters.Add("scale=" + w.ToString(CultureInfo.InvariantCulture) + ":" + h.ToString(CultureInfo.InvariantCulture));
                filters.Add("setsar=1");
            }
            var uploadTail = ChannelBugFilterBuilder.GetHardwareUploadFilterTail(hw);
            if (!string.IsNullOrEmpty(uploadTail))
            {
                filters.Add(uploadTail);
            }
            if (filters.Count > 0)
            {
                sb.Append(" -vf ").Append(q).Append(string.Join(",", filters)).Append(q);
            }

            sb.Append(BuildVideoEncoderArguments(options.VideoCodec, hw, options));
            sb.Append(" -force_key_frames ").Append(q).Append("expr:gte(t,n_forced*").Append(kf.ToString(CultureInfo.InvariantCulture)).Append(")").Append(q);

            if (!probe.HasAudio)
            {
                sb.Append(" -an");
            }
            else if (ShouldCopyAudio(probe))
            {
                sb.Append(" -c:a copy");
            }
            else if (options.AudioCodec == LibraryOptimizerAudioCodec.Ac3)
            {
                sb.Append(" -c:a ac3 -b:a 384k");
            }
            else
            {
                sb.Append(" -c:a aac -b:a 192k");
            }

            sb.Append(" -c:s copy ");
            sb.Append(FillerFormatAuditor.Quote(outputPath));
            return sb.ToString();
        }

        public static string BuildVideoEncoderArguments(LibraryOptimizerVideoCodec codec, HardwareAccelMode hw, LibraryOptimizerOptions options)
        {
            options = options ?? new LibraryOptimizerOptions();
            if (codec == LibraryOptimizerVideoCodec.H264)
            {
                var crf = options.H264Crf.ToString(CultureInfo.InvariantCulture);
                switch (hw)
                {
                    case HardwareAccelMode.Nvenc:
                        return " -c:v h264_nvenc -preset p4 -rc vbr -cq " + crf + " -b:v 0 -pix_fmt yuv420p";
                    case HardwareAccelMode.Qsv:
                        return " -c:v h264_qsv -preset medium -global_quality " + crf;
                    case HardwareAccelMode.Vaapi:
                        return " -c:v h264_vaapi -qp " + crf;
                    default:
                        return " -c:v libx264 -preset medium -crf " + crf + " -pix_fmt yuv420p";
                }
            }

            var hevcCrf = options.HevcCrf.ToString(CultureInfo.InvariantCulture);
            switch (hw)
            {
                case HardwareAccelMode.Nvenc:
                    return " -c:v hevc_nvenc -preset p4 -rc vbr -cq " + hevcCrf + " -b:v 0 -pix_fmt yuv420p";
                case HardwareAccelMode.Qsv:
                    return " -c:v hevc_qsv -preset medium -global_quality " + hevcCrf;
                case HardwareAccelMode.Vaapi:
                    return " -c:v hevc_vaapi -qp " + hevcCrf;
                default:
                    return " -c:v libx265 -preset medium -crf " + hevcCrf + " -pix_fmt yuv420p";
            }
        }

        /// <summary>
        /// Verifies a converted temp file before replacing the original:
        /// duration, video/audio codecs, resolution (no upscale), audio/subtitle/chapter track counts,
        /// and keyframe spacing.
        /// </summary>
        public static FillerConvertVerification Verify(
            bool tempExists,
            long tempSizeBytes,
            MediaProbeInfo temp,
            MediaProbeInfo original,
            LibraryOptimizerOptions options = null)
        {
            options = options ?? new LibraryOptimizerOptions();
            if (!tempExists)
            {
                return FillerConvertVerification.Fail("Temp file does not exist.");
            }
            if (tempSizeBytes <= 0)
            {
                return FillerConvertVerification.Fail("Temp file is empty.");
            }
            if (temp == null || temp.ProbeFailed || !temp.HasStreamMetadata)
            {
                return FillerConvertVerification.Fail("Temp file could not be probed.");
            }
            if (!temp.HasVideo || string.IsNullOrWhiteSpace(temp.VideoCodec))
            {
                return FillerConvertVerification.Fail("Temp file has no video stream.");
            }

            bool videoCodecOk = options.VideoCodec == LibraryOptimizerVideoCodec.H264
                ? LibraryOptimizerAuditor.IsH264Codec(temp.VideoCodec)
                : LibraryOptimizerAuditor.IsHevcCodec(temp.VideoCodec);
            if (!videoCodecOk)
            {
                return FillerConvertVerification.Fail("Temp video codec is " + temp.VideoCodec + ", expected " + LibraryOptimizerAuditor.FormatVideoCodec(options.VideoCodec) + ".");
            }

            if (temp.IsInterlaced)
            {
                return FillerConvertVerification.Fail("Temp video is interlaced.");
            }

            if (temp.DurationSeconds <= 0)
            {
                return FillerConvertVerification.Fail("Temp duration is not positive.");
            }

            if (original != null)
            {
                if (original.DurationSeconds > 0)
                {
                    double tol = FillerConvertVerifier.DurationTolerance(original.DurationSeconds);
                    if (Math.Abs(temp.DurationSeconds - original.DurationSeconds) > tol + 1e-6)
                    {
                        return FillerConvertVerification.Fail("Temp duration " + temp.DurationSeconds.ToString("0.###", CultureInfo.InvariantCulture)
                            + "s differs from original " + original.DurationSeconds.ToString("0.###", CultureInfo.InvariantCulture)
                            + "s by more than " + tol.ToString("0.###", CultureInfo.InvariantCulture) + "s.");
                    }
                }

                if (original.Width > 0 && original.Height > 0)
                {
                    if (temp.Width <= 0 || temp.Height <= 0)
                    {
                        return FillerConvertVerification.Fail("Temp video resolution is unknown.");
                    }
                    if (temp.Width > original.Width || temp.Height > original.Height)
                    {
                        return FillerConvertVerification.Fail("Temp resolution " + temp.Width + "x" + temp.Height
                            + " is larger than original " + original.Width + "x" + original.Height + " (upscaling is not allowed).");
                    }
                }

                int origAudio = original.AudioStreamCount > 0 ? original.AudioStreamCount : (original.HasAudio ? 1 : 0);
                int tempAudio = temp.AudioStreamCount > 0 ? temp.AudioStreamCount : (temp.HasAudio ? 1 : 0);
                if (origAudio > 0 && tempAudio < origAudio)
                {
                    return FillerConvertVerification.Fail("Temp file has " + tempAudio + " audio track(s), expected at least " + origAudio + ".");
                }

                if (original.SubtitleStreamCount > 0 && temp.SubtitleStreamCount < original.SubtitleStreamCount)
                {
                    return FillerConvertVerification.Fail("Temp file has " + temp.SubtitleStreamCount + " subtitle track(s), expected at least " + original.SubtitleStreamCount + ".");
                }

                if (original.ChapterCount > 0 && temp.ChapterCount < original.ChapterCount)
                {
                    return FillerConvertVerification.Fail("Temp file has " + temp.ChapterCount + " chapter(s), expected at least " + original.ChapterCount + ".");
                }
            }

            if (temp.HasAudio)
            {
                if (temp.AudioCodecs != null && temp.AudioCodecs.Count > 0)
                {
                    foreach (var c in temp.AudioCodecs)
                    {
                        if (!IsCompatibleAudioCodec(c))
                        {
                            return FillerConvertVerification.Fail("Temp audio codec '" + c + "' is not compatible (expected AAC or AC-3).");
                        }
                    }
                }
                else if (!IsCompatibleAudioCodec(temp.AudioCodec))
                {
                    return FillerConvertVerification.Fail("Temp audio codec '" + (temp.AudioCodec ?? "unknown") + "' is not compatible (expected AAC or AC-3).");
                }
            }

            if (!temp.MaxKeyframeIntervalSeconds.HasValue)
            {
                return FillerConvertVerification.Fail("Temp keyframe spacing could not be checked.");
            }
            double maxAllowed = Math.Max(1, options.KeyframeIntervalSeconds) + 1.0;
            if (temp.MaxKeyframeIntervalSeconds.Value > maxAllowed + 1e-6)
            {
                return FillerConvertVerification.Fail("Temp max keyframe interval " + temp.MaxKeyframeIntervalSeconds.Value.ToString("0.###", CultureInfo.InvariantCulture)
                    + "s exceeds allowed " + maxAllowed.ToString("0.###", CultureInfo.InvariantCulture) + "s.");
            }

            return FillerConvertVerification.Pass("Temp file verified: codec, resolution, duration, tracks, and keyframe spacing OK.");
        }
    }
}
