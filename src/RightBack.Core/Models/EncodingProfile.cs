namespace RightBack.Core.Models
{
    public enum TargetDevice
    {
        CrtAnalog = 0,
        Hdtv = 1,
        DirectEmby = 2
    }

    /// <summary>Resolution-aware encode target. Output never exceeds the source size.</summary>
    public sealed class EncodingProfile
    {
        public string Name { get; set; }

        public TargetDevice Device { get; set; }

        /// <summary>Maximum output display width (e.g. 720 for NTSC CRT, 1920 for HDTV).</summary>
        public int MaxWidth { get; set; }

        /// <summary>Maximum output display height (e.g. 480 for NTSC CRT, 1080 for HDTV).</summary>
        public int MaxHeight { get; set; }

        public string VideoCodec { get; set; } = "libx264";

        public int? VideoBitrateKbps { get; set; }

        public static EncodingProfile NtscCrt()
        {
            return new EncodingProfile { Name = "NTSC CRT", Device = TargetDevice.CrtAnalog, MaxWidth = 720, MaxHeight = 480 };
        }

        public static EncodingProfile FullHd()
        {
            return new EncodingProfile { Name = "1080p HDTV", Device = TargetDevice.Hdtv, MaxWidth = 1920, MaxHeight = 1080 };
        }
    }
}
