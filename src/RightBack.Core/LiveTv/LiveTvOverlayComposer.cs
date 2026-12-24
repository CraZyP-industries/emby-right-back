using System;
using System.Collections.Generic;
using System.IO;
using RightBack.Core.Weather;

namespace RightBack.Core.LiveTv
{
    /// <summary>Builds overlay PNG files and the compose request for one Live TV segment.</summary>
    public static class LiveTvOverlayComposer
    {
        public static LiveTvOverlayComposeRequest Compose(
            LiveTvOverlaySettings settings,
            GpuOverlayResolution overlay,
            ChannelBugConfig bug,
            BroadcastSegment segment,
            IList<BroadcastSegment> queue,
            int queueIndex,
            double seekSeconds,
            double durationSeconds,
            LiveTvStreamProfile profile,
            HdCrtSettings hdCrt,
            LocalWeatherSnapshot weather,
            string workDirectory,
            Func<string, bool> fileExists = null,
            int frameWidth = 0,
            int frameHeight = 0)
        {
            settings = settings ?? LiveTvOverlaySettings.Default;
            overlay = overlay ?? GpuOverlayResolution.SoftwareDefault;
            var plan = BroadcastOverlayPlanner.Plan(settings, bug, segment, queue, queueIndex, seekSeconds, durationSeconds, weather, fileExists);
            if (!plan.HasAny)
            {
                return null;
            }

            // Rich overlays (Now/Next or ticker) use the multi-layer graph. A bug alone keeps the original graph
            // unless GPU overlay compositing is on.
            if (!plan.ApplyNowNext && !plan.ApplyWeatherTicker && !(plan.ApplyBug && overlay.UsesGpu))
            {
                return null;
            }

            int frameW, frameH;
            LiveTvOverlayLayout.FrameSize(profile, hdCrt, out frameW, out frameH);
            if (profile == LiveTvStreamProfile.Default && frameWidth >= 16 && frameHeight >= 16)
            {
                frameW = (frameWidth / 2) * 2;
                frameH = (frameHeight / 2) * 2;
            }
            else if (profile == LiveTvStreamProfile.Default && overlay.UsesGpu)
            {
                // GPU overlays use the probed frame size. Without it, the CPU overlay scales to the real picture.
                overlay = new GpuOverlayResolution
                {
                    RequestedBackend = overlay.RequestedBackend,
                    EffectiveBackend = GpuOverlayBackend.Software,
                    UsedSoftwareFallback = true,
                    Reason = "Source frame size is unknown; CPU overlay keeps banners aligned."
                };
            }
            var layers = new List<LiveTvOverlayLayer>();
            var dir = string.IsNullOrWhiteSpace(workDirectory) ? Path.Combine(Path.GetTempPath(), "wbrb-overlays") : workDirectory;

            int drawW = frameW;
            if (profile == LiveTvStreamProfile.HdCrt && (hdCrt ?? HdCrtSettings.Default).Mode == HdCrtResolutionMode.P480p)
            {
                // Draw banners in square pixels, then squeeze them into the 720-wide anamorphic frame.
                drawW = HdCrtProfile.SquarePixelCanvasWidth(HdCrtResolutionMode.P480p);
            }

            if (plan.ApplyWeatherTicker)
            {
                var png = LiveTvOverlayRenderer.RenderWeatherTickerPng(plan.WeatherText, plan.WeatherIsAlert, drawW, frameH);
                var path = LiveTvOverlayRenderer.WritePng(dir, "ticker-" + queueIndex.ToString() + ".png", png);
                layers.Add(new LiveTvOverlayLayer
                {
                    ImagePath = path,
                    X = 0,
                    Y = 0,
                    Width = frameW,
                    Height = LiveTvOverlayLayout.TickerHeight(frameH),
                    Opacity = 1.0,
                    HideAfterSeconds = plan.WeatherHideAfterSeconds,
                    Role = "ticker",
                    Placement = "top",
                    MarginPx = 0
                });
            }

            if (plan.ApplyNowNext)
            {
                int h = LiveTvOverlayLayout.LowerThirdHeight(frameH);
                var png = LiveTvOverlayRenderer.RenderNowNextPng(plan.NowTitle, plan.NextTitle, drawW, frameH);
                var path = LiveTvOverlayRenderer.WritePng(dir, "l3-" + queueIndex.ToString() + ".png", png);
                int margin = profile == LiveTvStreamProfile.CrtNtsc ? 16 : 24;
                layers.Add(new LiveTvOverlayLayer
                {
                    ImagePath = path,
                    X = 0,
                    Y = Math.Max(0, frameH - h - (plan.ApplyBug ? margin : 8)),
                    Width = frameW,
                    Height = h,
                    Opacity = 1.0,
                    HideAfterSeconds = plan.NowNextHideAfterSeconds,
                    Role = "l3",
                    Placement = "bottom",
                    MarginPx = plan.ApplyBug ? margin : 8
                });
            }

            if (plan.ApplyBug && bug != null)
            {
                int bugW = profile == LiveTvStreamProfile.HdCrt
                    ? HdCrtProfile.BugWidthPx((hdCrt ?? HdCrtSettings.Default).Mode, bug.WidthPercent)
                    : Math.Max(16, ((frameW * bug.WidthPercent / 100) / 2) * 2);
                int bugH = EstimateBugHeight(bug.ImagePath, bugW);
                if (profile == LiveTvStreamProfile.HdCrt && (hdCrt ?? HdCrtSettings.Default).Mode == HdCrtResolutionMode.P480p)
                {
                    bugH = Math.Max(2, ((bugH * 32 / 27) / 2) * 2);
                }
                int margin = bug.MarginPx;
                int x = margin;
                int y = margin;
                switch (bug.NormalizedCorner)
                {
                    case ChannelBugConfig.CornerTopRight:
                        x = Math.Max(0, frameW - bugW - margin);
                        y = margin;
                        break;
                    case ChannelBugConfig.CornerBottomLeft:
                        x = margin;
                        y = Math.Max(0, frameH - bugH - margin);
                        break;
                    case ChannelBugConfig.CornerBottomRight:
                        x = Math.Max(0, frameW - bugW - margin);
                        y = Math.Max(0, frameH - bugH - margin);
                        break;
                }
                layers.Add(new LiveTvOverlayLayer
                {
                    ImagePath = bug.ImagePath,
                    X = x,
                    Y = y,
                    Width = bugW,
                    Height = profile == LiveTvStreamProfile.HdCrt && (hdCrt ?? HdCrtSettings.Default).Mode == HdCrtResolutionMode.P480p ? bugH : 0,
                    Opacity = bug.Opacity,
                    HideAfterSeconds = bug.HideAfterSeconds,
                    Role = "bug",
                    Placement = "bug",
                    MarginPx = margin,
                    WidthPercent = bug.WidthPercent,
                    BugCorner = bug.NormalizedCorner
                });

            if (overlay.UsesGpu && overlay.EffectiveBackend == GpuOverlayBackend.Vaapi)
            {
                bool hasBug = false;
                for (int i = 0; i < layers.Count; i++)
                {
                    if (layers[i] != null && string.Equals(layers[i].Role, "bug", StringComparison.OrdinalIgnoreCase))
                    {
                        hasBug = true;
                        break;
                    }
                }
                if (hasBug)
                {
                    // ffmpeg 5.1 overlay_vaapi blends with global alpha only, which would turn a transparent bug into a box.
                    overlay = new GpuOverlayResolution
                    {
                        RequestedBackend = overlay.RequestedBackend,
                        EffectiveBackend = GpuOverlayBackend.Software,
                        UsedSoftwareFallback = true,
                        Reason = "VAAPI overlay cannot keep a transparent channel bug; CPU overlay is used."
                    };
                }
            }
            }

            if (layers.Count == 0)
            {
                return null;
            }

            return new LiveTvOverlayComposeRequest
            {
                Overlay = overlay,
                Layers = layers
            };
        }

        private static int EstimateBugHeight(string imagePath, int bugW)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath))
                {
                    int w, h;
                    var bytes = File.ReadAllBytes(imagePath);
                    if ((PngCodec.TryReadIhdr(bytes, out w, out h) || TryReadWebpSize(bytes, out w, out h)) && w > 0 && h > 0)
                    {
                        return Math.Max(2, ((bugW * h / w) / 2) * 2);
                    }
                }
            }
            catch (Exception)
            {
            }
            return Math.Max(2, bugW);
        }

        /// <summary>Reads width and height from a WebP VP8, VP8L or VP8X header.</summary>
        public static bool TryReadWebpSize(byte[] data, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (data == null || data.Length < 30)
            {
                return false;
            }
            if (data[0] != (byte)'R' || data[1] != (byte)'I' || data[2] != (byte)'F' || data[3] != (byte)'F'
                || data[8] != (byte)'W' || data[9] != (byte)'E' || data[10] != (byte)'B' || data[11] != (byte)'P')
            {
                return false;
            }
            string chunk = System.Text.Encoding.ASCII.GetString(data, 12, 4);
            if (chunk == "VP8X" && data.Length >= 30)
            {
                width = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
                height = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
                return width > 0 && height > 0;
            }
            if (chunk == "VP8L" && data.Length >= 25 && data[20] == 0x2f)
            {
                int bits = data[21] | (data[22] << 8) | (data[23] << 16) | (data[24] << 24);
                width = (bits & 0x3FFF) + 1;
                height = ((bits >> 14) & 0x3FFF) + 1;
                return width > 0 && height > 0;
            }
            if (chunk == "VP8 " && data.Length >= 30 && data[23] == 0x9d && data[24] == 0x01 && data[25] == 0x2a)
            {
                width = (data[26] | (data[27] << 8)) & 0x3FFF;
                height = (data[28] | (data[29] << 8)) & 0x3FFF;
                return width > 0 && height > 0;
            }
            return false;
        }
    }
}
