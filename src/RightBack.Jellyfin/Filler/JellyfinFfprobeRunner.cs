using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;
using RightBack.Jellyfin.Detection;

namespace RightBack.Jellyfin.Filler
{
    /// <summary>Finds and runs ffprobe for filler staging. Convert stays Emby-only.</summary>
    public sealed class JellyfinFfprobeRunner
    {
        private readonly IMediaEncoder _mediaEncoder;
        private readonly PluginConfiguration _config;
        private readonly RollingDebugLog _log;

        public JellyfinFfprobeRunner(IMediaEncoder mediaEncoder, PluginConfiguration config, RollingDebugLog log)
        {
            _mediaEncoder = mediaEncoder;
            _config = config ?? new PluginConfiguration();
            _log = log;
        }

        public string ResolveFfprobePath()
        {
            if (!string.IsNullOrWhiteSpace(_config.FfprobePath) && File.Exists(_config.FfprobePath))
            {
                return _config.FfprobePath;
            }
            string ffmpeg = new JellyfinFfmpegProber(_mediaEncoder, null, _config.FfmpegPath, _log).ResolveFfmpegPath();
            if (!string.IsNullOrWhiteSpace(ffmpeg))
            {
                try
                {
                    var dir = Path.GetDirectoryName(ffmpeg);
                    var name = Path.GetFileName(ffmpeg);
                    var probeName = name.IndexOf("ffmpeg", StringComparison.OrdinalIgnoreCase) >= 0
                        ? ReplaceIgnoreCase(name, "ffmpeg", "ffprobe")
                        : "ffprobe";
                    if (!string.IsNullOrEmpty(dir))
                    {
                        var candidate = Path.Combine(dir, probeName);
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                }
                catch (Exception)
                {
                }
            }
            if (File.Exists("/bin/ffprobe"))
            {
                return "/bin/ffprobe";
            }
            if (File.Exists("/usr/bin/ffprobe"))
            {
                return "/usr/bin/ffprobe";
            }
            return "ffprobe";
        }

        public string ResolveFfmpegPath()
        {
            return new JellyfinFfmpegProber(_mediaEncoder, null, _config.FfmpegPath, _log).ResolveFfmpegPath();
        }

        private static string ReplaceIgnoreCase(string text, string find, string replace)
        {
            int i = text.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            return i < 0 ? text : text.Substring(0, i) + replace + text.Substring(i + find.Length);
        }

        public async Task<MediaProbeInfo> ProbeAsync(string path, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var info = new MediaProbeInfo { Path = path, Source = "ffprobe" };
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists)
                {
                    info.FileExists = false;
                    return info;
                }
                info.FileSizeBytes = fi.Length;
                info.FileLastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks;
                if (fi.Length == 0)
                {
                    return info;
                }
            }
            catch (Exception ex)
            {
                info.ProbeFailed = true;
                info.ProbeError = ex.Message;
                return info;
            }

            var exe = ResolveFfprobePath();
            var args = "-v error -print_format json -show_format -show_streams -show_chapters " + FillerFormatAuditor.Quote(path);
            var run = await LowPriorityProcess.RunAsync(exe, args, timeout, belowNormal: true, cancellationToken).ConfigureAwait(false);
            if (run.StartFailed)
            {
                info.ProbeFailed = true;
                info.ProbeToolMissing = true;
                info.ProbeError = run.Error;
                _log?.Warn("ffprobe", run.Error);
                return info;
            }
            if (run.TimedOut)
            {
                info.ProbeFailed = true;
                info.ProbeError = "ffprobe timed out";
                return info;
            }
            if (run.ExitCode != 0)
            {
                info.ProbeFailed = true;
                info.ProbeError = "ffprobe exit " + run.ExitCode;
                return info;
            }
            var parsed = FfprobeJsonParser.Parse(path, run.StdOut);
            parsed.FileExists = true;
            if (parsed.FileSizeBytes < 0)
            {
                parsed.FileSizeBytes = info.FileSizeBytes;
            }
            return parsed;
        }
    }
}
