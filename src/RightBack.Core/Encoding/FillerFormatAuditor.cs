using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RightBack.Core.Models;

namespace RightBack.Core.Encoding
{
    /// <summary>What we know about one filler clip, from Emby's media streams or ffprobe.</summary>
    public sealed class MediaProbeInfo
    {
        public string Path { get; set; }

        /// <summary>False when the file is missing on disk.</summary>
        public bool FileExists { get; set; } = true;

        /// <summary>File size in bytes, or -1 when unknown.</summary>
        public long FileSizeBytes { get; set; } = -1;

        /// <summary>File last write time (UTC ticks) from the same stat as FileSizeBytes; 0 = unknown.</summary>
        public long FileLastWriteUtcTicks { get; set; }

        /// <summary>False when no stream metadata is available yet (Emby has not probed the item).</summary>
        public bool HasStreamMetadata { get; set; }

        /// <summary>True when ffprobe ran and failed (non-zero exit, bad JSON, timeout).</summary>
        public bool ProbeFailed { get; set; }

        public string ProbeError { get; set; }

        /// <summary>Container name or names (ffprobe format_name, e.g. "mov,mp4,m4a", or Emby's Container).</summary>
        public string Container { get; set; }

        public bool HasVideo { get; set; }

        public string VideoCodec { get; set; }

        public string PixelFormat { get; set; }

        public bool IsInterlaced { get; set; }

        /// <summary>True for HDR10, HLG and Dolby Vision. Filled in by ffprobe only.</summary>
        public bool IsHdr { get; set; }

        /// <summary>True when the file asks players to rotate the picture. Filled in by ffprobe only.</summary>
        public bool IsRotated { get; set; }

        public string ColorPrimaries { get; set; }

        public string ColorTransfer { get; set; }

        public string ColorSpace { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        /// <summary>Sample aspect ratio numerator/denominator (1:1 = square pixels).</summary>
        public int SarNum { get; set; } = 1;

        public int SarDen { get; set; } = 1;

        public bool HasAudio { get; set; }

        public string AudioCodec { get; set; }

        public int? AudioChannels { get; set; }

        public int? AudioSampleRate { get; set; }

        public double DurationSeconds { get; set; }

        /// <summary>Overall media bitrate in bits per second (0 = unknown).</summary>
        public long BitrateBps { get; set; }

        /// <summary>Video stream bitrate in bits per second (0 = unknown).</summary>
        public long VideoBitrateBps { get; set; }

        /// <summary>Video frame rate in frames per second (0 = unknown).</summary>
        public double FrameRate { get; set; }

        /// <summary>All audio stream codecs present in the file.</summary>
        public List<string> AudioCodecs { get; set; } = new List<string>();

        public int AudioStreamCount { get; set; }

        public int SubtitleStreamCount { get; set; }

        public int ChapterCount { get; set; }

        /// <summary>True when the probe failed because ffprobe itself could not be started, which says nothing about the file.</summary>
        public bool ProbeToolMissing { get; set; }

        /// <summary>Maximum interval between consecutive video keyframes in seconds, when probed.</summary>
        public double? MaxKeyframeIntervalSeconds { get; set; }

        /// <summary>MP4 faststart: true = moov before mdat, false = mdat before moov, null = not checked/unknown.</summary>
        public bool? HasFastStart { get; set; }

        /// <summary>Where the metadata came from: "emby" or "ffprobe".</summary>
        public string Source { get; set; }
    }

    public enum FillerAuditStatus
    {
        UniversalOk = 0,
        NeedsRemux = 1,
        NeedsReencode = 2,
        Unprobed = 3,
        Corrupt = 4
    }

    public sealed class FillerAuditResult
    {
        public string ItemId { get; set; }

        public string Path { get; set; }

        public string ProfileName { get; set; }

        public FillerAuditStatus Status { get; set; }

        public List<string> Reasons { get; set; } = new List<string>();

        /// <summary>Planned output size for a re-encode (never larger than the source).</summary>
        public int TargetWidth { get; set; }

        public int TargetHeight { get; set; }

        public string Container { get; set; }

        public string VideoCodec { get; set; }

        public string PixelFormat { get; set; }

        public string AudioCodec { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        public double DurationSeconds { get; set; }
    }

    public sealed class FillerAuditSummary
    {
        public int Total { get; set; }

        public int UniversalOk { get; set; }

        public int NeedsRemux { get; set; }

        public int NeedsReencode { get; set; }

        public int Unprobed { get; set; }

        public int Corrupt { get; set; }

        public Dictionary<string, int> ByContainer { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> ByVideoCodec { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, int> ByAudioCodec { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public void Add(FillerAuditResult r, MediaProbeInfo probe)
        {
            Total++;
            switch (r.Status)
            {
                case FillerAuditStatus.UniversalOk: UniversalOk++; break;
                case FillerAuditStatus.NeedsRemux: NeedsRemux++; break;
                case FillerAuditStatus.NeedsReencode: NeedsReencode++; break;
                case FillerAuditStatus.Unprobed: Unprobed++; break;
                case FillerAuditStatus.Corrupt: Corrupt++; break;
            }
            if (probe != null && probe.HasStreamMetadata)
            {
                Bump(ByContainer, FillerFormatAuditor.ContainerLabel(probe));
                Bump(ByVideoCodec, string.IsNullOrEmpty(probe.VideoCodec) ? "none" : probe.VideoCodec.ToLowerInvariant());
                Bump(ByAudioCodec, probe.HasAudio ? (string.IsNullOrEmpty(probe.AudioCodec) ? "unknown" : probe.AudioCodec.ToLowerInvariant()) : "none");
            }
        }

        private static void Bump(Dictionary<string, int> d, string key)
        {
            int n;
            d.TryGetValue(key ?? "unknown", out n);
            d[key ?? "unknown"] = n + 1;
        }
    }

    /// <summary>Target profiles for the compatibility audit, including the UniversalMp4 default.</summary>
    public static class FillerCompatProfiles
    {
        public const string DefaultName = "UniversalMp4";

        public static readonly string[] AllowedNames = { "UniversalMp4", "Fs42CrtSd", "NostalgexHd720", "NostalgexHd1080", "DirectEmby" };

        /// <summary>UniversalMp4 keeps the native resolution (no profile cap) and never upscales.</summary>
        public static FillerEncodingProfile UniversalMp4()
        {
            return new FillerEncodingProfile { Name = "UniversalMp4", MaxWidth = int.MaxValue, MaxHeight = int.MaxValue };
        }

        public static bool IsAllowed(string name)
        {
            foreach (var n in AllowedNames)
            {
                if (string.Equals(n, (name ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Returns the profile, or UniversalMp4 when the name is blank or unknown.</summary>
        public static FillerEncodingProfile Resolve(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || !IsAllowed(name))
            {
                return UniversalMp4();
            }
            if (string.Equals(name.Trim(), "UniversalMp4", StringComparison.OrdinalIgnoreCase))
            {
                return UniversalMp4();
            }
            return FillerEncodingProfile.ByName(name);
        }
    }

    /// <summary>
    /// Classifies filler clips against the universal playback baseline:
    /// MP4 container, H.264 yuv420p progressive video, AAC (or no) audio, within the profile cap.
    /// Pure logic: never touches files.
    /// </summary>
    public static class FillerFormatAuditor
    {
        public static FillerAuditResult Audit(MediaProbeInfo probe, FillerEncodingProfile profile, string itemId = null)
        {
            profile = profile ?? FillerCompatProfiles.UniversalMp4();
            var r = new FillerAuditResult
            {
                ItemId = itemId,
                Path = probe?.Path,
                ProfileName = profile.Name
            };
            if (probe == null)
            {
                r.Status = FillerAuditStatus.Unprobed;
                r.Reasons.Add("No probe information.");
                return r;
            }
            r.Container = ContainerLabel(probe);
            r.VideoCodec = probe.VideoCodec;
            r.PixelFormat = probe.PixelFormat;
            r.AudioCodec = probe.HasAudio ? probe.AudioCodec : null;
            r.Width = probe.Width;
            r.Height = probe.Height;
            r.DurationSeconds = probe.DurationSeconds;

            if (!probe.FileExists)
            {
                r.Status = FillerAuditStatus.Corrupt;
                r.Reasons.Add("File is missing.");
                return r;
            }
            if (probe.FileSizeBytes == 0)
            {
                r.Status = FillerAuditStatus.Corrupt;
                r.Reasons.Add("File is 0 bytes.");
                return r;
            }
            if (probe.ProbeFailed)
            {
                r.Status = FillerAuditStatus.Corrupt;
                r.Reasons.Add("ffprobe failed" + (string.IsNullOrEmpty(probe.ProbeError) ? "." : ": " + probe.ProbeError));
                return r;
            }
            if (!probe.HasStreamMetadata)
            {
                r.Status = FillerAuditStatus.Unprobed;
                r.Reasons.Add("No stream metadata yet; probe with ffprobe.");
                return r;
            }
            if (!probe.HasVideo || string.IsNullOrEmpty(probe.VideoCodec))
            {
                r.Status = FillerAuditStatus.Corrupt;
                r.Reasons.Add("No readable video stream.");
                return r;
            }
            if (probe.DurationSeconds <= 0)
            {
                r.Status = FillerAuditStatus.Corrupt;
                r.Reasons.Add("Duration is missing or not positive.");
                return r;
            }

            bool codecOk = IsCodec(probe.VideoCodec, "h264");
            bool pixOk = string.IsNullOrEmpty(probe.PixelFormat)
                ? false
                : string.Equals(probe.PixelFormat.Trim(), "yuv420p", StringComparison.OrdinalIgnoreCase);
            bool progressive = !probe.IsInterlaced;
            bool audioOk = !probe.HasAudio || IsCodec(probe.AudioCodec, "aac");
            bool mp4 = IsMp4(probe);
            bool sizeKnown = probe.Width > 0 && probe.Height > 0;
            bool anamorphic = probe.SarNum > 0 && probe.SarDen > 0 && probe.SarNum != probe.SarDen;

            ScaledDimensions target = null;
            if (sizeKnown)
            {
                target = NoUpscaleCalculator.Calculate(new VideoDimensions(probe.Width, probe.Height, Math.Max(1, probe.SarNum), Math.Max(1, probe.SarDen)), profile.MaxWidth, profile.MaxHeight);
                r.TargetWidth = target.Width;
                r.TargetHeight = target.Height;
            }
            bool fits = sizeKnown && !anamorphic && probe.Width <= profile.MaxWidth && probe.Height <= profile.MaxHeight;

            if (!codecOk) r.Reasons.Add("Video codec is " + probe.VideoCodec + ", not H.264.");
            if (!pixOk) r.Reasons.Add("Pixel format is " + (string.IsNullOrEmpty(probe.PixelFormat) ? "unknown" : probe.PixelFormat) + ", not yuv420p.");
            if (!progressive) r.Reasons.Add("Video is interlaced (needs yadif deinterlacing).");
            if (!audioOk) r.Reasons.Add("Audio codec is " + (probe.AudioCodec ?? "unknown") + ", not AAC.");
            if (!sizeKnown) r.Reasons.Add("Video size is unknown.");
            else if (!fits) r.Reasons.Add(anamorphic
                ? "Anamorphic (non-square pixels); convert to square pixels without upscaling."
                : "Resolution " + probe.Width + "x" + probe.Height + " exceeds " + profile.Name + " limit " + profile.MaxWidth + "x" + profile.MaxHeight + "; scale down.");

            bool streamsOk = codecOk && pixOk && progressive && audioOk && fits;
            // Pixel format unknown, but nothing else is wrong: we can't call it OK or bad yet. Ask for ffprobe.
            if (string.IsNullOrEmpty(probe.PixelFormat) && codecOk && progressive && audioOk && fits && mp4)
            {
                r.Status = FillerAuditStatus.Unprobed;
                r.Reasons.Clear();
                r.Reasons.Add("Pixel format unknown; probe with ffprobe.");
                return r;
            }
            if (streamsOk && mp4 && probe.HasFastStart == false)
            {
                r.Status = FillerAuditStatus.NeedsRemux;
                r.Reasons.Add("missing_faststart: moov box is after mdat; stream-copy remux with +faststart.");
                return r;
            }
            if (streamsOk && mp4)
            {
                r.Status = FillerAuditStatus.UniversalOk;
                r.Reasons.Add("MP4, H.264 yuv420p progressive, " + (probe.HasAudio ? "AAC" : "no audio") + ", within " + profile.Name + ".");
                return r;
            }
            if (streamsOk)
            {
                r.Status = FillerAuditStatus.NeedsRemux;
                r.Reasons.Add("Container is " + r.Container + ", not MP4; stream-copy remux to .mp4 with +faststart.");
                return r;
            }
            r.Status = FillerAuditStatus.NeedsReencode;
            if (profile.NeverReencode)
            {
                r.Reasons.Add("Profile DirectEmby never re-encodes; convert manually or pick another profile.");
            }
            return r;
        }

        public static string ContainerLabel(MediaProbeInfo probe)
        {
            if (probe == null)
            {
                return "unknown";
            }
            var ext = Extension(probe.Path);
            if (!string.IsNullOrEmpty(ext))
            {
                return ext;
            }
            return string.IsNullOrEmpty(probe.Container) ? "unknown" : probe.Container.ToLowerInvariant();
        }

        /// <summary>True when the file is an MP4. The file extension decides when present; otherwise the container names.</summary>
        public static bool IsMp4(MediaProbeInfo probe)
        {
            var ext = Extension(probe.Path);
            if (!string.IsNullOrEmpty(ext))
            {
                return ext == "mp4" || ext == "m4v";
            }
            var c = (probe.Container ?? string.Empty).ToLowerInvariant();
            foreach (var part in c.Split(','))
            {
                if (part.Trim() == "mp4")
                {
                    return true;
                }
            }
            return false;
        }

        private static string Extension(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            try
            {
                var e = Path.GetExtension(path);
                return string.IsNullOrEmpty(e) ? null : e.TrimStart('.').ToLowerInvariant();
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static bool IsCodec(string codec, string wanted) => string.Equals(codec?.Trim(), wanted, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Builds ffmpeg arguments that write the converted clip to <paramref name="outputPath"/>.
        /// Remux: stream copy. Re-encode: H.264 yuv420p, yadif when interlaced, scale down only when
        /// over the profile cap (never upscale), AAC stereo 48 kHz, +faststart, one thread.
        /// </summary>
        public static string BuildConvertArguments(MediaProbeInfo probe, FillerAuditResult audit, FillerEncodingProfile profile, string outputPath)
        {
            return BuildConvertArguments(probe, audit, profile, outputPath, null);
        }

        /// <summary>
        /// v1.7.0: same as the overload above, but the H.264 encode can run on the GPU (NVENC, QSV or VAAPI) when
        /// <paramref name="hwAccel"/> resolves to one. The size rules are identical (filters run on the CPU first, so
        /// the clip is never upscaled); with <c>null</c>, Software or Auto it is the old libx264 command.
        /// </summary>
        public static string BuildConvertArguments(MediaProbeInfo probe, FillerAuditResult audit, FillerEncodingProfile profile, string outputPath, RightBack.Core.LiveTv.HardwareAccelResolution hwAccel, RightBack.Core.LiveTv.FillerLoudnessSettings fillerLoudness = null)
        {
            profile = profile ?? FillerCompatProfiles.UniversalMp4();
            var q = (char)34;
            var sb = new StringBuilder();
            var hw = hwAccel != null ? hwAccel.EffectiveMode : RightBack.Core.LiveTv.HardwareAccelMode.Software;
            if (audit.Status == FillerAuditStatus.NeedsRemux || hw == RightBack.Core.LiveTv.HardwareAccelMode.Auto)
            {
                hw = RightBack.Core.LiveTv.HardwareAccelMode.Software;
            }
            var device = RightBack.Core.LiveTv.HardwareAccelPlanner.NormalizeVaapiDevicePath(hwAccel?.VaapiDevicePath);
            sb.Append("-hide_banner -nostdin -y -threads 1");
            if (hw == RightBack.Core.LiveTv.HardwareAccelMode.Vaapi)
            {
                sb.Append(" -vaapi_device ").Append(Quote(device));
            }
            else if (hw == RightBack.Core.LiveTv.HardwareAccelMode.Qsv)
            {
                sb.Append(" -init_hw_device vaapi=va:").Append(Quote(device));
                sb.Append(" -init_hw_device qsv=hw@va -filter_hw_device hw");
            }
            sb.Append(" -i ").Append(Quote(probe.Path));
            sb.Append(" -map 0:v:0 -map 0:a:0?");
            if (audit.Status == FillerAuditStatus.NeedsRemux)
            {
                sb.Append(" -c copy -movflags +faststart ").Append(Quote(outputPath));
                return sb.ToString();
            }
            var filters = new List<string>();
            if (probe.IsInterlaced)
            {
                filters.Add("yadif=0");
            }
            int w = audit.TargetWidth > 0 ? audit.TargetWidth : probe.Width;
            int h = audit.TargetHeight > 0 ? audit.TargetHeight : probe.Height;
            bool anamorphic = probe.SarNum > 0 && probe.SarDen > 0 && probe.SarNum != probe.SarDen;
            if (probe.Width > 0 && probe.Height > 0 && (w != probe.Width || h != probe.Height || anamorphic))
            {
                // Never scale above the source size.
                w = Math.Min(w, anamorphic ? int.MaxValue : probe.Width);
                h = Math.Min(h, probe.Height);
                filters.Add("scale=" + w.ToString(CultureInfo.InvariantCulture) + ":" + h.ToString(CultureInfo.InvariantCulture));
                filters.Add("setsar=1");
            }
            var uploadTail = RightBack.Core.LiveTv.ChannelBugFilterBuilder.GetHardwareUploadFilterTail(hw);
            if (!string.IsNullOrEmpty(uploadTail))
            {
                filters.Add(uploadTail);
            }
            if (filters.Count > 0)
            {
                sb.Append(" -vf ").Append(q).Append(string.Join(",", filters)).Append(q);
            }
            sb.Append(BuildFillerVideoEncoderArguments(hw, profile.Crf));
            sb.Append(" -threads 1");
            if (probe.HasAudio)
            {
                var af = RightBack.Core.LiveTv.FillerLoudnessFilter.BuildFillerConvertAudioFilter(fillerLoudness);
                if (!string.IsNullOrEmpty(af))
                {
                    sb.Append(" -af ").Append(q).Append(af).Append(q);
                }
                sb.Append(" -c:a aac -b:a 160k -ac 2 -ar 48000");
            }
            else
            {
                sb.Append(" -an");
            }
            sb.Append(" -movflags +faststart ").Append(Quote(outputPath));
            return sb.ToString();
        }

        /// <summary>
        /// Video encoder arguments of the Filler converter. Software keeps the exact v1.1 text
        /// (libx264 veryfast, CRF, yuv420p); the GPU encoders map the same CRF to their constant-quality setting.
        /// </summary>
        public static string BuildFillerVideoEncoderArguments(RightBack.Core.LiveTv.HardwareAccelMode hw, int crf)
        {
            var c = crf.ToString(CultureInfo.InvariantCulture);
            switch (hw)
            {
                case RightBack.Core.LiveTv.HardwareAccelMode.Nvenc:
                    return " -c:v h264_nvenc -preset p4 -rc vbr -cq " + c + " -b:v 0 -pix_fmt yuv420p";
                case RightBack.Core.LiveTv.HardwareAccelMode.Qsv:
                    return " -c:v h264_qsv -preset medium -global_quality " + c;
                case RightBack.Core.LiveTv.HardwareAccelMode.Vaapi:
                    return " -c:v h264_vaapi -qp " + c;
                default:
                    return " -c:v libx264 -preset veryfast -crf " + c + " -pix_fmt yuv420p";
            }
        }

        /// <summary>Quotes one argument with Windows/CommandLineToArgvW rules (trailing backslashes doubled).</summary>
        public static string Quote(string path)
        {
            path = path ?? string.Empty;
            var sb = new StringBuilder();
            sb.Append('"');
            int slashes = 0;
            foreach (var ch in path)
            {
                if (ch == '\\')
                {
                    slashes++;
                    continue;
                }
                if (ch == '"')
                {
                    sb.Append('\\', slashes * 2 + 1);
                    sb.Append('"');
                    slashes = 0;
                    continue;
                }
                sb.Append('\\', slashes);
                slashes = 0;
                sb.Append(ch);
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }
    }
}
