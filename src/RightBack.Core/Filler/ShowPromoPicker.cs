using System;
using System.Collections.Generic;
using RightBack.Core.Abstractions;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>Finds a show-specific promo clip for the program that is about to start.</summary>
    public static class ShowPromoPicker
    {
        public static FillerClip Pick(IFillerIndex index, LiveTvContentItem program, int seed)
        {
            var mem = index as InMemoryFillerIndex;
            if (mem == null || program == null)
            {
                return null;
            }
            var matches = mem.PromosFor(program);
            if (matches.Count == 0)
            {
                return null;
            }
            return matches[(seed & 0x7fffffff) % matches.Count];
        }
    }
}
