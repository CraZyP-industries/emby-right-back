using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RightBack.Core.Weather;

namespace RightBack.Core.LiveTv
{
    /// <summary>One channel row displayed on the rolling Prevue / TV Guide channel (v1.9.0).</summary>
    public sealed class TvGuideListingRow
    {
        public string ChannelId { get; set; }
        public string ChannelNumber { get; set; }
        public string ChannelName { get; set; }
        public string NowPlaying { get; set; }
        public string NextUp { get; set; }
    }

    /// <summary>
    /// Builds the rolling Prevue / TV-Guide synthetic virtual channel (v1.9.0): "Now &amp; Next" listings across
    /// all enabled WBRB channels rendered as a real MPEG-TS/HLS stream for Default, CRT, and HD CRT profiles.
    /// </summary>
    public static class TvGuideChannelBuilder
    {
        public const string ChannelId = "tv-guide";
        public const string DefaultChannelNumber = "99";
        public const string DefaultChannelName = "TV Guide";
        public const double DefaultSegmentSeconds = 60.0;

        /// <summary>Creates the synthetic TV Guide channel definition, shifting its number if already taken.</summary>
        public static VirtualChannelDefinition CreateChannelDefinition(
            string configuredNumber,
            string configuredName,
            IEnumerable<VirtualChannelDefinition> existingChannels)
        {
            var number = ResolveFreeChannelNumber(
                string.IsNullOrWhiteSpace(configuredNumber) ? DefaultChannelNumber : configuredNumber.Trim(),
                existingChannels);
            return new VirtualChannelDefinition
            {
                Id = ChannelId,
                Number = number,
                Name = string.IsNullOrWhiteSpace(configuredName) ? DefaultChannelName : configuredName.Trim(),
                ContentType = "Mixed",
                Tier = "cable",
                Enabled = true
            };
        }

        /// <summary>Returns <paramref name="preferredNumber"/> if unused by enabled channels, otherwise the next free integer slot.</summary>
        public static string ResolveFreeChannelNumber(string preferredNumber, IEnumerable<VirtualChannelDefinition> existingChannels)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existingChannels != null)
            {
                foreach (var c in existingChannels)
                {
                    if (c != null && ChannelMediaGate.IsLive(c) && !string.IsNullOrWhiteSpace(c.Number))
                    {
                        used.Add(c.Number.Trim());
                    }
                }
            }
            var pref = (preferredNumber ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(pref) && !used.Contains(pref))
            {
                return pref;
            }
            int parsed;
            int candidate = int.TryParse(pref, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? Math.Max(2, parsed) : 99;
            while (used.Contains(candidate.ToString(CultureInfo.InvariantCulture)))
            {
                candidate++;
            }
            return candidate.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Sorts rows by numeric channel number and caps/sanitizes display strings.</summary>
        public static List<TvGuideListingRow> BuildListings(IEnumerable<TvGuideListingRow> rows, int maxRows = 10)
        {
            var list = new List<TvGuideListingRow>();
            if (rows != null)
            {
                foreach (var r in rows)
                {
                    if (r == null) continue;
                    list.Add(new TvGuideListingRow
                    {
                        ChannelId = r.ChannelId ?? string.Empty,
                        ChannelNumber = (r.ChannelNumber ?? string.Empty).Trim(),
                        ChannelName = Truncate(r.ChannelName ?? string.Empty, 18),
                        NowPlaying = Truncate(string.IsNullOrWhiteSpace(r.NowPlaying) ? "Off Air" : r.NowPlaying.Trim(), 28),
                        NextUp = Truncate(string.IsNullOrWhiteSpace(r.NextUp) ? "TBA" : r.NextUp.Trim(), 24)
                    });
                }
            }

            list.Sort((a, b) =>
            {
                int na, nb;
                bool pa = int.TryParse(a.ChannelNumber, NumberStyles.Integer, CultureInfo.InvariantCulture, out na);
                bool pb = int.TryParse(b.ChannelNumber, NumberStyles.Integer, CultureInfo.InvariantCulture, out nb);
                if (pa && pb && na != nb) return na.CompareTo(nb);
                return string.Compare(a.ChannelNumber, b.ChannelNumber, StringComparison.OrdinalIgnoreCase);
            });

            if (maxRows > 0 && list.Count > maxRows)
            {
                list.RemoveRange(maxRows, list.Count - maxRows);
            }
            return list;
        }

        /// <summary>
        /// Builds a complete ffmpeg MPEG-TS command line rendering a retro Prevue-style rolling "Now &amp; Next"
        /// TV Guide grid with silent AAC stereo audio so every player (Emby, HLS, CRT, HD CRT) locks cleanly.
        /// </summary>
        public static string BuildFfmpegArguments(
            IEnumerable<TvGuideListingRow> rows,
            DateTime localNow,
            double durationSeconds = DefaultSegmentSeconds,
            double timelineOffsetSeconds = 0,
            LiveTvStreamProfile profile = LiveTvStreamProfile.Default,
            HdCrtSettings hdCrt = null,
            string fontFile = null,
            string channelTitle = "TV GUIDE")
        {
            var ci = CultureInfo.InvariantCulture;
            double dur = Math.Max(1.0, durationSeconds);
            var listings = BuildListings(rows, 8);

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

            // Use the caller's font, else the bundled Liberation Sans, so drawtext works without system fonts.
            string fontOpt = DrawtextFontProvider.BuildFontFileOption(DrawtextFontProvider.ResolveFontFile(fontFile));

            int headerH = (int)(height * 0.13);
            int colBarH = (int)(height * 0.065);
            int footerH = (int)(height * 0.065);
            int padX = (int)(width * 0.03);
            int colChX = padX;
            int colNameX = (int)(width * 0.11);
            int colNowX = (int)(width * 0.34);
            int colNextX = (int)(width * 0.69);

            int titleSize = Math.Max(18, (int)(height * 0.048));
            int headerFontSize = Math.Max(13, (int)(height * 0.026));
            int rowFontSize = Math.Max(13, (int)(height * 0.028));

            var vf = new StringBuilder();
            vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(headerH).Append(":color=#102a6b@1.0:t=fill");
            vf.Append(",drawbox=x=0:y=").Append(headerH - 4).Append(":w=").Append(width).Append(":h=4:color=#e0a800@1.0:t=fill");
            vf.Append(",drawbox=x=0:y=").Append(headerH).Append(":w=").Append(width).Append(":h=").Append(colBarH).Append(":color=#1a3c8a@1.0:t=fill");
            vf.Append(",drawbox=x=0:y=").Append(height - footerH).Append(":w=").Append(width).Append(":h=").Append(footerH).Append(":color=#071333@1.0:t=fill");

            var titleText = (string.IsNullOrWhiteSpace(channelTitle) ? "TV GUIDE" : channelTitle.Trim()).ToUpperInvariant()
                + "   " + localNow.ToString("ddd MMM d  h:mm tt", ci).ToUpperInvariant();
            vf.Append(",drawtext=").Append(fontOpt)
              .Append("text='").Append(WeatherSlideRenderer.EscapeDrawtextText(titleText)).Append("'")
              .Append(":x=").Append(padX).Append(":y=").Append((int)(headerH * 0.22))
              .Append(":fontsize=").Append(titleSize).Append(":fontcolor=#ffd54f");

            int colTextY = headerH + (int)(colBarH * 0.25);
            AppendText(vf, fontOpt, "CH", colChX, colTextY, headerFontSize, "#ffd54f");
            AppendText(vf, fontOpt, "CHANNEL", colNameX, colTextY, headerFontSize, "#ffd54f");
            AppendText(vf, fontOpt, "NOW PLAYING", colNowX, colTextY, headerFontSize, "#ffd54f");
            AppendText(vf, fontOpt, "NEXT UP", colNextX, colTextY, headerFontSize, "#ffd54f");

            int gridTop = headerH + colBarH + 4;
            int gridAvail = height - footerH - gridTop - 4;
            int rowCount = Math.Max(1, Math.Min(8, listings.Count));
            int rowH = Math.Max(28, gridAvail / Math.Max(6, rowCount));

            if (listings.Count == 0)
            {
                AppendText(vf, fontOpt, "No active virtual channels scheduled yet.", padX, gridTop + 24, rowFontSize, "white");
            }
            else
            {
                for (int i = 0; i < listings.Count; i++)
                {
                    int y = gridTop + i * rowH;
                    if (y + rowH > height - footerH) break;
                    var rowColor = (i % 2 == 0) ? "#0d2154@0.95" : "#08173d@0.95";
                    vf.Append(",drawbox=x=0:y=").Append(y).Append(":w=").Append(width).Append(":h=").Append(rowH - 2).Append(":color=").Append(rowColor).Append(":t=fill");
                    int textY = y + Math.Max(4, (rowH - rowFontSize) / 2 - 2);
                    var r = listings[i];
                    AppendText(vf, fontOpt, r.ChannelNumber, colChX, textY, rowFontSize, "#ffd54f");
                    AppendText(vf, fontOpt, r.ChannelName, colNameX, textY, rowFontSize, "#cfe2ff");
                    AppendText(vf, fontOpt, r.NowPlaying, colNowX, textY, rowFontSize, "white");
                    AppendText(vf, fontOpt, r.NextUp, colNextX, textY, rowFontSize, "#a9c5f5");
                }
            }

            AppendText(vf, fontOpt, "WE'LL BE RIGHT BACK  -  LIVE CHANNEL LISTINGS", padX, height - footerH + (int)(footerH * 0.24), headerFontSize, "#9ec2ff");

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
            sb.Append(" -f lavfi -i \"color=c=#0a1a44:s=").Append(width).Append('x').Append(height).Append(":r=30000/1001:d=").Append(dur.ToString("0.###", ci)).Append('"');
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

        private static void AppendText(StringBuilder vf, string fontOpt, string text, int x, int y, int fontSize, string color)
        {
            vf.Append(",drawtext=").Append(fontOpt)
              .Append("text='").Append(WeatherSlideRenderer.EscapeDrawtextText(text)).Append("'")
              .Append(":x=").Append(x).Append(":y=").Append(y)
              .Append(":fontsize=").Append(fontSize).Append(":fontcolor=").Append(color);
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxLen) return s ?? string.Empty;
            return s.Substring(0, Math.Max(1, maxLen - 3)).TrimEnd() + "...";
        }
    }
}
