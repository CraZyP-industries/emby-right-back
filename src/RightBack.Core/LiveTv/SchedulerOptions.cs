using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// v1.5: global defaults for the programming features of <see cref="VirtualChannelScheduler"/>. A channel (or a daypart, for
    /// marathons) can override each value; see the Resolve methods. Every default keeps v1.4 behavior except multi-part episodes,
    /// which are now kept together, and the filler cooldown, which now spans a whole day's breaks.
    /// </summary>
    public sealed class SchedulerOptions
    {
        /// <summary>Episodes per marathon block. 1 = normal single episodes, 2-6 = that many in a row of one series.</summary>
        public int MarathonBlockSize { get; set; } = 1;

        /// <summary>Clock grid in minutes: 0 = off (default), 15, 30 or 60. Next program starts on the grid of the schedule time zone.</summary>
        public int ClockAlignMinutes { get; set; }

        /// <summary>A pad shorter than this is skipped.</summary>
        public int ClockAlignMinPadSeconds { get; set; } = ClockAlignPacer.DefaultMinPadSeconds;

        /// <summary>A pad longer than this is skipped, so a short show is never stretched into a long slot.</summary>
        public int ClockAlignMaxPadSeconds { get; set; } = ClockAlignPacer.DefaultMaxPadSeconds;

        /// <summary>A commercial is not repeated until this many other clips have played. 0 = off. Relaxes when the pool is smaller.</summary>
        public int FillerCooldownCount { get; set; } = 5;

        /// <summary>A commercial is not repeated for this many minutes of schedule time. 0 = off.</summary>
        public int FillerCooldownMinutes { get; set; }

        /// <summary>Picking weight multiplier for clips from the channel's decade. 1 = no preference.</summary>
        public double FillerEraWeight { get; set; } = 2.0;

        /// <summary>Fixed mid-roll break interval for episodes with no scanned marks. 0 = off (default), otherwise 5-30.</summary>
        public int UnscannedFallbackBreakIntervalMinutes { get; set; }

        /// <summary>Episodes shorter than this never get fallback breaks.</summary>
        public int UnscannedFallbackMinDurationMinutes { get; set; } = UnscannedBreakFallback.DefaultMinDurationMinutes;

        /// <summary>Keep linked multi-part episodes together and in order. Default true.</summary>
        public bool KeepMultiPartEpisodesTogether { get; set; } = true;

        /// <summary>Master switch for holiday / seasonal rules.</summary>
        public bool HolidayOverridesEnabled { get; set; } = true;

        /// <summary>Holiday rules that apply to every channel.</summary>
        public List<HolidayOverrideRule> GlobalHolidayOverrides { get; set; } = new List<HolidayOverrideRule>();

        public int ResolveMarathonBlockSize(VirtualChannelDefinition channel, DaypartRule rule)
        {
            int size = rule != null && rule.MarathonBlockSize.HasValue && rule.MarathonBlockSize.Value > 0
                ? rule.MarathonBlockSize.Value
                : (channel != null && channel.MarathonBlockSize.HasValue && channel.MarathonBlockSize.Value > 0 ? channel.MarathonBlockSize.Value : MarathonBlockSize);
            return Math.Max(1, Math.Min(ProgramSequencer.MaxBlockSize, size));
        }

        public int ResolveClockAlignMinutes(VirtualChannelDefinition channel)
        {
            int m = channel != null && channel.ClockAlignMinutes.HasValue ? channel.ClockAlignMinutes.Value : ClockAlignMinutes;
            return ClockAlignPacer.NormalizeAlignMinutes(m);
        }

        public int ResolveFallbackIntervalMinutes(VirtualChannelDefinition channel)
        {
            int m = channel != null && channel.UnscannedFallbackBreakIntervalMinutes.HasValue ? channel.UnscannedFallbackBreakIntervalMinutes.Value : UnscannedFallbackBreakIntervalMinutes;
            return UnscannedBreakFallback.NormalizeInterval(m);
        }

        public int ResolveCooldownCount(VirtualChannelDefinition channel)
        {
            int c = channel != null && channel.FillerCooldownCount.HasValue ? channel.FillerCooldownCount.Value : FillerCooldownCount;
            return Math.Max(0, Math.Min(50, c));
        }

        public IList<HolidayOverrideRule> ActiveGlobalHolidays => HolidayOverridesEnabled ? GlobalHolidayOverrides : null;
    }
}
