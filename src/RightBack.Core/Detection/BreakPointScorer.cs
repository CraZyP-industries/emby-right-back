using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RightBack.Core.Models;

namespace RightBack.Core.Detection
{
    /// <summary>
    /// Turns black, silence and scene-change detections into scored break marks.
    /// </summary>
    public sealed class BreakPointScorer
    {
        private readonly BreakDetectionOptions _options;

        public BreakPointScorer()
            : this(new BreakDetectionOptions())
        {
        }

        public BreakPointScorer(BreakDetectionOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public BreakDetectionOptions Options => _options;

        /// <summary>Scores candidates without guards or spacing (useful for preview reports).</summary>
        public List<BreakMark> ScoreCandidates(FfmpegDetectionResult detections)
        {
            var candidates = new List<BreakMark>();
            if (detections == null)
            {
                return candidates;
            }

            double window = Math.Max(0, _options.OverlapWindowSeconds);
            var usedSilence = new HashSet<int>();

            foreach (var black in detections.BlackIntervals)
            {
                int bestSilence = -1;
                double bestOverlap = double.MinValue;
                for (int i = 0; i < detections.SilenceIntervals.Count; i++)
                {
                    var s = detections.SilenceIntervals[i];
                    if (s.Start <= black.End + window && black.Start <= s.End + window)
                    {
                        double overlap = Math.Min(black.End, s.End) - Math.Max(black.Start, s.Start);
                        if (overlap > bestOverlap)
                        {
                            bestOverlap = overlap;
                            bestSilence = i;
                        }
                    }
                }

                double time;
                double score;
                BreakMarkSource source;
                if (bestSilence >= 0)
                {
                    usedSilence.Add(bestSilence);
                    var s = detections.SilenceIntervals[bestSilence];
                    double overlapStart = Math.Max(black.Start, s.Start);
                    double overlapEnd = Math.Min(black.End, s.End);
                    time = overlapEnd >= overlapStart ? (overlapStart + overlapEnd) / 2.0 : black.Midpoint;
                    score = 0.75;
                    source = BreakMarkSource.BlackFrame;
                }
                else
                {
                    time = black.Midpoint;
                    score = 0.50;
                    source = BreakMarkSource.BlackFrame;
                }

                score += SceneBoost(detections.SceneChanges, black, window);
                candidates.Add(Make(time, score, source));
            }

            for (int i = 0; i < detections.SilenceIntervals.Count; i++)
            {
                if (usedSilence.Contains(i))
                {
                    continue;
                }
                var s = detections.SilenceIntervals[i];
                double score = 0.30 + SceneBoost(detections.SceneChanges, s, window);
                candidates.Add(Make(s.Midpoint, score, BreakMarkSource.Silence));
            }

            candidates.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            return candidates;
        }

        /// <summary>Full pipeline: score, drop weak ones, apply intro/outro guards and minimum spacing.</summary>
        public List<BreakMark> SelectBreaks(FfmpegDetectionResult detections, double durationSeconds)
        {
            var candidates = ScoreCandidates(detections);
            var kept = new List<BreakMark>();
            foreach (var c in candidates)
            {
                if (c.Confidence + 1e-9 < _options.MinConfidenceScore)
                {
                    continue;
                }
                double t = c.StartSeconds;
                if (t < _options.IntroGuardSeconds)
                {
                    continue;
                }
                if (durationSeconds > 0 && t > durationSeconds - _options.OutroGuardSeconds)
                {
                    continue;
                }
                kept.Add(c);
            }

            // Greedy: strongest first; skip anything too close to an already chosen break.
            var byScore = new List<BreakMark>(kept);
            byScore.Sort((a, b) =>
            {
                int cmp = b.Confidence.CompareTo(a.Confidence);
                return cmp != 0 ? cmp : a.StartPositionTicks.CompareTo(b.StartPositionTicks);
            });

            var chosen = new List<BreakMark>();
            foreach (var c in byScore)
            {
                bool tooClose = false;
                foreach (var k in chosen)
                {
                    if (Math.Abs(k.StartSeconds - c.StartSeconds) < _options.MinSpacingSeconds)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (!tooClose)
                {
                    chosen.Add(c);
                }
            }

            chosen.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            return chosen;
        }

        private double SceneBoost(List<SceneChangeHit> scenes, TimeInterval interval, double window)
        {
            double best = 0;
            foreach (var s in scenes)
            {
                if (s.Score + 1e-9 < _options.SceneChangeThreshold)
                {
                    continue;
                }
                bool nearEdge = Math.Abs(s.Time - interval.Start) <= window || Math.Abs(s.Time - interval.End) <= window;
                bool inside = s.Time >= interval.Start && s.Time <= interval.End;
                if (nearEdge || inside)
                {
                    best = Math.Max(best, 0.15);
                }
            }
            return best;
        }

        private static BreakMark Make(double seconds, double score, BreakMarkSource source)
        {
            return new BreakMark
            {
                StartPositionTicks = (long)Math.Round(Math.Max(0, seconds) * ChapterEntry.TicksPerSecond),
                Source = source,
                Confidence = Math.Min(1.0, Math.Round(score, 4)),
                Label = BreakMark.DefaultLabel
            };
        }

        /// <summary>
        /// Builds read-only ffmpeg arguments: decodes video and audio through blackdetect, scdet and
        /// silencedetect, writes nothing (output goes to the null muxer), low thread count.
        /// </summary>
        public static string BuildFfmpegArguments(string inputPath, BreakDetectionOptions options)
        {
            if (string.IsNullOrEmpty(inputPath))
            {
                throw new ArgumentException("Input path is required.", nameof(inputPath));
            }
            options = options ?? new BreakDetectionOptions();
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            int threads = Math.Max(1, options.Threads);
            sb.Append("-hide_banner -nostdin -nostats -threads ").Append(threads.ToString(ci));
            sb.Append(" -i ").Append(Quote(inputPath));
            sb.Append(" -map 0:v:0? -map 0:a:0?");
            sb.Append(" -vf \"blackdetect=d=").Append(F(options.BlackMinDurationSeconds));
            sb.Append(":pix_th=").Append(F(options.BlackPixelThreshold));
            sb.Append(":pic_th=").Append(F(options.BlackPictureRatioThreshold));
            sb.Append(",scdet=t=").Append(F(options.SceneChangeThreshold)).Append("\"");
            sb.Append(" -af \"silencedetect=noise=").Append(F(options.SilenceNoiseDb)).Append("dB:d=").Append(F(options.SilenceMinDurationSeconds)).Append("\"");
            sb.Append(" -f null -");
            return sb.ToString();
        }

        private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>
        /// Quotes one argument using Windows/C# (CommandLineToArgvW) rules: backslashes are literal
        /// unless they precede a quote, so backslashes before an embedded quote or before the closing
        /// quote are doubled. A path ending in a backslash therefore never escapes the closing quote.
        /// </summary>
        public static string Quote(string path)
        {
            path = path ?? string.Empty;
            var sb = new StringBuilder();
            sb.Append('"');
            int slashes = 0;
            foreach (var ch in path)
            {
                if (ch == '\\')
                {
                    slashes++;
                    continue;
                }
                if (ch == '"')
                {
                    sb.Append('\\', slashes * 2 + 1);
                    sb.Append('"');
                    slashes = 0;
                    continue;
                }
                sb.Append('\\', slashes);
                slashes = 0;
                sb.Append(ch);
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }
    }
}
