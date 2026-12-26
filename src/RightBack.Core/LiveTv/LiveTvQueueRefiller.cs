using System;
using System.Threading;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Tracks a live stream's scheduled horizon and safely replenishes its segment queue when playback
    /// reaches the end of the current lookahead window, with a cap on empty/unplayable refill loops.
    /// </summary>
    public sealed class LiveTvQueueRefiller
    {
        public const int MaxRefillsWithoutOutput = 3;

        private readonly Func<DateTime> _utcNow;
        private DateTime _planStartUtc;
        private DateTime _horizonEndUtc;
        private double _planDurationSeconds;
        private int _refillsWithoutOutput;

        public LiveTvQueueRefiller(LivePlaybackPlan initialPlan, Func<DateTime> utcNow = null)
        {
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            ResetFromPlan(initialPlan, default(DateTime));
        }

        public DateTime NextRefillUtc => _horizonEndUtc != default(DateTime)
            ? _horizonEndUtc
            : (_planStartUtc != default(DateTime) ? _planStartUtc.AddSeconds(_planDurationSeconds) : _utcNow());

        public int RefillsWithoutOutput => _refillsWithoutOutput;

        /// <summary>Call once the stream produces media bytes so healthy refills are never capped.</summary>
        public void NoteOutput()
        {
            _refillsWithoutOutput = 0;
        }

        /// <summary>
        /// Requests the next lookahead plan starting where the previous plan ended.
        /// Returns false when cancelled, no refiller is configured, the retry cap is exceeded,
        /// or the refiller returns null/empty.
        /// </summary>
        public bool TryRefill(Func<DateTime, LivePlaybackPlan> refillPlan, CancellationToken token, out LivePlaybackPlan nextPlan, out Exception error)
        {
            nextPlan = null;
            error = null;
            if (refillPlan == null || token.IsCancellationRequested)
            {
                return false;
            }
            if (_refillsWithoutOutput >= MaxRefillsWithoutOutput)
            {
                return false;
            }

            _refillsWithoutOutput++;
            var fromUtc = NextRefillUtc;
            try
            {
                var candidate = refillPlan(fromUtc);
                if (token.IsCancellationRequested || candidate == null || candidate.Queue == null || candidate.Queue.Count == 0)
                {
                    return false;
                }
                ResetFromPlan(candidate, fromUtc);
                nextPlan = candidate;
                return true;
            }
            catch (Exception ex)
            {
                error = ex;
                return false;
            }
        }

        public static double QueueDurationSeconds(LivePlaybackPlan plan)
        {
            if (plan == null || plan.Queue == null || plan.Queue.Count == 0)
            {
                return 0;
            }
            double total = Math.Max(0, plan.CurrentSegmentRemainingSeconds);
            for (int i = 1; i < plan.Queue.Count; i++)
            {
                var seg = plan.Queue[i];
                if (seg != null && seg.DurationSeconds > 0)
                {
                    total += seg.DurationSeconds;
                }
            }
            return total;
        }

        private void ResetFromPlan(LivePlaybackPlan plan, DateTime fallbackStartUtc)
        {
            if (plan != null && plan.TunedAtUtc != default(DateTime))
            {
                _planStartUtc = plan.TunedAtUtc.Kind == DateTimeKind.Utc
                    ? plan.TunedAtUtc
                    : DateTime.SpecifyKind(plan.TunedAtUtc, DateTimeKind.Utc);
            }
            else if (fallbackStartUtc != default(DateTime))
            {
                _planStartUtc = fallbackStartUtc.Kind == DateTimeKind.Utc
                    ? fallbackStartUtc
                    : DateTime.SpecifyKind(fallbackStartUtc, DateTimeKind.Utc);
            }
            else
            {
                _planStartUtc = default(DateTime);
            }
            _planDurationSeconds = QueueDurationSeconds(plan);
            if (plan != null && plan.HorizonEndUtc != default(DateTime))
            {
                _horizonEndUtc = plan.HorizonEndUtc.Kind == DateTimeKind.Utc
                    ? plan.HorizonEndUtc
                    : DateTime.SpecifyKind(plan.HorizonEndUtc, DateTimeKind.Utc);
            }
            else
            {
                _horizonEndUtc = default(DateTime);
            }
        }
    }
}
