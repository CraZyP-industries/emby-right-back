using System;

namespace RightBack.Core.Diagnostics
{
    public enum DebugLogLevel
    {
        Debug = 0,
        Info = 1,
        Warn = 2,
        Error = 3
    }

    /// <summary>One line in the plugin's rolling debug log.</summary>
    public sealed class DebugLogEntry
    {
        public DateTime TimestampUtc { get; set; }

        public DebugLogLevel Level { get; set; }

        public string Category { get; set; }

        public string Message { get; set; }

        public string ItemId { get; set; }
    }
}
