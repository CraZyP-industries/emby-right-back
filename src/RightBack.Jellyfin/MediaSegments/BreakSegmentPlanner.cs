using System;
using System.Collections.Generic;
using RightBack.Core.Models;

namespace RightBack.Jellyfin.MediaSegments
{
    /// <summary>
    /// Turns saved break chapter points into Commercial Media Segments.
    /// A break mark is a point. The emitted Commercial span is a near-zero-length marker of
    /// <see cref="MarkerDurationTicks"/> (1 ms), clamped to the item runtime.
    /// Jellyfin 12 stores a segment when EndTicks is greater than or equal to StartTicks;
    /// this planner always emits a strictly positive span so the marker stays valid.
    /// The source file has no commercial footage; the marker shows where Live TV inserts filler.
    /// Commercial skip = None: commercial breaks are never skippable.
    /// </summary>
    public static class BreakSegmentPlanner
    {
        /// <summary>
        /// Near-zero-length Commercial marker duration. 1 ms = 10,000 ticks (1 tick = 100 ns).
        /// Short enough that a client which ignores Commercial skip = None cannot skip show footage.
        /// </summary>
        public const long MarkerDurationTicks = ChapterEntry.TicksPerSecond / 1000;

        public static IReadOnlyList<BreakSegment> Plan(IReadOnlyList<ChapterEntry> chapters, string labelPrefix, double? runtimeSeconds)
        {
            var result = new List<BreakSegment>();
            if (chapters == null || chapters.Count == 0)
            {
                return result;
            }

            var prefix = string.IsNullOrWhiteSpace(labelPrefix) ? BreakMark.DefaultLabel : labelPrefix.Trim();
            var starts = new List<long>();
            foreach (var chapter in chapters)
            {
                if (chapter?.Name != null && chapter.Name.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    starts.Add(Math.Max(0, chapter.StartPositionTicks));
                }
            }
            starts.Sort();

            long? runtimeTicks = runtimeSeconds.HasValue && runtimeSeconds.Value > 0
                ? (long)Math.Round(runtimeSeconds.Value * ChapterEntry.TicksPerSecond)
                : (long?)null;

            for (int i = 0; i < starts.Count; i++)
            {
                var start = starts[i];
                var end = start + MarkerDurationTicks;
                if (i + 1 < starts.Count && starts[i + 1] < end)
                {
                    end = starts[i + 1];
                }
                if (runtimeTicks.HasValue && end > runtimeTicks.Value)
                {
                    end = runtimeTicks.Value;
                }
                if (end <= start)
                {
                    continue;
                }
                result.Add(new BreakSegment { StartTicks = start, EndTicks = end });
            }
            return result;
        }
    }

    public sealed class BreakSegment
    {
        public long StartTicks { get; set; }

        public long EndTicks { get; set; }
    }
}
