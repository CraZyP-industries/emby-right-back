using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Builds the ffmpeg filter_complex that composites one or more overlay images.
    /// GPU graphs use overlay_vaapi, overlay_cuda, overlay_qsv or overlay_vulkan.
    /// The CPU graph uses the classic overlay filter. CRT scanlines are never added.
    /// </summary>
    public static class LiveTvOverlayFilterBuilder
    {
        public static string BuildFilterComplex(
            IList<LiveTvOverlayLayer> layers,
            LiveTvStreamProfile profile,
            HardwareAccelMode encoderMode,
            GpuOverlayBackend overlayBackend,
            HdCrtSettings hdCrt = null,
            string burnInFilter = null)
        {
            if (layers == null || layers.Count == 0)
            {
                throw new ArgumentException("At least one overlay layer is required.", "layers");
            }

            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            string baseFilter = BuildBaseFilter(profile, encoderMode, hdCrt);
            if (!string.IsNullOrEmpty(burnInFilter))
            {
                baseFilter += "," + burnInFilter;
            }
            bool gpu = overlayBackend != GpuOverlayBackend.Software;

            if (gpu)
            {
                sb.Append("[0:v]").Append(baseFilter).Append(',').Append(UploadMain(overlayBackend)).Append("[base0];");
            }
            else
            {
                sb.Append("[0:v]").Append(baseFilter).Append("[base0];");
            }

            bool relativeSoftware = !gpu && profile == LiveTvStreamProfile.Default;
            for (int i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                int input = i + 1;
                string src = "base" + i.ToString(ci);
                string dst = i == layers.Count - 1 ? "mixed" : "base" + (i + 1).ToString(ci);
                sb.Append('[').Append(input.ToString(ci)).Append(":v]");
                sb.Append(PrepareOverlay(layer, overlayBackend, relativeSoftware, profile, hdCrt));
                if (relativeSoftware)
                {
                    sb.Append("[ovp").Append(i.ToString(ci)).Append("];");
                    sb.Append("[ovp").Append(i.ToString(ci)).Append("][").Append(src).Append(']');
                    sb.Append(Scale2Ref(layer));
                    sb.Append("[ov").Append(i.ToString(ci)).Append("][base").Append(i.ToString(ci)).Append("r];");
                    src = "base" + i.ToString(ci) + "r";
                }
                else
                {
                    sb.Append("[ov").Append(i.ToString(ci)).Append("];");
                }

                sb.Append('[').Append(src).Append("][ov").Append(i.ToString(ci)).Append(']');
                sb.Append(OverlayFilter(layer, overlayBackend, relativeSoftware));
                sb.Append('[').Append(dst).Append("];");
            }

            sb.Append("[mixed]");
            var tail = BuildOutputTail(profile, encoderMode, overlayBackend, hdCrt);
            // A bare [mixed][vout] is not a valid filter chain. Pass frames through when no tail is needed.
            sb.Append(string.IsNullOrEmpty(tail) ? "null" : tail);
            sb.Append("[vout]");
            return sb.ToString();
        }

        public static string BuildBaseFilter(LiveTvStreamProfile profile, HardwareAccelMode encoderMode, HdCrtSettings hdCrt)
        {
            if (profile == LiveTvStreamProfile.HdCrt)
            {
                return HdCrtProfile.BuildFrameFilter(hdCrt ?? HdCrtSettings.Default, encoderMode);
            }
            if (profile == LiveTvStreamProfile.CrtNtsc)
            {
                return LiveTvFfmpegArgs.CrtVideoFilter;
            }
            // Keep the source sample aspect ratio. The plain Live TV path and the channel-bug graph do the same.
            return "scale=trunc(iw/2)*2:trunc(ih/2)*2";
        }

        private static string PrepareOverlay(LiveTvOverlayLayer layer, GpuOverlayBackend backend, bool relativeSoftware, LiveTvStreamProfile profile, HdCrtSettings hdCrt)
        {
            var ci = CultureInfo.InvariantCulture;
            var opacity = Math.Max(0.1, Math.Min(1.0, layer.Opacity <= 0 ? 1.0 : layer.Opacity)).ToString("0.##", ci);
            var prep = "format=rgba,colorchannelmixer=aa=" + opacity;
            if (!relativeSoftware)
            {
                int w = Math.Max(2, (layer.Width / 2) * 2);
                string h;
                bool hd480Bug = profile == LiveTvStreamProfile.HdCrt
                    && (hdCrt ?? HdCrtSettings.Default).Mode == HdCrtResolutionMode.P480p
                    && layer != null
                    && string.Equals(layer.Role, "bug", StringComparison.OrdinalIgnoreCase);
                if (hd480Bug)
                {
                    // 480p pixels are 32:27. Stretch the bug height so it keeps its shape on a 16:9 screen.
                    h = "trunc(" + w.ToString(ci) + "*32/27*ih/iw/2)*2";
                }
                else
                {
                    h = layer.Height <= 0 ? "-2" : Math.Max(2, (layer.Height / 2) * 2).ToString(ci);
                }
                prep += ",scale=w=" + w.ToString(ci) + ":h=" + h;
            }
            switch (backend)
            {
                case GpuOverlayBackend.Cuda:
                    return prep + ",format=yuva420p,hwupload_cuda";
                case GpuOverlayBackend.Vaapi:
                    // Emby 4.10 ffmpeg 5.1 overlay_vaapi needs an alpha overlay surface. nv12 would drop it.
                    return prep + ",format=yuva420p,hwupload";
                case GpuOverlayBackend.Qsv:
                    return prep + ",format=rgb32,hwupload=extra_hw_frames=64";
                case GpuOverlayBackend.Vulkan:
                    return prep + ",format=rgba,hwupload";
                default:
                    return prep;
            }
        }

        private static string Scale2Ref(LiveTvOverlayLayer layer)
        {
            var ci = CultureInfo.InvariantCulture;
            if (layer != null && string.Equals(layer.Role, "bug", StringComparison.OrdinalIgnoreCase) && layer.WidthPercent > 0)
            {
                return "scale2ref=w=trunc(main_w*" + layer.WidthPercent.ToString(ci) + "/100/2)*2:h=-2";
            }
            return "scale2ref=w=main_w:h=-2";
        }

        private static string UploadMain(GpuOverlayBackend backend)
        {
            switch (backend)
            {
                case GpuOverlayBackend.Cuda:
                    return "format=yuv420p,hwupload_cuda";
                case GpuOverlayBackend.Qsv:
                    return "format=nv12,hwupload=extra_hw_frames=64";
                case GpuOverlayBackend.Vulkan:
                    // overlay_vulkan requires the same software format on both inputs.
                    return "format=rgba,hwupload";
                case GpuOverlayBackend.Vaapi:
                    return "format=nv12,hwupload";
                default:
                    return "format=yuv420p";
            }
        }

        private static string OverlayFilter(LiveTvOverlayLayer layer, GpuOverlayBackend backend, bool relativeSoftware)
        {
            var xy = relativeSoftware ? RelativeCoordinates(layer) : IntegerCoordinates(layer);
            var enable = LiveTvOverlayLayout.FormatEnable(layer.HideAfterSeconds);
            switch (backend)
            {
                case GpuOverlayBackend.Vaapi:
                    // ffmpeg 5.1 overlay_vaapi defaults alpha to 0, so this must be set. Opacity is already baked into the PNG.
                    return "overlay_vaapi=" + xy + ":alpha=1";
                case GpuOverlayBackend.Cuda:
                    return "overlay_cuda=" + xy + ":eof_action=" + EofAction(layer);
                case GpuOverlayBackend.Qsv:
                    // Opacity is baked into the PNG; keep the QSV global alpha fully opaque.
                    return "overlay_qsv=" + xy + ":alpha=255:eof_action=" + EofAction(layer);
                case GpuOverlayBackend.Vulkan:
                    return "overlay_vulkan=" + xy;
                default:
                    return "overlay=" + xy + ":format=auto:eof_action=" + EofAction(layer) + enable;
            }
        }

        private static string IntegerCoordinates(LiveTvOverlayLayer layer)
        {
            var ci = CultureInfo.InvariantCulture;
            return "x=" + layer.X.ToString(ci) + ":y=" + layer.Y.ToString(ci);
        }

        private static string RelativeCoordinates(LiveTvOverlayLayer layer)
        {
            var ci = CultureInfo.InvariantCulture;
            int margin = layer != null ? Math.Max(0, layer.MarginPx) : 0;
            var ms = margin.ToString(ci);
            var placement = layer != null ? (layer.Placement ?? string.Empty).Trim().ToLowerInvariant() : string.Empty;
            if (placement == "bug")
            {
                return ChannelBugFilterBuilder.GetOverlayCoordinates(layer.BugCorner, margin);
            }
            if (placement == "bottom")
            {
                return "x=0:y=H-h-" + ms;
            }
            return "x=" + (layer != null ? layer.X : 0).ToString(ci) + ":y=" + (layer != null ? layer.Y : 0).ToString(ci);
        }

        private static string BuildOutputTail(
            LiveTvStreamProfile profile,
            HardwareAccelMode encoderMode,
            GpuOverlayBackend overlayBackend,
            HdCrtSettings hdCrt)
        {
            var parts = new List<string>();
            if (overlayBackend == GpuOverlayBackend.Vulkan)
            {
                parts.Add("hwdownload");
                parts.Add("format=rgba");
                parts.Add("format=yuv420p");
            }
            else if (overlayBackend == GpuOverlayBackend.Cuda && encoderMode != HardwareAccelMode.Nvenc)
            {
                parts.Add("hwdownload");
                parts.Add("format=yuv420p");
            }
            else if (overlayBackend == GpuOverlayBackend.Vaapi && encoderMode != HardwareAccelMode.Vaapi)
            {
                parts.Add("hwdownload");
                parts.Add("format=nv12");
            }
            else if (overlayBackend == GpuOverlayBackend.Qsv && encoderMode != HardwareAccelMode.Qsv)
            {
                parts.Add("hwdownload");
                parts.Add("format=nv12");
            }

            if (profile == LiveTvStreamProfile.HdCrt)
            {
                var interlace = HdCrtProfile.BuildInterlaceTail(hdCrt ?? HdCrtSettings.Default, encoderMode);
                bool framesInSystemMemory = overlayBackend == GpuOverlayBackend.Software
                    || overlayBackend == GpuOverlayBackend.Vulkan
                    || (overlayBackend == GpuOverlayBackend.Cuda && encoderMode != HardwareAccelMode.Nvenc)
                    || (overlayBackend == GpuOverlayBackend.Vaapi && encoderMode != HardwareAccelMode.Vaapi)
                    || (overlayBackend == GpuOverlayBackend.Qsv && encoderMode != HardwareAccelMode.Qsv);
                if (!string.IsNullOrEmpty(interlace) && framesInSystemMemory)
                {
                    parts.Add(interlace);
                }
            }

            bool alreadyHw = overlayBackend == GpuOverlayBackend.Vaapi && encoderMode == HardwareAccelMode.Vaapi
                || overlayBackend == GpuOverlayBackend.Cuda && encoderMode == HardwareAccelMode.Nvenc
                || overlayBackend == GpuOverlayBackend.Qsv && encoderMode == HardwareAccelMode.Qsv;
            if (!alreadyHw)
            {
                var hwTail = ChannelBugFilterBuilder.GetHardwareUploadFilterTail(encoderMode);
                if (!string.IsNullOrEmpty(hwTail))
                {
                    parts.Add(hwTail);
                }
            }

            return parts.Count == 0 ? string.Empty : string.Join(",", parts);
        }

        /// <summary>
        /// True when a timed overlay can disappear after its image input ends.
        /// Emby 4.10 ffmpeg 5.1 overlay_vaapi has no eof_action, and overlay_vulkan has none either,
        /// so those backends split the segment instead of leaving the banner on screen.
        /// </summary>
        public static bool SupportsTimedOverlay(GpuOverlayBackend backend)
        {
            return backend == GpuOverlayBackend.Software
                || backend == GpuOverlayBackend.Cuda
                || backend == GpuOverlayBackend.Qsv;
        }

        private static string EofAction(LiveTvOverlayLayer layer)
        {
            return layer != null && layer.HideAfterSeconds > 0 ? "pass" : "repeat";
        }
    }
}
