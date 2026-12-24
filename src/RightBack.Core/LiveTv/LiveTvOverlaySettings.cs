using System;
using System.Globalization;
using System.Runtime.Serialization;

namespace RightBack.Core.LiveTv
{
    /// <summary>GPU overlay backend used to composite Live TV overlays.</summary>
    public enum GpuOverlayBackend
    {
        /// <summary>CPU <c>overlay</c> filter. Always available.</summary>
        Software = 0,

        /// <summary><c>overlay_vaapi</c> after <c>hwupload</c>.</summary>
        Vaapi = 1,

        /// <summary><c>overlay_cuda</c> after <c>hwupload_cuda</c>.</summary>
        Cuda = 2,

        /// <summary><c>overlay_qsv</c> after <c>hwupload</c>.</summary>
        Qsv = 3,

        /// <summary><c>overlay_vulkan</c> after <c>hwupload</c>, then download for the encoder.</summary>
        Vulkan = 4
    }

    /// <summary>
    /// Opt-in Live TV overlay settings. Every switch defaults to off so existing streams stay unchanged.
    /// CRT scanlines and other display effects stay client-side and are never written into this object.
    /// </summary>
    [DataContract]
    public sealed class LiveTvOverlaySettings
    {
        public const int DefaultNowNextSeconds = 8;
        public const int MinNowNextSeconds = 3;
        public const int MaxNowNextSeconds = 20;

        public const int DefaultWeatherTickerSeconds = 12;
        public const int MinWeatherTickerSeconds = 4;
        public const int MaxWeatherTickerSeconds = 30;

        public const string BackendAuto = "Auto";
        public const string BackendSoftware = "Software";
        public const string BackendVaapi = "Vaapi";
        public const string BackendCuda = "Cuda";
        public const string BackendQsv = "Qsv";
        public const string BackendVulkan = "Vulkan";

        public static readonly LiveTvOverlaySettings Default = new LiveTvOverlaySettings();

        private int _nowNextSeconds = DefaultNowNextSeconds;
        private int _weatherTickerSeconds = DefaultWeatherTickerSeconds;
        private string _gpuBackend = BackendAuto;

        /// <summary>Master switch for Now/Next banners, the weather ticker, and GPU overlay compositing. Default false.</summary>
        [DataMember(Name = "enabled")]
        public bool Enabled { get; set; }

        /// <summary>Show a Now/Next lower-third at the start of a show and when returning from a break. Default false.</summary>
        [DataMember(Name = "enableNowNextLowerThird")]
        public bool EnableNowNextLowerThird { get; set; }

        /// <summary>How long the Now/Next banner stays on screen, in seconds (3-20, default 8).</summary>
        [DataMember(Name = "nowNextSeconds")]
        public int NowNextSeconds
        {
            get { return _nowNextSeconds; }
            set { _nowNextSeconds = Clamp(value, MinNowNextSeconds, MaxNowNextSeconds, DefaultNowNextSeconds); }
        }

        /// <summary>Show a weather / alert ticker. Needs local weather to be enabled as well. Default false.</summary>
        [DataMember(Name = "enableWeatherTicker")]
        public bool EnableWeatherTicker { get; set; }

        /// <summary>How long the weather ticker stays on screen, in seconds (4-30, default 12).</summary>
        [DataMember(Name = "weatherTickerSeconds")]
        public int WeatherTickerSeconds
        {
            get { return _weatherTickerSeconds; }
            set { _weatherTickerSeconds = Clamp(value, MinWeatherTickerSeconds, MaxWeatherTickerSeconds, DefaultWeatherTickerSeconds); }
        }

        /// <summary>
        /// Composite overlays with a GPU filter when one is available. Default false.
        /// When false, overlays still use the CPU <c>overlay</c> filter.
        /// </summary>
        [DataMember(Name = "enableGpuOverlayCompositing")]
        public bool EnableGpuOverlayCompositing { get; set; }

        /// <summary>Auto, Software, Vaapi, Cuda, Qsv or Vulkan. Default Auto.</summary>
        [DataMember(Name = "gpuBackend")]
        public string GpuBackend
        {
            get { return _gpuBackend; }
            set { _gpuBackend = NormalizeBackend(value); }
        }

        /// <summary>True when any burned-in overlay from this settings object should be drawn.</summary>
        public bool HasBroadcastOverlays => Enabled && (EnableNowNextLowerThird || EnableWeatherTicker);

        public static string NormalizeBackend(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant().Replace("-", string.Empty).Replace("_", string.Empty);
            switch (v)
            {
                case "software":
                case "sw":
                case "cpu":
                case "overlay":
                    return BackendSoftware;
                case "vaapi":
                    return BackendVaapi;
                case "cuda":
                case "nvenc":
                case "nvidia":
                    return BackendCuda;
                case "qsv":
                case "quicksync":
                    return BackendQsv;
                case "vulkan":
                case "vk":
                    return BackendVulkan;
                default:
                    return BackendAuto;
            }
        }

        public static GpuOverlayBackend ParseBackend(string value)
        {
            switch (NormalizeBackend(value))
            {
                case BackendSoftware: return GpuOverlayBackend.Software;
                case BackendVaapi: return GpuOverlayBackend.Vaapi;
                case BackendCuda: return GpuOverlayBackend.Cuda;
                case BackendQsv: return GpuOverlayBackend.Qsv;
                case BackendVulkan: return GpuOverlayBackend.Vulkan;
                default: return GpuOverlayBackend.Software;
            }
        }

        public static string FormatBackend(GpuOverlayBackend backend)
        {
            switch (backend)
            {
                case GpuOverlayBackend.Vaapi: return BackendVaapi;
                case GpuOverlayBackend.Cuda: return BackendCuda;
                case GpuOverlayBackend.Qsv: return BackendQsv;
                case GpuOverlayBackend.Vulkan: return BackendVulkan;
                default: return BackendSoftware;
            }
        }

        private static int Clamp(int value, int min, int max, int fallback)
        {
            if (value <= 0)
            {
                return fallback;
            }
            return Math.Max(min, Math.Min(max, value));
        }
    }

    /// <summary>One overlay image to composite onto a Live TV segment.</summary>
    public sealed class LiveTvOverlayLayer
    {
        public string ImagePath { get; set; }

        public int X { get; set; }

        public int Y { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        /// <summary>0.1 to 1.0. Baked into the PNG; GPU filters that support alpha also receive it.</summary>
        public double Opacity { get; set; } = 1.0;

        /// <summary>Seconds from the start of this ffmpeg segment after which the overlay is hidden. 0 = whole segment.</summary>
        public double HideAfterSeconds { get; set; }

        /// <summary>Short name used in filter labels and logs: bug, l3 or ticker.</summary>
        public string Role { get; set; }

        /// <summary>top, bottom or bug. Software overlay on the default profile uses this instead of a guessed frame size.</summary>
        public string Placement { get; set; }

        /// <summary>Edge margin in pixels for a bottom banner or corner bug.</summary>
        public int MarginPx { get; set; }

        /// <summary>Corner bug width as a percent of the main video. 0 for banners.</summary>
        public int WidthPercent { get; set; }

        /// <summary>TopLeft, TopRight, BottomLeft or BottomRight for a corner bug.</summary>
        public string BugCorner { get; set; }
    }

    /// <summary>Resolved overlay work for one Live TV segment.</summary>
    public sealed class LiveTvOverlayPlan
    {
        public static readonly LiveTvOverlayPlan None = new LiveTvOverlayPlan();

        public bool ApplyBug { get; set; }

        public bool ApplyNowNext { get; set; }

        public bool ApplyWeatherTicker { get; set; }

        public double NowNextHideAfterSeconds { get; set; }

        public double WeatherHideAfterSeconds { get; set; }

        public string NowTitle { get; set; }

        public string NextTitle { get; set; }

        public string WeatherText { get; set; }

        public bool WeatherIsAlert { get; set; }

        public bool HasAny => ApplyBug || ApplyNowNext || ApplyWeatherTicker;
    }

    /// <summary>Resolved GPU overlay backend for one stream.</summary>
    public sealed class GpuOverlayResolution
    {
        public static readonly GpuOverlayResolution SoftwareDefault = new GpuOverlayResolution
        {
            RequestedBackend = GpuOverlayBackend.Software,
            EffectiveBackend = GpuOverlayBackend.Software,
            UsedSoftwareFallback = false,
            Reason = "CPU overlay selected."
        };

        public GpuOverlayBackend RequestedBackend { get; set; }

        public GpuOverlayBackend EffectiveBackend { get; set; }

        public bool UsedSoftwareFallback { get; set; }

        public string Reason { get; set; } = string.Empty;

        public bool UsesGpu => EffectiveBackend != GpuOverlayBackend.Software;
    }

    /// <summary>ffmpeg overlay filters and devices found on the host.</summary>
    public sealed class GpuOverlayCapabilities
    {
        public bool HasOverlayVaapi { get; set; }

        public bool HasOverlayCuda { get; set; }

        public bool HasOverlayQsv { get; set; }

        public bool HasOverlayVulkan { get; set; }

        public bool HasHwuploadCuda { get; set; }

        public bool HasVulkanDevice { get; set; }

        public DateTime ProbedAtUtc { get; set; }
    }

    /// <summary>Integer overlay position. GPU filters on ffmpeg 5.1 need numbers, not W-w expressions.</summary>
    public static class LiveTvOverlayLayout
    {
        public static void FrameSize(LiveTvStreamProfile profile, HdCrtSettings hdCrt, out int width, out int height)
        {
            if (profile == LiveTvStreamProfile.CrtNtsc)
            {
                width = LiveTvFfmpegArgs.CrtWidth;
                height = LiveTvFfmpegArgs.CrtHeight;
                return;
            }
            if (profile == LiveTvStreamProfile.HdCrt)
            {
                hdCrt = hdCrt ?? HdCrtSettings.Default;
                width = HdCrtProfile.Width(hdCrt.Mode);
                height = HdCrtProfile.Height(hdCrt.Mode);
                return;
            }
            width = 1280;
            height = 720;
        }

        public static int LowerThirdHeight(int frameHeight)
        {
            return Math.Max(48, ((frameHeight * 16 / 100) / 2) * 2);
        }

        public static int TickerHeight(int frameHeight)
        {
            return Math.Max(28, ((frameHeight * 8 / 100) / 2) * 2);
        }

        public static string FormatEnable(double hideAfterSeconds)
        {
            if (hideAfterSeconds <= 0)
            {
                return string.Empty;
            }
            return ":enable='lt(t," + hideAfterSeconds.ToString("0.###", CultureInfo.InvariantCulture) + ")'";
        }
    }
}
