using System;

namespace RightBack.Core.LiveTv
{
    /// <summary>v1.5: why a clock-align pad was or was not added.</summary>
    public enum PadDecision
    {
        /// <summary>Clock alignment is off.</summary>
        Off = 0,

        /// <summary>The program already ends on the grid, or within the minimum pad of the next grid line.</summary>
        AlreadyAligned = 1,

        /// <summary>The wait for the next grid line is longer than the maximum pad: the next program just starts right away.</summary>
        TooLong = 2,

        /// <summary>A pad of PadSeconds will be added.</summary>
        Pad = 3
    }

    public struct PadPlan
    {
        public PadDecision Decision;
        public double PadSeconds;

        /// <summary>The grid line the next program will start on (UTC). Set when Decision is Pad.</summary>
        public DateTime TargetUtc;
    }

    /// <summary>
    /// v1.5: clock-aligned smart break pacing. After a program and its mid-roll breaks, works out how much filler (commercials, promos,
    /// bumpers) is needed so the next program starts on the :00 / :30 (or :15) grid of the channel's local time zone. Pure math; the
    /// scheduler fills the pad with filler clips.
    /// </summary>
    public static class ClockAlignPacer
    {
        public const int DefaultMinPadSeconds = 15;
        public const int DefaultMaxPadSeconds = 900;

        /// <summary>Grid sizes that make sense for a broadcast schedule. Anything else is rounded to the nearest of these (0 = off).</summary>
        public static int NormalizeAlignMinutes(int minutes)
        {
            if (minutes <= 0) return 0;
            if (minutes < 23) return 15;
            if (minutes < 45) return 30;
            return 60;
        }

        /// <summary>
        /// The pad needed after a program that ends at endUtc.
        /// </summary>
        /// <param name="endUtc">When the program (content plus its mid-roll breaks) ends.</param>
        /// <param name="zone">The channel's schedule time zone. The grid is read on this zone's wall clock.</param>
        /// <param name="alignMinutes">Grid size: 0 = off, 15, 30 or 60.</param>
        /// <param name="minPadSeconds">A pad shorter than this is skipped (not worth a filler clip).</param>
        /// <param name="maxPadSeconds">A pad longer than this is skipped, so a short show is never stretched into a long slot and nothing is clipped.</param>
        public static PadPlan Plan(DateTime endUtc, TimeZoneInfo zone, int alignMinutes, int minPadSeconds = DefaultMinPadSeconds, int maxPadSeconds = DefaultMaxPadSeconds)
        {
            int grid = NormalizeAlignMinutes(alignMinutes);
            if (grid <= 0)
            {
                return new PadPlan { Decision = PadDecision.Off };
            }
            minPadSeconds = Math.Max(0, minPadSeconds);
            maxPadSeconds = Math.Max(minPadSeconds, Math.Min(grid * 60, maxPadSeconds));

            var utc = endUtc.Kind == DateTimeKind.Utc ? endUtc : DateTime.SpecifyKind(endUtc, DateTimeKind.Utc);
            var offset = (zone ?? TimeZoneInfo.Local).GetUtcOffset(utc);
            long gridTicks = TimeSpan.TicksPerMinute * grid;
            long localTicks = utc.Ticks + offset.Ticks;
            long rem = ((localTicks % gridTicks) + gridTicks) % gridTicks;
            if (rem == 0)
            {
                return new PadPlan { Decision = PadDecision.AlreadyAligned };
            }
            double pad = (gridTicks - rem) / (double)TimeSpan.TicksPerSecond;
            if (pad < minPadSeconds)
            {
                return new PadPlan { Decision = PadDecision.AlreadyAligned };
            }
            if (pad > maxPadSeconds)
            {
                return new PadPlan { Decision = PadDecision.TooLong, PadSeconds = pad };
            }
            return new PadPlan { Decision = PadDecision.Pad, PadSeconds = pad, TargetUtc = utc.AddSeconds(pad) };
        }

        /// <summary>Convenience: the pad in seconds (0 when none is needed or allowed).</summary>
        public static double PadSeconds(DateTime endUtc, TimeZoneInfo zone, int alignMinutes, int minPadSeconds = DefaultMinPadSeconds, int maxPadSeconds = DefaultMaxPadSeconds)
        {
            var plan = Plan(endUtc, zone, alignMinutes, minPadSeconds, maxPadSeconds);
            return plan.Decision == PadDecision.Pad ? plan.PadSeconds : 0;
        }
    }
}
