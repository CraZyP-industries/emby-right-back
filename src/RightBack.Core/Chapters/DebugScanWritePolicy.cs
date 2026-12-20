namespace RightBack.Core.Chapters
{
    /// <summary>
    /// Decides whether POST /RightBack/Debug/ScanItem writes.
    /// DryRun defaults to true. When the DryRunPreviewOnly setting is on, DryRun=false alone
    /// stays a dry run; the caller must also pass ForceWrite=true.
    /// </summary>
    public static class DebugScanWritePolicy
    {
        /// <summary>True when the scan must stay a dry run.</summary>
        public static bool IsDryRun(bool? dryRun, bool? forceWrite, bool dryRunPreviewOnly)
        {
            bool dry = dryRun ?? true;
            if (!dry && dryRunPreviewOnly && forceWrite != true)
            {
                return true;
            }
            return dry;
        }

        /// <summary>True when the dry run was forced by the DryRunPreviewOnly setting.</summary>
        public static bool ForcedByPreviewSetting(bool? dryRun, bool? forceWrite, bool dryRunPreviewOnly)
        {
            return !(dryRun ?? true) && dryRunPreviewOnly && forceWrite != true;
        }
    }
}
