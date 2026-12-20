using System.Collections.Generic;
using RightBack.Core.Models;

namespace RightBack.Core.Abstractions
{
    public sealed class MediaProbeResult
    {
        public string Path { get; set; }

        public double DurationSeconds { get; set; }

        public VideoDimensions Dimensions { get; set; }

        public List<ChapterEntry> EmbeddedChapters { get; set; } = new List<ChapterEntry>();
    }

    /// <summary>Reads media info (e.g. via ffprobe) without changing the file.</summary>
    public interface IMediaProber
    {
        MediaProbeResult Probe(string path);
    }
}
