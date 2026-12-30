using System;
using System.Text;
using System.Threading;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>Temporary Windows stall diagnostics. Inactive unless WBRB_STALL_DIAG=1.</summary>
    public static class StallDiag
    {
        public static readonly AsyncLocal<ViewerDiag> Current = new AsyncLocal<ViewerDiag>();

        public static bool Enabled
        {
            get { return string.Equals(Environment.GetEnvironmentVariable("WBRB_STALL_DIAG"), "1", StringComparison.Ordinal); }
        }

        public static string Pool()
        {
            int workers;
            int io;
            ThreadPool.GetAvailableThreads(out workers, out io);
            int maxWorkers;
            int maxIo;
            ThreadPool.GetMaxThreads(out maxWorkers, out maxIo);
            return "pool threads=" + ThreadPool.ThreadCount
                + " pending=" + ThreadPool.PendingWorkItemCount
                + " availWorkers=" + workers + "/" + maxWorkers
                + " availIo=" + io + "/" + maxIo;
        }
    }

    public sealed class ViewerDiag
    {
        public string Name;
        public DateTime CreatedUtc = DateTime.UtcNow;
        public DateTime? FfmpegStartUtc;
        public int FfmpegPid;
        public string FfmpegPath;
        public string FfmpegProcessName;
        public readonly StringBuilder Stderr = new StringBuilder();
        public DateTime? StdoutReadEnterUtc;
        public DateTime? FirstStdoutByteUtc;
        public long StdoutBytes;
        public int StdoutReads;
        public bool StdoutReadBlocked;
        public DateTime? BodyStartedUtc;
        public DateTime? WriteEnterUtc;
        public DateTime? WriteDoneUtc;
        public DateTime? FlushDoneUtc;
        public long SocketBytesWritten;
        public long SocketBytesFlushed;
        public bool WritePending;
        public string LastError;

        public string Snapshot()
        {
            var sb = new StringBuilder();
            sb.Append(Name ?? "?");
            sb.Append(" ffmpegPath=").Append(FfmpegPath ?? "");
            sb.Append(" pid=").Append(FfmpegPid);
            sb.Append(" proc=").Append(FfmpegProcessName ?? "");
            sb.Append(" start=").Append(Stamp(FfmpegStartUtc));
            sb.Append(" readEnter=").Append(Stamp(StdoutReadEnterUtc));
            sb.Append(" firstStdout=").Append(Stamp(FirstStdoutByteUtc));
            sb.Append(" stdoutBytes=").Append(StdoutBytes);
            sb.Append(" stdoutReads=").Append(StdoutReads);
            sb.Append(" stdoutBlocked=").Append(StdoutReadBlocked);
            sb.Append(" bodyStarted=").Append(Stamp(BodyStartedUtc));
            sb.Append(" writeEnter=").Append(Stamp(WriteEnterUtc));
            sb.Append(" writeDone=").Append(Stamp(WriteDoneUtc));
            sb.Append(" flushDone=").Append(Stamp(FlushDoneUtc));
            sb.Append(" wrote=").Append(SocketBytesWritten);
            sb.Append(" flushed=").Append(SocketBytesFlushed);
            sb.Append(" writePending=").Append(WritePending);
            if (!string.IsNullOrEmpty(LastError)) sb.Append(" err=").Append(LastError);
            var err = Stderr.ToString().Replace("\r", " ").Replace("\n", " | ");
            if (err.Length > 500) err = err.Substring(0, 500);
            sb.Append(" stderr=").Append(err);
            return sb.ToString();
        }

        private static string Stamp(DateTime? value)
        {
            return value.HasValue ? value.Value.ToString("HH:mm:ss.fff") : "-";
        }
    }
}
