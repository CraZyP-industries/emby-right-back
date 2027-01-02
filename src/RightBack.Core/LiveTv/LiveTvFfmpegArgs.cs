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
        CrtNtsc = 1,

        /// <summary>
        /// v1.7.0: HD CRT feed (16:9 1080i, 720p or 480p, see <see cref="HdCrtProfile"/>) for HD CRTs on HDMI, component or an ATSC / QAM board.
        /// Selected with ?profile=hd-crt (alias crt-hd). The size comes from the HdCrtResolutionMode setting.
        /// </summary>
        HdCrt = 2,

        /// <summary>
        /// Low-power feed for Raspberry Pi Zero 2 W, older sticks, and lightweight analog players:
        /// 720x480 4:3, 29.97 fps, H.264 Constrained Baseline L3.1 at about 1.5 Mbps, AAC 48 kHz 128 kbps.
        /// Smaller sources are never upscaled. Selected with ?profile=low-power.
        /// </summary>
        LowPower = 3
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

        /// <summary>
        /// The same head start for native HLS sessions. AVPlayer needs six 2-second segments before it can start
        /// (three target durations of live hold-back), so the burst has to cover those plus the keyframe that
        /// closes the sixth one; otherwise a cold start waits on the wall clock.
        /// </summary>
        public const double HlsBurstSeconds = 14;

        /// <summary>Keyframe interval in frames (about 1 second at 30 fps).</summary>
        public const int GopFrames = 30;

        public const double PatPeriodSeconds = 0.5;

        public const int DefaultHlsSegmentSeconds = 2;

        /// <summary>
        /// Segments in the live playlist. The window stays at 8 so a cold playlist of
        /// <see cref="HlsPlaylistReadiness.DefaultMinInitialSegments"/> segments is still fully on disk when it is served,
        /// and a player that starts late still has older segments to fetch.
        /// </summary>
        public const int DefaultHlsListSize = 8;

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
            if (HdCrtProfile.IsHdCrtQueryValue(v))
            {
                return LiveTvStreamProfile.HdCrt;
            }
            if (LowPowerProfile.IsLowPowerQueryValue(v))
            {
                return LiveTvStreamProfile.LowPower;
            }
            if (v == CrtProfileQueryValue || v == "crt-ntsc" || v == "ntsc")
            {
                return LiveTvStreamProfile.CrtNtsc;
            }
            return LiveTvStreamProfile.Default;
        }

        /// <summary>Relative stream path of a channel, with ?profile= when the profile is not the default.</summary>
        public static string BuildStreamPath(string channelId, LiveTvStreamProfile profile = LiveTvStreamProfile.Default)
        {
            var path = "/RightBack/LiveTv/stream/" + (channelId ?? string.Empty);
            return AppendProfileQuery(path, profile);
        }

        /// <summary>Relative HLS playlist path of a channel, with ?profile= when the profile is not the default.</summary>
        public static string BuildHlsPlaylistPath(string channelId, LiveTvStreamProfile profile = LiveTvStreamProfile.Default)
        {
            return AppendProfileQuery(LiveTvHls.BuildPlaylistPath(channelId), profile);
        }

        /// <summary>Adds ?profile= (or &amp;profile=) when <paramref name="profile"/> is not the default.</summary>
        public static string AppendProfileQuery(string url, LiveTvStreamProfile profile)
        {
            var q = ProfileQueryValue(profile);
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(q))
            {
                return url ?? string.Empty;
            }
            return url + (url.IndexOf('?') >= 0 ? "&" : "?") + "profile=" + q;
        }

        /// <summary>The ?profile= query value for a profile, or null for the default profile.</summary>
        public static string ProfileQueryValue(LiveTvStreamProfile profile)
        {
            switch (profile)
            {
                case LiveTvStreamProfile.HdCrt: return HdCrtProfile.QueryValue;
                case LiveTvStreamProfile.LowPower: return LowPowerProfile.QueryValue;
                case LiveTvStreamProfile.CrtNtsc: return CrtProfileQueryValue;
                default: return null;
            }
        }

        /// <summary>Short log tag for a profile, for example " [low-power]". Empty for the default profile.</summary>
        public static string ProfileLogTag(LiveTvStreamProfile profile, HdCrtSettings hdCrt = null)
        {
            switch (profile)
            {
                case LiveTvStreamProfile.CrtNtsc:
                    return " [crt]";
                case LiveTvStreamProfile.HdCrt:
                    hdCrt = hdCrt ?? HdCrtSettings.Default;
                    return " [hd-crt " + HdCrtProfile.FormatMode(hdCrt.Mode) + "]";
                case LiveTvStreamProfile.LowPower:
                    return " [low-power]";
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// v1.7.0 optional hardware decode. Returns the matching input flags (placed before -i) when the effective mode is
        /// NVENC, QSV or VAAPI and hardware decode is enabled; otherwise an empty string (software decode). No
        /// -hwaccel_output_format is given, so decoded frames come back to system memory and every software filter,
        /// the channel bug overlay and the hwupload tail keep working. If the device cannot be opened the stream
        /// falls back to software decode (see LiveTvMpegTsStream).
        /// </summary>
        public static string BuildHardwareDecodeArguments(HardwareAccelResolution hwAccel)
        {
            if (hwAccel == null || !hwAccel.EnableHardwareDecode)
            {
                return string.Empty;
            }
            switch (hwAccel.EffectiveMode)
            {
                case HardwareAccelMode.Nvenc:
                    return " -hwaccel cuda";
                case HardwareAccelMode.Qsv:
                    return " -hwaccel qsv";
                case HardwareAccelMode.Vaapi:
                    return " -hwaccel vaapi -hwaccel_device " + FillerFormatAuditor.Quote(HardwareAccelPlanner.NormalizeVaapiDevicePath(hwAccel.VaapiDevicePath));
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// Arguments for one show / break / slice, written as MPEG-TS to stdout. Not paced with -re.
        /// Uses Software (libx264) with no channel bug overlay (backwards-compatible overload).
        /// </summary>
        public static string BuildSegmentArguments(string mediaPath, double seekSeconds, double durationSeconds, double timelineOffsetSeconds, LiveTvStreamProfile profile = LiveTvStreamProfile.Default)
        {
            return BuildSegmentArguments(mediaPath, seekSeconds, durationSeconds, timelineOffsetSeconds, profile, null, null, SegmentKind.Content, null);
        }

        /// <summary>
        /// Arguments for one show / break / slice, written as MPEG-TS to stdout, with optional hardware acceleration
        /// (VAAPI / NVENC / QSV with safe Software fallback) and optional on-screen channel bug overlay.
        /// </summary>
        public static string BuildSegmentArguments(
            string mediaPath,
            double seekSeconds,
            double durationSeconds,
            double timelineOffsetSeconds,
            LiveTvStreamProfile profile,
            HardwareAccelResolution hwAccel,
            ChannelBugConfig bug = null,
            SegmentKind segmentKind = SegmentKind.Content,
            Func<string, bool> fileExists = null,
            HdCrtSettings hdCrt = null,
            FillerLoudnessSettings fillerLoudness = null,
            LiveTvTrackOptions trackOptions = null,
            FillerJoinFades fades = null,
            FillerLevel fillerLevel = null,
            LiveTvOverlayComposeRequest overlays = null)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            var effectiveHw = hwAccel != null ? hwAccel.EffectiveMode : HardwareAccelMode.Software;
            if (effectiveHw == HardwareAccelMode.Auto)
            {
                effectiveHw = HardwareAccelMode.Software;
            }
            var vaapiDevice = HardwareAccelPlanner.NormalizeVaapiDevicePath(hwAccel?.VaapiDevicePath);
            bool applyBug = ChannelBugFilterBuilder.ShouldApply(bug, segmentKind, fileExists);
            bool crt = profile == LiveTvStreamProfile.CrtNtsc;
            bool hdProfile = profile == LiveTvStreamProfile.HdCrt;
            bool lowPower = profile == LiveTvStreamProfile.LowPower;
            hdCrt = hdCrt ?? HdCrtSettings.Default;

            sb.Append("-hide_banner -nostdin -nostats -loglevel error");
            if (effectiveHw == HardwareAccelMode.Vaapi)
            {
                sb.Append(" -vaapi_device ").Append(FillerFormatAuditor.Quote(vaapiDevice));
            }
            else if (effectiveHw == HardwareAccelMode.Qsv)
            {
                sb.Append(" -init_hw_device vaapi=va:").Append(FillerFormatAuditor.Quote(vaapiDevice));
                sb.Append(" -init_hw_device qsv=hw@va -filter_hw_device hw");
            }
            bool richOverlays = overlays != null && overlays.HasLayers;
            var overlayBackend = richOverlays ? overlays.Backend : GpuOverlayBackend.Software;
            if (richOverlays)
            {
                sb.Append(GpuOverlayPlanner.BuildDeviceArguments(overlayBackend, hwAccel));
            }
            sb.Append(BuildHardwareDecodeArguments(hwAccel));

            if (seekSeconds > 0.05)
            {
                sb.Append(" -ss ").Append(seekSeconds.ToString("0.###", ci));
            }
            sb.Append(" -i ").Append(FillerFormatAuditor.Quote(mediaPath));
            int nextInputIndex = 1;
            if (richOverlays)
            {
                foreach (var layer in overlays.Layers)
                {
                    if (layer == null || string.IsNullOrWhiteSpace(layer.ImagePath))
                    {
                        continue;
                    }
                    sb.Append(" -loop 1");
                    if (layer.HideAfterSeconds > 0)
                    {
                        sb.Append(" -t ").Append(layer.HideAfterSeconds.ToString("0.###", ci));
                    }
                    sb.Append(" -i ").Append(FillerFormatAuditor.Quote(layer.ImagePath));
                    nextInputIndex++;
                }
            }
            else if (applyBug)
            {
                sb.Append(" -i ").Append(FillerFormatAuditor.Quote(bug.ImagePath));
                nextInputIndex++;
            }
            int sidecarInputIndex = -1;
            if (segmentKind == SegmentKind.Content && trackOptions != null && !trackOptions.BurnInSubtitles
                && ClosedCaptionArgs.HasSidecar(trackOptions.SidecarSubtitlePath, fileExists))
            {
                sb.Append(" -i ").Append(FillerFormatAuditor.Quote(trackOptions.SidecarSubtitlePath));
                sidecarInputIndex = nextInputIndex++;
            }
            sb.Append(" -t ").Append(durationSeconds.ToString("0.###", ci));

            var audioMap = ClosedCaptionArgs.BuildAudioMapArguments(trackOptions, segmentKind);
            var subMap = ClosedCaptionArgs.BuildSubtitleMapArguments(trackOptions, segmentKind, sidecarInputIndex, fileExists);
            var burnSubFilter = ClosedCaptionArgs.BuildBurnInSubtitleFilter(trackOptions, mediaPath, segmentKind, fileExists);

            var videoFade = segmentKind == SegmentKind.Filler && fades != null ? fades.BuildVideoFilter(durationSeconds) : string.Empty;
            var hwTail = ChannelBugFilterBuilder.GetHardwareUploadFilterTail(effectiveHw);
            if (richOverlays)
            {
                var filterComplex = LiveTvOverlayFilterBuilder.BuildFilterComplex(overlays.Layers, profile, effectiveHw, overlayBackend, hdCrt, burnSubFilter);
                if (!string.IsNullOrEmpty(videoFade))
                {
                    filterComplex = "[0:v]" + videoFade + "[faded];" + filterComplex.Replace("[0:v]", "[faded]");
                }
                sb.Append(" -filter_complex \"").Append(filterComplex).Append('"');
                sb.Append(" -map \"[vout]\" ").Append(audioMap).Append(subMap).Append(" -threads 2");
            }
            else if (applyBug)
            {
                var filterComplex = ChannelBugFilterBuilder.BuildFilterComplex(bug, profile, effectiveHw, hdCrt);
                if (!string.IsNullOrEmpty(videoFade))
                {
                    filterComplex = "[0:v]" + videoFade + "[faded];" + filterComplex.Replace("[0:v]", "[faded]");
                }
                sb.Append(" -filter_complex \"").Append(filterComplex).Append('"');
                sb.Append(" -map \"[vout]\" ").Append(audioMap).Append(subMap).Append(" -threads 2");
            }
            else
            {
                sb.Append(" -map 0:v:0 ").Append(audioMap).Append(subMap).Append(" -threads 2");
                var vfParts = new System.Collections.Generic.List<string>();
                if (!string.IsNullOrEmpty(videoFade))
                {
                    vfParts.Add(videoFade);
                }
                if (hdProfile)
                {
                    vfParts.Add(HdCrtProfile.BuildVideoFilter(hdCrt, effectiveHw));
                }
                else if (crt)
                {
                    vfParts.Add(CrtVideoFilter);
                }
                else if (lowPower)
                {
                    vfParts.Add(LowPowerProfile.VideoFilter);
                }
                if (!string.IsNullOrEmpty(burnSubFilter))
                {
                    vfParts.Add(burnSubFilter);
                }
                if (!string.IsNullOrEmpty(hwTail))
                {
                    vfParts.Add(hwTail);
                }
                if (vfParts.Count > 0)
                {
                    sb.Append(" -vf \"").Append(string.Join(",", vfParts)).Append('"');
                }
            }

            if (hdProfile)
            {
                HdCrtProfile.AppendEncoderArguments(sb, effectiveHw, hdCrt);
                ClosedCaptionArgs.AppendVideoCaptionFlags(sb, effectiveHw, trackOptions != null && trackOptions.EnableClosedCaptions608);
                sb.Append(HdCrtProfile.AudioArguments);
            }
            else if (lowPower)
            {
                LowPowerProfile.AppendEncoderArguments(sb, effectiveHw);
                ClosedCaptionArgs.AppendVideoCaptionFlags(sb, effectiveHw, trackOptions != null && trackOptions.EnableClosedCaptions608);
                sb.Append(LowPowerProfile.AudioArguments);
            }
            else
            {
                AppendVideoEncoderArgs(sb, effectiveHw, crt, ci);
                ClosedCaptionArgs.AppendVideoCaptionFlags(sb, effectiveHw, trackOptions != null && trackOptions.EnableClosedCaptions608);
                if (crt)
                {
                    sb.Append(" -c:a aac -b:a 128k -ac 2 -ar 48000");
                }
                else
                {
                    sb.Append(" -c:a aac -b:a 160k -ac 2 -ar 48000");
                }
            }

            var fillerAudioFilter = FillerLoudnessFilter.BuildLiveTvAudioFilter(fillerLoudness, segmentKind, fillerLevel);
            var audioFade = segmentKind == SegmentKind.Filler && fades != null ? fades.BuildAudioFilter(durationSeconds) : string.Empty;
            if (!string.IsNullOrEmpty(audioFade))
            {
                fillerAudioFilter = string.IsNullOrEmpty(fillerAudioFilter) ? audioFade : fillerAudioFilter + "," + audioFade;
            }
            if (!string.IsNullOrEmpty(fillerAudioFilter))
            {
                sb.Append(" -af \"").Append(fillerAudioFilter).Append('"');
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

        private static void AppendVideoEncoderArgs(StringBuilder sb, HardwareAccelMode effectiveHw, bool crt, CultureInfo ci)
        {
            switch (effectiveHw)
            {
                case HardwareAccelMode.Vaapi:
                    if (crt)
                    {
                        sb.Append(" -c:v h264_vaapi -profile:v main -level 31");
                        sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci));
                        sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                        sb.Append(" -b:v 2500k -maxrate 3000k -bufsize 6000k");
                    }
                    else
                    {
                        sb.Append(" -c:v h264_vaapi -qp 23");
                        sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci));
                        sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                    }
                    break;

                case HardwareAccelMode.Nvenc:
                    if (crt)
                    {
                        sb.Append(" -c:v h264_nvenc -profile:v main -level 3.1 -preset p1 -tune ll");
                        sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci));
                        sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                        sb.Append(" -b:v 2500k -maxrate 3000k -bufsize 6000k -pix_fmt yuv420p");
                    }
                    else
                    {
                        sb.Append(" -c:v h264_nvenc -preset p1 -tune ll -rc vbr -cq 23 -pix_fmt yuv420p");
                        sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci));
                        sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                    }
                    break;

                case HardwareAccelMode.Qsv:
                    if (crt)
                    {
                        sb.Append(" -c:v h264_qsv -profile:v main -level 3.1 -preset veryfast");
                        sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci));
                        sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                        sb.Append(" -b:v 2500k -maxrate 3000k -bufsize 6000k");
                    }
                    else
                    {
                        sb.Append(" -c:v h264_qsv -preset veryfast -global_quality 23");
                        sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci));
                        sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                    }
                    break;

                case HardwareAccelMode.Software:
                default:
                    if (crt)
                    {
                        sb.Append(" -c:v libx264 -profile:v main -level 3.1 -preset ultrafast -tune zerolatency");
                        sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci)).Append(" -sc_threshold 0");
                        sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                        sb.Append(" -b:v 2500k -maxrate 3000k -bufsize 6000k -pix_fmt yuv420p");
                    }
                    else
                    {
                        sb.Append(" -c:v libx264 -preset ultrafast -tune zerolatency -crf 23 -pix_fmt yuv420p");
                        sb.Append(" -bf 0 -g ").Append(GopFrames.ToString(ci)).Append(" -sc_threshold 0");
                        // A keyframe every second whatever the frame rate, so 2-second HLS segments never run long (24 fps would otherwise give 2.5s).
                        sb.Append(" -force_key_frames \"expr:gte(t,n_forced*1)\"");
                    }
                    break;
            }
        }

        /// <summary>Recently unlisted segments kept on disk before delete_segments removes them (ffmpeg default is 1).</summary>
        public const int HlsDeleteThreshold = 16;

        /// <summary>
        /// Arguments for the lightweight HLS packager: reads the continuous MPEG-TS from stdin and copies
        /// it into 2-second rolling segments. No re-encoding.
        /// </summary>
        /// <param name="playlistPath">Full path of live.m3u8.</param>
        /// <param name="segmentPattern">Full segment path pattern, for example /tmp/x/seg_%05d.ts.</param>
        /// <param name="startNumber">First media sequence number (use the last number + 1 when restarting).</param>
        /// <param name="discontinuityAtStart">Mark a discontinuity at the start of the playlist (set when restarting).</param>
        public static string BuildHlsMuxerArguments(string playlistPath, string segmentPattern, int segmentSeconds = DefaultHlsSegmentSeconds, int listSize = DefaultHlsListSize, int startNumber = 0, bool discontinuityAtStart = false, bool retainSegments = false)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -nostats -loglevel error");
            sb.Append(" -probesize 1000000 -analyzeduration 1000000");
            sb.Append(" -f mpegts -i pipe:0");
            sb.Append(" -map 0:v:0 -map 0:a:0? -c copy");
            sb.Append(" -f hls -hls_time ").Append(Math.Max(1, segmentSeconds).ToString(ci));
            sb.Append(" -hls_list_size ").Append(Math.Max(3, listSize).ToString(ci));
            // Timeshift keeps old .ts files; the session prunes them to the window and disk cap.
            sb.Append(retainSegments
                ? " -hls_flags independent_segments+omit_endlist+program_date_time"
                : " -hls_flags delete_segments+independent_segments+omit_endlist+program_date_time");
            if (discontinuityAtStart)
            {
                sb.Append("+discont_start");
            }
            if (!retainSegments)
            {
                // Keep recently unlisted segments on disk, so a player running a few seconds behind the
                // live edge can still fetch them instead of getting a 404 (ffmpeg's default is 1).
                sb.Append(" -hls_delete_threshold ").Append(HlsDeleteThreshold.ToString(ci));
            }
            sb.Append(" -start_number ").Append(Math.Max(0, startNumber).ToString(ci));
            sb.Append(" -hls_segment_type mpegts");
            sb.Append(" -hls_segment_filename ").Append(FillerFormatAuditor.Quote(segmentPattern));
            sb.Append(' ').Append(FillerFormatAuditor.Quote(playlistPath));
            return sb.ToString();
        }

        /// <summary>
        /// Remuxes one upstream or file MPEG-TS input into HLS. Copy is the default. When
        /// <paramref name="transcode"/> is true the codec could not be copied, so video and audio
        /// are encoded at the source size. No scale filter is added, so the picture is never upscaled.
        /// </summary>
        public static string BuildHlsRemuxArguments(string input, string playlistPath, string segmentPattern, bool transcode = false, int segmentSeconds = DefaultHlsSegmentSeconds, int listSize = DefaultHlsListSize, int startNumber = 0)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -nostats -loglevel error");
            sb.Append(" -probesize 1000000 -analyzeduration 1000000");
            if (MpegTsHlsRemux.IsHttpInput(input))
            {
                // FAST / IPTV origins often require a User-Agent and stall without a socket timeout.
                sb.Append(" -user_agent ").Append(FillerFormatAuditor.Quote("RightBack-HLS-Remux/1.0"));
                sb.Append(" -timeout 15000000 -rw_timeout 15000000");
                sb.Append(" -reconnect 1 -reconnect_streamed 1 -reconnect_delay_max 4");
            }
            sb.Append(" -i ").Append(FillerFormatAuditor.Quote(input));
            sb.Append(" -map 0:v:0 -map 0:a:0?");
            if (transcode)
            {
                sb.Append(" -c:v libx264 -preset veryfast -c:a aac");
            }
            else
            {
                sb.Append(" -c copy");
            }
            sb.Append(" -f hls -hls_time ").Append(Math.Max(1, segmentSeconds).ToString(ci));
            sb.Append(" -hls_list_size ").Append(Math.Max(3, listSize).ToString(ci));
            sb.Append(" -hls_flags delete_segments+independent_segments+omit_endlist+program_date_time");
            sb.Append(" -start_number ").Append(Math.Max(0, startNumber).ToString(ci));
            sb.Append(" -hls_segment_type mpegts");
            sb.Append(" -hls_segment_filename ").Append(FillerFormatAuditor.Quote(segmentPattern));
            sb.Append(' ').Append(FillerFormatAuditor.Quote(playlistPath));
            return sb.ToString();
        }
    }
}
