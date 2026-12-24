using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using RightBack.Core.LiveTv;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>
    /// Measures the loudness of upcoming clips on a background thread while the current segment plays, one low-priority ffmpeg at a time.
    /// Filler measured by the overnight loudness task is not measured again. Results are shared by all streams and kept until the file changes. Files are only read.
    /// </summary>
    internal sealed class LoudnessProbe : IDisposable
    {
        private const int MaxCacheEntries = 10000;
        private static readonly TimeSpan MeasureTimeout = TimeSpan.FromSeconds(30);
        private static readonly ConcurrentDictionary<string, LoudnessMeasurement> Cache = new ConcurrentDictionary<string, LoudnessMeasurement>(StringComparer.Ordinal);

        private readonly string _ffmpeg;
        private readonly LiveTvTrackOptions _trackOptions;
        private readonly TimeSpan _startDelay;
        private readonly object _sync = new object();
        private readonly HashSet<string> _failed = new HashSet<string>(StringComparer.Ordinal);
        private List<LoudnessWindow> _wanted = new List<LoudnessWindow>();
        private Thread _worker;
        private Process _process;
        private bool _disposed;

        /// <param name="ffmpegPath">ffmpeg executable.</param>
        /// <param name="trackOptions">Audio track choice of the stream, so the show is measured on the track that is heard.</param>
        /// <param name="startDelay">Wait before the first measurement, so it does not compete with a cold start.</param>
        public LoudnessProbe(string ffmpegPath, LiveTvTrackOptions trackOptions, TimeSpan startDelay)
        {
            _ffmpeg = ffmpegPath;
            _trackOptions = trackOptions;
            _startDelay = startDelay;
        }

        /// <summary>Replaces the list of things to measure, most urgent first.</summary>
        public void Want(List<LoudnessWindow> windows)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _wanted = windows;
                if (_worker == null && windows.Count > 0)
                {
                    _worker = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "wbrb-loudness" };
                    _worker.Start();
                }
                Monitor.PulseAll(_sync);
            }
        }

        /// <summary>The measurement, waiting for one in progress until the deadline. Null when it is not available.</summary>
        public LoudnessMeasurement Get(LoudnessWindow window, DateTime deadlineUtc)
        {
            if (window == null)
            {
                return null;
            }
            var key = Key(window);
            lock (_sync)
            {
                while (true)
                {
                    LoudnessMeasurement found;
                    if (TryFind(key, window, out found))
                    {
                        return found;
                    }
                    var left = deadlineUtc - DateTime.UtcNow;
                    if (_disposed || _failed.Contains(key) || left <= TimeSpan.Zero)
                    {
                        return null;
                    }
                    Monitor.Wait(_sync, left);
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
                Kill(_process);
                Monitor.PulseAll(_sync);
            }
        }

        private void Work()
        {
            var startAt = DateTime.UtcNow + _startDelay;
            while (true)
            {
                List<LoudnessWindow> wanted;
                lock (_sync)
                {
                    TimeSpan left;
                    while (!_disposed && (left = startAt - DateTime.UtcNow) > TimeSpan.Zero)
                    {
                        Monitor.Wait(_sync, left);
                    }
                    if (_disposed)
                    {
                        return;
                    }
                    wanted = _wanted;
                }

                LoudnessWindow next = null;
                string key = null;
                foreach (var w in wanted)
                {
                    key = Key(w);
                    LoudnessMeasurement known;
                    if (!_failed.Contains(key) && !TryFind(key, w, out known))
                    {
                        next = w;
                        break;
                    }
                }
                if (next == null)
                {
                    lock (_sync)
                    {
                        while (!_disposed && ReferenceEquals(wanted, _wanted))
                        {
                            Monitor.Wait(_sync);
                        }
                    }
                    continue;
                }

                var result = Measure(next);
                lock (_sync)
                {
                    if (result == null)
                    {
                        _failed.Add(key);
                    }
                    else
                    {
                        Remember(key, result);
                    }
                    Monitor.PulseAll(_sync);
                }
            }
        }

        /// <summary>Measured by a stream before, or by the overnight loudness task.</summary>
        private static bool TryFind(string key, LoudnessWindow window, out LoudnessMeasurement found)
        {
            if (Cache.TryGetValue(key, out found))
            {
                return true;
            }
            found = Plugin.Instance?.FillerLoudness.LoudnessFor(window);
            if (found != null)
            {
                Remember(key, found);
            }
            return found != null;
        }

        private static void Remember(string key, LoudnessMeasurement value)
        {
            if (Cache.Count >= MaxCacheEntries)
            {
                Cache.Clear();
            }
            Cache[key] = value;
        }

        private LoudnessMeasurement Measure(LoudnessWindow window)
        {
            try
            {
                using (var p = new Process())
                {
                    p.StartInfo = new ProcessStartInfo
                    {
                        FileName = _ffmpeg,
                        Arguments = window.BuildArguments(_trackOptions),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true
                    };
                    lock (_sync)
                    {
                        if (_disposed)
                        {
                            return null;
                        }
                        p.Start();
                        _process = p;
                    }
                    try
                    {
                        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
                        using (new Timer(_ => Kill(p), null, MeasureTimeout, Timeout.InfiniteTimeSpan))
                        {
                            var text = p.StandardError.ReadToEnd();
                            p.WaitForExit();
                            return p.ExitCode == 0 ? LoudnessMeasurement.Parse(text) : null;
                        }
                    }
                    finally
                    {
                        lock (_sync)
                        {
                            _process = null;
                        }
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void Kill(Process process)
        {
            try { process?.Kill(); } catch (Exception) { }
        }

        private string Key(LoudnessWindow w)
        {
            var ci = CultureInfo.InvariantCulture;
            string stamp = string.Empty;
            try
            {
                var file = new FileInfo(w.MediaPath);
                stamp = file.Length.ToString(ci) + "|" + file.LastWriteTimeUtc.Ticks.ToString(ci);
            }
            catch (Exception) { }
            var track = w.Kind == SegmentKind.Content ? _trackOptions?.PreferredAudioLanguage : null;
            return w.MediaPath + "|" + stamp + "|" + track + "|" + w.StartSeconds.ToString("0.#", ci) + "|" + w.DurationSeconds.ToString("0.#", ci);
        }
    }
}
