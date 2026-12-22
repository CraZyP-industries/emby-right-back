using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.Weather
{
    /// <summary>
    /// v1.9.1: Era-authentic Weather Channel visual theme definition for Local on the 8s slides,
    /// bumpers, and the dedicated Local Weather virtual channel.
    /// </summary>
    [DataContract]
    public sealed class WeatherChannelThemeDefinition
    {
        [DataMember(Name = "id", Order = 0)]
        public string Id { get; set; }

        [DataMember(Name = "displayName", Order = 1)]
        public string DisplayName { get; set; }

        [DataMember(Name = "era", Order = 2)]
        public string Era { get; set; }

        [DataMember(Name = "matchedOsdTheme", Order = 3)]
        public string MatchedOsdTheme { get; set; }

        [DataMember(Name = "bannerTitle", Order = 4)]
        public string BannerTitle { get; set; }

        [DataMember(Name = "backgroundHex", Order = 5)]
        public string BackgroundHex { get; set; }

        [DataMember(Name = "headerHex", Order = 6)]
        public string HeaderHex { get; set; }

        [DataMember(Name = "accentHex", Order = 7)]
        public string AccentHex { get; set; }

        [DataMember(Name = "footerHex", Order = 8)]
        public string FooterHex { get; set; }

        [DataMember(Name = "cardPanelHex", Order = 9)]
        public string CardPanelHex { get; set; }

        [DataMember(Name = "titleTextHex", Order = 10)]
        public string TitleTextHex { get; set; }

        [DataMember(Name = "bodyTextHex", Order = 11)]
        public string BodyTextHex { get; set; }

        [DataMember(Name = "rowTextHex", Order = 12)]
        public string RowTextHex { get; set; }

        [DataMember(Name = "footerTextHex", Order = 13)]
        public string FooterTextHex { get; set; }

        /// <summary>Optional secondary border / lower-third accent bar hex.</summary>
        [DataMember(Name = "secondaryAccentHex", Order = 14)]
        public string SecondaryAccentHex { get; set; }

        /// <summary>Layout variant: "ws3000", "ws4000", "intellistar", or "modern-hd".</summary>
        [DataMember(Name = "layoutStyle", Order = 15)]
        public string LayoutStyle { get; set; }
    }

    /// <summary>
    /// v1.9.1: Resolves iconic Weather Channel era themes (1980s WeatherStar 3000, 1990s WeatherStar 4000,
    /// 2000s IntelliStar, and Modern HD) either automatically from the selected OSD theme or via manual override.
    /// </summary>
    public static class WeatherChannelThemeResolver
    {
        public const string ModeAuto = "auto";
        public const string ThemeWeatherStar3000 = "weatherstar-3000";
        public const string ThemeWeatherStar4000 = "weatherstar-4000";
        public const string ThemeIntelliStar = "intellistar";
        public const string ThemeModernHd = "modern-hd";

        public const string Osd80sCrt = "80s-crt";
        public const string Osd90sCable = "90s-cable";
        public const string Osd2000sDigital = "2000s-digital";
        public const string OsdModernHd = "modern-hd";
        public const string OsdMonochrome = "monochrome";

        public const string DefaultOsdTheme = Osd90sCable;

        public static readonly WeatherChannelThemeDefinition WeatherStar3000 = new WeatherChannelThemeDefinition
        {
            Id = ThemeWeatherStar3000,
            DisplayName = "1980s WeatherStar 3000",
            Era = "1980s",
            MatchedOsdTheme = Osd80sCrt,
            BannerTitle = "WEATHERSTAR 3000  -  LOCAL FORECAST",
            BackgroundHex = "#001f5b",
            HeaderHex = "#c95b00",
            AccentHex = "#ff8c00",
            FooterHex = "#00123a",
            CardPanelHex = "#002b7a",
            TitleTextHex = "#fff3a0",
            BodyTextHex = "#ffffff",
            RowTextHex = "#ffe8a3",
            FooterTextHex = "#ffb84d",
            SecondaryAccentHex = "#ff8c00",
            LayoutStyle = "ws3000"
        };

        public static readonly WeatherChannelThemeDefinition WeatherStar4000 = new WeatherChannelThemeDefinition
        {
            Id = ThemeWeatherStar4000,
            DisplayName = "1990s WeatherStar 4000",
            Era = "1990s",
            MatchedOsdTheme = Osd90sCable,
            BannerTitle = "LOCAL ON THE 8s",
            BackgroundHex = "#0b2d6b",
            HeaderHex = "#16468c",
            AccentHex = "#f5c518",
            FooterHex = "#071a40",
            CardPanelHex = "#143e82",
            TitleTextHex = "#f5c518",
            BodyTextHex = "#ffffff",
            RowTextHex = "#e8f1ff",
            FooterTextHex = "#b8d4ff",
            SecondaryAccentHex = "#2a5ea8",
            LayoutStyle = "ws4000"
        };

        public static readonly WeatherChannelThemeDefinition IntelliStar = new WeatherChannelThemeDefinition
        {
            Id = ThemeIntelliStar,
            DisplayName = "2000s WeatherStar XL / IntelliStar",
            Era = "2000s",
            MatchedOsdTheme = Osd2000sDigital,
            BannerTitle = "LOCAL ON THE 8s  |  INTELLISTAR",
            BackgroundHex = "#0e3b4e",
            HeaderHex = "#165470",
            AccentHex = "#a8e6ff",
            FooterHex = "#082430",
            CardPanelHex = "#1d6a8a",
            TitleTextHex = "#e0f7ff",
            BodyTextHex = "#ffffff",
            RowTextHex = "#d4ecf7",
            FooterTextHex = "#a8e6ff",
            SecondaryAccentHex = "#38bdf8",
            LayoutStyle = "intellistar"
        };

        public static readonly WeatherChannelThemeDefinition ModernHd = new WeatherChannelThemeDefinition
        {
            Id = ThemeModernHd,
            DisplayName = "Modern HD Broadcast",
            Era = "Modern HD",
            MatchedOsdTheme = OsdModernHd,
            BannerTitle = "LOCAL WEATHER",
            BackgroundHex = "#111827",
            HeaderHex = "#1f2937",
            AccentHex = "#38bdf8",
            FooterHex = "#0b0f19",
            CardPanelHex = "#1e293b",
            TitleTextHex = "#f8fafc",
            BodyTextHex = "#ffffff",
            RowTextHex = "#e2e8f0",
            FooterTextHex = "#94a3b8",
            SecondaryAccentHex = "#38bdf8",
            LayoutStyle = "modern-hd"
        };

        public static WeatherChannelThemeDefinition Default => WeatherStar4000;

        public static IReadOnlyList<WeatherChannelThemeDefinition> AllThemes { get; } = new[]
        {
            WeatherStar3000,
            WeatherStar4000,
            IntelliStar,
            ModernHd
        };

        /// <summary>Normalizes a configured OSD theme name or client alias to one of the canonical OSD theme IDs.</summary>
        public static string NormalizeOsdTheme(string osdTheme)
        {
            if (string.IsNullOrWhiteSpace(osdTheme))
            {
                return DefaultOsdTheme;
            }

            var norm = osdTheme.Trim().ToLowerInvariant().Replace("_", "-").Replace(" ", "-");
            switch (norm)
            {
                case "80s-crt":
                case "80s":
                case "1980s":
                case "crt":
                case "classic-crt":
                case "retro-80s":
                case "vhs":
                case "weatherstar-3000":
                case "ws3000":
                    return Osd80sCrt;

                case "90s-cable":
                case "90s":
                case "1990s":
                case "cable":
                case "classic-cable":
                case "retro-90s":
                case "prevue":
                case "default":
                case "weatherstar-4000":
                case "ws4000":
                    return Osd90sCable;

                case "2000s-digital":
                case "2000s":
                case "digital":
                case "digital-cable":
                case "hd-cable":
                case "2000s-cable":
                case "intellistar":
                case "weatherstar-xl":
                case "wsxl":
                    return Osd2000sDigital;

                case "modern-hd":
                case "modern":
                case "hd":
                case "minimal":
                case "clean":
                case "appletv":
                case "tvos":
                case "contemporary":
                    return OsdModernHd;

                case "monochrome":
                case "mono":
                case "bw":
                case "black-and-white":
                case "amber":
                case "green-phosphor":
                    return OsdMonochrome;

                default:
                    return DefaultOsdTheme;
            }
        }

        /// <summary>Normalizes WeatherThemeMode ("auto" or an explicit era theme ID).</summary>
        public static string NormalizeWeatherThemeMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode))
            {
                return ModeAuto;
            }

            var norm = mode.Trim().ToLowerInvariant().Replace("_", "-").Replace(" ", "-");
            switch (norm)
            {
                case "auto":
                case "match":
                case "match-osd":
                case "osd":
                    return ModeAuto;

                case "weatherstar-3000":
                case "ws3000":
                case "80s":
                case "1980s":
                case "80s-crt":
                    return ThemeWeatherStar3000;

                case "weatherstar-4000":
                case "ws4000":
                case "90s":
                case "1990s":
                case "90s-cable":
                    return ThemeWeatherStar4000;

                case "intellistar":
                case "weatherstar-xl":
                case "wsxl":
                case "2000s":
                case "2000s-digital":
                    return ThemeIntelliStar;

                case "modern-hd":
                case "modern":
                case "hd":
                    return ThemeModernHd;

                default:
                    return ModeAuto;
            }
        }

        /// <summary>
        /// Resolves the Weather Channel era theme from <paramref name="weatherThemeMode"/> (default "auto")
        /// and <paramref name="osdTheme"/>. Explicit modes override auto-matching.
        /// </summary>
        public static WeatherChannelThemeDefinition Resolve(string weatherThemeMode, string osdTheme)
        {
            string normalizedMode = NormalizeWeatherThemeMode(weatherThemeMode);
            string normalizedOsd = NormalizeOsdTheme(osdTheme);

            WeatherChannelThemeDefinition baseTheme;
            switch (normalizedMode)
            {
                case ThemeWeatherStar3000:
                    baseTheme = WeatherStar3000;
                    break;
                case ThemeWeatherStar4000:
                    baseTheme = WeatherStar4000;
                    break;
                case ThemeIntelliStar:
                    baseTheme = IntelliStar;
                    break;
                case ThemeModernHd:
                    baseTheme = ModernHd;
                    break;
                default:
                    baseTheme = ResolveForOsdTheme(normalizedOsd);
                    break;
            }

            return new WeatherChannelThemeDefinition
            {
                Id = baseTheme.Id,
                DisplayName = baseTheme.DisplayName,
                Era = baseTheme.Era,
                MatchedOsdTheme = normalizedOsd,
                BannerTitle = baseTheme.BannerTitle,
                BackgroundHex = baseTheme.BackgroundHex,
                HeaderHex = baseTheme.HeaderHex,
                AccentHex = baseTheme.AccentHex,
                FooterHex = baseTheme.FooterHex,
                CardPanelHex = baseTheme.CardPanelHex,
                TitleTextHex = baseTheme.TitleTextHex,
                BodyTextHex = baseTheme.BodyTextHex,
                RowTextHex = baseTheme.RowTextHex,
                FooterTextHex = baseTheme.FooterTextHex,
                SecondaryAccentHex = baseTheme.SecondaryAccentHex,
                LayoutStyle = baseTheme.LayoutStyle
            };
        }

        /// <summary>Maps a canonical OSD theme ID directly to its era-authentic Weather Channel theme.</summary>
        public static WeatherChannelThemeDefinition ResolveForOsdTheme(string osdTheme)
        {
            switch (NormalizeOsdTheme(osdTheme))
            {
                case Osd80sCrt:
                case OsdMonochrome:
                    return WeatherStar3000;
                case Osd2000sDigital:
                    return IntelliStar;
                case OsdModernHd:
                    return ModernHd;
                case Osd90sCable:
                default:
                    return WeatherStar4000;
            }
        }
    }
}
