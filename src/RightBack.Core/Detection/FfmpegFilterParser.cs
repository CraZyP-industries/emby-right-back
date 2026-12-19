using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RightBack.Core.Detection
{
    public sealed class TimeInterval
    {
        public TimeInterval(double start, double end)
        {
            Start = start;
            End = end < start ? start : end;
        }

        public double Start { get; }

        public double End { get; }

        public double Duration => End - Start;

        public double Midpoint => (Start + End) / 2.0;
    }

    public sealed class SceneChangeHit
    {
        public SceneChangeHit(double time, double score)
        {
            Time = time;
            Score = score;
        }

        public double Time { get; }

        /// <summary>ffmpeg scdet score, 0..100.</summary>
        public double Score { get; }
    }

    public sealed class FfmpegDetectionResult
    {
        public List<TimeInterval> BlackIntervals { get; } = new List<TimeInterval>();

        public List<TimeInterval> SilenceIntervals { get; } = new List<TimeInterval>();

        public List<SceneChangeHit> SceneChanges { get; } = new List<SceneChangeHit>();
    }

    /// <summary>
    /// Parses ffmpeg stderr lines from blackdetect, silencedetect and scdet.
    /// Malformed or partial lines are skipped, never thrown.
    /// </summary>
    public sealed class FfmpegFilterParser
    {
        private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.Compiled;
        private const string Num = @"(-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)";

        private static readonly Regex BlackFull = new Regex(@"black_start:" + Num + @"\s+black_end:" + Num + @"(?:\s+black_duration:" + Num + @")?", Opts);
        private static readonly Regex SilenceStart = new Regex(@"silence_start:\s*" + Num, Opts);
        private static readonly Regex SilenceEnd = new Regex(@"silence_end:\s*" + Num, Opts);
        private static readonly Regex SceneScoreTime = new Regex(@"lavfi\.scd\.score[:=]\s*" + Num + @"\s*,?\s*lavfi\.scd\.time[:=]\s*" + Num, Opts);
        private static readonly Regex FrameTime = new Regex(@"pts_time:" + Num, Opts);
        private static readonly Regex SceneScoreOnly = new Regex(@"lavfi\.scd\.score[:=]\s*" + Num, Opts);

        private double? _pendingSilenceStart;
        private double? _pendingFrameTime;

        public FfmpegDetectionResult Result { get; } = new FfmpegDetectionResult();

        public void ParseLines(IEnumerable<string> lines)
        {
            if (lines == null)
            {
                return;
            }
            foreach (var line in lines)
            {
                ParseLine(line);
            }
        }

        public void ParseLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            try
            {
                if (line.IndexOf("black_start:", StringComparison.Ordinal) >= 0)
                {
                    var m = BlackFull.Match(line);
                    if (m.Success && TryNum(m.Groups[1].Value, out var bs) && TryNum(m.Groups[2].Value, out var be))
                    {
                        Result.BlackIntervals.Add(new TimeInterval(bs, be));
                    }
                    return;
                }

                if (line.IndexOf("silence_", StringComparison.Ordinal) >= 0)
                {
                    var ms = SilenceStart.Match(line);
                    if (ms.Success && TryNum(ms.Groups[1].Value, out var ss))
                    {
                        _pendingSilenceStart = ss;
                    }
                    var me = SilenceEnd.Match(line);
                    if (me.Success && TryNum(me.Groups[1].Value, out var se))
                    {
                        if (_pendingSilenceStart.HasValue)
                        {
                            Result.SilenceIntervals.Add(new TimeInterval(_pendingSilenceStart.Value, se));
                        }
                        _pendingSilenceStart = null;
                    }
                    return;
                }

                if (line.IndexOf("lavfi.scd.score", StringComparison.Ordinal) >= 0)
                {
                    var m = SceneScoreTime.Match(line);
                    if (m.Success && TryNum(m.Groups[1].Value, out var score) && TryNum(m.Groups[2].Value, out var time))
                    {
                        Result.SceneChanges.Add(new SceneChangeHit(time, score));
                        _pendingFrameTime = null;
                        return;
                    }
                    // metadata=print format: score on its own line after a "pts_time:" frame line.
                    var so = SceneScoreOnly.Match(line);
                    if (so.Success && _pendingFrameTime.HasValue && TryNum(so.Groups[1].Value, out var score2))
                    {
                        Result.SceneChanges.Add(new SceneChangeHit(_pendingFrameTime.Value, score2));
                    }
                    return;
                }

                if (line.IndexOf("pts_time:", StringComparison.Ordinal) >= 0)
                {
                    var m = FrameTime.Match(line);
                    if (m.Success && TryNum(m.Groups[1].Value, out var t))
                    {
                        _pendingFrameTime = t;
                    }
                }
            }
            catch (Exception)
            {
                // Never fail the scan because of one odd line.
            }
        }

        /// <summary>Closes a silence that runs to the end of the file (no silence_end line).</summary>
        public void Finish(double? durationSeconds)
        {
            if (_pendingSilenceStart.HasValue && durationSeconds.HasValue && durationSeconds.Value > _pendingSilenceStart.Value)
            {
                Result.SilenceIntervals.Add(new TimeInterval(_pendingSilenceStart.Value, durationSeconds.Value));
            }
            _pendingSilenceStart = null;
        }

        public static FfmpegDetectionResult Parse(IEnumerable<string> lines, double? durationSeconds = null)
        {
            var p = new FfmpegFilterParser();
            p.ParseLines(lines);
            p.Finish(durationSeconds);
            return p.Result;
        }

        private static bool TryNum(string s, out double value)
        {
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
