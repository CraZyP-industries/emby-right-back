using System;
using System.Globalization;
using System.IO;
using System.Text;
using RightBack.Core.Models;

namespace RightBack.Core.Encoding
{
    public enum FillerEncodeAction
    {
        StreamCopy = 0,
        Transcode = 1
    }

    public sealed class FillerEncodingProfile
    {
        public string Name { get; set; }

        public int MaxWidth { get; set; }

        public int MaxHeight { get; set; }

        /// <summary>True for DirectEmby: never re-encode.</summary>
        public bool NeverReencode { get; set; }

        /// <summary>Pad to the full target box (letterbox/pillarbox).</summary>
        public bool Pad { get; set; }

        public int Crf { get; set; } = 20;

        public static FillerEncodingProfile Fs42CrtSd() => new FillerEncodingProfile { Name = "Fs42CrtSd", MaxWidth = 720, MaxHeight = 480 };

        public static FillerEncodingProfile NostalgexHd720() => new FillerEncodingProfile { Name = "NostalgexHd720", MaxWidth = 1280, MaxHeight = 720 };

        public static FillerEncodingProfile NostalgexHd1080() => new FillerEncodingProfile { Name = "NostalgexHd1080", MaxWidth = 1920, MaxHeight = 1080 };

        public static FillerEncodingProfile DirectEmby() => new FillerEncodingProfile { Name = "DirectEmby", MaxWidth = int.MaxValue, MaxHeight = int.MaxValue, NeverReencode = true };

        public static FillerEncodingProfile ByName(string name)
        {
            switch ((name ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "fs42crtsd": return Fs42CrtSd();
                case "nostalgexhd720": return NostalgexHd720();
                case "nostalgexhd1080": return NostalgexHd1080();
                case "directemby": return DirectEmby();
                default: throw new ArgumentException("Unknown filler encoding profile: " + name, nameof(name));
            }
        }
    }

    /// <summary>What we know about a source clip (from ffprobe or Emby's media info).</summary>
    public sealed class FillerSourceInfo
    {
        public string Path { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        public int SarNum { get; set; } = 1;

        public int SarDen { get; set; } = 1;

        public string VideoCodec { get; set; }

        public string AudioCodec { get; set; }

        public bool HasAudio { get; set; } = true;
    }

    public sealed class FillerEncodingPlan
    {
        public string SourcePath { get; set; }

        public string OutputPath { get; set; }

        public string ProfileName { get; set; }

        public FillerEncodeAction Action { get; set; }

        public ScaledDimensions TargetDimensions { get; set; }

        public string FfmpegArguments { get; set; }

        public string Reason { get; set; }
    }

    /// <summary>
    /// Plans a filler clip encode for a target profile. Never upscales (uses NoUpscaleCalculator),
    /// stream-copies clips that already fit and use H.264 + AAC.
    /// </summary>
    public sealed class FillerEncoderPlanner
    {
        public FillerEncodingPlan Plan(FillerSourceInfo source, FillerEncodingProfile profile, string cacheRoot, string itemId)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (profile == null) throw new ArgumentNullException(nameof(profile));

            var output = CachePath(cacheRoot, profile.Name, itemId);
            var plan = new FillerEncodingPlan
            {
                SourcePath = source.Path,
                OutputPath = output,
                ProfileName = profile.Name
            };

            if (profile.NeverReencode)
            {
                plan.Action = FillerEncodeAction.StreamCopy;
                plan.TargetDimensions = new ScaledDimensions(source.Width, source.Height, false);
                plan.Reason = "DirectEmby: no re-encode.";
                plan.FfmpegArguments = CopyArgs(source.Path, output);
                return plan;
            }

            var dims = new VideoDimensions(source.Width, source.Height, source.SarNum, source.SarDen);
            var target = NoUpscaleCalculator.Calculate(dims, profile.MaxWidth, profile.MaxHeight);
            plan.TargetDimensions = target;

            bool square = !dims.IsAnamorphic;
            bool fits = square && source.Width <= profile.MaxWidth && source.Height <= profile.MaxHeight;
            bool compatible = IsCodec(source.VideoCodec, "h264") && (!source.HasAudio || IsCodec(source.AudioCodec, "aac"));

            if (fits && compatible && !profile.Pad)
            {
                plan.Action = FillerEncodeAction.StreamCopy;
                plan.Reason = "Already fits " + profile.Name + " with square pixels and H.264" + (source.HasAudio ? " + AAC" : "") + "; stream copy.";
                plan.FfmpegArguments = CopyArgs(source.Path, output);
                return plan;
            }

            plan.Action = FillerEncodeAction.Transcode;
            var reasons = new System.Collections.Generic.List<string>();
            if (!fits) reasons.Add(square ? "larger than profile" : "anamorphic source converted to square pixels");
            if (!compatible) reasons.Add("codec not H.264/AAC");
            if (profile.Pad) reasons.Add("padding requested");
            plan.Reason = "Transcode: " + string.Join(", ", reasons) + ". Output " + target + " (never upscaled).";
            plan.FfmpegArguments = TranscodeArgs(source, profile, target, output);
            return plan;
        }

        public static string CachePath(string cacheRoot, string profileName, string itemId)
        {
            var safeProfile = Safe(profileName);
            var safeId = Safe(itemId);
            return Path.Combine(cacheRoot ?? string.Empty, "filler-cache", safeProfile, safeId + ".mp4");
        }

        private static string Safe(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "_";
            }
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');
            }
            return sb.ToString();
        }

        private static bool IsCodec(string codec, string wanted) => string.Equals(codec?.Trim(), wanted, StringComparison.OrdinalIgnoreCase);

        private static string CopyArgs(string input, string output)
        {
            return "-hide_banner -nostdin -y -i " + Quote(input) + " -map 0 -c copy -movflags +faststart " + Quote(output);
        }

        private static string TranscodeArgs(FillerSourceInfo source, FillerEncodingProfile profile, ScaledDimensions target, string output)
        {
            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -y -threads 1 -i ").Append(Quote(source.Path));
            sb.Append(" -map 0:v:0 -map 0:a:0?");
            string vf;
            if (profile.Pad)
            {
                int boxW = EvenDown(Math.Min(profile.MaxWidth, Math.Max(target.Width, 2)));
                int boxH = EvenDown(Math.Min(profile.MaxHeight, Math.Max(target.Height, 2)));
                // Never pad beyond the source display size either.
                vf = "scale=" + target.Width + ":" + target.Height + ",setsar=1,pad=" + boxW + ":" + boxH + ":(ow-iw)/2:(oh-ih)/2";
            }
            else
            {
                vf = "scale=" + target.Width + ":" + target.Height + ",setsar=1";
            }
            sb.Append(" -vf ").Append((char)34).Append(vf).Append((char)34);
            sb.Append(" -c:v libx264 -preset veryfast -crf ").Append(profile.Crf.ToString(CultureInfo.InvariantCulture)).Append(" -pix_fmt yuv420p");
            if (source.HasAudio)
            {
                sb.Append(" -c:a aac -b:a 160k -ac 2");
            }
            sb.Append(" -movflags +faststart ").Append(Quote(output));
            return sb.ToString();
        }

        private static int EvenDown(int v) => v % 2 == 0 ? v : v - 1;

        private static string Quote(string path) => (char)34 + (path ?? string.Empty).Replace(((char)34).ToString(), ((char)92).ToString() + (char)34) + (char)34;
    }
}
