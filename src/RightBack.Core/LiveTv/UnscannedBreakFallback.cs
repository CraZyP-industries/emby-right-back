using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// v1.5: fixed-interval mid-roll breaks for episodes the overnight scanner has not scanned yet (no saved break marks).
    /// Off by default (interval 0). Short clips are never cut up, and no break lands near the start or the end.
    /// </summary>
    public static class UnscannedBreakFallback
    {
        public const int MinIntervalMinutes = 5;
        public const int MaxIntervalMinutes = 30;
        public const int DefaultMinDurationMinutes = 12;

        /// <summary>No break within this many seconds of the start or the end of the program.</summary>
        public const double EdgeGuardSeconds = 120;

        public static int NormalizeInterval(int minutes)
        {
            return minutes <= 0 ? 0 : Math.Max(MinIntervalMinutes, Math.Min(MaxIntervalMinutes, minutes));
        }

        /// <summary>
        /// Break points (seconds into the file) at every interval. Empty when the fallback is off, or the file is shorter than
        /// minDurationMinutes (or shorter than two intervals), or no break would be clear of the start and the end.
        /// </summary>
        public static List<double> Plan(double durationSeconds, int intervalMinutes, int minDurationMinutes = DefaultMinDurationMinutes)
        {
            var cuts = new List<double>();
            int interval = NormalizeInterval(intervalMinutes);
            if (interval <= 0)
            {
                return cuts;
            }
            double minDuration = Math.Max(minDurationMinutes, interval) * 60.0;
            if (durationSeconds < minDuration)
            {
                return cuts;
            }
            double step = interval * 60.0;
            for (double t = step; t <= durationSeconds - EdgeGuardSeconds; t += step)
            {
                if (t >= EdgeGuardSeconds)
                {
                    cuts.Add(t);
                }
            }
            return cuts;
        }
    }
}
