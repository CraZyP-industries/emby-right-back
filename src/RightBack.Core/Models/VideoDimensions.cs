namespace RightBack.Core.Models
{
    /// <summary>
    /// Coded (stored) frame size plus sample aspect ratio. Display width = Width * SarNum / SarDen.
    /// Square pixels: SarNum = SarDen = 1.
    /// </summary>
    public sealed class VideoDimensions
    {
        public VideoDimensions()
        {
        }

        public VideoDimensions(int width, int height, int sarNum = 1, int sarDen = 1)
        {
            Width = width;
            Height = height;
            SarNum = sarNum;
            SarDen = sarDen;
        }

        public int Width { get; set; }

        public int Height { get; set; }

        public int SarNum { get; set; } = 1;

        public int SarDen { get; set; } = 1;

        public bool HasValidSar => SarNum > 0 && SarDen > 0;

        public double DisplayWidth => HasValidSar ? Width * (double)SarNum / SarDen : Width;

        public bool IsAnamorphic => HasValidSar && SarNum != SarDen;
    }

    /// <summary>Square-pixel output size chosen by the no-upscale calculator.</summary>
    public sealed class ScaledDimensions
    {
        public ScaledDimensions(int width, int height, bool wasScaled)
        {
            Width = width;
            Height = height;
            WasScaled = wasScaled;
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>True when the output is smaller than the source display size.</summary>
        public bool WasScaled { get; }

        public override string ToString() => Width + "x" + Height;
    }
}
