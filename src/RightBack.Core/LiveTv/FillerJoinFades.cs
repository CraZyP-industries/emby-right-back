using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Short audio fade and dip to black at the edges of a filler clip. Only filler gets one, so at a join with a show
    /// just the filler side fades and the show plays as it is.
    /// </summary>
    public sealed class FillerJoinFades
    {
        /// <summary>Length of each fade: 6 frames at 30 fps. Out plus in makes a dip of about 0.4 seconds.</summary>
        public const double FadeSeconds = 0.2;

        /// <summary>
        /// Some clips' video ends before their audio. The last picture is held for up to this long so the fade to black still happens.
        /// </summary>
        private const double HoldLastFrameSeconds = 1;

        public bool FadeIn { get; set; }

        public bool FadeOut { get; set; }

        /// <summary>The fades for one queue entry, or null for a show. <paramref name="afterJoin"/> is false when the viewer tunes in on this clip.</summary>
        public static FillerJoinFades For(IList<BroadcastSegment> queue, int index, bool afterJoin)
        {
            var seg = queue[index];
            if (seg == null || seg.Kind != SegmentKind.Filler)
            {
                return null;
            }
            return new FillerJoinFades
            {
                FadeIn = afterJoin && !IsLoopRepeat(index > 0 ? queue[index - 1] : null, seg),
                FadeOut = !IsLoopRepeat(seg, index + 1 < queue.Count ? queue[index + 1] : null)
            };
        }

        /// <summary>The off-air loop repeats one clip for hours. A dip on every pass would make it blink.</summary>
        private static bool IsLoopRepeat(BroadcastSegment first, BroadcastSegment second)
        {
            return first != null && second != null && second.IsSignOffLoop
                && string.Equals(first.MediaPath, second.MediaPath, StringComparison.Ordinal);
        }

        public string BuildVideoFilter(double durationSeconds)
        {
            var fades = Build("fade", durationSeconds);
            return FadeOut
                ? "tpad=stop_mode=clone:stop_duration=" + Num(HoldLastFrameSeconds) + "," + fades
                : fades;
        }

        public string BuildAudioFilter(double durationSeconds)
        {
            return Build("afade", durationSeconds);
        }

        private string Build(string filter, double durationSeconds)
        {
            double length = Math.Min(FadeSeconds, durationSeconds / 4);
            var parts = new List<string>(2);
            if (FadeIn)
            {
                parts.Add(filter + "=t=in:st=0:d=" + Num(length));
            }
            if (FadeOut)
            {
                parts.Add(filter + "=t=out:st=" + Num(durationSeconds - length) + ":d=" + Num(length));
            }
            return string.Join(",", parts);
        }

        private static string Num(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
