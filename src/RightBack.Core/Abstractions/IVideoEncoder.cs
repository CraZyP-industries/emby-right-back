using RightBack.Core.Models;

namespace RightBack.Core.Abstractions
{
    /// <summary>Re-encodes to a new output file. Must never overwrite the source.</summary>
    public interface IVideoEncoder
    {
        void Encode(string sourcePath, string outputPath, EncodingProfile profile, ScaledDimensions outputSize);
    }
}
