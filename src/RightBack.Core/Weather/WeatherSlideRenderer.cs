using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Weather
{
    /// <summary>
    /// Builds retro "Local on the 8s" weather card text and self-contained ffmpeg lavfi MPEG-TS command lines
    /// for both short weather bumpers and the dedicated Local Weather channel (v1.9.0; era themes added v1.9.1).
    /// </summary>
    public static class WeatherSlideRenderer
    {
        public const string WeatherChannelId = "weather-local";
        public const string DefaultWeatherChannelNumber = "36";
        public const string DefaultWeatherChannelName = "Local Weather";
        public const double DefaultBumperDurationSeconds = 15.0;
        public const double DefaultChannelSegmentSeconds = 60.0;

        /// <summary>Creates the synthetic Local Weather virtual channel definition, auto-shifting its number on conflict.</summary>
        public static VirtualChannelDefinition CreateChannelDefinition(
            string configuredNumber,
            IEnumerable<VirtualChannelDefinition> existingChannels)
        {
            var number = TvGuideChannelBuilder.ResolveFreeChannelNumber(
                string.IsNullOrWhiteSpace(configuredNumber) ? DefaultWeatherChannelNumber : configuredNumber.Trim(),
                existingChannels);
            return new VirtualChannelDefinition
            {
                Id = WeatherChannelId,
                Number = number,
                Name = DefaultWeatherChannelName,
                ContentType = "Mixed",
                Tier = "cable",
                Enabled = true
            };
        }

        /// <summary>Formats human-readable Weather Channel card lines from a <see cref="LocalWeatherSnapshot"/>.</summary>
        public static List<string> BuildCardLines(
            LocalWeatherSnapshot snapshot,
            DateTime localNow,
            WeatherChannelThemeDefinition theme = null)
        {
            var activeTheme = theme ?? WeatherChannelThemeResolver.Default;
            var lines = new List<string>();
            var loc = snapshot != null && !string.IsNullOrWhiteSpace(snapshot.LocationLabel)
                ? snapshot.LocationLabel.Trim()
                : "Local Area";
            var zipPart = snapshot != null && !string.IsNullOrWhiteSpace(snapshot.ZipCode)
                ? " (" + snapshot.ZipCode.Trim() + ")"
                : string.Empty;

            var banner = string.IsNullOrWhiteSpace(activeTheme.BannerTitle)
                ? "LOCAL ON THE 8s"
                : activeTheme.BannerTitle.Trim();
            lines.Add(banner + "  -  " + loc.ToUpperInvariant() + zipPart);
            lines.Add("UPDATED " + localNow.ToString("ddd MMM d  h:mm tt", CultureInfo.InvariantCulture).ToUpperInvariant());

            if (snapshot == null || !snapshot.CurrentTemperature.HasValue)
            {
                lines.Add("CURRENT CONDITIONS: " + (snapshot?.ShortConditions ?? "Forecast Unavailable"));
                if (!string.IsNullOrWhiteSpace(snapshot?.StatusMessage))
                {
                    lines.Add(Truncate(snapshot.StatusMessage, 64));
                }
                return lines;
            }

            var unit = string.IsNullOrWhiteSpace(snapshot.TemperatureUnit) ? "F" : snapshot.TemperatureUnit.Trim();
            var cond = string.IsNullOrWhiteSpace(snapshot.ShortConditions) ? "Clear" : snapshot.ShortConditions.Trim();
            var wind = string.IsNullOrWhiteSpace(snapshot.WindSummary) ? string.Empty : "  |  WIND " + snapshot.WindSummary.Trim();
            lines.Add("NOW: " + snapshot.CurrentTemperature.Value + " " + unit + "  -  " + Truncate(cond, 36) + wind);

            if (snapshot.ForecastPeriods != null)
            {
                int added = 0;
                foreach (var p in snapshot.ForecastPeriods)
                {
                    if (p == null) continue;
                    if (added >= 4) break;
                    var pName = (p.Name ?? string.Empty).Trim().ToUpperInvariant();
                    var pCond = Truncate(p.ShortForecast ?? string.Empty, 34);
                    lines.Add(pName + ": " + p.Temperature + " " + (p.TemperatureUnit ?? unit) + " - " + pCond);
                    added++;
                }
            }

            return lines;
        }

        /// <summary>
        /// Builds an ffmpeg command line that renders an era-themed Weather Channel MPEG-TS video + silent AAC stream.
        /// Supports Default (1280x720), CRT NTSC (720x480 4:3 SAR 8:9 29.97 fps), and HD CRT (1080i/720p/480p),
        /// plus WeatherStar 3000 (1980s), WeatherStar 4000 (1990s), IntelliStar (2000s), and Modern HD palettes.
        /// </summary>
        public static string BuildWeatherStreamArguments(
            LocalWeatherSnapshot snapshot,
            DateTime localNow,
            double durationSeconds = DefaultChannelSegmentSeconds,
            double timelineOffsetSeconds = 0,
            LiveTvStreamProfile profile = LiveTvStreamProfile.Default,
            HdCrtSettings hdCrt = null,
            string fontFile = null,
            WeatherChannelThemeDefinition theme = null)
        {
            var ci = CultureInfo.InvariantCulture;
            double dur = Math.Max(1.0, durationSeconds);
            var activeTheme = theme ?? snapshot?.WeatherTheme ?? WeatherChannelThemeResolver.Default;
            var lines = BuildCardLines(snapshot, localNow, activeTheme);

            int width = 1280;
            int height = 720;
            bool crt = profile == LiveTvStreamProfile.CrtNtsc;
            bool hdCrtMode = profile == LiveTvStreamProfile.HdCrt;
            bool lowPower = profile == LiveTvStreamProfile.LowPower;
            hdCrt = hdCrt ?? HdCrtSettings.Default;

            if (crt || lowPower)
            {
                width = 640;
                height = 480;
            }
            else if (hdCrtMode)
            {
                width = HdCrtProfile.Width(hdCrt.Mode);
                height = HdCrtProfile.Height(hdCrt.Mode);
            }

            string bgHex = SafeHex(activeTheme.BackgroundHex, "#0b2d6b");
            string headerHex = SafeHex(activeTheme.HeaderHex, "#16468c");
            string accentHex = SafeHex(activeTheme.AccentHex, "#f5c518");
            string secondaryHex = SafeHex(activeTheme.SecondaryAccentHex, accentHex);
            string footerHex = SafeHex(activeTheme.FooterHex, "#071a40");
            string cardHex = SafeHex(activeTheme.CardPanelHex, "#143e82");
            string titleHex = SafeHex(activeTheme.TitleTextHex, "#f5c518");
            string bodyHex = SafeHex(activeTheme.BodyTextHex, "#ffffff");
            string rowHex = SafeHex(activeTheme.RowTextHex, "#e8f1ff");
            string footerTextHex = SafeHex(activeTheme.FooterTextHex, "#b8d4ff");
            string layout = (activeTheme.LayoutStyle ?? "ws4000").Trim().ToLowerInvariant();

            var vf = new StringBuilder();
            int headerH = (int)(height * 0.14);
            int footerH = (int)(height * (layout == "intellistar" ? 0.11 : 0.08));

            // Header bar + era-specific accent framing.
            vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(headerH).Append(":color=").Append(headerHex).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=0:y=").Append(headerH).Append(":w=").Append(width).Append(":h=4:color=").Append(accentHex).Append("@1.0:t=fill");

            if (layout == "ws3000")
            {
                // 1980s WeatherStar 3000: classic double-rule retro border + ticker divider.
                vf.Append(",drawbox=x=0:y=").Append(headerH + 6).Append(":w=").Append(width).Append(":h=2:color=").Append(secondaryHex).Append("@0.85:t=fill");
                vf.Append(",drawbox=x=0:y=").Append(height - footerH - 3).Append(":w=").Append(width).Append(":h=3:color=").Append(accentHex).Append("@1.0:t=fill");
            }
            else if (layout == "intellistar")
            {
                // 2000s IntelliStar: sleek broadcast lower-third accent stripe.
                vf.Append(",drawbox=x=0:y=").Append(height - footerH - 4).Append(":w=").Append(width).Append(":h=4:color=").Append(secondaryHex).Append("@0.95:t=fill");
            }
            else if (layout == "ws4000")
            {
                // 1990s WeatherStar 4000: subtle secondary cobalt rule above the footer.
                vf.Append(",drawbox=x=0:y=").Append(height - footerH - 2).Append(":w=").Append(width).Append(":h=2:color=").Append(secondaryHex).Append("@0.9:t=fill");
            }

            // Footer bar.
            vf.Append(",drawbox=x=0:y=").Append(height - footerH).Append(":w=").Append(width).Append(":h=").Append(footerH).Append(":color=").Append(footerHex).Append("@1.0:t=fill");

            // Use the caller's font, else the bundled Liberation Sans, so drawtext works without system fonts.
            string fontOpt = DrawtextFontProvider.BuildFontFileOption(DrawtextFontProvider.ResolveFontFile(fontFile));

            int padX = (int)(width * 0.045);
            int titleSize = Math.Max(18, (int)(height * 0.044));
            int subSize = Math.Max(14, (int)(height * 0.030));
            int bodySize = Math.Max(16, (int)(height * 0.036));
            int rowSize = Math.Max(14, (int)(height * 0.031));

            if (lines.Count > 0)
            {
                vf.Append(",drawtext=").Append(fontOpt)
                  .Append("text='").Append(EscapeDrawtextText(lines[0])).Append("'")
                  .Append(":x=").Append(padX).Append(":y=").Append((int)(headerH * 0.25))
                  .Append(":fontsize=").Append(titleSize).Append(":fontcolor=").Append(titleHex);
            }
            if (lines.Count > 1)
            {
                vf.Append(",drawtext=").Append(fontOpt)
                  .Append("text='").Append(EscapeDrawtextText(lines[1])).Append("'")
                  .Append(":x=").Append(padX).Append(":y=").Append(height - footerH + (int)(footerH * 0.28))
                  .Append(":fontsize=").Append(subSize).Append(":fontcolor=").Append(footerTextHex);
            }
            if (lines.Count > 2)
            {
                int boxY = headerH + (int)(height * 0.05);
                int boxH = (int)(height * 0.14);
                vf.Append(",drawbox=x=").Append(padX - 10).Append(":y=").Append(boxY)
                  .Append(":w=").Append(width - (padX - 10) * 2).Append(":h=").Append(boxH)
                  .Append(":color=").Append(cardHex).Append("@0.92:t=fill");
                if (layout == "modern-hd" || layout == "intellistar")
                {
                    // Left accent stripe on current conditions card.
                    vf.Append(",drawbox=x=").Append(padX - 10).Append(":y=").Append(boxY)
                      .Append(":w=6:h=").Append(boxH)
                      .Append(":color=").Append(accentHex).Append("@1.0:t=fill");
                }
                vf.Append(",drawtext=").Append(fontOpt)
                  .Append("text='").Append(EscapeDrawtextText(lines[2])).Append("'")
                  .Append(":x=").Append(padX + 8).Append(":y=").Append(boxY + (int)(boxH * 0.30))
                  .Append(":fontsize=").Append(bodySize).Append(":fontcolor=").Append(bodyHex);
            }

            int yStart = headerH + (int)(height * 0.24);
            int stepY = (int)(height * 0.11);
            for (int i = 3; i < lines.Count; i++)
            {
                int y = yStart + (i - 3) * stepY;
                if (y + rowSize > height - footerH - 8) break;
                vf.Append(",drawtext=").Append(fontOpt)
                  .Append("text='").Append(EscapeDrawtextText(lines[i])).Append("'")
                  .Append(":x=").Append(padX).Append(":y=").Append(y)
                  .Append(":fontsize=").Append(rowSize).Append(":fontcolor=").Append(rowHex);
            }

            if (crt || lowPower)
            {
                vf.Append(",scale=720:480,setsar=8/9,fps=30000/1001");
            }
            else if (hdCrtMode && hdCrt.Mode == HdCrtResolutionMode.P720p)
            {
                vf.Append(",setsar=1,fps=60000/1001");
            }
            else
            {
                vf.Append(",setsar=1,fps=30000/1001");
            }

            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -nostats -loglevel error");
            sb.Append(" -f lavfi -i \"color=c=").Append(bgHex).Append(":s=").Append(width).Append('x').Append(height).Append(":r=30000/1001:d=").Append(dur.ToString("0.###", ci)).Append('"');
            sb.Append(" -f lavfi -i \"anullsrc=channel_layout=stereo:sample_rate=48000\"");
            sb.Append(" -t ").Append(dur.ToString("0.###", ci));
            sb.Append(" -map 0:v:0 -map 1:a:0 -threads 2");
            sb.Append(" -vf \"").Append(vf).Append('"');

            if (hdCrtMode)
            {
                HdCrtProfile.AppendEncoderArguments(sb, HardwareAccelMode.Software, hdCrt);
                sb.Append(HdCrtProfile.AudioArguments);
            }
            else if (lowPower)
            {
                LowPowerProfile.AppendEncoderArguments(sb, HardwareAccelMode.Software);
                sb.Append(LowPowerProfile.AudioArguments);
            }
            else if (crt)
            {
                sb.Append(" -c:v libx264 -profile:v main -level 3.1 -preset veryfast -pix_fmt yuv420p");
                sb.Append(" -bf 0 -g ").Append(LiveTvFfmpegArgs.GopFrames.ToString(ci));
                sb.Append(" -b:v 2500k -maxrate 3000k -bufsize 6000k");
                sb.Append(" -c:a aac -b:a 128k -ac 2 -ar 48000");
            }
            else
            {
                sb.Append(" -c:v libx264 -preset veryfast -crf 23 -pix_fmt yuv420p");
                sb.Append(" -bf 0 -g ").Append(LiveTvFfmpegArgs.GopFrames.ToString(ci));
                sb.Append(" -c:a aac -b:a 128k -ac 2 -ar 48000");
            }

            if (timelineOffsetSeconds > 0)
            {
                sb.Append(" -output_ts_offset ").Append(timelineOffsetSeconds.ToString("0.###", ci));
            }
            sb.Append(" -muxdelay 0 -muxpreload 0 -mpegts_flags +resend_headers");
            sb.Append(" -pat_period ").Append(LiveTvFfmpegArgs.PatPeriodSeconds.ToString("0.###", ci));
            sb.Append(" -sdt_period ").Append(LiveTvFfmpegArgs.PatPeriodSeconds.ToString("0.###", ci));
            sb.Append(" -f mpegts pipe:1");
            return sb.ToString();
        }

        private static string SafeHex(string hex, string fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            var t = hex.Trim();
            if (t.Length == 7 && t[0] == '#') return t;
            return fallback;
        }

        internal static string EscapeDrawtextText(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length + 8);
            foreach (char c in text)
            {
                if (c == '\\') sb.Append("\\\\");
                else if (c == ':') sb.Append("\\:");
                else if (c == '\'' || c == '"') sb.Append("'\\''");
                else if (c == '%') sb.Append("\\%");
                else if (c == ',') sb.Append("\\,");
                else if (c == ';') sb.Append("\\;");
                else if (c == '\r' || c == '\n') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        internal static string EscapeDrawtextValue(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("\\", "\\\\").Replace(":", "\\:").Replace("'", "\\'").Replace("\"", "\\'");
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? string.Empty;
            return s.Substring(0, Math.Max(1, maxLen - 3)).TrimEnd() + "...";
        }
    }
}
