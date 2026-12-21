using System;
using System.Globalization;
using System.Text;
using RightBack.Core.Encoding;

namespace RightBack.Core.LiveTv
{
    /// <summary>Output profile of a live MPEG-TS stream.</summary>
    public enum LiveTvStreamProfile
    {
        /// <summary>Source-resolution H.264 + AAC (the normal Emby / RightBack TV stream).</summary>
        Default = 0,

        /// <summary>
        /// CRT / analog broadcast feed (Raspberry Pi Zero 2 W + PCM5102A DAC): 720x480 NTSC, 4:3 display
        /// aspect ratio, 29.97 fps, H.264 Main L3.1 at 2-3 Mbps, AAC 48 kHz. Selected with ?profile=crt.
        /// </summary>
        CrtNtsc = 1
    }

    /// <summary>
    /// Builds the ffmpeg command lines used by the virtual Live TV streamer. Pure string logic, no
    /// process handling, so it can be unit-tested.
    ///
    /// Compatibility note: Emby 4.10.3.0 ships ffmpeg 5.1 (emby_2023_06_25_p6). Only options that exist
    /// in ffmpeg 4.x to 7.x are used here. In particular this does NOT use -readrate_initial_burst
    /// (ffmpeg 6.1+) and no longer uses -re. Real-time pacing is done by <see cref="MpegTsPacer"/>
    /// instead, which works the same on every ffmpeg version.
    /// </summary>
    public static class LiveTvFfmpegArgs
    {
        /// <summary>Seconds of video that may be sent ahead of the wall clock. The first few seconds go out at once.</summary>
        public const double DefaultBurstSeconds = 4;

        /// <summary>Keyframe interval in frames (about 1 second at 30 fps).</summary>
        public const int GopFrames = 30;

        public const double PatPeriodSeconds = 0.5;

        public const int DefaultHlsSegmentSeconds = 2;

        public const int DefaultHlsListSize = 6;

        /// <summary>Query value that selects <see cref="LiveTvStreamProfile.CrtNtsc"/>.</summary>
        public const string CrtProfileQueryValue = "crt";

        /// <summary>Frame size of the CRT NTSC profile.</summary>
        public const int CrtWidth = 720;

        public const int CrtHeight = 480;

        /// <summary>
        /// Video filter chain of the CRT NTSC profile. Always lands on exactly 720x480 with SAR 8:9 (so the
        /// display aspect ratio is 4:3) at 29.97 fps, and never crops:
        /// 1) make the source square-pixel (scale by its own SAR), 2) fit it inside a 640x480 square-pixel 4:3
        /// box (letterbox for 16:9, pillarbox for narrower), 3) stretch the width by 9/8 into NTSC's 720 wide
        /// non-square pixels, 4) pad with black to 720x480, 5) tag SAR 8:9, 6) 30000/1001 fps.
        /// A plain scale=720:480:force_original_aspect_ratio=decrease would squeeze 16:9 pictures 11% too narrow,
        /// because NTSC pixels are 8:9, so step 3 corrects for that. Uses only filters and options present in ffmpeg 4.3 to 7.x.
        /// </summary>
        public const string CrtVideoFilter =
            "scale=trunc(iw*sar/2)*2:ih,setsar=1,"
            + "scale=640:480:force_original_aspect_ratio=decrease:force_divisible_by=2,"
            + "scale=trunc(iw*9/8/2)*2:ih,"
            + "pad=720:480:(ow-iw)/2:(oh-ih)/2:black,"
            + "setsar=8/9,fps=30000/1001";

        /// <summary>Maps the ?profile= query value to a profile. Blank, "default" or unknown values give <see cref="LiveTvStreamProfile.Default"/>.</summary>
        public static LiveTvStreamProfile ParseProfile(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            if (v == CrtProfileQueryValue || v == "crt-ntsc" || v == "ntsc")
            {
                return LiveTvStreamProfile.CrtNtsc;
            }
            return LiveTvStreamProfile.Default;
        }

        /// <summary>Relative stream path of a channel, with ?profile=crt for the CRT profile.</summary>
        public static string BuildStreamPath(string channelId, LiveTvStreamProfile profile = LiveTvStreamProfile.Default)
        {
            var path = "/RightBack/LiveTv/stream/" + (channelId ?? string.Empty);
            return profile == LiveTvStreamProfile.CrtNtsc ? path + "?profile=" + CrtProfileQueryValue : path;
        }

        /// <summary>
        /// Arguments for one show / break / slice, written as MPEG-TS to stdout. Not paced with -re.
        /// </summary>
        /// <param name="mediaPath">Input file.</param>
        /// <param name="seekSeconds">Seek into the input (ignored when 0.05s or less).</param>
        /// <param name="durationSeconds">How much to play.</param>
        /// <param name="timelineOffsetSeconds">Output timestamp offset so timestamps keep rising across segments (ignored when 0 or less).</param>
        /// <param name="profile">Output profile. <see cref="LiveTvStreamProfile.CrtNtsc"/> gives the 720x480 NTSC 4:3 CRT feed.</param>
        public static string BuildSegmentArguments(string mediaPath, double seekSeconds, double durationSeconds, double timelineOffsetSeconds, LiveTvStreamProfile profile = LiveTvStreamProfile.Default)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -nostats -loglevel error");
            if (seekSeconds > 0.05)
            {
                sb.Append(" -ss ").Append(seekSeconds.ToString("0.###", ci));
            }
            sb.Append(" -i ").Append(FillerFormatAuditor.Quote(mediaPath));
            sb.Append(" -t ").Append(durationSeconds.ToString("0.###", ci));
            sb.Append(" -map 0:v:0 -map 0:a:0? -threads 2");
            bool crt = profile == LiveTvStreamProfile.CrtNtsc;
            if (crt)
            {
                sb.Append(" -vf \"").Append(CrtVideoFilter).Append('"');
                sb.Append(" -c:v libx264 -profile:v main -level 3.1 -preset ultrafast -tune zerolatency");
                sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci)).Append(" -sc_threshold 0");
                sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                sb.Append(" -b:v 2500k -maxrate 3000k -bufsize 6000k -pix_fmt yuv420p");
                sb.Append(" -c:a aac -b:a 128k -ac 2 -ar 48000");
            }
            else
            {
                sb.Append(" -c:v libx264 -preset ultrafast -tune zerolatency -crf 23 -pix_fmt yuv420p");
                sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci)).Append(" -sc_threshold 0");
                // A keyframe every second whatever the frame rate, so 2-second HLS segments never run long (24 fps would otherwise give 2.5s).
                sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                sb.Append(" -c:a aac -b:a 160k -ac 2 -ar 48000");
            }
            if (timelineOffsetSeconds > 0)
            {
                sb.Append(" -output_ts_offset ").Append(timelineOffsetSeconds.ToString("0.###", ci));
            }
            sb.Append(" -muxdelay 0 -muxpreload 0");
            sb.Append(" -mpegts_flags +resend_headers");
            sb.Append(" -pat_period ").Append(PatPeriodSeconds.ToString("0.###", ci));
            sb.Append(" -sdt_period ").Append(PatPeriodSeconds.ToString("0.###", ci));
            sb.Append(" -f mpegts pipe:1");
            return sb.ToString();
        }

        /// <summary>
        /// Arguments for the lightweight HLS packager: reads the continuous MPEG-TS from stdin and copies
        /// it into 2-second rolling segments. No re-encoding.
        /// </summary>
        /// <param name="playlistPath">Full path of live.m3u8.</param>
        /// <param name="segmentPattern">Full segment path pattern, for example /tmp/x/seg_%05d.ts.</param>
        /// <param name="startNumber">First media sequence number (use the last number + 1 when restarting).</param>
        /// <param name="discontinuityAtStart">Mark a discontinuity at the start of the playlist (set when restarting).</param>
        public static string BuildHlsMuxerArguments(string playlistPath, string segmentPattern, int segmentSeconds = DefaultHlsSegmentSeconds, int listSize = DefaultHlsListSize, int startNumber = 0, bool discontinuityAtStart = false)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -nostats -loglevel error");
            sb.Append(" -probesize 1000000 -analyzeduration 1000000");
            sb.Append(" -f mpegts -i pipe:0");
            sb.Append(" -map 0:v:0 -map 0:a:0? -c copy");
            sb.Append(" -f hls -hls_time ").Append(Math.Max(1, segmentSeconds).ToString(ci));
            sb.Append(" -hls_list_size ").Append(Math.Max(3, listSize).ToString(ci));
            sb.Append(" -hls_flags delete_segments+independent_segments+omit_endlist+program_date_time");
            if (discontinuityAtStart)
            {
                sb.Append("+discont_start");
            }
            sb.Append(" -start_number ").Append(Math.Max(0, startNumber).ToString(ci));
            sb.Append(" -hls_segment_type mpegts");
            sb.Append(" -hls_segment_filename ").Append(FillerFormatAuditor.Quote(segmentPattern));
            sb.Append(' ').Append(FillerFormatAuditor.Quote(playlistPath));
            return sb.ToString();
        }
    }
}
