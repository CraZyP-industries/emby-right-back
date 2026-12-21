using System;
using System.Runtime.Serialization;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// v1.4: optional on-screen channel bug / watermark overlay settings for a virtual Live TV channel.
    /// Stored under the channel's JSON "bug" property; omitted when unused for 100% v1.3.x compatibility.
    /// </summary>
    [DataContract]
    public sealed class ChannelBugConfig
    {
        public const string CornerTopLeft = "TopLeft";
        public const string CornerTopRight = "TopRight";
        public const string CornerBottomLeft = "BottomLeft";
        public const string CornerBottomRight = "BottomRight";

        public const string DefaultCorner = CornerBottomRight;
        public const double MinOpacity = 0.1;
        public const double MaxOpacity = 1.0;
        public const double DefaultOpacity = 0.7;

        public const int MinWidthPercent = 3;
        public const int MaxWidthPercent = 25;
        public const int DefaultWidthPercent = 10;

        public const int MinMarginPx = 0;
        public const int MaxMarginPx = 120;
        public const int DefaultMarginPx = 24;

        private string _corner = DefaultCorner;
        private double _opacity = DefaultOpacity;
        private int _widthPercent = DefaultWidthPercent;
        private int _marginPx = DefaultMarginPx;
        private int _hideAfterSeconds;
        private bool _hideDuringBreaks = true;

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            // DataContract deserialization skips field initializers, so partial JSON still gets clean defaults.
            _corner = DefaultCorner;
            _opacity = DefaultOpacity;
            _widthPercent = DefaultWidthPercent;
            _marginPx = DefaultMarginPx;
            _hideAfterSeconds = 0;
            _hideDuringBreaks = true;
        }

        [DataMember(Name = "enabled", Order = 0)]
        public bool Enabled { get; set; }

        /// <summary>Local PNG or WebP path on the Emby server, for example /fieldstation42/bugs/mtv.png.</summary>
        [DataMember(Name = "imagePath", Order = 1, EmitDefaultValue = false)]
        public string ImagePath { get; set; }

        /// <summary>TopLeft, TopRight, BottomLeft or BottomRight. Default BottomRight.</summary>
        [DataMember(Name = "corner", Order = 2, EmitDefaultValue = false)]
        public string Corner
        {
            get { return _corner; }
            set { _corner = NormalizeCorner(value); }
        }

        /// <summary>Alpha opacity from 0.1 to 1.0. Default 0.7.</summary>
        [DataMember(Name = "opacity", Order = 3)]
        public double Opacity
        {
            get { return _opacity; }
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
                {
                    _opacity = DefaultOpacity;
                }
                else
                {
                    _opacity = Math.Max(MinOpacity, Math.Min(MaxOpacity, value));
                }
            }
        }

        /// <summary>Bug width as a percentage of video width (3-25), preserving aspect ratio. Default 10.</summary>
        [DataMember(Name = "widthPercent", Order = 4)]
        public int WidthPercent
        {
            get { return _widthPercent; }
            set
            {
                _widthPercent = value <= 0
                    ? DefaultWidthPercent
                    : Math.Max(MinWidthPercent, Math.Min(MaxWidthPercent, value));
            }
        }

        /// <summary>Edge margin in pixels (0-120). Default 24.</summary>
        [DataMember(Name = "marginPx", Order = 5)]
        public int MarginPx
        {
            get { return _marginPx; }
            set { _marginPx = Math.Max(MinMarginPx, Math.Min(MaxMarginPx, value)); }
        }

        /// <summary>0 = always visible; > 0 = show for the first N seconds of each program segment, then hide.</summary>
        [DataMember(Name = "hideAfterSeconds", Order = 6)]
        public int HideAfterSeconds
        {
            get { return _hideAfterSeconds; }
            set { _hideAfterSeconds = Math.Max(0, value); }
        }

        /// <summary>When true (default), do not burn the bug onto commercial breaks, bumpers, idents or sign-offs.</summary>
        [DataMember(Name = "hideDuringBreaks", Order = 7)]
        public bool HideDuringBreaks
        {
            get { return _hideDuringBreaks; }
            set { _hideDuringBreaks = value; }
        }

        /// <summary>True when the bug is enabled and has a non-blank image path.</summary>
        public bool IsActive => Enabled && !string.IsNullOrWhiteSpace(ImagePath);

        /// <summary>Canonical corner string (TopLeft, TopRight, BottomLeft or BottomRight).</summary>
        public string NormalizedCorner => NormalizeCorner(_corner);

        public static string NormalizeCorner(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant().Replace("-", string.Empty).Replace("_", string.Empty).Replace(" ", string.Empty);
            switch (v)
            {
                case "topleft": return CornerTopLeft;
                case "topright": return CornerTopRight;
                case "bottomleft": return CornerBottomLeft;
                case "bottomright":
                default:
                    return CornerBottomRight;
            }
        }
    }
}
