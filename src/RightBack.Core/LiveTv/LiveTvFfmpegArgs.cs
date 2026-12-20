using System;
using System.Globalization;
using System.Text;
using RightBack.Core.Encoding;

namespace RightBack.Core.LiveTv
{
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

        /// <summary>
        /// Arguments for one show / break / slice, written as MPEG-TS to stdout. Not paced with -re.
        /// </summary>
        /// <param name="mediaPath">Input file.</param>
        /// <param name="seekSeconds">Seek into the input (ignored when 0.05s or less).</param>
        /// <param name="durationSeconds">How much to play.</param>
        /// <param name="timelineOffsetSeconds">Output timestamp offset so timestamps keep rising across segments (ignored when 0 or less).</param>
        public static string BuildSegmentArguments(string mediaPath, double seekSeconds, double durationSeconds, double timelineOffsetSeconds)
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
            sb.Append(" -c:v libx264 -preset ultrafast -tune zerolatency -crf 23 -pix_fmt yuv420p");
            sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci)).Append(" -sc_threshold 0");
            // A keyframe every second whatever the frame rate, so 2-second HLS segments never run long (24 fps would otherwise give 2.5s).
            sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
            sb.Append(" -c:a aac -b:a 160k -ac 2 -ar 48000");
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
            sb.Append(" -hls_flags delete_segments+independent_segments+omit_endlist");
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
