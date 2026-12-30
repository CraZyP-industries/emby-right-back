using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RightBack.Core.Weather;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Stand-by screens and Off Air guide blocks for channels that have nothing fitting yet,
    /// or that are still below their media minimum. Artwork is drawn by the plugin.
    /// </summary>
    public static class OffAirScreen
    {
        public const string GuideTitle = "Off Air";

        public const int GuideBlockMinutes = 30;

        public const double LoopSeconds = 4;

        public const string HlsSegmentFileName = "offair.ts";

        public static string LookFor(VirtualChannelDefinition channel)
        {
            return OffAirLookCatalog.AutomaticLook(channel);
        }

        public static void FrameSize(LiveTvStreamProfile profile, out int width, out int height)
        {
            if (profile == LiveTvStreamProfile.CrtNtsc || profile == LiveTvStreamProfile.LowPower)
            {
                width = LiveTvFfmpegArgs.CrtWidth;
                height = LiveTvFfmpegArgs.CrtHeight;
                return;
            }
            width = 1920;
            height = 1080;
        }

        /// <summary>Square-pixel sizes for the owner's preview PNGs. CRT previews are 640x480 so they look 4:3.</summary>
        public static void SampleFrameSize(bool crt43, out int width, out int height)
        {
            width = crt43 ? 640 : 1920;
            height = crt43 ? 480 : 1080;
        }

        public static bool IsOffAirPlan(LivePlaybackPlan plan)
        {
            return plan != null
                && plan.CurrentProgram != null
                && string.Equals(plan.CurrentProgram.Title, GuideTitle, StringComparison.Ordinal);
        }

        public static LivePlaybackPlan BuildPlaybackPlan(VirtualChannelDefinition channel, DateTime nowUtc)
        {
            nowUtc = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            var programs = BuildGuide(channel, nowUtc.AddMinutes(-GuideBlockMinutes), nowUtc.AddHours(6));
            return VirtualChannelScheduler.PlanFromSchedule(channel, programs, nowUtc);
        }

        public static List<BroadcastProgram> BuildGuide(VirtualChannelDefinition channel, DateTime fromUtc, DateTime toUtc)
        {
            var programs = new List<BroadcastProgram>();
            if (channel == null || toUtc <= fromUtc)
            {
                return programs;
            }
            fromUtc = AsUtc(fromUtc);
            toUtc = AsUtc(toUtc);
            var cursor = fromUtc;
            int index = 0;
            while (cursor < toUtc)
            {
                var end = cursor.AddMinutes(GuideBlockMinutes);
                if (end > toUtc)
                {
                    end = toUtc;
                }
                double seconds = (end - cursor).TotalSeconds;
                var program = new BroadcastProgram
                {
                    ProgramItemId = "off-air-" + (channel.Id ?? "channel") + "-" + index.ToString(CultureInfo.InvariantCulture),
                    Title = GuideTitle,
                    Overview = ReasonText(channel),
                    StartUtc = cursor,
                    EndUtc = end,
                    TotalDurationSeconds = seconds
                };
                program.Segments.Add(new BroadcastSegment
                {
                    Kind = SegmentKind.Content,
                    ItemId = program.ProgramItemId,
                    Title = GuideTitle,
                    DurationSeconds = seconds,
                    ChannelStartOffsetSeconds = 0
                });
                programs.Add(program);
                cursor = end;
                index++;
            }
            return programs;
        }

        /// <summary>Uses a built guide when it has programs. Otherwise marks the channel and returns Off Air blocks, unless hiding is on.</summary>
        public static List<BroadcastProgram> GuideForChannel(VirtualChannelDefinition channel, List<BroadcastProgram> built, DateTime fromUtc, DateTime toUtc)
        {
            if (channel != null && channel.StandbyScreen)
            {
                return channel.HideWhenEmpty ? new List<BroadcastProgram>() : BuildGuide(channel, fromUtc, toUtc);
            }
            if (built != null && built.Count > 0)
            {
                return built;
            }
            ChannelMediaGate.MarkEmptySchedule(channel);
            if (channel != null && channel.HideWhenEmpty)
            {
                return new List<BroadcastProgram>();
            }
            return BuildGuide(channel, fromUtc, toUtc);
        }

        public static string ReasonText(VirtualChannelDefinition channel)
        {
            if (channel != null && !string.IsNullOrWhiteSpace(channel.AvailabilityReason))
            {
                return channel.AvailabilityReason;
            }
            return ChannelMediaGate.ReasonNoFittingProgramming;
        }

        /// <summary>ffmpeg arguments that write one PNG of the stand-by screen.</summary>
        public static string BuildPngArguments(VirtualChannelDefinition channel, LiveTvStreamProfile profile, string outputPath, string fontFile)
        {
            return BuildPngArguments(channel, profile, outputPath, fontFile, null);
        }

        public static string BuildPngArguments(VirtualChannelDefinition channel, LiveTvStreamProfile profile, string outputPath, string fontFile, string lookKey)
        {
            int width;
            int height;
            FrameSize(profile, out width, out height);
            return BuildPngArguments(channel, width, height, outputPath, fontFile, lookKey);
        }

        public static string BuildSamplePngArguments(VirtualChannelDefinition channel, bool crt43, string outputPath, string fontFile)
        {
            return BuildSamplePngArguments(channel, crt43, outputPath, fontFile, null);
        }

        public static string BuildSamplePngArguments(VirtualChannelDefinition channel, bool crt43, string outputPath, string fontFile, string lookKey)
        {
            int width;
            int height;
            SampleFrameSize(crt43, out width, out height);
            return BuildPngArguments(channel, width, height, outputPath, fontFile, lookKey);
        }

        /// <summary>Writes a preview PNG. Redesigned looks are painted directly. Color bars and present day still use ffmpeg.</summary>
        public static bool TryWriteSamplePng(VirtualChannelDefinition channel, bool crt43, string outputPath, string lookKey, string ffmpegPath)
        {
            int width;
            int height;
            SampleFrameSize(crt43, out width, out height);
            string look = OffAirLookCatalog.TryParseLook(lookKey) ?? LookFor(channel);
            if (OffAirCardPainter.IsPaintedLook(look))
            {
                return OffAirCardPainter.TryWrite(outputPath, channel, width, height, look);
            }
            var args = BuildPngArguments(channel, width, height, outputPath, null, look);
            return RunSampleFfmpeg(ffmpegPath, args) && File.Exists(outputPath);
        }

        private static bool RunSampleFfmpeg(string ffmpegPath, string arguments)
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = string.IsNullOrWhiteSpace(ffmpegPath) ? "ffmpeg" : ffmpegPath,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var process = System.Diagnostics.Process.Start(start))
                {
                    if (process == null)
                    {
                        return false;
                    }
                    process.StandardError.ReadToEnd();
                    process.StandardOutput.ReadToEnd();
                    process.WaitForExit(20000);
                    return process.ExitCode == 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static string BuildPngArguments(VirtualChannelDefinition channel, int width, int height, string outputPath, string fontFile)
        {
            return BuildPngArguments(channel, width, height, outputPath, fontFile, null);
        }

        public static string BuildPngArguments(VirtualChannelDefinition channel, int width, int height, string outputPath, string fontFile, string lookKey)
        {
            var vf = BuildFilter(channel, width, height, fontFile, lookKey);
            return "-y -f lavfi -i color=c=black:s=" + width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture)
                + " -vf \"" + vf + "\" -frames:v 1 " + Quote(outputPath);
        }

        /// <summary>ffmpeg arguments that encode the PNG once into a short silent MPEG-TS loop.</summary>
        public static string BuildLoopArguments(string pngPath, string outputPath, LiveTvStreamProfile profile)
        {
            bool ntsc = profile == LiveTvStreamProfile.CrtNtsc || profile == LiveTvStreamProfile.LowPower;
            string video = ntsc
                ? "-vf setsar=8/9 -c:v libx264 -preset veryfast -profile:v baseline -pix_fmt yuv420p -r 30000/1001 -g 30"
                : "-c:v libx264 -preset veryfast -profile:v main -pix_fmt yuv420p -r 30 -g 30";
            return "-y -loop 1 -i " + Quote(pngPath)
                + " -f lavfi -i anullsrc=channel_layout=stereo:sample_rate=48000"
                + " -t " + LoopSeconds.ToString("0.###", CultureInfo.InvariantCulture)
                + " " + video
                + " -c:a aac -b:a 64k -ac 2 -shortest -f mpegts " + Quote(outputPath);
        }

        public static string BuildFilter(VirtualChannelDefinition channel, int width, int height, string fontFile)
        {
            return BuildFilter(channel, width, height, fontFile, null);
        }

        public static string BuildFilter(VirtualChannelDefinition channel, int width, int height, string fontFile, string lookKey)
        {
            string look = OffAirLookCatalog.TryParseLook(lookKey) ?? LookFor(channel);
            string fontOpt = DrawtextFontProvider.BuildFontFileOption(DrawtextFontProvider.ResolveFontFile(fontFile));
            var vf = new StringBuilder();
            string number = channel != null && !string.IsNullOrWhiteSpace(channel.Number) ? channel.Number.Trim() : "";
            string name = channel != null && !string.IsNullOrWhiteSpace(channel.Name) ? channel.Name.Trim() : "Channel";
            string label = string.IsNullOrEmpty(number) ? name : number + "  " + name;
            int safeX = Math.Max(16, width / 12);
            int titleSize = FitSize(Math.Max(20, height / 16), width - safeX * 2, 22);
            int subSize = Math.Max(16, height / 26);
            int nameSize = FitLabel(label, Math.Max(16, height / 24), width - safeX * 2);

            if (look == OffAirLookCatalog.TestCard)
            {
                AppendTestCard(vf, width, height);
                int bandW = (int)(width * 0.62);
                int bandH = (int)(height * 0.24);
                vf.Append(",drawbox=x=").Append((width - bandW) / 2).Append(":y=").Append((int)(height * 0.36)).Append(":w=").Append(bandW).Append(":h=").Append(bandH).Append(":color=#101010@1.0:t=fill");
                AppendCentered(vf, fontOpt, "PLEASE STAND BY", width, (int)(height * 0.39), titleSize, "white");
                AppendCentered(vf, fontOpt, label, width, (int)(height * 0.50), nameSize, "white");
            }
            else if (look == OffAirLookCatalog.StandBySlide)
            {
                vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#6b2a12@1.0:t=fill");
                int cardW = (int)(width * 0.70);
                int cardH = (int)(height * 0.52);
                int cardX = (width - cardW) / 2;
                int cardY = (int)(height * 0.22);
                vf.Append(",drawbox=x=").Append(cardX).Append(":y=").Append(cardY).Append(":w=").Append(cardW).Append(":h=").Append(cardH).Append(":color=#f3e0b5@1.0:t=fill");
                vf.Append(",drawbox=x=").Append(cardX + 14).Append(":y=").Append(cardY + 14).Append(":w=").Append(cardW - 28).Append(":h=").Append(cardH - 28).Append(":color=#f3e0b5@1.0:t=fill");
                vf.Append(",drawbox=x=").Append(cardX).Append(":y=").Append(cardY).Append(":w=").Append(cardW).Append(":h=").Append(cardH).Append(":color=#3a1608@1.0:t=10");
                vf.Append(",drawbox=x=").Append(cardX + 14).Append(":y=").Append(cardY + 14).Append(":w=").Append(cardW - 28).Append(":h=").Append(cardH - 28).Append(":color=#8a3b16@1.0:t=3");
                AppendCentered(vf, fontOpt, "PLEASE STAND BY", width, cardY + (int)(cardH * 0.28), titleSize, "#6b2a12");
                AppendCentered(vf, fontOpt, label, width, cardY + (int)(cardH * 0.58), nameSize, "#3a1a0c");
            }
            else if (look == OffAirLookCatalog.ColorBars)
            {
                AppendColorBars(vf, width, height);
                int bandY = (int)(height * 0.74);
                vf.Append(",drawbox=x=0:y=").Append(bandY).Append(":w=").Append(width).Append(":h=").Append(height - bandY).Append(":color=#101010@0.88:t=fill");
                AppendCentered(vf, fontOpt, "OFF AIR", width, bandY + (int)(height * 0.035), titleSize, "white");
                AppendCentered(vf, fontOpt, label, width, bandY + (int)(height * 0.13), nameSize, "#f0d48a");
            }
            else if (look == OffAirLookCatalog.CharacterGenerator)
            {
                vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#0000aa@1.0:t=fill");
                AppendShadowed(vf, fontOpt, "PLEASE STAND BY", width, (int)(height * 0.34), titleSize, "yellow", "black", 5);
                AppendShadowed(vf, fontOpt, "OFF AIR", width, (int)(height * 0.48), subSize, "white", "black", 5);
                AppendShadowed(vf, fontOpt, label, width, (int)(height * 0.62), nameSize, "yellow", "black", 5);
            }
            else if (look == OffAirLookCatalog.DigitalCable)
            {
                vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#071428@1.0:t=fill");
                vf.Append(",drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(Math.Max(8, height / 18)).Append(":color=#1f6feb@1.0:t=fill");
                vf.Append(",drawbox=x=0:y=").Append(height - Math.Max(8, height / 18)).Append(":w=").Append(width).Append(":h=").Append(Math.Max(8, height / 18)).Append(":color=#1f6feb@1.0:t=fill");
                int panelW = (int)(width * 0.74);
                int panelH = (int)(height * 0.42);
                int panelX = (width - panelW) / 2;
                int panelY = (int)(height * 0.28);
                vf.Append(",drawbox=x=").Append(panelX).Append(":y=").Append(panelY).Append(":w=").Append(panelW).Append(":h=").Append(panelH).Append(":color=#123056@1.0:t=fill");
                AppendCentered(vf, fontOpt, "TECHNICAL DIFFICULTIES", width, panelY + (int)(panelH * 0.18), titleSize, "white");
                AppendCentered(vf, fontOpt, "PLEASE STAND BY", width, panelY + (int)(panelH * 0.46), subSize, "#7ec8ff");
                AppendCentered(vf, fontOpt, label, width, panelY + (int)(panelH * 0.70), nameSize, "white");
            }
            else if (look == OffAirLookCatalog.ListingsBlue)
            {
                vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#0A1A7A@1.0:t=fill");
                int panelW = (int)(width * 0.76);
                int panelH = (int)(height * 0.50);
                int panelX = (width - panelW) / 2;
                int panelY = (int)(height * 0.24);
                vf.Append(",drawbox=x=").Append(panelX).Append(":y=").Append(panelY).Append(":w=").Append(panelW).Append(":h=").Append(panelH).Append(":color=#071257@1.0:t=fill");
                AppendShadowed(vf, fontOpt, "PLEASE STAND BY", width, panelY + (int)(panelH * 0.22), titleSize, "#FFE347", "black", 4);
                AppendShadowed(vf, fontOpt, label, width, panelY + (int)(panelH * 0.55), nameSize, "#FFE347", "black", 4);
            }
            else if (look == OffAirLookCatalog.CableNavy)
            {
                vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#0A1B4D@1.0:t=fill");
                int panelW = (int)(width * 0.72);
                int panelH = (int)(height * 0.48);
                int panelX = (width - panelW) / 2;
                int panelY = (int)(height * 0.24);
                AppendBevel(vf, panelX, panelY, panelW, panelH, "#12307A", "#3d62b0", "#071433");
                vf.Append(",drawbox=x=").Append(panelX).Append(":y=").Append(panelY).Append(":w=").Append(panelW).Append(":h=6:color=#F2B01E@1.0:t=fill");
                AppendCentered(vf, fontOpt, "PLEASE STAND BY", width, panelY + (int)(panelH * 0.28), titleSize, "white");
                AppendCentered(vf, fontOpt, label, width, panelY + (int)(panelH * 0.58), nameSize, "#F2B01E");
            }
            else if (look == OffAirLookCatalog.SatelliteSlate)
            {
                vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#1B2A4A@1.0:t=fill");
                int cellW = (int)(width * 0.78);
                int cellH = (int)(height * 0.22);
                int cellX = (width - cellW) / 2;
                vf.Append(",drawbox=x=").Append(cellX).Append(":y=").Append((int)(height * 0.22)).Append(":w=").Append(cellW).Append(":h=").Append(cellH).Append(":color=#2B4070@1.0:t=fill");
                vf.Append(",drawbox=x=").Append(cellX).Append(":y=").Append((int)(height * 0.48)).Append(":w=").Append(cellW).Append(":h=").Append(cellH).Append(":color=#2B4070@1.0:t=fill");
                AppendCentered(vf, fontOpt, string.IsNullOrEmpty(number) ? "--" : number, width, (int)(height * 0.26), titleSize, "#FFD21F");
                AppendCentered(vf, fontOpt, "PLEASE STAND BY", width, (int)(height * 0.52), subSize, "white");
                AppendCentered(vf, fontOpt, name, width, (int)(height * 0.62), nameSize, "white");
            }
            else if (look == OffAirLookCatalog.RecorderIndigo)
            {
                vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#1B1445@1.0:t=fill");
                int cardW = (int)(width * 0.68);
                int cardH = (int)(height * 0.46);
                int cardX = (width - cardW) / 2;
                int cardY = (int)(height * 0.26);
                AppendRoundedCard(vf, cardX, cardY, cardW, cardH, "#2A2166", "#1B1445");
                AppendCentered(vf, fontOpt, "PLEASE STAND BY", width, cardY + (int)(cardH * 0.28), titleSize, "#F2EEFF");
                AppendCentered(vf, fontOpt, label, width, cardY + (int)(cardH * 0.58), nameSize, "#F7C948");
            }
            else
            {
                vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#102038@1.0:t=fill");
                int cardW = (int)(width * 0.72);
                int cardH = (int)(height * 0.46);
                int cardX = (width - cardW) / 2;
                int cardY = (int)(height * 0.22);
                vf.Append(",drawbox=x=").Append(cardX).Append(":y=").Append(cardY).Append(":w=").Append(cardW).Append(":h=").Append(cardH).Append(":color=#1b3a5f@1.0:t=fill");
                vf.Append(",drawbox=x=").Append(cardX).Append(":y=").Append(cardY).Append(":w=").Append(cardW).Append(":h=8:color=#d7b15a@1.0:t=fill");
                AppendCentered(vf, fontOpt, "TECHNICAL DIFFICULTIES", width, (int)(height * 0.34), titleSize, "white");
                AppendCentered(vf, fontOpt, "PLEASE STAND BY", width, (int)(height * 0.46), subSize, "#f0d48a");
                AppendCentered(vf, fontOpt, label, width, (int)(height * 0.58), nameSize, "white");
            }
            return vf.ToString();
        }

        private static void AppendTestCard(StringBuilder vf, int width, int height)
        {
            vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#d0d0d0@1.0:t=fill");
            int inset = Math.Max(12, width / 16);
            vf.Append(",drawbox=x=").Append(inset).Append(":y=").Append(inset).Append(":w=").Append(width - inset * 2).Append(":h=").Append(height - inset * 2).Append(":color=#202020@1.0:t=6");
            int cx = width / 2;
            int cy = height / 2;
            int arm = Math.Max(16, height / 14);
            vf.Append(",drawbox=x=").Append(cx - 3).Append(":y=").Append(cy - arm).Append(":w=6:h=").Append(arm * 2).Append(":color=#101010@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(cx - arm).Append(":y=").Append(cy - 3).Append(":w=").Append(arm * 2).Append(":h=6:color=#101010@1.0:t=fill");
            int box = Math.Max(28, height / 7);
            vf.Append(",drawbox=x=").Append(inset + 16).Append(":y=").Append(inset + 16).Append(":w=").Append(box).Append(":h=").Append(box).Append(":color=#101010@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(width - inset - 16 - box).Append(":y=").Append(inset + 16).Append(":w=").Append(box).Append(":h=").Append(box).Append(":color=#f4f4f4@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(width - inset - 16 - box).Append(":y=").Append(inset + 16).Append(":w=").Append(box).Append(":h=").Append(box).Append(":color=#101010@1.0:t=4");
            vf.Append(",drawbox=x=").Append(inset + 16).Append(":y=").Append(height - inset - 16 - box).Append(":w=").Append(box).Append(":h=").Append(box / 2).Append(":color=#707070@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(width - inset - 16 - box).Append(":y=").Append(height - inset - 16 - box).Append(":w=").Append(box).Append(":h=").Append(box / 2).Append(":color=#404040@1.0:t=fill");
            int barW = Math.Max(8, width / 18);
            int barH = Math.Max(16, height / 10);
            int barY = height - inset - 16 - barH;
            for (int i = 0; i < 5; i++)
            {
                string shade = i % 2 == 0 ? "#101010" : "#f2f2f2";
                vf.Append(",drawbox=x=").Append(cx - barW * 3 + i * barW).Append(":y=").Append(barY).Append(":w=").Append(barW).Append(":h=").Append(barH).Append(":color=").Append(shade).Append("@1.0:t=fill");
            }
        }

        private static void AppendBevel(StringBuilder vf, int x, int y, int w, int h, string fill, string light, string dark)
        {
            vf.Append(",drawbox=x=").Append(x).Append(":y=").Append(y).Append(":w=").Append(w).Append(":h=").Append(h).Append(":color=").Append(fill).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(x).Append(":y=").Append(y).Append(":w=").Append(w).Append(":h=5:color=").Append(light).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(x).Append(":y=").Append(y).Append(":w=5:h=").Append(h).Append(":color=").Append(light).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(x).Append(":y=").Append(y + h - 5).Append(":w=").Append(w).Append(":h=5:color=").Append(dark).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(x + w - 5).Append(":y=").Append(y).Append(":w=5:h=").Append(h).Append(":color=").Append(dark).Append("@1.0:t=fill");
        }

        private static void AppendRoundedCard(StringBuilder vf, int x, int y, int w, int h, string fill, string background)
        {
            int r = Math.Max(12, Math.Min(w, h) / 10);
            vf.Append(",drawbox=x=").Append(x).Append(":y=").Append(y).Append(":w=").Append(w).Append(":h=").Append(h).Append(":color=").Append(fill).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(x).Append(":y=").Append(y).Append(":w=").Append(r).Append(":h=").Append(r).Append(":color=").Append(background).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(x + w - r).Append(":y=").Append(y).Append(":w=").Append(r).Append(":h=").Append(r).Append(":color=").Append(background).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(x).Append(":y=").Append(y + h - r).Append(":w=").Append(r).Append(":h=").Append(r).Append(":color=").Append(background).Append("@1.0:t=fill");
            vf.Append(",drawbox=x=").Append(x + w - r).Append(":y=").Append(y + h - r).Append(":w=").Append(r).Append(":h=").Append(r).Append(":color=").Append(background).Append("@1.0:t=fill");
            FillQuarter(vf, x + r, y + r, r, fill, -1, -1);
            FillQuarter(vf, x + w - r, y + r, r, fill, 1, -1);
            FillQuarter(vf, x + r, y + h - r, r, fill, -1, 1);
            FillQuarter(vf, x + w - r, y + h - r, r, fill, 1, 1);
        }

        private static void FillQuarter(StringBuilder vf, int cx, int cy, int r, string fill, int xDir, int yDir)
        {
            for (int dy = 0; dy < r; dy++)
            {
                int dx = (int)Math.Floor(Math.Sqrt((r * r) - (dy * dy)));
                if (dx <= 0)
                {
                    continue;
                }
                int x = xDir < 0 ? cx - dx : cx;
                int y = yDir < 0 ? cy - dy - 1 : cy + dy;
                vf.Append(",drawbox=x=").Append(x).Append(":y=").Append(y).Append(":w=").Append(dx).Append(":h=1:color=").Append(fill).Append("@1.0:t=fill");
            }
        }

        private static int FitSize(int size, int maxWidth, int characters)
        {
            int fitted = size;
            while (fitted > 16 && fitted * characters * 0.62 > maxWidth)
            {
                fitted--;
            }
            return fitted;
        }

        private static int FitLabel(string label, int size, int maxWidth)
        {
            int chars = Math.Max(1, (label ?? string.Empty).Length);
            return FitSize(size, maxWidth, chars);
        }

        private static void AppendColorBars(StringBuilder vf, int width, int height)
        {
            string[] colors = { "#c0c0c0", "#c0c000", "#00c0c0", "#00c000", "#c000c0", "#c00000", "#0000c0" };
            int barW = Math.Max(2, width / colors.Length);
            vf.Append("drawbox=x=0:y=0:w=").Append(width).Append(":h=").Append(height).Append(":color=#101010@1.0:t=fill");
            int barsH = (int)(height * 0.72);
            for (int i = 0; i < colors.Length; i++)
            {
                int x = i * barW;
                int w = i == colors.Length - 1 ? width - x : barW;
                vf.Append(",drawbox=x=").Append(x).Append(":y=0:w=").Append(w).Append(":h=").Append(barsH).Append(":color=").Append(colors[i]).Append("@1.0:t=fill");
            }
        }

        private static void AppendCentered(StringBuilder vf, string fontOpt, string text, int width, int y, int size, string color)
        {
            vf.Append(",drawtext=").Append(fontOpt)
              .Append("text='").Append(WeatherSlideRenderer.EscapeDrawtextText(text ?? string.Empty)).Append("'")
              .Append(":x=(w-text_w)/2:y=").Append(y)
              .Append(":fontsize=").Append(size)
              .Append(":fontcolor=").Append(color);
        }

        private static void AppendShadowed(StringBuilder vf, string fontOpt, string text, int width, int y, int size, string color, string shadow, int offset)
        {
            AppendCentered(vf, fontOpt, text, width, y, size, color);
            // drawtext shadow is applied on the same glyph, so the hard offset stays with the centered line.
            vf.Append(":shadowx=").Append(offset).Append(":shadowy=").Append(offset).Append(":shadowcolor=").Append(shadow);
            vf.Append(":borderw=1:bordercolor=").Append(shadow);
        }

        private static string Quote(string path)
        {
            return "\"" + (path ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        private static DateTime AsUtc(DateTime value)
        {
            return value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        }
    }
}
