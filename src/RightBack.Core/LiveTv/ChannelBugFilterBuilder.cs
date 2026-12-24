using System;
using System.Globalization;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Pure ffmpeg filter_complex builder for on-screen channel bugs / watermarks.
    /// Composes cleanly with both default HD scaling and CRT NTSC 720x480 (SAR 8:9, DAR 4:3) scaling,
    /// and with VAAPI / QSV hardware upload tails.
    /// </summary>
    public static class ChannelBugFilterBuilder
    {
        /// <summary>
        /// Decides whether the channel bug should be composited onto this broadcast segment.
        /// Safely returns false when disabled, path is blank or missing on disk, or during commercial/bumper filler
        /// when <see cref="ChannelBugConfig.HideDuringBreaks"/> is true.
        /// </summary>
        public static bool ShouldApply(ChannelBugConfig bug, SegmentKind segmentKind, Func<string, bool> fileExists = null)
        {
            if (bug == null || !bug.Enabled || string.IsNullOrWhiteSpace(bug.ImagePath))
            {
                return false;
            }
            if (bug.HideDuringBreaks && segmentKind == SegmentKind.Filler)
            {
                return false;
            }
            if (fileExists != null)
            {
                try
                {
                    if (!fileExists(bug.ImagePath))
                    {
                        return false;
                    }
                }
                catch (Exception)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Returns the ffmpeg overlay x=...:y=... coordinate expression for the given corner and margin.</summary>
        public static string GetOverlayCoordinates(string corner, int marginPx)
        {
            int m = Math.Max(ChannelBugConfig.MinMarginPx, Math.Min(ChannelBugConfig.MaxMarginPx, marginPx));
            var ms = m.ToString(CultureInfo.InvariantCulture);
            switch (ChannelBugConfig.NormalizeCorner(corner))
            {
                case ChannelBugConfig.CornerTopLeft:
                    return "x=" + ms + ":y=" + ms;
                case ChannelBugConfig.CornerTopRight:
                    return "x=W-w-" + ms + ":y=" + ms;
                case ChannelBugConfig.CornerBottomLeft:
                    return "x=" + ms + ":y=H-h-" + ms;
                case ChannelBugConfig.CornerBottomRight:
                default:
                    return "x=W-w-" + ms + ":y=H-h-" + ms;
            }
        }

        /// <summary>
        /// Builds the complete -filter_complex expression outputting <c>[vout]</c>.
        /// Expects input 0 to be the media video stream and input 1 to be the bug PNG/WebP image.
        /// </summary>
        public static string BuildFilterComplex(
            ChannelBugConfig bug,
            LiveTvStreamProfile profile = LiveTvStreamProfile.Default,
            HardwareAccelMode effectiveHwMode = HardwareAccelMode.Software,
            HdCrtSettings hdCrt = null)
        {
            if (bug == null)
            {
                throw new ArgumentNullException(nameof(bug));
            }

            var ci = CultureInfo.InvariantCulture;
            var opacity = bug.Opacity.ToString("0.##", ci);
            var coords = GetOverlayCoordinates(bug.NormalizedCorner, bug.MarginPx);
            var enable = bug.HideAfterSeconds > 0
                ? ":enable='lt(t," + bug.HideAfterSeconds.ToString(ci) + ")'"
                : string.Empty;
            var hwTail = GetHardwareUploadFilterTail(effectiveHwMode);

            var sb = new StringBuilder();
            if (profile == LiveTvStreamProfile.HdCrt)
            {
                // v1.7.0: HD CRT frame (1080i / 720p / 480p). The bug is overlaid on the progressive frame; the fields are woven
                // afterwards (tinterlace), so the bug never combs. For 480p the stored pixels are 32:27 wide, so the bug height is
                // stretched to keep its shape on a 16:9 screen.
                hdCrt = hdCrt ?? HdCrtSettings.Default;
                int bugW = HdCrtProfile.BugWidthPx(hdCrt.Mode, bug.WidthPercent);
                var hdBugHeight = hdCrt.Mode == HdCrtResolutionMode.P480p
                    ? "trunc(" + bugW.ToString(ci) + "*32/27*ih/iw/2)*2"
                    : "-2";
                sb.Append("[0:v]").Append(HdCrtProfile.BuildFrameFilter(hdCrt, effectiveHwMode)).Append("[base];");
                sb.Append("[1:v]format=rgba,colorchannelmixer=aa=").Append(opacity)
                  .Append(",scale=w=").Append(bugW.ToString(ci)).Append(":h='").Append(hdBugHeight).Append("'[bug];");
                sb.Append("[base][bug]overlay=").Append(coords)
                  .Append(":format=auto:eof_action=repeat").Append(enable);
                var interlaceTail = HdCrtProfile.BuildInterlaceTail(hdCrt, effectiveHwMode);
                if (!string.IsNullOrEmpty(interlaceTail))
                {
                    sb.Append(',').Append(interlaceTail);
                }
                if (!string.IsNullOrEmpty(hwTail))
                {
                    sb.Append(',').Append(hwTail);
                }
                sb.Append("[vout]");
            }
            else if (profile == LiveTvStreamProfile.CrtNtsc || profile == LiveTvStreamProfile.LowPower)
            {
                // CRT and low-power frames are always 720x480 with SAR 8:9 (4:3 DAR). Scale bug to even pixel width preserving aspect ratio.
                var frameFilter = profile == LiveTvStreamProfile.LowPower ? LowPowerProfile.VideoFilter : LiveTvFfmpegArgs.CrtVideoFilter;
                int bugWidthPx = Math.Max(16, ((LiveTvFfmpegArgs.CrtWidth * bug.WidthPercent / 100) / 2) * 2);
                sb.Append("[0:v]").Append(frameFilter).Append("[base];");
                sb.Append("[1:v]format=rgba,colorchannelmixer=aa=").Append(opacity)
                  .Append(",scale=w=").Append(bugWidthPx.ToString(ci)).Append(":h=-2[bug];");
                sb.Append("[base][bug]overlay=").Append(coords)
                  .Append(":format=auto:eof_action=repeat").Append(enable);
                if (!string.IsNullOrEmpty(hwTail))
                {
                    sb.Append(',').Append(hwTail);
                }
                sb.Append("[vout]");
            }
            else
            {
                // Default HD: scale bug dynamically to widthPercent% of main video width via scale2ref, preserving aspect ratio.
                sb.Append("[1:v]format=rgba,colorchannelmixer=aa=").Append(opacity).Append("[bug0];");
                sb.Append("[bug0][0:v]scale2ref=w=trunc(main_w*")
                  .Append(bug.WidthPercent.ToString(ci))
                  .Append("/100/2)*2:h=-2[bug][base];");
                sb.Append("[base][bug]overlay=").Append(coords)
                  .Append(":format=auto:eof_action=repeat").Append(enable);
                if (!string.IsNullOrEmpty(hwTail))
                {
                    sb.Append(',').Append(hwTail);
                }
                sb.Append("[vout]");
            }
            return sb.ToString();
        }

        /// <summary>Returns the filter tail required to upload software frames to GPU memory for VAAPI or QSV, or empty for Software/NVENC.</summary>
        public static string GetHardwareUploadFilterTail(HardwareAccelMode effectiveHwMode)
        {
            switch (effectiveHwMode)
            {
                case HardwareAccelMode.Vaapi:
                    return "format=nv12,hwupload";
                case HardwareAccelMode.Qsv:
                    return "format=nv12,hwupload=extra_hw_frames=64";
                default:
                    return string.Empty;
            }
        }
    }
}
