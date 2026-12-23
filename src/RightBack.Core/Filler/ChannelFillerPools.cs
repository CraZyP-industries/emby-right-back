using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using RightBack.Core.Abstractions;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// Gives each channel the filler index it should pick from. A channel without filler pools gets the normal index itself, so nothing
    /// changes for it. For the others, each kind of filler (commercials, bumpers, idents) that has a pool is swapped for the pool's clips.
    /// An empty pool leaves the normal clips of that kind in place.
    ///
    /// A clip the library already knows as one kind only counts for that kind, so one collection can feed all three pools. A clip of
    /// unknown kind counts as whatever it was chosen for, and a promo can be a commercial. Pool clips lose their station, because the
    /// channel chose them itself. They keep their decade.
    /// </summary>
    public sealed class ChannelFillerPools
    {
        /// <summary>Clips outside the Filler library may be whole shows that share a tag, so longer ones are never used as filler.</summary>
        public const double MaxOutsideClipSeconds = VirtualChannelDefinition.MaxBreakSeconds;

        private readonly IFillerIndex _normal;
        private readonly List<FillerClip> _candidates = new List<FillerClip>();
        private readonly ConcurrentDictionary<ChannelFillerPoolSettings, IFillerIndex> _views = new ConcurrentDictionary<ChannelFillerPoolSettings, IFillerIndex>();
        private readonly ConcurrentDictionary<ChannelFillerPoolSettings, IFillerIndex> _viewsWithNormalCommercials = new ConcurrentDictionary<ChannelFillerPoolSettings, IFillerIndex>();

        /// <param name="normal">The Filler library.</param>
        /// <param name="outsideClips">Tagged or collected clips from other libraries. Only pools can use them.</param>
        public ChannelFillerPools(IFillerIndex normal, IEnumerable<FillerClip> outsideClips = null)
        {
            _normal = normal;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in normal?.Query(new FillerQuery()) ?? new List<FillerClip>())
            {
                _candidates.Add(c);
                ids.Add(c.ItemId ?? string.Empty);
            }
            foreach (var c in outsideClips ?? new List<FillerClip>())
            {
                if (c != null && c.DurationSeconds <= MaxOutsideClipSeconds && ids.Add(c.ItemId ?? string.Empty))
                {
                    _candidates.Add(c);
                }
            }
        }

        /// <summary>The index this channel picks commercials, bumpers and idents from.</summary>
        public IFillerIndex For(VirtualChannelDefinition channel)
        {
            return HasPools(channel) ? _views.GetOrAdd(channel.FillerPools, p => Build(p, true)) : _normal;
        }

        /// <summary>Like <see cref="For"/>, but with the normal commercials. For a break that no commercial of the pool fits in.</summary>
        public IFillerIndex WithNormalCommercials(VirtualChannelDefinition channel)
        {
            return HasPools(channel) ? _viewsWithNormalCommercials.GetOrAdd(channel.FillerPools, p => Build(p, false)) : _normal;
        }

        /// <summary>The channel's pools that hold no usable clip ("commercials", "bumpers", "idents"). They play the normal filler instead.</summary>
        public List<string> EmptyPools(VirtualChannelDefinition channel)
        {
            var empty = new List<string>();
            if (HasPools(channel))
            {
                var p = channel.FillerPools;
                AddIfEmpty(empty, "commercials", p.Commercials, FillerKind.Commercial);
                AddIfEmpty(empty, "bumpers", p.Bumpers, FillerKind.Bump);
                AddIfEmpty(empty, "idents", p.Idents, FillerKind.Ident);
            }
            return empty;
        }

        private void AddIfEmpty(List<string> empty, string name, FillerPoolSource source, FillerKind kind)
        {
            if (ChannelFillerPoolSettings.IsPoolSet(source) && Pool(source, kind).Count == 0)
            {
                empty.Add(name);
            }
        }

        private static bool HasPools(VirtualChannelDefinition channel)
        {
            return channel?.FillerPools != null && channel.FillerPools.IsSet;
        }

        private IFillerIndex Build(ChannelFillerPoolSettings pools, bool useCommercialPool)
        {
            var clips = new List<FillerClip>(_normal?.Query(new FillerQuery()) ?? new List<FillerClip>());
            if (useCommercialPool)
            {
                Swap(clips, Pool(pools.Commercials, FillerKind.Commercial), c => c.Type == FillerClipType.Commercial);
            }
            Swap(clips, Pool(pools.Idents, FillerKind.Ident), c => c.Type == FillerClipType.StationId);

            // A pool with bumpers for only one side of the break leaves the other side to the normal bumpers.
            var bumpers = Pool(pools.Bumpers, FillerKind.Bump);
            bool generic = bumpers.Exists(c => c.Role == FillerKind.Bump);
            bool hasOut = generic || bumpers.Exists(c => c.Role == FillerKind.BumperOut);
            bool hasIn = generic || bumpers.Exists(c => c.Role == FillerKind.BumperIn);
            Swap(clips, bumpers, c => (c.Role == FillerKind.BumperOut && hasOut) || (c.Role == FillerKind.BumperIn && hasIn) || (c.Role == FillerKind.Bump && hasOut && hasIn));

            var view = new InMemoryFillerIndex();
            view.ReplaceAll(clips);
            return view;
        }

        private static void Swap(List<FillerClip> clips, List<FillerClip> pool, Predicate<FillerClip> replaced)
        {
            if (pool.Count > 0)
            {
                clips.RemoveAll(replaced);
                clips.AddRange(pool);
            }
        }

        private List<FillerClip> Pool(FillerPoolSource source, FillerKind kind)
        {
            var pool = new List<FillerClip>();
            if (!ChannelFillerPoolSettings.IsPoolSet(source))
            {
                return pool;
            }
            foreach (var c in _candidates)
            {
                if (c.DurationSeconds <= 0 || (kind == FillerKind.Ident && c.DurationSeconds > BumperSelector.MaxIdentSeconds)
                    || !(AnyShared(source.Tags, c.Tags) || AnyShared(source.Collections, c.Collections)))
                {
                    continue;
                }
                var type = TypeInPool(c.Type, kind);
                if (type.HasValue)
                {
                    pool.Add(new FillerClip
                    {
                        ItemId = c.ItemId,
                        Name = c.Name,
                        FilePath = c.FilePath,
                        Type = type.Value,
                        DurationSeconds = c.DurationSeconds,
                        Decade = c.Decade,
                        Weight = c.Weight,
                        Tags = c.Tags,
                        Collections = c.Collections,
                        PromotedTitle = c.PromotedTitle
                    });
                }
            }
            return pool;
        }

        /// <summary>The type a clip plays as in a pool of this kind, or null when it does not belong there.</summary>
        private static FillerClipType? TypeInPool(FillerClipType type, FillerKind kind)
        {
            switch (kind)
            {
                case FillerKind.Commercial:
                    return type == FillerClipType.Commercial || type == FillerClipType.Promo || type == FillerClipType.Unknown ? FillerClipType.Commercial : (FillerClipType?)null;
                case FillerKind.Ident:
                    return type == FillerClipType.StationId || type == FillerClipType.Unknown ? FillerClipType.StationId : (FillerClipType?)null;
                default:
                    if (type == FillerClipType.Unknown)
                    {
                        return FillerClipType.Bump;
                    }
                    return InMemoryFillerIndex.TypeMatches(type, FillerClipType.Bump) ? type : (FillerClipType?)null;
            }
        }

        private static bool AnyShared(List<string> wanted, List<string> actual)
        {
            if (wanted == null || actual == null)
            {
                return false;
            }
            foreach (var w in wanted)
            {
                if (!string.IsNullOrWhiteSpace(w) && actual.Exists(a => a != null && string.Equals(a.Trim(), w.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
