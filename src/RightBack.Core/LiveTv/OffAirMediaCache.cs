using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>Renders each stand-by screen once and reuses the PNG and MPEG-TS loop.</summary>
    public static class OffAirMediaCache
    {
        public static string CacheDirectory(string dataFolder)
        {
            var root = string.IsNullOrWhiteSpace(dataFolder) ? Path.GetTempPath() : dataFolder;
            return Path.Combine(root, "rightback-offair");
        }

        public const int MaxCacheFiles = 80;

        /// <summary>Bump when stand-by artwork changes so previously rendered cards are not reused.</summary>
        public const string CardVersion = "6";

        public static string EnsurePng(string cacheDirectory, string ffmpegPath, VirtualChannelDefinition channel, LiveTvStreamProfile profile)
        {
            return EnsurePng(cacheDirectory, ffmpegPath, channel, profile, null);
        }

        public static string EnsurePng(string cacheDirectory, string ffmpegPath, VirtualChannelDefinition channel, LiveTvStreamProfile profile, string lookKey)
        {
            var png = Path.Combine(cacheDirectory, Key(channel, profile, lookKey) + ".png");
            if (File.Exists(png) && new FileInfo(png).Length > 0)
            {
                return png;
            }
            Directory.CreateDirectory(cacheDirectory);
            string look = OffAirLookCatalog.TryParseLook(lookKey) ?? OffAirScreen.LookFor(channel);
            int width;
            int height;
            OffAirScreen.FrameSize(profile, out width, out height);
            if (OffAirCardPainter.IsPaintedLook(look))
            {
                if (!OffAirCardPainter.TryWrite(png, channel, width, height, look) || !File.Exists(png))
                {
                    return null;
                }
            }
            else
            {
                var args = OffAirScreen.BuildPngArguments(channel, profile, png, null, look);
                if (!RunFfmpeg(ffmpegPath, args) || !File.Exists(png))
                {
                    return null;
                }
            }
            TrimCache(cacheDirectory);
            return png;
        }

        public static string EnsureTransportStream(string cacheDirectory, string ffmpegPath, VirtualChannelDefinition channel, LiveTvStreamProfile profile)
        {
            return EnsureTransportStream(cacheDirectory, ffmpegPath, channel, profile, null);
        }

        public static string EnsureTransportStream(string cacheDirectory, string ffmpegPath, VirtualChannelDefinition channel, LiveTvStreamProfile profile, string lookKey)
        {
            var ts = Path.Combine(cacheDirectory, Key(channel, profile, lookKey) + ".ts");
            if (File.Exists(ts) && new FileInfo(ts).Length > 0)
            {
                return ts;
            }
            var png = EnsurePng(cacheDirectory, ffmpegPath, channel, profile, lookKey);
            if (png == null)
            {
                return null;
            }
            var args = OffAirScreen.BuildLoopArguments(png, ts, profile);
            if (!RunFfmpeg(ffmpegPath, args) || !File.Exists(ts))
            {
                return null;
            }
            TrimCache(cacheDirectory);
            return ts;
        }

        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static string BuildHlsPlaylist(string segmentUrl, DateTime utcNow)
        {
            DateTime utc = utcNow.Kind == DateTimeKind.Local ? utcNow.ToUniversalTime() : utcNow;
            long elapsedTicks = utc.Ticks - UnixEpoch.Ticks;
            long loopTicks = (long)(OffAirScreen.LoopSeconds * TimeSpan.TicksPerSecond);
            long sequence = elapsedTicks <= 0L ? 0L : elapsedTicks / loopTicks;

            var sb = new StringBuilder();
            sb.Append("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:").Append(((int)OffAirScreen.LoopSeconds + 1).ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("#EXT-X-MEDIA-SEQUENCE:").Append(sequence.ToString(CultureInfo.InvariantCulture)).Append('\n');
            // Every loop resets the timestamps of the same media file. Segment 0 has no
            // preceding discontinuity; each later segment starts a new one.
            sb.Append("#EXT-X-DISCONTINUITY-SEQUENCE:").Append(sequence.ToString(CultureInfo.InvariantCulture)).Append('\n');
            for (int i = 0; i < 4; i++)
            {
                if (i > 0)
                {
                    sb.Append("#EXT-X-DISCONTINUITY\n");
                }
                sb.Append("#EXTINF:").Append(OffAirScreen.LoopSeconds.ToString("0.0", CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append(segmentUrl).Append('\n');
            }
            return sb.ToString();
        }

        public static string Key(VirtualChannelDefinition channel, LiveTvStreamProfile profile)
        {
            return Key(channel, profile, null);
        }

        public static string Key(VirtualChannelDefinition channel, LiveTvStreamProfile profile, string lookKey)
        {
            string look = OffAirLookCatalog.TryParseLook(lookKey) ?? OffAirScreen.LookFor(channel);
            var raw = (channel != null ? channel.Id : "") + "|" + (channel != null ? channel.Number : "") + "|" + (channel != null ? channel.Name : "")
                + "|" + look + "|" + profile + "|card-" + CardVersion;
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(raw));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static void TrimCache(string cacheDirectory)
        {
            try
            {
                if (!Directory.Exists(cacheDirectory))
                {
                    return;
                }
                var files = new DirectoryInfo(cacheDirectory).GetFiles();
                if (files.Length <= MaxCacheFiles)
                {
                    return;
                }
                Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                int remove = files.Length - MaxCacheFiles;
                for (int i = 0; i < remove; i++)
                {
                    try { files[i].Delete(); } catch (Exception) { }
                }
            }
            catch (Exception)
            {
            }
        }

        private static bool RunFfmpeg(string ffmpegPath, string arguments)
        {
            if (string.IsNullOrWhiteSpace(ffmpegPath))
            {
                ffmpegPath = "ffmpeg";
            }
            try
            {
                var start = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var process = Process.Start(start))
                {
                    if (process == null)
                    {
                        return false;
                    }
                    process.StandardError.ReadToEnd();
                    process.StandardOutput.ReadToEnd();
                    if (!process.WaitForExit(20000))
                    {
                        try { process.Kill(); } catch (Exception) { }
                        return false;
                    }
                    return process.ExitCode == 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
