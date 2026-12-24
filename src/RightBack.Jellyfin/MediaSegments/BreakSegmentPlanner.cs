using System;
using System.Collections.Generic;
using RightBack.Core.Models;

namespace RightBack.Jellyfin.MediaSegments
{
    /// <summary>
    /// Turns saved break chapter points into Commercial Media Segments.
    /// A break mark is a point. The segment runs for the configured break length, clamped to the runtime and the next break.
    /// The source file has no commercial footage; the segment marks where Live TV inserts filler.
    /// </summary>
    public static class BreakSegmentPlanner
    {
        public static IReadOnlyList<BreakSegment> Plan(IReadOnlyList<ChapterEntry> chapters, string labelPrefix, double breakSeconds, double? runtimeSeconds)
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

            var lengthTicks = (long)Math.Round(Math.Max(1, breakSeconds) * ChapterEntry.TicksPerSecond);
            long? runtimeTicks = runtimeSeconds.HasValue && runtimeSeconds.Value > 0
                ? (long)Math.Round(runtimeSeconds.Value * ChapterEntry.TicksPerSecond)
                : (long?)null;

            for (int i = 0; i < starts.Count; i++)
            {
                var start = starts[i];
                var end = start + lengthTicks;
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
