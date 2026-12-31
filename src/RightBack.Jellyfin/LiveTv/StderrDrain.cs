using System;
using System.IO;
using System.Threading;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>
    /// Reads a live ffmpeg's stderr to the end on its own thread. The read blocks for as long as the stream runs, so doing it on
    /// the shared thread pool lets a few running channels use up the pool, and the next tune then waits seconds for a free thread.
    /// </summary>
    internal static class StderrDrain
    {
        public static void Start(StreamReader stderr, string name, Action<string> onText = null)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    var text = stderr.ReadToEnd();
                    if (onText != null && !string.IsNullOrWhiteSpace(text))
                    {
                        onText(text);
                    }
                }
                catch (Exception)
                {
                }
            }, 256 * 1024) { IsBackground = true, Name = "wbrb-stderr-" + name };
            thread.Start();
        }

        /// <summary>Reads stderr line by line so a remux session can classify an upstream failure before ffmpeg exits.</summary>
        public static void StartLines(StreamReader stderr, string name, Action<string> onLine)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    string line;
                    while ((line = stderr.ReadLine()) != null)
                    {
                        if (onLine != null && !string.IsNullOrWhiteSpace(line))
                        {
                            onLine(line);
                        }
                    }
                }
                catch (Exception)
                {
                }
            }, 256 * 1024) { IsBackground = true, Name = "wbrb-stderr-" + name };
            thread.Start();
        }
    }
}
