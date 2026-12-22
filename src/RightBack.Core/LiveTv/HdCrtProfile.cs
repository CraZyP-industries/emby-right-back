using System;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>Output size of the HD CRT profile (v1.7.0).</summary>
    public enum HdCrtResolutionMode
    {
        /// <summary>1920x1080 16:9 interlaced, 29.97 fps (default).</summary>
        P1080i = 0,

        /// <summary>1280x720 16:9 progressive, 59.94 fps.</summary>
        P720p = 1,

        /// <summary>720x480 progressive, 16:9 anamorphic (SAR 32:27), 29.97 fps.</summary>
        P480p = 2
    }

    /// <summary>Settings of the <c>?profile=hd-crt</c> stream profile.</summary>
    public sealed class HdCrtSettings
    {
        public static readonly HdCrtSettings Default = new HdCrtSettings();

        public HdCrtResolutionMode Mode { get; set; } = HdCrtResolutionMode.P1080i;

        /// <summary>
        /// When true (off by default since v1.7.1) a standard-definition source (576 lines or fewer) is never scaled above its own size:
        /// it is centered with black borders inside the HD frame. HD sources are still fitted to the frame.
        /// </summary>
        public bool AvoidUpscalingSd { get; set; } = false;
    }

    /// <summary>
    /// Pure filter and encoder helper for the HD CRT profile: a fixed 16:9 HD (or 480p) frame for HD CRTs fed by HDMI,
    /// component or an ATSC / QAM board. 4:3 sources are pillarboxed, never stretched, and never cropped.
    /// Only filters present in ffmpeg 4.x to 7.x are used.
    /// </summary>
    public static class HdCrtProfile
    {
        /// <summary>Query value that selects <see cref="LiveTvStreamProfile.HdCrt"/>.</summary>
        public const string QueryValue = "hd-crt";

        /// <summary>Largest source height (lines) that counts as standard definition for the no-upscaling rule.</summary>
        public const int SdMaxLines = 576;

        public const string ModeAuto1080i = "1080i";
        public const string Mode720p = "720p";
        public const string Mode480p = "480p";

        /// <summary>True for "hd-crt" and its aliases ("crt-hd", "hdcrt", "hd_crt", "crt_hd").</summary>
        public static bool IsHdCrtQueryValue(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            return v == QueryValue || v == "crt-hd" || v == "hdcrt" || v == "hd_crt" || v == "crt_hd";
        }

        public static HdCrtResolutionMode ParseMode(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            switch (v)
            {
                case "720p":
                case "720":
                    return HdCrtResolutionMode.P720p;
                case "480p":
                case "480":
                    return HdCrtResolutionMode.P480p;
                default:
                    return HdCrtResolutionMode.P1080i;
            }
        }

        public static string FormatMode(HdCrtResolutionMode mode)
        {
            switch (mode)
            {
                case HdCrtResolutionMode.P720p: return Mode720p;
                case HdCrtResolutionMode.P480p: return Mode480p;
                default: return ModeAuto1080i;
            }
        }

        /// <summary>Stored frame width (pixels in the encoded picture).</summary>
        public static int Width(HdCrtResolutionMode mode)
        {
            switch (mode)
            {
                case HdCrtResolutionMode.P720p: return 1280;
                case HdCrtResolutionMode.P480p: return 720;
                default: return 1920;
            }
        }

        public static int Height(HdCrtResolutionMode mode)
        {
            switch (mode)
            {
                case HdCrtResolutionMode.P720p: return 720;
                case HdCrtResolutionMode.P480p: return 480;
                default: return 1080;
            }
        }

        /// <summary>Width of the square-pixel 16:9 canvas the picture is fitted into (854 for 480p, whose pixels are 32:27).</summary>
        public static int SquarePixelCanvasWidth(HdCrtResolutionMode mode)
        {
            return mode == HdCrtResolutionMode.P480p ? 854 : Width(mode);
        }

        /// <summary>The setsar value of the output: 1 for 1080 and 720, 32/27 for 16:9 anamorphic 480p.</summary>
        public static string SampleAspectRatio(HdCrtResolutionMode mode)
        {
            return mode == HdCrtResolutionMode.P480p ? "32/27" : "1";
        }

        public static bool IsInterlacedMode(HdCrtResolutionMode mode)
        {
            return mode == HdCrtResolutionMode.P1080i;
        }

        /// <summary>
        /// True when the stream is encoded as real interlaced video. Only libx264 (Software) writes interlaced (MBAFF) H.264;
        /// the hardware encoders send 1080 at 29.97 fps progressive instead, which the board or display interlaces itself.
        /// </summary>
        public static bool UsesInterlacedEncode(HdCrtResolutionMode mode, HardwareAccelMode effectiveHw)
        {
            return IsInterlacedMode(mode) && (effectiveHw == HardwareAccelMode.Software || effectiveHw == HardwareAccelMode.Auto);
        }

        /// <summary>Output frame rate as an ffmpeg fraction: 30000/1001 (29.97) or 60000/1001 (59.94).</summary>
        public static string OutputFps(HdCrtResolutionMode mode)
        {
            return mode == HdCrtResolutionMode.P720p ? "60000/1001" : "30000/1001";
        }

        /// <summary>Keyframe interval in frames (one second).</summary>
        public static int GopFrames(HdCrtResolutionMode mode)
        {
            return mode == HdCrtResolutionMode.P720p ? 60 : 30;
        }

        /// <summary>
        /// Picture filter up to (and including) the frame rate. Steps: 1) square-pixel source, 2) fit inside the canvas
        /// keeping aspect (pillarbox 4:3, letterbox wider than 16:9; never crop), with SD capped at 1.0x when
        /// <see cref="HdCrtSettings.AvoidUpscalingSd"/>, 3) pad to the canvas, 4) for 480p squeeze to 720 wide and tag SAR 32/27,
        /// 5) frame rate (59.94 for interlaced 1080 encoded as fields, so interlacing yields 29.97).
        /// </summary>
        public static string BuildFrameFilter(HdCrtSettings settings, HardwareAccelMode effectiveHw)
        {
            settings = settings ?? HdCrtSettings.Default;
            var mode = settings.Mode;
            var ci = CultureInfo.InvariantCulture;
            int canvasW = SquarePixelCanvasWidth(mode);
            int h = Height(mode);
            var fit = "min(" + canvasW.ToString(ci) + "/iw," + h.ToString(ci) + "/ih)";
            var factor = settings.AvoidUpscalingSd
                ? "min(" + fit + ",if(lte(ih," + SdMaxLines.ToString(ci) + "),1,100))"
                : fit;
            var sb = new System.Text.StringBuilder();
            sb.Append("scale=trunc(iw*sar/2)*2:ih,setsar=1,");
            sb.Append("scale=w='trunc(iw*").Append(factor).Append("/2)*2':h='trunc(ih*").Append(factor).Append("/2)*2',");
            sb.Append("pad=").Append(canvasW.ToString(ci)).Append(':').Append(h.ToString(ci)).Append(":(ow-iw)/2:(oh-ih)/2:black,");
            if (mode == HdCrtResolutionMode.P480p)
            {
                sb.Append("scale=").Append(Width(mode).ToString(ci)).Append(':').Append(h.ToString(ci)).Append(',');
            }
            sb.Append("setsar=").Append(SampleAspectRatio(mode)).Append(',');
            sb.Append("fps=").Append(UsesInterlacedEncode(mode, effectiveHw) ? "60000/1001" : OutputFps(mode));
            return sb.ToString();
        }

        /// <summary>Filter that weaves fields (top field first) after any overlay, or empty when the stream is progressive.</summary>
        public static string BuildInterlaceTail(HdCrtSettings settings, HardwareAccelMode effectiveHw)
        {
            settings = settings ?? HdCrtSettings.Default;
            return UsesInterlacedEncode(settings.Mode, effectiveHw) ? "tinterlace=mode=interleave_top" : string.Empty;
        }

        /// <summary>Complete -vf chain (without a hardware upload tail): frame filter plus interlace tail.</summary>
        public static string BuildVideoFilter(HdCrtSettings settings, HardwareAccelMode effectiveHw)
        {
            var frame = BuildFrameFilter(settings, effectiveHw);
            var tail = BuildInterlaceTail(settings, effectiveHw);
            return string.IsNullOrEmpty(tail) ? frame : frame + "," + tail;
        }

        /// <summary>Video bitrate in kbps: about 7 Mbps for 1080i, 5 Mbps for 720p, 3.5 Mbps for 480p.</summary>
        public static int VideoKbps(HdCrtResolutionMode mode)
        {
            switch (mode)
            {
                case HdCrtResolutionMode.P720p: return 5000;
                case HdCrtResolutionMode.P480p: return 3500;
                default: return 7000;
            }
        }

        public static int MaxRateKbps(HdCrtResolutionMode mode)
        {
            switch (mode)
            {
                case HdCrtResolutionMode.P720p: return 6000;
                case HdCrtResolutionMode.P480p: return 4000;
                default: return 8000;
            }
        }

        /// <summary>H.264 Main level as ffmpeg text: 4.0 (1080i), 3.2 (720p60), 3.1 (480p).</summary>
        public static string Level(HdCrtResolutionMode mode)
        {
            switch (mode)
            {
                case HdCrtResolutionMode.P720p: return "3.2";
                case HdCrtResolutionMode.P480p: return "3.1";
                default: return "4.0";
            }
        }

        /// <summary>Level as an integer (40, 32, 31) for VAAPI and QSV.</summary>
        public static string LevelInt(HdCrtResolutionMode mode)
        {
            return Level(mode).Replace(".", string.Empty);
        }

        /// <summary>Audio arguments of the HD CRT profile: AAC stereo, 48 kHz, 192 kbps.</summary>
        public const string AudioArguments = " -c:a aac -b:a 192k -ac 2 -ar 48000";

        /// <summary>Appends the video encoder arguments for the HD CRT profile.</summary>
        public static void AppendEncoderArguments(System.Text.StringBuilder sb, HardwareAccelMode effectiveHw, HdCrtSettings settings)
        {
            settings = settings ?? HdCrtSettings.Default;
            var mode = settings.Mode;
            var ci = CultureInfo.InvariantCulture;
            var gop = GopFrames(mode).ToString(ci);
            var rate = " -b:v " + VideoKbps(mode).ToString(ci) + "k -maxrate " + MaxRateKbps(mode).ToString(ci) + "k -bufsize " + (MaxRateKbps(mode) * 2).ToString(ci) + "k";
            const string keys = " -force_key_frames \"expr:gte(t,n_forced*1)\"";
            switch (effectiveHw)
            {
                case HardwareAccelMode.Vaapi:
                    sb.Append(" -c:v h264_vaapi -profile:v main -level ").Append(LevelInt(mode)).Append(" -bf 0 -g ").Append(gop).Append(keys).Append(rate);
                    break;
                case HardwareAccelMode.Nvenc:
                    sb.Append(" -c:v h264_nvenc -profile:v main -level ").Append(Level(mode)).Append(" -preset p1 -tune ll -bf 0 -g ").Append(gop).Append(keys).Append(rate).Append(" -pix_fmt yuv420p");
                    break;
                case HardwareAccelMode.Qsv:
                    sb.Append(" -c:v h264_qsv -profile:v main -level ").Append(LevelInt(mode)).Append(" -preset veryfast -bf 0 -g ").Append(gop).Append(keys).Append(rate);
                    break;
                default:
                    sb.Append(" -c:v libx264 -profile:v main -level ").Append(Level(mode)).Append(" -preset ultrafast -tune zerolatency");
                    if (UsesInterlacedEncode(mode, effectiveHw))
                    {
                        sb.Append(" -flags +ilme+ildct -top 1");
                    }
                    sb.Append(" -coder 1 -bf 0 -g ").Append(gop).Append(" -sc_threshold 0").Append(keys).Append(rate).Append(" -pix_fmt yuv420p");
                    break;
            }
        }

        /// <summary>Display width of the channel bug in the encoded frame: percent of the picture width (for 480p, in stored pixels).</summary>
        public static int BugWidthPx(HdCrtResolutionMode mode, int widthPercent)
        {
            return Math.Max(16, ((Width(mode) * widthPercent / 100) / 2) * 2);
        }
    }
}
