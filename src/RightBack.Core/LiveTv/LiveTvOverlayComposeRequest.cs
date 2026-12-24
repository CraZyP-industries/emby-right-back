using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>Overlay images and GPU backend for one Live TV ffmpeg segment.</summary>
    public sealed class LiveTvOverlayComposeRequest
    {
        public GpuOverlayResolution Overlay { get; set; }

        public List<LiveTvOverlayLayer> Layers { get; set; } = new List<LiveTvOverlayLayer>();

        public bool HasLayers => Layers != null && Layers.Count > 0;

        public GpuOverlayBackend Backend
        {
            get
            {
                return Overlay != null ? Overlay.EffectiveBackend : GpuOverlayBackend.Software;
            }
        }
    }
}
