using System;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Per-channel audio/subtitle track preferences and CEA-608 closed-caption options for Live TV segments (v1.9.0).
    /// </summary>
    public sealed class LiveTvTrackOptions
    {
        public static readonly LiveTvTrackOptions Default = new LiveTvTrackOptions();

        /// <summary>ISO-639 language code for preferred audio track (e.g. "eng", "spa", "jpn"). Blank = default track.</summary>
        public string PreferredAudioLanguage { get; set; }

        /// <summary>ISO-639 language code for preferred subtitle track (e.g. "eng", "spa"). Blank = off.</summary>
        public string PreferredSubtitleLanguage { get; set; }

        /// <summary>When true and a subtitle track/sidecar is selected, burn subtitles into the video frame.</summary>
        public bool BurnInSubtitles { get; set; }

        /// <summary>
        /// When true, preserve ATSC A/53 CEA-608/708 closed-caption SEI data (-a53cc 1 on libx264/NVENC)
        /// and copy/preserve subtitle/caption streams in MPEG-TS where supported.
        /// Note: analog Line 21 VBI insertion on composite NTSC CRTs still requires an external VBI inserter or
        /// composite hardware driver; -a53cc 1 handles digital ATSC/HD-CRT/MPEG-TS closed captions directly in ffmpeg.
        /// </summary>
        public bool EnableClosedCaptions608 { get; set; }

        /// <summary>Optional path to a sidecar .srt or .scc caption/subtitle file alongside the media item.</summary>
        public string SidecarSubtitlePath { get; set; }

        public static LiveTvTrackOptions FromChannel(VirtualChannelDefinition channel, bool enableClosedCaptions608, string sidecarSubtitlePath = null)
        {
            return new LiveTvTrackOptions
            {
                PreferredAudioLanguage = channel?.PreferredAudioLanguage,
                PreferredSubtitleLanguage = channel?.PreferredSubtitleLanguage,
                BurnInSubtitles = channel != null && channel.BurnInSubtitles,
                EnableClosedCaptions608 = enableClosedCaptions608,
                SidecarSubtitlePath = sidecarSubtitlePath
            };
        }
    }

    /// <summary>
    /// Host-free ffmpeg argument helpers for v1.9.0 multi-audio language mapping, subtitle selection,
    /// and CEA-608/ATSC A/53 closed-caption pass-through.
    /// </summary>
    public static class ClosedCaptionArgs
    {
        /// <summary>Sanitizes an ISO-639 language tag to lowercase ASCII letters/digits/hyphens (max 12 chars).</summary>
        public static string NormalizeLanguageCode(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            var sb = new StringBuilder();
            foreach (char c in value.Trim().ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')
                {
                    sb.Append(c);
                    if (sb.Length >= 12) break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Builds the audio stream mapping arguments for a segment.
        /// When a preferred audio language is set on a Content segment, maps the matching language first
        /// with optional fallback to 0:a:0? using ffmpeg's ":?" metadata optional syntax so missing languages
        /// never fail on ffmpeg 4.x through 7.x.
        /// </summary>
        public static string BuildAudioMapArguments(LiveTvTrackOptions options, SegmentKind segmentKind)
        {
            if (segmentKind != SegmentKind.Content || options == null)
            {
                return "-map 0:a:0?";
            }
            var lang = NormalizeLanguageCode(options.PreferredAudioLanguage);
            if (string.IsNullOrEmpty(lang))
            {
                return "-map 0:a:0?";
            }
            return "-map 0:a:m:language:" + lang + ":? -map 0:a:0?";
        }

        /// <summary>
        /// Builds optional subtitle stream mapping arguments when non-burn-in subtitles or CEA-608 copy are enabled.
        /// </summary>
        public static string BuildSubtitleMapArguments(
            LiveTvTrackOptions options,
            SegmentKind segmentKind,
            int sidecarInputIndex,
            Func<string, bool> fileExists = null)
        {
            if (segmentKind != SegmentKind.Content || options == null)
            {
                return string.Empty;
            }

            if (sidecarInputIndex > 0 && !options.BurnInSubtitles && HasSidecar(options.SidecarSubtitlePath, fileExists))
            {
                return " -map " + sidecarInputIndex + ":0 -c:s copy";
            }

            var subLang = NormalizeLanguageCode(options.PreferredSubtitleLanguage);
            if (!string.IsNullOrEmpty(subLang) && !options.BurnInSubtitles)
            {
                return " -map 0:s:m:language:" + subLang + ":? -c:s copy";
            }

            if (options.EnableClosedCaptions608 && !options.BurnInSubtitles)
            {
                return " -map 0:s:0? -c:s copy";
            }

            return string.Empty;
        }

        /// <summary>
        /// Builds a software subtitles burn-in filter snippet when BurnInSubtitles is true on a Content segment.
        /// </summary>
        public static string BuildBurnInSubtitleFilter(LiveTvTrackOptions options, string mediaPath, SegmentKind segmentKind, Func<string, bool> fileExists = null)
        {
            if (segmentKind != SegmentKind.Content || options == null || !options.BurnInSubtitles)
            {
                return string.Empty;
            }
            var subLang = NormalizeLanguageCode(options.PreferredSubtitleLanguage);
            string targetPath = HasSidecar(options.SidecarSubtitlePath, fileExists)
                ? options.SidecarSubtitlePath
                : (!string.IsNullOrEmpty(subLang) ? mediaPath : null);
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                return string.Empty;
            }
            var escaped = targetPath.Replace("\\", "\\\\").Replace(":", "\\:").Replace("'", "\\'");
            return "subtitles='" + escaped + "'";
        }

        /// <summary>
        /// Appends -a53cc 1 for encoders that support ATSC A/53 CEA-608/708 SEI closed-caption pass-through
        /// (libx264 and h264_nvenc). VAAPI and QSV are omitted to avoid invalid-option failures on builds without it.
        /// </summary>
        public static void AppendVideoCaptionFlags(StringBuilder sb, HardwareAccelMode effectiveHw, bool enableClosedCaptions608)
        {
            if (sb == null || !enableClosedCaptions608)
            {
                return;
            }
            if (effectiveHw == HardwareAccelMode.Software || effectiveHw == HardwareAccelMode.Nvenc)
            {
                sb.Append(" -a53cc 1");
            }
        }

        public static bool HasSidecar(string path, Func<string, bool> fileExists)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var check = fileExists ?? System.IO.File.Exists;
            return check(path);
        }
    }
}
