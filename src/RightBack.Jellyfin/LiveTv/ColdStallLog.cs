using System;
using System.IO;
using System.Threading;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>Temporary cold-run timestamps. Inactive unless WBRB_COLD_STALL_LOG is set.</summary>
    public static class ColdStallLog
    {
        private static readonly object Gate = new object();
        private static readonly string PathName = Environment.GetEnvironmentVariable("WBRB_COLD_STALL_LOG");
        private static int _viewer;

        public static readonly AsyncLocal<int> Viewer = new AsyncLocal<int>();

        public static bool Enabled => !string.IsNullOrEmpty(PathName);

        public static int NextViewer()
        {
            return Interlocked.Increment(ref _viewer);
        }

        public static void Write(string message)
        {
            Write(Viewer.Value, message);
        }

        public static void Write(int viewer, string message)
        {
            if (!Enabled)
            {
                return;
            }
            ThreadPool.GetAvailableThreads(out int workers, out int io);
            ThreadPool.GetMaxThreads(out int maxWorkers, out int maxIo);
            string line = DateTime.UtcNow.ToString("o")
                + " v" + viewer
                + " tid" + Thread.CurrentThread.ManagedThreadId
                + " pool=" + ThreadPool.ThreadCount
                + " pending=" + ThreadPool.PendingWorkItemCount
                + " workers=" + workers + "/" + maxWorkers
                + " io=" + io + "/" + maxIo
                + " " + message
                + Environment.NewLine;
            try
            {
                lock (Gate)
                {
                    File.AppendAllText(PathName, line);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
