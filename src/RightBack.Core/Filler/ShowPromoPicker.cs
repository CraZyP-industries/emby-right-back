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
            var matches = new List<FillerClip>();
            foreach (var c in mem.All)
            {
                if (ShowPromoCatalog.IsTagged(c) && c.DurationSeconds > 0 && ShowPromoCatalog.Matches(c.PromotedTitle, program))
                {
                    matches.Add(c);
                }
            }
            if (matches.Count == 0)
            {
                return null;
            }
            matches.Sort((a, b) => string.CompareOrdinal(a.ItemId ?? string.Empty, b.ItemId ?? string.Empty));
            return matches[(seed & 0x7fffffff) % matches.Count];
        }
    }
}
