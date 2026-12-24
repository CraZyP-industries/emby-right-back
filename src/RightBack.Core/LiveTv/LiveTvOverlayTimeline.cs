using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>One constant overlay slice of a Live TV ffmpeg segment.</summary>
    public sealed class LiveTvOverlayPhase
    {
        public double StartSeconds { get; set; }

        public double DurationSeconds { get; set; }

        public List<LiveTvOverlayLayer> Layers { get; set; } = new List<LiveTvOverlayLayer>();
    }

    /// <summary>
    /// Splits a segment when the GPU overlay filter cannot hide a timed banner.
    /// CUDA, QSV and the CPU overlay hide in one pass. VAAPI and Vulkan on ffmpeg 5.1 cannot.
    /// </summary>
    public static class LiveTvOverlayTimeline
    {
        public static List<LiveTvOverlayPhase> Build(double durationSeconds, IList<LiveTvOverlayLayer> layers, GpuOverlayBackend backend)
        {
            var phases = new List<LiveTvOverlayPhase>();
            if (durationSeconds < 0.2)
            {
                return phases;
            }

            var source = layers ?? new List<LiveTvOverlayLayer>();
            if (LiveTvOverlayFilterBuilder.SupportsTimedOverlay(backend) || !HasEarlyHide(source, durationSeconds))
            {
                phases.Add(new LiveTvOverlayPhase
                {
                    StartSeconds = 0,
                    DurationSeconds = durationSeconds,
                    Layers = CloneVisible(source, 0, durationSeconds, true)
                });
                return phases;
            }

            var cuts = new List<double> { 0, durationSeconds };
            for (int i = 0; i < source.Count; i++)
            {
                var layer = source[i];
                if (layer == null || layer.HideAfterSeconds <= 0.2 || layer.HideAfterSeconds >= durationSeconds - 0.05)
                {
                    continue;
                }
                AddCut(cuts, layer.HideAfterSeconds);
            }
            cuts.Sort();

            for (int i = 0; i < cuts.Count - 1; i++)
            {
                double start = cuts[i];
                double end = cuts[i + 1];
                double length = end - start;
                if (length < 0.2)
                {
                    continue;
                }
                phases.Add(new LiveTvOverlayPhase
                {
                    StartSeconds = start,
                    DurationSeconds = length,
                    Layers = CloneVisible(source, start, length, false)
                });
            }
            return phases;
        }

        private static bool HasEarlyHide(IList<LiveTvOverlayLayer> layers, double durationSeconds)
        {
            for (int i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                if (layer != null && layer.HideAfterSeconds > 0.2 && layer.HideAfterSeconds < durationSeconds - 0.05)
                {
                    return true;
                }
            }
            return false;
        }

        private static void AddCut(List<double> cuts, double value)
        {
            for (int i = 0; i < cuts.Count; i++)
            {
                if (Math.Abs(cuts[i] - value) < 0.05)
                {
                    return;
                }
            }
            cuts.Add(value);
        }

        private static List<LiveTvOverlayLayer> CloneVisible(IList<LiveTvOverlayLayer> layers, double phaseStart, double phaseDuration, bool keepHide)
        {
            var visible = new List<LiveTvOverlayLayer>();
            for (int i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                if (layer == null)
                {
                    continue;
                }
                if (layer.HideAfterSeconds > 0 && layer.HideAfterSeconds <= phaseStart + 0.05)
                {
                    continue;
                }
                double hide = 0;
                if (keepHide)
                {
                    hide = layer.HideAfterSeconds;
                }
                else if (layer.HideAfterSeconds > 0)
                {
                    hide = Math.Max(0, layer.HideAfterSeconds - phaseStart);
                    if (hide >= phaseDuration - 0.05)
                    {
                        hide = 0;
                    }
                }
                visible.Add(new LiveTvOverlayLayer
                {
                    ImagePath = layer.ImagePath,
                    X = layer.X,
                    Y = layer.Y,
                    Width = layer.Width,
                    Height = layer.Height,
                    Opacity = layer.Opacity,
                    HideAfterSeconds = hide,
                    Role = layer.Role,
                    Placement = layer.Placement,
                    MarginPx = layer.MarginPx,
                    WidthPercent = layer.WidthPercent,
                    BugCorner = layer.BugCorner
                });
            }
            return visible;
        }
    }
}
