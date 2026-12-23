using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace RightBack.Core.Encoding
{
    public enum BakedBarVerdict
    {
        /// <summary>No bars, or bars that are not there for the whole video.</summary>
        NotConfirmed = 0,
        Confirmed = 1,

        /// <summary>Too many frames could not be read.</summary>
        Unreadable = 2
    }

    public sealed class BakedBarAnalysis
    {
        public BakedBarVerdict Verdict { get; set; }

        public string Reason { get; set; }

        /// <summary>Set when Verdict is Confirmed.</summary>
        public BakedBars Bars { get; set; }
    }

    /// <summary>
    /// Decides whether a whole video has baked-in bars. A crop is permanent, so this is stricter than the player: frames
    /// from all over the video must show the same bars, and not one sampled frame may have anything inside them.
    /// </summary>
    public static class BakedBarAnalyzer
    {
        public const int SearchFrames = 24;
        private const int MinFramesWithBars = 6;
        private const double MinShareWithBars = 0.4;
        private const double MaxUnreadableShare = 0.25;

        /// <summary>Evenly spaced times between 4% and 96% of the video, which leaves out most logos and end cards.</summary>
        public static List<double> SampleTimes(double durationSeconds, int count)
        {
            return Enumerable.Range(0, count).Select(i => durationSeconds * (0.04 + 0.92 * (i + 0.5) / count)).ToList();
        }

        /// <summary>
        /// Reads one frame at each time through <paramref name="readFrame"/> (null = could not be read).
        /// <paramref name="checkFrames"/> is how many frames are checked for anything inside the bars once bars were found.
        /// </summary>
        public static async Task<BakedBarAnalysis> AnalyzeAsync(double durationSeconds, double minBar, int checkFrames, Func<double, Task<RgbFrame>> readFrame)
        {
            if (durationSeconds < 10)
            {
                return No("The video is too short to judge.");
            }
            var found = new List<BakedBars>();
            int[] firstLook = null;
            bool pictureChanged = false;
            int read = 0, unreadable = 0;
            foreach (var time in InterleavedOrder(SampleTimes(durationSeconds, SearchFrames)))
            {
                var frame = await readFrame(time).ConfigureAwait(false);
                if (frame == null)
                {
                    if (++unreadable > SearchFrames * MaxUnreadableShare)
                    {
                        return Unreadable();
                    }
                    continue;
                }
                read++;
                var bars = BakedBarDetector.Measure(frame, minBar);
                if (bars != null)
                {
                    found.Add(bars);
                    // A video that is one still picture may simply have a dark border.
                    var look = BakedBarDetector.Look(bars.Picture, frame);
                    firstLook = firstLook ?? look;
                    pictureChanged |= BakedBarDetector.LooksDifferent(firstLook, look);
                }
                else if (read >= SearchFrames / 2 && found.Count == 0)
                {
                    return No("No bars found.");
                }
            }
            if (found.Count == 0)
            {
                return No("No bars found.");
            }

            var picture = found.Select(b => b.Picture).Aggregate((a, b) => a.Union(b));
            var same = found.Where(b => b.Picture.IsClose(picture, BakedBarDetector.PositionTolerance)).ToList();
            if (same.Count < Math.Max(MinFramesWithBars, read * MinShareWithBars))
            {
                return No("Bars of this size show in only " + same.Count + " of " + read + " frames.");
            }
            if (!pictureChanged)
            {
                return No("The picture never changes.");
            }

            unreadable = 0;
            foreach (var time in SampleTimes(durationSeconds, checkFrames))
            {
                var frame = await readFrame(time).ConfigureAwait(false);
                if (frame == null)
                {
                    if (++unreadable > checkFrames * MaxUnreadableShare)
                    {
                        return Unreadable();
                    }
                }
                else if (!BakedBarDetector.BarsAreIntact(picture, frame))
                {
                    return No(string.Format(CultureInfo.InvariantCulture, "There is something inside the bars at {0:0} s, such as picture, subtitles or a logo.", time));
                }
            }
            var luma = same.Select(b => b.Luma).OrderBy(v => v).ElementAt(same.Count / 2);
            return new BakedBarAnalysis
            {
                Verdict = BakedBarVerdict.Confirmed,
                Bars = new BakedBars { Picture = picture, Luma = luma },
                Reason = string.Format(CultureInfo.InvariantCulture, "Bars confirmed: left {0:0.0}%, top {1:0.0}%, right {2:0.0}%, bottom {3:0.0}%, brightness {4}.",
                    picture.Left * 100, picture.Top * 100, (1 - picture.Right) * 100, (1 - picture.Bottom) * 100, luma)
            };
        }

        /// <summary>
        /// False when a 16:9 screen shows the same picture with or without the crop: black bars where the player would add
        /// its own black bars anyway. <paramref name="displayAspect"/> is the display shape of the whole frame.
        /// </summary>
        public static bool ChangesA16By9Screen(BakedBars bars, double displayAspect)
        {
            const double Screen = 16.0 / 9.0;
            double pictureAspect = displayAspect * bars.Picture.Width / bars.Picture.Height;
            double before = Math.Max(1, displayAspect / Screen);
            double after = bars.Picture.Height * Math.Max(1, pictureAspect / Screen);
            return before / after > 1.03 || bars.Luma > 24;
        }

        /// <summary>Every other time first, so that a dark or odd stretch does not end the search early.</summary>
        private static IEnumerable<double> InterleavedOrder(List<double> times)
        {
            return times.Where((t, i) => i % 2 == 0).Concat(times.Where((t, i) => i % 2 == 1));
        }

        private static BakedBarAnalysis No(string reason) => new BakedBarAnalysis { Verdict = BakedBarVerdict.NotConfirmed, Reason = reason };

        private static BakedBarAnalysis Unreadable() => new BakedBarAnalysis { Verdict = BakedBarVerdict.Unreadable, Reason = "Too many frames could not be read." };
    }
}
