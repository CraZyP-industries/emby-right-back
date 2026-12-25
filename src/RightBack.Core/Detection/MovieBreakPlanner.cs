using System;
using System.Collections.Generic;
using RightBack.Core.Models;

namespace RightBack.Core.Detection
{
    public sealed class MovieBreakOptions
    {
        /// <summary>Default first-act length before the first movie break (18 minutes).</summary>
        public const double DefaultFirstActSeconds = 1080.0;

        /// <summary>Default spacing between movie breaks after the first act (11 minutes).</summary>
        public const double DefaultIntervalSeconds = 660.0;

        /// <summary>Default spacing in the late-act window (9 minutes).</summary>
        public const double DefaultLateActIntervalSeconds = 540.0;

        /// <summary>Default late-act window measured back from the end of the movie (30 minutes).</summary>
        public const double DefaultLateActWindowSeconds = 1800.0;

        /// <summary>Seconds of movie before the first break target. 0 uses <see cref="MovieBreakIntervalSeconds"/>.</summary>
        public double MovieFirstActSeconds { get; set; } = DefaultFirstActSeconds;

        /// <summary>Target spacing between movie breaks after the first act, in seconds (default 11 minutes).</summary>
        public double MovieBreakIntervalSeconds { get; set; } = DefaultIntervalSeconds;

        /// <summary>How far from a target a detected fade/silence may be to snap to it.</summary>
        public double MovieSnapWindowSeconds { get; set; } = 120.0;

        public double IntroGuardSeconds { get; set; } = 120.0;

        public double OutroGuardSeconds { get; set; } = 90.0;

        /// <summary>Minimum gap kept between two chosen breaks.</summary>
        public double MinSpacingSeconds { get; set; } = 180.0;

        /// <summary>
        /// Spacing used once a placed target sits inside the late-act window.
        /// 0 or a value that is not tighter than <see cref="MovieBreakIntervalSeconds"/> keeps the main interval.
        /// </summary>
        public double MovieLateActIntervalSeconds { get; set; } = DefaultLateActIntervalSeconds;

        /// <summary>Seconds from the end of the movie that use late-act spacing. 0 disables late-act tightening.</summary>
        public double MovieLateActWindowSeconds { get; set; } = DefaultLateActWindowSeconds;
    }

    /// <summary>A movie break with the reason it was placed there.</summary>
    public sealed class MovieBreak
    {
        public const string SnappedReason = "Snapped to fade/silence";
        public const string SceneCutReason = "Snapped to scene cut";
        public const string FallbackReason = "Evenly spaced fallback";

        public long StartPositionTicks { get; set; }

        public double TargetSeconds { get; set; }

        public double Confidence { get; set; }

        public string Reason { get; set; }

        public double StartSeconds => StartPositionTicks / (double)ChapterEntry.TicksPerSecond;

        public BreakMark ToBreakMark()
        {
            return new BreakMark
            {
                StartPositionTicks = StartPositionTicks,
                Confidence = Confidence,
                Source = Reason == SnappedReason ? BreakMarkSource.BlackFrame
                    : Reason == SceneCutReason ? BreakMarkSource.MovieSceneCut
                    : BreakMarkSource.MovieSpacing,
                Reason = Reason
            };
        }
    }

    /// <summary>
    /// Places movie breaks with a longer first act, then tighter spacing, snapping each target to the best
    /// detected fade/silence/scene candidate within the snap window, or keeping the target.
    /// </summary>
    public sealed class MovieBreakPlanner
    {
        private readonly MovieBreakOptions _options;

        public MovieBreakPlanner()
            : this(new MovieBreakOptions())
        {
        }

        public MovieBreakPlanner(MovieBreakOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (_options.MovieBreakIntervalSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MovieBreakIntervalSeconds must be positive.");
            }
        }

        public List<MovieBreak> Plan(double durationSeconds, IReadOnlyList<BreakMark> candidates)
        {
            return Plan(durationSeconds, candidates, null);
        }

        /// <summary>
        /// 3 tiers per target: (1) best scored black/silence candidate in the snap window,
        /// (2) nearest scdet scene cut in the window, (3) the exact target time.
        /// </summary>
        public List<MovieBreak> Plan(double durationSeconds, IReadOnlyList<BreakMark> candidates, IReadOnlyList<SceneChangeHit> sceneCuts)
        {
            var result = new List<MovieBreak>();
            double interval = _options.MovieBreakIntervalSeconds;
            double firstAct = _options.MovieFirstActSeconds > 0 ? _options.MovieFirstActSeconds : interval;
            double intro = Math.Max(0, _options.IntroGuardSeconds);
            double outro = Math.Max(0, _options.OutroGuardSeconds);
            double window = Math.Max(0, _options.MovieSnapWindowSeconds);
            double lateInterval = _options.MovieLateActIntervalSeconds;
            double lateWindow = Math.Max(0, _options.MovieLateActWindowSeconds);
            double openingFloor = Math.Max(intro, firstAct);

            if (durationSeconds <= 0 || durationSeconds <= intro + outro)
            {
                return result;
            }

            var targets = BuildTargets(durationSeconds, firstAct, interval, lateInterval, lateWindow, intro, outro);

            // Short movie with no first-act target inside the guards: one middle break only when
            // the midpoint still sits after the opening act and before the credits tail.
            if (targets.Count == 0 && durationSeconds >= firstAct + outro)
            {
                double mid = durationSeconds / 2.0;
                if (mid >= openingFloor && mid <= durationSeconds - outro)
                {
                    targets.Add(mid);
                }
            }

            var usedCandidates = new HashSet<int>();
            var usedSceneCuts = new HashSet<int>();
            for (int targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                double target = targets[targetIndex];
                double minTime = targetIndex == 0 ? openingFloor : intro;
                int bestIndex = -1;
                double bestScore = double.MinValue;
                double bestDistance = double.MaxValue;
                if (candidates != null)
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        var c = candidates[i];
                        if (c == null || usedCandidates.Contains(i))
                        {
                            continue;
                        }
                        double dist = Math.Abs(c.StartSeconds - target);
                        if (dist > window + 1e-9)
                        {
                            continue;
                        }
                        if (c.StartSeconds < minTime || c.StartSeconds > durationSeconds - outro)
                        {
                            continue;
                        }
                        if (c.Confidence > bestScore + 1e-9 || (Math.Abs(c.Confidence - bestScore) <= 1e-9 && dist < bestDistance))
                        {
                            bestIndex = i;
                            bestScore = c.Confidence;
                            bestDistance = dist;
                        }
                    }
                }

                MovieBreak mb;
                int sceneIndex = -1;
                // A weak candidate (for example a silence-only cue at 0.30) must not outrank a scene cut (0.35).
                if (bestIndex >= 0 && bestScore + 1e-9 < SceneCutConfidence)
                {
                    sceneIndex = FindSceneCut(sceneCuts, usedSceneCuts, target, window, minTime, durationSeconds - outro, result);
                }
                if (bestIndex >= 0 && sceneIndex < 0)
                {
                    usedCandidates.Add(bestIndex);
                    mb = new MovieBreak
                    {
                        StartPositionTicks = candidates[bestIndex].StartPositionTicks,
                        Confidence = candidates[bestIndex].Confidence,
                        Reason = MovieBreak.SnappedReason
                    };
                }
                else
                {
                    sceneIndex = FindSceneCut(sceneCuts, usedSceneCuts, target, window, minTime, durationSeconds - outro, result);
                    if (sceneIndex >= 0)
                    {
                        usedSceneCuts.Add(sceneIndex);
                        mb = new MovieBreak
                        {
                            StartPositionTicks = (long)Math.Round(sceneCuts[sceneIndex].Time * ChapterEntry.TicksPerSecond),
                            Confidence = SceneCutConfidence,
                            Reason = MovieBreak.SceneCutReason
                        };
                    }
                    else
                    {
                        mb = new MovieBreak
                        {
                            StartPositionTicks = (long)Math.Round(target * ChapterEntry.TicksPerSecond),
                            Confidence = 0,
                            Reason = MovieBreak.FallbackReason
                        };
                    }
                }
                mb.TargetSeconds = target;

                // Keep minimum spacing; drop the later one if snapping pulled two breaks together.
                bool tooClose = false;
                foreach (var r in result)
                {
                    if (Math.Abs(r.StartSeconds - mb.StartSeconds) < _options.MinSpacingSeconds)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose)
                {
                    // The snap pulled this break too close to an earlier one. Fall back to the exact
                    // target time when that keeps the minimum spacing, instead of dropping the slot.
                    var fallback = new MovieBreak
                    {
                        StartPositionTicks = (long)Math.Round(target * ChapterEntry.TicksPerSecond),
                        Confidence = 0,
                        Reason = MovieBreak.FallbackReason,
                        TargetSeconds = target
                    };
                    bool fallbackOk = mb.Reason != MovieBreak.FallbackReason
                        && target >= minTime && target <= durationSeconds - outro;
                    if (fallbackOk)
                    {
                        foreach (var r in result)
                        {
                            if (Math.Abs(r.StartSeconds - target) < _options.MinSpacingSeconds)
                            {
                                fallbackOk = false;
                                break;
                            }
                        }
                    }
                    if (fallbackOk)
                    {
                        result.Add(fallback);
                    }
                }
                else
                {
                    result.Add(mb);
                }
            }

            result.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            return result;
        }

        /// <summary>Confidence for a scene-cut snap: below fade candidates, above the timer fallback.</summary>
        public const double SceneCutConfidence = 0.35;

        private static List<double> BuildTargets(
            double durationSeconds,
            double firstAct,
            double interval,
            double lateInterval,
            double lateWindow,
            double intro,
            double outro)
        {
            var targets = new List<double>();
            double lastAllowed = durationSeconds - outro;
            for (double t = firstAct; t <= lastAllowed + 1e-6; t += StepAfter(t, durationSeconds, interval, lateInterval, lateWindow))
            {
                if (t >= intro)
                {
                    targets.Add(t);
                }
            }
            return targets;
        }

        private static double StepAfter(double placedTarget, double durationSeconds, double interval, double lateInterval, double lateWindow)
        {
            if (lateWindow > 0
                && lateInterval > 0
                && lateInterval + 1e-9 < interval
                && durationSeconds - placedTarget <= lateWindow + 1e-6)
            {
                return lateInterval;
            }
            return interval;
        }

        private int FindSceneCut(
            IReadOnlyList<SceneChangeHit> sceneCuts,
            HashSet<int> used,
            double target,
            double window,
            double minTime,
            double maxTime,
            List<MovieBreak> chosen)
        {
            if (sceneCuts == null)
            {
                return -1;
            }
            int best = -1;
            double bestDistance = double.MaxValue;
            double bestScore = double.MinValue;
            for (int i = 0; i < sceneCuts.Count; i++)
            {
                var sc = sceneCuts[i];
                if (sc == null || used.Contains(i))
                {
                    continue;
                }
                double dist = Math.Abs(sc.Time - target);
                if (dist > window + 1e-9)
                {
                    continue;
                }
                if (sc.Time < minTime || sc.Time > maxTime)
                {
                    continue;
                }
                bool tooClose = false;
                foreach (var r in chosen)
                {
                    if (Math.Abs(r.StartSeconds - sc.Time) < _options.MinSpacingSeconds)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose)
                {
                    continue;
                }
                if (dist < bestDistance - 1e-9 || (Math.Abs(dist - bestDistance) <= 1e-9 && sc.Score > bestScore))
                {
                    best = i;
                    bestDistance = dist;
                    bestScore = sc.Score;
                }
            }
            return best;
        }

        public List<BreakMark> PlanMarks(double durationSeconds, IReadOnlyList<BreakMark> candidates)
        {
            return PlanMarks(durationSeconds, candidates, null);
        }

        public List<BreakMark> PlanMarks(double durationSeconds, IReadOnlyList<BreakMark> candidates, IReadOnlyList<SceneChangeHit> sceneCuts)
        {
            var marks = new List<BreakMark>();
            foreach (var m in Plan(durationSeconds, candidates, sceneCuts))
            {
                marks.Add(m.ToBreakMark());
            }
            return marks;
        }
    }
}
