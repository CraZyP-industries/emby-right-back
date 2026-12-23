using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;

namespace RightBack.Emby.Encoding
{
    public sealed class ProcessRunResult
    {
        public int ExitCode { get; set; } = -1;

        public bool TimedOut { get; set; }

        public bool StartFailed { get; set; }

        public string StdOut { get; set; } = string.Empty;

        public string StdErr { get; set; } = string.Empty;

        public string Error { get; set; }
    }

    /// <summary>Runs an external tool with both output streams drained, a timeout, cancellation and low priority.</summary>
    internal static class LowPriorityProcess
    {
        public static async Task<ProcessRunResult> RunAsync(string fileName, string arguments, TimeSpan timeout, bool belowNormal, CancellationToken cancellationToken)
        {
            var result = new ProcessRunResult();
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            using (var process = new Process { StartInfo = psi })
            {
                try
                {
                    process.Start();
                }
                catch (Exception ex)
                {
                    result.StartFailed = true;
                    result.Error = "Could not start " + fileName + ": " + ex.Message;
                    return result;
                }
                if (belowNormal)
                {
                    try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
                }
                var outTask = process.StandardOutput.ReadToEndAsync();
                var errTask = process.StandardError.ReadToEndAsync();
                var timeoutMs = (int)Math.Min(int.MaxValue, Math.Max(1000, timeout.TotalMilliseconds));
                using (cancellationToken.Register(() => TryKill(process)))
                {
                    var exited = await Task.Run(() => process.WaitForExit(timeoutMs)).ConfigureAwait(false);
                    if (!exited)
                    {
                        result.TimedOut = true;
                        TryKill(process);
                        process.WaitForExit(5000);
                    }
                }
                try
                {
                    var both = Task.WhenAll(outTask, errTask);
                    await Task.WhenAny(both, Task.Delay(5000)).ConfigureAwait(false);
                    if (outTask.Status == TaskStatus.RanToCompletion) result.StdOut = outTask.Result;
                    if (errTask.Status == TaskStatus.RanToCompletion) result.StdErr = errTask.Result;
                }
                catch (Exception)
                {
                }
                result.ExitCode = process.HasExited ? process.ExitCode : -1;
            }
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }

        private static void TryKill(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception)
            {
            }
        }
    }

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
        /// Returns null when probing fails or fewer than 2 keyframes are found.
        /// </summary>
        public async Task<double?> ProbeMaxKeyframeIntervalAsync(string path, TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }
            var exe = ResolveFfprobePath();
            var args = "-v error -select_streams v:0 -skip_frame nokey -show_entries frame=best_effort_timestamp_time -of csv=p=0 " + FillerFormatAuditor.Quote(path);
            var run = await LowPriorityProcess.RunAsync(exe, args, timeout, belowNormal: true, cancellationToken).ConfigureAwait(false);
            if (run.StartFailed || run.TimedOut || run.ExitCode != 0)
            {
                return null;
            }
            return FfprobeJsonParser.ParseMaxKeyframeIntervalSeconds(run.StdOut);
        }

        private static string Trim(string s)
        {
            s = (s ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length > 200 ? s.Substring(0, 200) : s;
        }
    }
}
