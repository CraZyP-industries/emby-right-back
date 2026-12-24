using System;

namespace RightBack.Core.Diagnostics
{
    /// <summary>
    /// Opt-in gate and clamps for debug diagnostics. Reporting stays off until an administrator
    /// turns <c>EnableDiagnosticsReporting</c> on. Nothing in this type sends network traffic.
    /// </summary>
    public static class DiagnosticsGate
    {
        public const int DefaultMaxCrashEntries = 25;
        public const int MinMaxCrashEntries = 5;
        public const int MaxMaxCrashEntries = 100;

        /// <summary>True only when the administrator has opted in.</summary>
        public static bool AllowsAccess(bool enableDiagnosticsReporting)
        {
            return enableDiagnosticsReporting;
        }

        /// <summary>Clamps the crash ring-buffer size to 5–100. Values below 5 become 5; above 100 become 100. Non-positive values use the default 25, then clamp.</summary>
        public static int ClampMaxCrashEntries(int value)
        {
            if (value <= 0)
            {
                value = DefaultMaxCrashEntries;
            }
            return Math.Max(MinMaxCrashEntries, Math.Min(MaxMaxCrashEntries, value));
        }
    }
}
