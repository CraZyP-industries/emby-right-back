using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RightBack.Core.Encoding
{
    public sealed class BakedBarCropOptions
    {
        /// <summary>"auto" (keep H.264 or HEVC, H.264 for anything else), "h264" or "hevc".</summary>
        public string VideoCodec { get; set; } = "auto";

        public int Crf { get; set; } = 18;
    }

    /// <summary>Builds the ffmpeg commands for baked-in bars, checks the cropped file and replaces the original with it.</summary>
    public static class BakedBarCropper
    {
        /// <summary>Not a video extension, so Emby never lists a half-written file.</summary>
        public const string TempSuffix = ".wbrb-bars-tmp";

        /// <summary>
        /// The original is moved here only while the cropped file is put in place: Movie.wbrb-bars-orig.20261224020000.mkv.bak.
        /// After a verified crop it is deleted. Restore still finds one left by an earlier crop.
        /// </summary>
        public const string OriginalMarker = ".wbrb-bars-orig.";

        private static readonly string[] SameContainer = { ".mkv", ".mp4", ".m4v", ".mov" };
        private static readonly string[] ToMkv = { ".avi", ".divx", ".mpg", ".mpeg", ".ts", ".m2ts", ".mts", ".wmv", ".asf", ".flv", ".webm", ".ogm" };

        /// <summary>False for disc folders, disc images, stream links and anything else that is not one plain video file.</summary>
        public static bool IsSupportedPath(string path)
        {
            var ext = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
            if (!SameContainer.Contains(ext) && !ToMkv.Contains(ext))
            {
                return false;
            }
            return !path.Replace('\\', '/').Split('/').Any(p => p.Equals("BDMV", StringComparison.OrdinalIgnoreCase) || p.Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Why this file must not be cropped, or null. ffmpeg cannot carry HDR details over reliably, and rotated video has swapped sides.</summary>
        public static string UnsupportedReason(MediaProbeInfo probe)
        {
            if (probe.IsHdr) return "HDR and Dolby Vision videos are not cropped, because their HDR details would be lost.";
            if (probe.IsRotated) return "Rotated videos are not cropped.";
            return null;
        }

        public static LibrarySwapPaths Plan(string originalPath, DateTime nowUtc)
        {
            var dir = Path.GetDirectoryName(originalPath) ?? string.Empty;
            var stem = Path.GetFileNameWithoutExtension(originalPath);
            var ext = Path.GetExtension(originalPath);
            var stamp = nowUtc.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            return new LibrarySwapPaths
            {
                OriginalPath = originalPath,
                TempPath = Path.Combine(dir, stem + TempSuffix),
                // The same path keeps the Emby item, with its tags and watch history.
                FinalPath = SameContainer.Contains(ext.ToLowerInvariant()) ? originalPath : Path.Combine(dir, stem + ".mkv"),
                BackupPath = Path.Combine(dir, stem + OriginalMarker + stamp + ext + LibraryOptimizerFileSwapper.HiddenSuffix)
            };
        }

        /// <summary>
        /// Puts a verified cropped file in place, then deletes the original. The original is moved aside only for the
        /// swap, and is put back if the cropped file cannot take its place. Same-container files (MKV, MP4, M4V, MOV)
        /// and container changes (AVI, TS and the like become MKV) both end with no original and no .bak left.
        /// </summary>
        public static LibrarySwapResult ReplaceAndRemoveOriginal(LibrarySwapPaths p)
        {
            var swap = LibraryOptimizerFileSwapper.SwapWithBackup(p);
            if (!swap.Success)
            {
                return swap;
            }
            try
            {
                if (!string.IsNullOrEmpty(p.BackupPath) && File.Exists(p.BackupPath))
                {
                    File.Delete(p.BackupPath);
                }
            }
            catch (Exception ex)
            {
                swap.Success = false;
                swap.Message = "The cropped file is in place, but the original could not be deleted and is at " + p.BackupPath + ": " + ex.Message;
                return swap;
            }
            if (!string.IsNullOrEmpty(p.BackupPath) && File.Exists(p.BackupPath))
            {
                swap.Success = false;
                swap.Message = "The cropped file is in place, but the original is still at " + p.BackupPath + ".";
                return swap;
            }
            if (!SameContainerPath(p.OriginalPath, p.FinalPath) && File.Exists(p.OriginalPath))
            {
                swap.Success = false;
                swap.Message = "The cropped file is in place, but the original is still at " + p.OriginalPath + ".";
                return swap;
            }
            swap.BackupPath = null;
            swap.Message = "Replaced with " + Path.GetFileName(p.FinalPath) + ". The original was removed.";
            return swap;
        }

        private static bool SameContainerPath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>The newest kept original of a cropped file, or null. New crops do not leave one.</summary>
        public static string FindOriginal(string croppedPath)
        {
            var dir = Path.GetDirectoryName(croppedPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return null;
            }
            var prefix = Path.GetFileNameWithoutExtension(croppedPath) + OriginalMarker;
            return Directory.GetFiles(dir)
                .Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.Ordinal) && f.EndsWith(LibraryOptimizerFileSwapper.HiddenSuffix, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>
        /// Puts the kept original back under its own name and removes the cropped file. The cropped file goes only after the
        /// original is back in place.
        /// </summary>
        public static LibrarySwapResult Restore(string croppedPath)
        {
            var result = new LibrarySwapResult();
            if (!File.Exists(croppedPath))
            {
                result.Message = "This file is no longer at " + croppedPath + ". Scan the library in Emby, then try again with the item it shows.";
                return result;
            }
            var original = FindOriginal(croppedPath);
            if (original == null)
            {
                result.Message = "No kept original was found next to this file.";
                return result;
            }
            result.BackupPath = original;
            var name = Path.GetFileName(original);
            // Marker, 14-digit timestamp, original extension, .bak
            int extAt = name.LastIndexOf(OriginalMarker, StringComparison.Ordinal) + OriginalMarker.Length + 14;
            var ext = name.Substring(extAt, name.Length - extAt - LibraryOptimizerFileSwapper.HiddenSuffix.Length);
            var target = Path.Combine(Path.GetDirectoryName(croppedPath), Path.GetFileNameWithoutExtension(croppedPath) + ext);
            var aside = croppedPath + TempSuffix;
            bool same = string.Equals(target, croppedPath, StringComparison.Ordinal);
            if ((!same && File.Exists(target)) || File.Exists(aside))
            {
                result.Message = "A file is in the way: " + (File.Exists(aside) ? aside : target);
                return result;
            }
            try
            {
                File.Move(croppedPath, aside);
                try
                {
                    File.Move(original, target);
                }
                catch (Exception)
                {
                    File.Move(aside, croppedPath);
                    throw;
                }
            }
            catch (Exception ex)
            {
                result.Message = "Could not restore the original: " + ex.Message;
                return result;
            }
            result.Success = true;
            result.FinalPath = target;
            result.Message = "Original restored to " + target + ".";
            try
            {
                File.Delete(aside);
            }
            catch (Exception ex)
            {
                result.Message += " The cropped file could not be deleted and is at " + aside + ": " + ex.Message;
            }
            return result;
        }

        /// <summary>One full-size frame as raw RGB.</summary>
        public static string BuildFrameArguments(string path, double seconds, string outputPath)
        {
            return "-hide_banner -nostdin -v error -y -threads 1 -ss " + seconds.ToString("0.###", CultureInfo.InvariantCulture)
                + " -i " + FillerFormatAuditor.Quote(path) + " -map 0:V:0 -frames:v 1 -pix_fmt rgb24 -c:v rawvideo -f rawvideo "
                + FillerFormatAuditor.Quote(outputPath);
        }

        private static bool IsHighBitDepth(MediaProbeInfo probe)
        {
            var p = (probe.PixelFormat ?? string.Empty).ToLowerInvariant();
            return p.Contains("p10") || p.Contains("p12") || p.Contains("p010");
        }

        public static LibraryOptimizerVideoCodec TargetCodec(MediaProbeInfo probe, BakedBarCropOptions options)
        {
            // 10-bit H.264 does not play on most devices.
            if (IsHighBitDepth(probe)) return LibraryOptimizerVideoCodec.Hevc;
            switch (NormalizeCodecSetting(options.VideoCodec))
            {
                case "h264": return LibraryOptimizerVideoCodec.H264;
                case "hevc": return LibraryOptimizerVideoCodec.Hevc;
                default: return LibraryOptimizerAuditor.IsHevcCodec(probe.VideoCodec) ? LibraryOptimizerVideoCodec.Hevc : LibraryOptimizerVideoCodec.H264;
            }
        }

        public static string NormalizeCodecSetting(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            return v == "h264" || v == "hevc" ? v : "auto";
        }

        /// <summary>Crops and re-encodes the picture on two threads. Sound, subtitles, chapters and the pixel shape stay as they are.</summary>
        public static string BuildCropArguments(MediaProbeInfo probe, CropArea area, BakedBarCropOptions options, LibrarySwapPaths paths)
        {
            var codec = TargetCodec(probe, options);
            bool high = IsHighBitDepth(probe);
            var ext = Path.GetExtension(paths.FinalPath).ToLowerInvariant();
            bool mkv = ext == ".mkv";
            var crf = options.Crf.ToString(CultureInfo.InvariantCulture);
            var sb = new StringBuilder("-hide_banner -nostdin -y -fflags +genpts -threads 2 -i ").Append(FillerFormatAuditor.Quote(probe.Path));
            sb.Append(" -map 0:V:0 -map 0:a? -map 0:s?").Append(mkv ? " -map 0:t?" : string.Empty).Append(" -map_metadata 0 -map_chapters 0");
            // Deinterlace first: a crop can start on the other field.
            sb.Append(" -vf \"").Append(probe.IsInterlaced ? "yadif=0," : string.Empty).Append(area.ToFilter()).Append('"');
            sb.Append(codec == LibraryOptimizerVideoCodec.Hevc
                ? " -c:v libx265 -preset medium -crf " + crf + " -x265-params pools=2:frame-threads=1"
                : " -c:v libx264 -preset medium -crf " + crf + " -threads 2");
            sb.Append(" -pix_fmt ").Append(high ? "yuv420p10le" : "yuv420p");
            AppendColor(sb, " -color_primaries ", probe.ColorPrimaries);
            AppendColor(sb, " -color_trc ", probe.ColorTransfer);
            AppendColor(sb, " -colorspace ", probe.ColorSpace);
            sb.Append(" -force_key_frames \"expr:gte(t,n_forced*2)\" -c:a copy -c:s copy").Append(mkv ? " -c:t copy" : string.Empty);
            sb.Append(" -max_muxing_queue_size 4096");
            if (mkv)
            {
                sb.Append(" -f matroska ");
            }
            else
            {
                sb.Append(codec == LibraryOptimizerVideoCodec.Hevc ? " -tag:v hvc1" : string.Empty).Append(" -movflags +faststart -f ").Append(ext == ".mov" ? "mov " : "mp4 ");
            }
            return sb.Append(FillerFormatAuditor.Quote(paths.TempPath)).ToString();
        }

        private static void AppendColor(StringBuilder sb, string option, string value)
        {
            if (!string.IsNullOrEmpty(value) && value != "unknown" && value != "reserved" && value.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'))
            {
                sb.Append(option).Append(value);
            }
        }

        /// <summary>Checks the cropped file before it may take the place of the original.</summary>
        public static FillerConvertVerification Verify(MediaProbeInfo temp, MediaProbeInfo original, CropArea area, BakedBarCropOptions options)
        {
            if (temp == null || temp.ProbeFailed || !temp.FileExists || temp.FileSizeBytes <= 0 || !temp.HasVideo)
            {
                return FillerConvertVerification.Fail("The cropped file could not be read.");
            }
            if (temp.Width != area.Width || temp.Height != area.Height)
            {
                return FillerConvertVerification.Fail("The cropped file is " + temp.Width + "x" + temp.Height + ", expected " + area.Width + "x" + area.Height + ".");
            }
            bool codecOk = TargetCodec(original, options) == LibraryOptimizerVideoCodec.Hevc
                ? LibraryOptimizerAuditor.IsHevcCodec(temp.VideoCodec)
                : LibraryOptimizerAuditor.IsH264Codec(temp.VideoCodec);
            if (!codecOk)
            {
                return FillerConvertVerification.Fail("Unexpected video codec " + temp.VideoCodec + ".");
            }
            double tolerance = Math.Max(2, original.DurationSeconds * 0.002);
            if (temp.DurationSeconds <= 0 || Math.Abs(temp.DurationSeconds - original.DurationSeconds) > tolerance)
            {
                return FillerConvertVerification.Fail(string.Format(CultureInfo.InvariantCulture, "The cropped file runs {0:0.#} s, the original {1:0.#} s.", temp.DurationSeconds, original.DurationSeconds));
            }
            if (temp.AudioStreamCount != original.AudioStreamCount || temp.SubtitleStreamCount != original.SubtitleStreamCount || temp.ChapterCount < original.ChapterCount)
            {
                return FillerConvertVerification.Fail("The cropped file is missing audio tracks, subtitles or chapters.");
            }
            return FillerConvertVerification.Pass("Size, codec, length and tracks are as expected.");
        }
    }
}
