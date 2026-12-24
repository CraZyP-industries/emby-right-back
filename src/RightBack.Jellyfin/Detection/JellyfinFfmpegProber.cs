using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;
using RightBack.Core.Detection;
using RightBack.Core.Diagnostics;

namespace RightBack.Jellyfin.Detection
{
    public sealed class FfmpegAnalysisResult
    {
        public FfmpegDetectionResult Detections { get; set; }

        public int ExitCode { get; set; }

        public bool TimedOut { get; set; }
    }

    /// <summary>
    /// Runs ffmpeg read-only (null output, low priority, one item at a time) and parses its stderr.
    ///
    /// Emby 4.8.11 has no IProcessFactory. Its process API (Emby.Model.ProcessRun.IProcessManager /
    /// IProcessRunner) does not expose stderr, where ffmpeg prints detections, and its ffmpeg runner
    /// (IFfmpegManager.CreateFfMpegRunner) only logs output. So this uses System.Diagnostics.Process
    /// with redirected stderr. The ffmpeg path comes from the plugin setting, or from
    /// IMediaEncoder.EncoderPath (present in 4.8.11 and 4.9.1.90, marked obsolete in favor of
    /// IFfmpegManager.FfmpegConfiguration.EncoderPath).
    /// </summary>
    public sealed class JellyfinFfmpegProber
    {
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ILogger _logger;
        private readonly string _configuredPath;
        private readonly RollingDebugLog _debugLog;

        public JellyfinFfmpegProber(IMediaEncoder mediaEncoder, ILogger logger, string configuredPath, RollingDebugLog debugLog = null)
        {
            _debugLog = debugLog;
            _mediaEncoder = mediaEncoder;
            _logger = logger;
            _configuredPath = configuredPath;
        }

        public string ResolveFfmpegPath()
        {
            if (!string.IsNullOrWhiteSpace(_configuredPath) && File.Exists(_configuredPath))
            {
                return _configuredPath;
            }
            try
            {
#pragma warning disable 618
                var encoderPath = _mediaEncoder?.EncoderPath;
#pragma warning restore 618
                if (!string.IsNullOrWhiteSpace(encoderPath))
                {
                    return encoderPath;
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("We'll Be Right Back: could not read Emby's ffmpeg path: " + ex.Message);
            }
            return "ffmpeg";
        }

        public async Task<FfmpegAnalysisResult> AnalyzeAsync(string mediaPath, BreakDetectionOptions options, double? durationSeconds, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var parser = new FfmpegFilterParser();
            var args = BreakPointScorer.BuildFfmpegArguments(mediaPath, options);
            var ffmpegPath = ResolveFfmpegPath();
            _debugLog?.Info("ffmpeg", "Starting ffmpeg: " + ffmpegPath + " " + args);

            var startInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            using (var process = new Process { StartInfo = startInfo })
            {
                try
                {
                    process.Start();
                }
                catch (Exception ex)
                {
                    _debugLog?.Error("ffmpeg", "Could not start ffmpeg '" + ffmpegPath + "': " + ex.Message);
                    throw;
                }
                TryLowerPriority(process);

                var stderrTask = Task.Run(() =>
                {
                    string line;
                    while ((line = process.StandardError.ReadLine()) != null)
                    {
                        parser.ParseLine(line);
                    }
                });
                var stdoutTask = process.StandardOutput.ReadToEndAsync();

                var timedOut = false;
                var timeoutMs = (int)Math.Min(int.MaxValue, Math.Max(1000, timeout.TotalMilliseconds));
                using (cancellationToken.Register(() => TryKill(process)))
                {
                    var exited = await Task.Run(() => process.WaitForExit(timeoutMs)).ConfigureAwait(false);
                    if (!exited)
                    {
                        timedOut = true;
                        TryKill(process);
                        process.WaitForExit(5000);
                    }
                }

                await Task.WhenAny(Task.WhenAll(stderrTask, stdoutTask), Task.Delay(5000)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();

                parser.Finish(durationSeconds);
                var result = new FfmpegAnalysisResult
                {
                    Detections = parser.Result,
                    ExitCode = process.HasExited ? process.ExitCode : -1,
                    TimedOut = timedOut
                };
                var d = result.Detections;
                var summary = "ffmpeg finished: exit " + result.ExitCode + (timedOut ? " (timed out)" : string.Empty)
                    + ", black " + d.BlackIntervals.Count + ", silence " + d.SilenceIntervals.Count + ", scene " + d.SceneChanges.Count;
                if (timedOut || result.ExitCode != 0)
                {
                    _debugLog?.Warn("ffmpeg", summary);
                }
                else
                {
                    _debugLog?.Info("ffmpeg", summary);
                }
                return result;
            }
        }

        private void TryLowerPriority(Process process)
        {
            try
            {
                process.PriorityClass = ProcessPriorityClass.BelowNormal;
            }
            catch (Exception ex)
            {
                _logger?.LogDebug("We'll Be Right Back: could not lower ffmpeg priority: " + ex.Message);
            }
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
                // Already exited.
            }
        }
    }
}
