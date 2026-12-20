namespace RightBack.Core.Models
{
    public enum BreakMarkSource
    {
        Unknown = 0,
        BlackFrame = 1,
        Silence = 2,
        ExistingChapter = 3,
        MovieSpacing = 4,
        Manual = 5,
        MovieSceneCut = 6
    }

    /// <summary>A planned commercial-break point for one item.</summary>
    public sealed class BreakMark
    {
        public const string DefaultLabel = "WBRB Break";

        public long StartPositionTicks { get; set; }

        public string Label { get; set; } = DefaultLabel;

        public BreakMarkSource Source { get; set; }

        public double StartSeconds => StartPositionTicks / (double)ChapterEntry.TicksPerSecond;

        /// <summary>0..1 confidence from the detector.</summary>
        public double Confidence { get; set; }

        /// <summary>Optional note on how the mark was placed (e.g. movie snapping).</summary>
        public string Reason { get; set; }
    }
}
