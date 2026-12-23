using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RightBack.Core.Encoding
{
    /// <summary>Freezes and resumes a running child process, so it uses no CPU or disk while someone is watching.</summary>
    internal static class ProcessSuspender
    {
        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        private static extern int SendSignal(int pid, int signal);

        [DllImport("ntdll.dll")]
        private static extern int NtSuspendProcess(IntPtr handle);

        [DllImport("ntdll.dll")]
        private static extern int NtResumeProcess(IntPtr handle);

        public static bool TrySuspend(Process process) => TrySet(process, true);

        public static bool TryResume(Process process) => TrySet(process, false);

        /// <summary>Returns false when the platform cannot do it or the process is gone.</summary>
        private static bool TrySet(Process process, bool suspend)
        {
            try
            {
                if (process.HasExited)
                {
                    return false;
                }
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    return (suspend ? NtSuspendProcess(process.Handle) : NtResumeProcess(process.Handle)) >= 0;
                }
                // SIGSTOP / SIGCONT have different numbers on Linux and on macOS / BSD.
                bool linux = RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
                return SendSignal(process.Id, suspend ? (linux ? 19 : 17) : (linux ? 18 : 19)) == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
