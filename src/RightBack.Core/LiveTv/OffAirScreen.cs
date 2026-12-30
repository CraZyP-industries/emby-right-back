using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RightBack.Core.Weather;

namespace RightBack.Core.LiveTv
{
    /// <summary>Which stand-by picture an empty channel shows.</summary>
    public enum OffAirLook
    {
        /// <summary>Modern, cable, PBS, and streaming channels.</summary>
        TechnicalDifficulties = 0,

        /// <summary>Old-branding channels: original color bars and an off-air card.</summary>
        ClassicOffAir = 1
    }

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

        public static OffAirLook LookFor(VirtualChannelDefinition channel)
        {
            var era = channel == null ? null : StationEraCatalog.FindForChannel(channel);
            if (era != null && era.IsOldBranding)
            {
                return OffAirLook.ClassicOffAir;
            }
            return OffAirLook.TechnicalDifficulties;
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
            int width;
            int height;
            FrameSize(profile, out width, out height);
            return BuildPngArguments(channel, width, height, outputPath, fontFile);
        }

        public static string BuildSamplePngArguments(VirtualChannelDefinition channel, bool crt43, string outputPath, string fontFile)
        {
            int width;
            int height;
            SampleFrameSize(crt43, out width, out height);
            return BuildPngArguments(channel, width, height, outputPath, fontFile);
        }

        public static string BuildPngArguments(VirtualChannelDefinition channel, int width, int height, string outputPath, string fontFile)
        {
            var vf = BuildFilter(channel, width, height, fontFile);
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
            var look = LookFor(channel);
            string fontOpt = DrawtextFontProvider.BuildFontFileOption(DrawtextFontProvider.ResolveFontFile(fontFile));
            var vf = new StringBuilder();
            if (look == OffAirLook.ClassicOffAir)
            {
                AppendColorBars(vf, width, height);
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
            }

            int titleSize = Math.Max(22, height / 16);
            int subSize = Math.Max(16, height / 24);
            int nameSize = Math.Max(16, height / 22);
            string number = channel != null && !string.IsNullOrWhiteSpace(channel.Number) ? channel.Number.Trim() : "";
            string name = channel != null && !string.IsNullOrWhiteSpace(channel.Name) ? channel.Name.Trim() : "Channel";
            string label = string.IsNullOrEmpty(number) ? name : number + "  " + name;

            if (look == OffAirLook.ClassicOffAir)
            {
                int bandY = (int)(height * 0.72);
                vf.Append(",drawbox=x=0:y=").Append(bandY).Append(":w=").Append(width).Append(":h=").Append(height - bandY).Append(":color=#101010@0.82:t=fill");
                AppendCentered(vf, fontOpt, "OFF AIR", width, bandY + (int)(height * 0.04), titleSize, "white");
                AppendCentered(vf, fontOpt, label, width, bandY + (int)(height * 0.14), nameSize, "#f0d48a");
            }
            else
            {
                AppendCentered(vf, fontOpt, "TECHNICAL DIFFICULTIES", width, (int)(height * 0.34), titleSize, "white");
                AppendCentered(vf, fontOpt, "PLEASE STAND BY", width, (int)(height * 0.46), subSize, "#f0d48a");
                AppendCentered(vf, fontOpt, label, width, (int)(height * 0.58), nameSize, "white");
            }
            return vf.ToString();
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
