using System;
using System.Diagnostics;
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

        public static string EnsurePng(string cacheDirectory, string ffmpegPath, VirtualChannelDefinition channel, LiveTvStreamProfile profile)
        {
            var png = Path.Combine(cacheDirectory, Key(channel, profile) + ".png");
            if (File.Exists(png) && new FileInfo(png).Length > 0)
            {
                return png;
            }
            Directory.CreateDirectory(cacheDirectory);
            var args = OffAirScreen.BuildPngArguments(channel, profile, png, null);
            if (!RunFfmpeg(ffmpegPath, args) || !File.Exists(png))
            {
                return null;
            }
            return png;
        }

        public static string EnsureTransportStream(string cacheDirectory, string ffmpegPath, VirtualChannelDefinition channel, LiveTvStreamProfile profile)
        {
            var ts = Path.Combine(cacheDirectory, Key(channel, profile) + ".ts");
            if (File.Exists(ts) && new FileInfo(ts).Length > 0)
            {
                return ts;
            }
            var png = EnsurePng(cacheDirectory, ffmpegPath, channel, profile);
            if (png == null)
            {
                return null;
            }
            var args = OffAirScreen.BuildLoopArguments(png, ts, profile);
            if (!RunFfmpeg(ffmpegPath, args) || !File.Exists(ts))
            {
                return null;
            }
            return ts;
        }

        public static string BuildHlsPlaylist(string segmentUrl, DateTime utcNow)
        {
            int sequence = (int)(utcNow.Ticks / TimeSpan.TicksPerSecond / (int)OffAirScreen.LoopSeconds);
            var sb = new StringBuilder();
            sb.Append("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:").Append((int)OffAirScreen.LoopSeconds + 1).Append('\n');
            sb.Append("#EXT-X-MEDIA-SEQUENCE:").Append(sequence).Append('\n');
            for (int i = 0; i < 4; i++)
            {
                sb.Append("#EXTINF:").Append(OffAirScreen.LoopSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append(segmentUrl).Append('\n');
            }
            return sb.ToString();
        }

        public static string Key(VirtualChannelDefinition channel, LiveTvStreamProfile profile)
        {
            var raw = (channel != null ? channel.Id : "") + "|" + (channel != null ? channel.Number : "") + "|" + (channel != null ? channel.Name : "")
                + "|" + OffAirScreen.LookFor(channel) + "|" + profile;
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
