using System;
using System.Collections.Generic;
using RightBack.Core.Abstractions;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>v1.5: a read-only view of a filler index that only shows clips accepted by a predicate (seasonal keywords, not on cooldown).</summary>
    public sealed class FilteredFillerIndex : IFillerIndex
    {
        private readonly IFillerIndex _inner;
        private readonly Func<FillerClip, bool> _accept;

        public FilteredFillerIndex(IFillerIndex inner, Func<FillerClip, bool> accept)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _accept = accept ?? (c => true);
        }

        public int Count => _inner.Count;

        public IReadOnlyList<FillerClip> FindClips(string channel, FillerKind? kind, int? decade)
        {
            return Filter(_inner.FindClips(channel, kind, decade));
        }

        public IReadOnlyList<FillerClip> Query(FillerQuery query)
        {
            return Filter(_inner.Query(query));
        }

        public FillerSummary GetSummary()
        {
            return _inner.GetSummary();
        }

        public BreakPlan BuildBreak(BreakRequest request)
        {
            return _inner.BuildBreak(request);
        }

        private List<FillerClip> Filter(IReadOnlyList<FillerClip> clips)
        {
            var list = new List<FillerClip>();
            if (clips != null)
            {
                foreach (var c in clips)
                {
                    if (c != null && _accept(c))
                    {
                        list.Add(c);
                    }
                }
            }
            return list;
        }
    }

    /// <summary>v1.5: picks bumpers and idents with seasonal preference and anti-repeat, always falling back to the unfiltered library.</summary>
    public static class SeasonalFillerPicker
    {
        /// <summary>
        /// Runs the picker against progressively looser views of the index: (seasonal and fresh), (seasonal), (fresh), (everything).
        /// The first view that yields a clip wins. With no keywords and no cooldown only the full index is tried, so behavior and random
        /// draws match v1.4 exactly.
        /// </summary>
        public static BumperSelection Pick(IFillerIndex index, IList<string> seasonalKeywords, IRecentClipTracker cooldown, Func<IFillerIndex, BumperSelection> select)
        {
            bool seasonal = seasonalKeywords != null && seasonalKeywords.Count > 0;
            var attempts = new List<IFillerIndex>();
            Func<FillerClip, bool> season = c => LiveTv.SeasonalOverrideMatcher.ClipMatches(seasonalKeywords, c.Name, c.FilePath);
            Func<FillerClip, bool> fresh = c => cooldown == null || !cooldown.IsOnCooldown(c.ItemId);
            if (seasonal && cooldown != null)
            {
                attempts.Add(new FilteredFillerIndex(index, c => season(c) && fresh(c)));
            }
            if (seasonal)
            {
                attempts.Add(new FilteredFillerIndex(index, season));
            }
            if (cooldown != null)
            {
                attempts.Add(new FilteredFillerIndex(index, fresh));
            }
            attempts.Add(index);
            BumperSelection last = null;
            foreach (var a in attempts)
            {
                last = select(a);
                if (last != null && last.Clip != null)
                {
                    return last;
                }
            }
            return last ?? new BumperSelection { Tier = BumperTier.None };
        }
    }
}
