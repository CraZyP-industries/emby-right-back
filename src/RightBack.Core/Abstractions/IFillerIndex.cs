using System.Collections.Generic;
using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.Abstractions
{
    /// <summary>Index over the Emby Filler library.</summary>
    public interface IFillerIndex
    {
        int Count { get; }

        IReadOnlyList<FillerClip> FindClips(string channel, FillerKind? kind, int? decade);

        IReadOnlyList<FillerClip> Query(FillerQuery query);

        FillerSummary GetSummary();

        BreakPlan BuildBreak(BreakRequest request);
    }
}
