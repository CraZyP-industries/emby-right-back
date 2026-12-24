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

            if (plan.ApplyWeatherTicker)
            {
                var png = LiveTvOverlayRenderer.RenderWeatherTickerPng(plan.WeatherText, plan.WeatherIsAlert, frameW, frameH);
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
                var png = LiveTvOverlayRenderer.RenderNowNextPng(plan.NowTitle, plan.NextTitle, frameW, frameH);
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
                    Height = 0,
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
                    if (PngCodec.TryReadIhdr(File.ReadAllBytes(imagePath), out w, out h) && w > 0 && h > 0)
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
    }
}
