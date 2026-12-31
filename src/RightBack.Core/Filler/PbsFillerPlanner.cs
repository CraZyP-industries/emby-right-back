using System;
using System.Collections.Generic;
using RightBack.Core.Abstractions;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// PBS breaks never use regular commercials. Prefer station IDs, PBS-style promos, and underwriting.
    /// If the library has none of those, a neutral ident or bumper is used. An empty result means the
    /// program continues with no gap.
    /// </summary>
    public static class PbsFillerPlanner
    {
        public static IList<FillerClip> BuildBreak(IFillerIndex index, VirtualChannelDefinition channel, int breakIndex, double targetSeconds)
        {
            var clips = new List<FillerClip>();
            if (index == null)
            {
                return clips;
            }
            var pool = CollectPool(index, channel);
            if (pool.Count == 0)
            {
                return clips;
            }
            double target = targetSeconds > 0 ? targetSeconds : 90;
            int seed = VirtualChannelScheduler.StableHash((channel != null ? channel.Id : "pbs") + "#pbs#" + breakIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var random = new Random(seed);
            double filled = 0;
            int guard = 0;
            while (filled < target && guard++ < 16)
            {
                var pick = pool[random.Next(pool.Count)];
                if (pick == null || pick.DurationSeconds <= 0)
                {
                    continue;
                }
                clips.Add(pick);
                filled += pick.DurationSeconds;
            }
            return clips;
        }

        public static FillerClip PickSlot(IFillerIndex index, VirtualChannelDefinition channel, int slotKey, FillerKind kind)
        {
            if (index == null)
            {
                return null;
            }
            var pool = CollectPool(index, channel);
            if (pool.Count == 0)
            {
                var fallback = BumperSelector.SelectIdent(index, channel != null ? channel.StationAlias : "pbs", channel != null ? channel.DecadeValue : null, null, new Random(slotKey & 0x7fffffff));
                return fallback != null ? fallback.Clip : null;
            }
            var ids = pool.FindAll(c => c.Type == FillerClipType.StationId || c.Type == FillerClipType.Promo);
            var use = ids.Count > 0 ? ids : pool;
            var random = new Random(slotKey & 0x7fffffff);
            return use[random.Next(use.Count)];
        }

        internal static List<FillerClip> CollectPool(IFillerIndex index, VirtualChannelDefinition channel)
        {
            var pool = new List<FillerClip>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Add(pool, seen, index.Query(new FillerQuery { Type = FillerClipType.StationId, Channel = channel != null ? channel.StationAlias : "pbs" }), false);
            Add(pool, seen, index.Query(new FillerQuery { Type = FillerClipType.Promo, Channel = channel != null ? channel.StationAlias : "pbs" }), false);
            Add(pool, seen, index.Query(new FillerQuery { Type = FillerClipType.Commercial, Channel = channel != null ? channel.StationAlias : "pbs" }), true);
            if (pool.Count == 0)
            {
                Add(pool, seen, index.Query(new FillerQuery { Type = FillerClipType.StationId }), false);
                Add(pool, seen, index.Query(new FillerQuery { Type = FillerClipType.Promo }), false);
                Add(pool, seen, index.Query(new FillerQuery { Type = FillerClipType.Bump }), false);
            }
            return pool;
        }

        private static void Add(List<FillerClip> pool, HashSet<string> seen, IReadOnlyList<FillerClip> clips, bool underwritingOnly)
        {
            if (clips == null)
            {
                return;
            }
            foreach (var clip in clips)
            {
                if (clip == null || clip.DurationSeconds <= 0)
                {
                    continue;
                }
                if (clip.Type == FillerClipType.Commercial && !IsUnderwriting(clip))
                {
                    continue;
                }
                if (underwritingOnly && !IsUnderwriting(clip))
                {
                    continue;
                }
                var key = clip.ItemId ?? clip.FilePath ?? clip.Name ?? string.Empty;
                if (seen.Add(key))
                {
                    pool.Add(clip);
                }
            }
        }

        public static bool IsUnderwriting(FillerClip clip)
        {
            if (clip == null)
            {
                return false;
            }
            if (ContainsHint(clip.Name) || ContainsHint(clip.FilePath))
            {
                return true;
            }
            if (clip.Tags != null)
            {
                foreach (var tag in clip.Tags)
                {
                    if (ContainsHint(tag))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool ContainsHint(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            var n = text.ToLowerInvariant();
            return n.Contains("underwrit")
                || n.Contains("viewers like you")
                || n.Contains("brought to you")
                || n.Contains("funding for")
                || n.Contains("pbs promo")
                || n.Contains("station id");
        }
    }
}
