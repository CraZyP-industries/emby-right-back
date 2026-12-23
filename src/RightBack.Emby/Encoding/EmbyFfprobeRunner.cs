using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;

namespace RightBack.Emby.Encoding
{
    /// <summary>Finds and runs ffprobe, returning MediaProbeInfo (or a failed/corrupt status).</summary>
    public sealed class EmbyFfprobeRunner
    {
        private readonly IMediaEncoder _mediaEncoder;
        private readonly PluginConfiguration _config;
        private readonly RollingDebugLog _log;

        public EmbyFfprobeRunner(IMediaEncoder mediaEncoder, PluginConfiguration config, RollingDebugLog log)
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
            string ffmpeg = _config.FfmpegPath;
            if (string.IsNullOrWhiteSpace(ffmpeg) || !File.Exists(ffmpeg))
            {
                try
                {
#pragma warning disable 618
                    ffmpeg = _mediaEncoder?.EncoderPath;
#pragma warning restore 618
                }
                catch (Exception)
                {
                    ffmpeg = null;
                }
            }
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
                info.ProbeError = "ffprobe exit " + run.ExitCode + (string.IsNullOrWhiteSpace(run.StdErr) ? string.Empty : ": " + Trim(run.StdErr));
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

        /// <summary>
        /// Probes the maximum interval between consecutive video keyframes in seconds using ffprobe.
        /// Reads packet flags instead of decoding, so a long file does not run into the timeout.
        /// Returns null when probing fails or finds too few keyframes to tell.
        /// </summary>
        public async Task<double?> ProbeMaxKeyframeIntervalAsync(string path, double durationSeconds, TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }
            var exe = ResolveFfprobePath();
            var args = "-v error -select_streams v:0 -show_entries packet=pts_time,flags -of csv=p=0 " + FillerFormatAuditor.Quote(path);
            var run = await LowPriorityProcess.RunAsync(exe, args, timeout, belowNormal: true, cancellationToken).ConfigureAwait(false);
            if (run.StartFailed || run.TimedOut || run.ExitCode != 0)
            {
                return null;
            }
            return FfprobeJsonParser.ParseMaxKeyframeIntervalSeconds(run.StdOut, durationSeconds);
        }

        private static string Trim(string s)
        {
            s = (s ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length > 200 ? s.Substring(0, 200) : s;
        }
    }
}
