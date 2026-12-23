using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace RightBack.Core.Encoding
{
    public sealed class ProcessRunResult
    {
        public int ExitCode { get; set; } = -1;

        public bool TimedOut { get; set; }

        public bool StartFailed { get; set; }

        /// <summary>Times the process was frozen by the pause check.</summary>
        public int PauseCount { get; set; }

        /// <summary>True when the process was ended because it had to pause and could not be frozen, or was frozen for too long.</summary>
        public bool StoppedByPause { get; set; }

        /// <summary>True when StoppedByPause was caused by the maximum pause time.</summary>
        public bool PauseLimitReached { get; set; }

        public string StdOut { get; set; } = string.Empty;

        public string StdErr { get; set; } = string.Empty;

        public string Error { get; set; }
    }

    /// <summary>When a running process must be frozen.</summary>
    public sealed class ProcessPauseOptions
    {
        /// <summary>Checked every PollInterval. If it throws, the process is paused.</summary>
        public Func<bool> ShouldPause { get; set; }

        public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(3);

        /// <summary>Total time the process may stay frozen before it is ended.</summary>
        public TimeSpan MaxPause { get; set; } = TimeSpan.FromHours(6);

        /// <summary>Called with true when the process is frozen and false when it continues.</summary>
        public Action<bool> OnChange { get; set; }
    }

    /// <summary>Runs an external tool with both output streams drained, a timeout, cancellation and low priority.</summary>
    public static class LowPriorityProcess
    {
        /// <summary>The timeout counts running time only, not time spent paused.</summary>
        public static async Task<ProcessRunResult> RunAsync(string fileName, string arguments, TimeSpan timeout, bool belowNormal, CancellationToken cancellationToken, ProcessPauseOptions pause = null)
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
                    var exited = await Task.Run(() => pause?.ShouldPause == null
                        ? process.WaitForExit(timeoutMs)
                        : WaitWithPauses(process, timeoutMs, pause, result)).ConfigureAwait(false);
                    if (!exited)
                    {
                        result.TimedOut = !result.StoppedByPause;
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

        /// <summary>Returns true when the process exited, false when it must be killed.</summary>
        private static bool WaitWithPauses(Process process, int timeoutMs, ProcessPauseOptions pause, ProcessRunResult result)
        {
            int pollMs = (int)Math.Max(50, Math.Min(60000, pause.PollInterval.TotalMilliseconds));
            var running = Stopwatch.StartNew();
            var paused = new Stopwatch();
            while (true)
            {
                if (process.WaitForExit(pollMs))
                {
                    return true;
                }
                bool wantPause;
                try { wantPause = pause.ShouldPause(); } catch (Exception) { wantPause = true; }

                if (wantPause && !paused.IsRunning)
                {
                    if (!ProcessSuspender.TrySuspend(process))
                    {
                        if (process.HasExited)
                        {
                            return true;
                        }
                        result.StoppedByPause = true;
                        return false;
                    }
                    running.Stop();
                    paused.Start();
                    result.PauseCount++;
                    Notify(pause, true);
                }
                else if (!wantPause && paused.IsRunning)
                {
                    if (!ProcessSuspender.TryResume(process))
                    {
                        if (process.HasExited)
                        {
                            return true;
                        }
                        result.StoppedByPause = true;
                        return false;
                    }
                    paused.Stop();
                    running.Start();
                    Notify(pause, false);
                }

                if (paused.IsRunning && paused.Elapsed >= pause.MaxPause)
                {
                    result.StoppedByPause = true;
                    result.PauseLimitReached = true;
                    return false;
                }
                if (running.ElapsedMilliseconds >= timeoutMs)
                {
                    return false;
                }
            }
        }

        private static void Notify(ProcessPauseOptions pause, bool paused)
        {
            try { pause.OnChange?.Invoke(paused); } catch (Exception) { }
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
}
