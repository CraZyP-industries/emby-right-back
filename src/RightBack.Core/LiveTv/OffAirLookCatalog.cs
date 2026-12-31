using System;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Stand-by screen looks. Age keys follow the channel. Theme keys are neutral palette names.
    /// Query parameter <see cref="QueryName"/> overrides the owner setting when the value is a known key.
    /// </summary>
    public static class OffAirLookCatalog
    {
        public const string QueryName = "offAirLook";

        public const string Automatic = "automatic";

        public const string TestCard = "test-card";
        public const string StandBySlide = "stand-by-slide";
        public const string ColorBars = "color-bars";
        public const string CharacterGenerator = "character-generator";
        public const string DigitalCable = "digital-cable";
        public const string PresentDay = "present-day";

        public const string ListingsBlue = "listings-blue";
        public const string CableNavy = "cable-navy";
        public const string SatelliteSlate = "satellite-slate";
        public const string RecorderIndigo = "recorder-indigo";

        public static readonly string[] LookKeys =
        {
            TestCard,
            StandBySlide,
            ColorBars,
            CharacterGenerator,
            DigitalCable,
            PresentDay,
            ListingsBlue,
            CableNavy,
            SatelliteSlate,
            RecorderIndigo
        };

        public static readonly string[] SettingKeys =
        {
            Automatic,
            TestCard,
            StandBySlide,
            ColorBars,
            CharacterGenerator,
            DigitalCable,
            PresentDay,
            ListingsBlue,
            CableNavy,
            SatelliteSlate,
            RecorderIndigo
        };

        /// <summary>Returns a known look key, or null when the value is missing or unknown.</summary>
        public static string TryParseLook(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            string trimmed = value.Trim();
            for (int i = 0; i < LookKeys.Length; i++)
            {
                if (string.Equals(LookKeys[i], trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return LookKeys[i];
                }
            }
            return null;
        }

        /// <summary>Owner setting. Unknown or blank values become Automatic.</summary>
        public static string NormalizeSetting(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), Automatic, StringComparison.OrdinalIgnoreCase))
            {
                return Automatic;
            }
            return TryParseLook(value) ?? Automatic;
        }

        /// <summary>
        /// Highest priority first: a valid client look, then a single owner look, then Automatic.
        /// An unknown or missing client value is ignored.
        /// </summary>
        public static string Resolve(VirtualChannelDefinition channel, string ownerSetting, string requestedLook)
        {
            string requested = TryParseLook(requestedLook);
            if (requested != null)
            {
                return requested;
            }
            string setting = NormalizeSetting(ownerSetting);
            if (!string.Equals(setting, Automatic, StringComparison.Ordinal))
            {
                return setting;
            }
            return AutomaticLook(channel);
        }

        /// <summary>
        /// Old-branding channels use the start year of their branding range.
        /// A regular channel uses its applied station year. Every other channel uses present day.
        /// </summary>
        public static string AutomaticLook(VirtualChannelDefinition channel)
        {
            int? year = AgeYear(channel);
            if (!year.HasValue)
            {
                return PresentDay;
            }
            return LookForYear(year.Value);
        }

        public static int? AgeYear(VirtualChannelDefinition channel)
        {
            var era = channel == null ? null : StationEraCatalog.FindForChannel(channel);
            if (era != null && era.IsOldBranding)
            {
                return ParseYear(era.Start);
            }
            if (channel != null && channel.StationYear.HasValue && channel.StationYear.Value > 0)
            {
                return channel.StationYear.Value;
            }
            return null;
        }

        /// <summary>
        /// Through 1969 uses the test card, including branding that starts before 1950.
        /// 1970-1979 slide, 1980-1989 color bars, 1990-1999 character generator,
        /// 2000-2009 digital cable, 2010 and later present day.
        /// </summary>
        public static string LookForYear(int year)
        {
            if (year <= 1969) return TestCard;
            if (year <= 1979) return StandBySlide;
            if (year <= 1989) return ColorBars;
            if (year <= 1999) return CharacterGenerator;
            if (year <= 2009) return DigitalCable;
            return PresentDay;
        }

        public static int? ParseYear(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            string text = value.Trim();
            if (text.Length >= 4
                && int.TryParse(text.Substring(0, 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out int year)
                && year > 0)
            {
                return year;
            }
            return null;
        }
    }
}
