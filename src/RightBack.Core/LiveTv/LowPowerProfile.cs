using System;
using System.Globalization;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Pure filter and encoder helper for the low-power Live TV profile: a 720x480 4:3 NTSC canvas
    /// encoded as H.264 Constrained Baseline for Raspberry Pi Zero 2 W, older sticks, and lightweight
    /// analog broadcast players. Pictures are letterboxed or pillarboxed, never cropped, and never
    /// scaled above the source size. Only filters present in ffmpeg 4.x to 7.x are used.
    /// </summary>
    public static class LowPowerProfile
    {
        /// <summary>Query value that selects <see cref="LiveTvStreamProfile.LowPower"/>.</summary>
        public const string QueryValue = "low-power";

        /// <summary>Stored frame width (NTSC 720 wide pixels).</summary>
        public const int Width = 720;

        /// <summary>Stored frame height.</summary>
        public const int Height = 480;

        /// <summary>Square-pixel 4:3 box the picture is fitted into before the NTSC 9/8 stretch.</summary>
        public const int SquarePixelCanvasWidth = 640;

        public const int SquarePixelCanvasHeight = 480;

        /// <summary>Target video bitrate in kbps.</summary>
        public const int VideoKbps = 1500;

        /// <summary>Peak video bitrate in kbps.</summary>
        public const int MaxRateKbps = 1500;

        /// <summary>H.264 Constrained Baseline level. 3.1 covers 720x480 at 29.97 fps.</summary>
        public const string Level = "3.1";

        /// <summary>Level as an integer (31) for VAAPI and QSV.</summary>
        public const string LevelInt = "31";

        /// <summary>Keyframe interval in frames (about 1 second at 29.97 fps).</summary>
        public const int GopFrames = 30;

        /// <summary>AAC stereo bitrate. Inside the 96-128 kbps range of this profile.</summary>
        public const int AudioKbps = 128;

        /// <summary>Audio arguments: AAC stereo, 48 kHz, 128 kbps.</summary>
        public const string AudioArguments = " -c:a aac -b:a 128k -ac 2 -ar 48000";

        /// <summary>
        /// Video filter chain. Always lands on 720x480 with SAR 8:9 (display aspect 4:3) at 29.97 fps:
        /// 1) square-pixel source, 2) fit inside 640x480 keeping aspect, never above 1.0x (no upscale),
        /// 3) stretch width by 9/8 into NTSC pixels, 4) pad with black to 720x480, 5) tag SAR 8:9,
        /// 6) 30000/1001 fps. Never crops.
        /// </summary>
        public const string VideoFilter =
            "scale=trunc(iw*sar/2)*2:ih,setsar=1,"
            + "scale=w='trunc(iw*min(1,min(640/iw,480/ih))/2)*2':h='trunc(ih*min(1,min(640/iw,480/ih))/2)*2',"
            + "scale=trunc(iw*9/8/2)*2:ih,"
            + "pad=720:480:(ow-iw)/2:(oh-ih)/2:black,"
            + "setsar=8/9,fps=30000/1001";

        /// <summary>True for "low-power" and its aliases ("lowpower", "low_power", "lp").</summary>
        public static bool IsLowPowerQueryValue(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            return v == QueryValue || v == "lowpower" || v == "low_power" || v == "lp";
        }

        /// <summary>Display width of the channel bug in the encoded 720-wide frame.</summary>
        public static int BugWidthPx(int widthPercent)
        {
            return Math.Max(16, ((Width * widthPercent / 100) / 2) * 2);
        }

        /// <summary>Appends the video encoder arguments for the low-power profile.</summary>
        public static void AppendEncoderArguments(StringBuilder sb, HardwareAccelMode effectiveHw)
        {
            var ci = CultureInfo.InvariantCulture;
            var gop = GopFrames.ToString(ci);
            var rate = " -b:v " + VideoKbps.ToString(ci) + "k -maxrate " + MaxRateKbps.ToString(ci) + "k -bufsize " + (MaxRateKbps * 2).ToString(ci) + "k";
            const string keys = " -force_key_frames \"expr:gte(t,n_forced*1)\"";
            switch (effectiveHw)
            {
                case HardwareAccelMode.Vaapi:
                    sb.Append(" -c:v h264_vaapi -profile:v constrained_baseline -level ").Append(LevelInt);
                    sb.Append(" -bf 0 -g ").Append(gop).Append(keys).Append(rate);
                    break;
                case HardwareAccelMode.Nvenc:
                    sb.Append(" -c:v h264_nvenc -profile:v baseline -level ").Append(Level).Append(" -preset p1 -tune ll");
                    sb.Append(" -bf 0 -g ").Append(gop).Append(keys).Append(rate).Append(" -pix_fmt yuv420p");
                    break;
                case HardwareAccelMode.Qsv:
                    sb.Append(" -c:v h264_qsv -profile:v baseline -level ").Append(Level).Append(" -preset veryfast");
                    sb.Append(" -bf 0 -g ").Append(gop).Append(keys).Append(rate);
                    break;
                default:
                    // Constrained Baseline: CAVLC, no B-frames, one reference, fastdecode (no deblock).
                    sb.Append(" -c:v libx264 -profile:v baseline -level ").Append(Level);
                    sb.Append(" -preset ultrafast -tune fastdecode");
                    sb.Append(" -bf 0 -refs 1 -coder 0 -g ").Append(gop).Append(" -sc_threshold 0");
                    sb.Append(keys).Append(rate).Append(" -pix_fmt yuv420p");
                    break;
            }
        }
    }
}
