using System;

namespace RightBack.Core.Diagnostics
{
    /// <summary>One redacted plugin exception kept in the diagnostics ring buffer.</summary>
    public sealed class DiagnosticsCrashEntry
    {
        public DateTime TimestampUtc { get; set; }

        /// <summary>Subsystem that caught the error, for example livetv-hls or overnight-scan.</summary>
        public string Component { get; set; }

        public string ExceptionType { get; set; }

        public string Message { get; set; }

        public string StackTrace { get; set; }

        /// <summary>Optional route pattern such as /RightBack/LiveTv/stream/{channelId}.</summary>
        public string RoutePattern { get; set; }
    }
}
