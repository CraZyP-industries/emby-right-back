using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.Abstractions;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>Which fallback step supplied a bumper, ident or sign-off clip (v1.3).</summary>
    public enum BumperTier
    {
        /// <summary>Nothing suitable exists. The caller skips the clip and playback goes on.</summary>
        None = 0,

        /// <summary>Same station and same decade.</summary>
        StationDecade = 1,

        /// <summary>Same station, any decade.</summary>
        StationAnyDecade = 2,

        /// <summary>Generic (no station) clip of the same decade.</summary>
        GenericDecade = 3,

        /// <summary>Generic (no station) clip, any decade.</summary>
        Generic = 4
    }

    public sealed class BumperSelection
    {
        public FillerClip Clip { get; set; }

        public BumperTier Tier { get; set; }

        public bool Found => Clip != null;
    }

    /// <summary>
    /// Classifies bumper / ident / sign-off clips and picks the best one for a station and decade (v1.3).
    ///
    /// Fallback chain: exact station + decade, then station (any decade), then generic clip of the decade, then any
    /// generic clip, then nothing. "Nothing" is a normal answer: callers skip the clip and playback continues.
    /// Station names are folded (nick = nickelodeon, cn = cartoon_network) and a call sign also finds its network's
    /// clips (wcbs finds cbs). Picks are random among equally good clips; pass a seeded Random for repeatable schedules.
    /// </summary>
    public static class BumperSelector
    {
        /// <summary>Longest ident or sign-off the scheduler will insert between programs.</summary>
        public const double MaxIdentSeconds = 45;

        /// <summary>
        /// The role of a clip: Commercial, BumperIn, BumperOut, Ident, SignOff, Promo, OffAir, a generic Bump, or Unknown.
        /// Pre-bumps are BumperOut, post-bumps are BumperIn, and a generic Bump is refined by its name (brb / wbrb / right_back = out,
        /// "back" / bumper_in = in) and stays Bump when the name does not say.
        /// </summary>
        public static FillerKind Classify(FillerClip clip)
        {
            if (clip == null)
            {
                return FillerKind.Unknown;
            }
            switch (clip.Type)
            {
                case FillerClipType.Commercial: return FillerKind.Commercial;
                case FillerClipType.PreBump: return FillerKind.BumperOut;
                case FillerClipType.PostBump: return FillerKind.BumperIn;
                case FillerClipType.StationId: return FillerKind.Ident;
                case FillerClipType.SignOff: return FillerKind.SignOff;
                case FillerClipType.Promo: return FillerKind.Promo;
                case FillerClipType.OffAir: return FillerKind.OffAir;
                case FillerClipType.Bump:
                    var refined = FillerPathParser.ClassifyName(clip.Name);
                    if (refined == FillerClipType.PreBump)
                    {
                        return FillerKind.BumperOut;
                    }
                    if (refined == FillerClipType.PostBump)
                    {
                        return FillerKind.BumperIn;
                    }
                    return FillerKind.Bump;
                default:
                    return FillerKind.Unknown;
            }
        }

        /// <summary>Picks a "we'll be right back" bumper (BumperOut). Generic bumps count when no BumperOut clip exists.</summary>
        public static BumperSelection SelectBumperOut(IFillerIndex index, string station, int? decade, string market, Random random, ISet<string> exclude = null, double maxSeconds = 0)
        {
            return Select(index, FillerKind.BumperOut, station, decade, market, random, exclude, maxSeconds);
        }

        /// <summary>Picks a "now back to our show" bumper (BumperIn). Generic bumps count when no BumperIn clip exists.</summary>
        public static BumperSelection SelectBumperIn(IFillerIndex index, string station, int? decade, string market, Random random, ISet<string> exclude = null, double maxSeconds = 0)
        {
            return Select(index, FillerKind.BumperIn, station, decade, market, random, exclude, maxSeconds);
        }

        /// <summary>Picks a short station ident (station id), at most <see cref="MaxIdentSeconds"/> long.</summary>
        public static BumperSelection SelectIdent(IFillerIndex index, string station, int? decade, string market, Random random, ISet<string> exclude = null)
        {
            return Select(index, FillerKind.Ident, station, decade, market, random, exclude, MaxIdentSeconds);
        }

        /// <summary>Picks a sign-off clip, at most <see cref="MaxIdentSeconds"/> long.</summary>
        public static BumperSelection SelectSignOff(IFillerIndex index, string station, int? decade, string market, Random random, ISet<string> exclude = null)
        {
            return Select(index, FillerKind.SignOff, station, decade, market, random, exclude, MaxIdentSeconds);
        }

        /// <summary>
        /// Core of the chain. role is BumperOut, BumperIn, Ident or SignOff. A null or empty index, or no clip of that role, returns
        /// a selection with Tier None and no clip. maxSeconds of 0 or less means no length limit.
        /// </summary>
        private static readonly BumperTier[] TierOrder =
        {
            BumperTier.StationDecade,
            BumperTier.StationAnyDecade,
            BumperTier.StationDecade,
            BumperTier.StationAnyDecade,
            BumperTier.GenericDecade,
            BumperTier.Generic
        };

        private sealed class CachedBumperTiers
        {
            public FillerClip[][] ExactTiers;
            public FillerClip[][] GenericTiers;
        }

        [ThreadStatic]
        private static InMemoryFillerIndex _cachedIndex;
        [ThreadStatic]
        private static string _cachedStamp;
        [ThreadStatic]
        private static Dictionary<string, CachedBumperTiers> _cachedTiers;
        [ThreadStatic]
        private static List<FillerClip> _pickBuf;

        /// <summary>
        /// Core of the chain. role is BumperOut, BumperIn, Ident or SignOff. A null or empty index, or no clip of that role, returns
        /// a selection with Tier None and no clip. maxSeconds of 0 or less means no length limit.
        /// </summary>
        public static BumperSelection Select(IFillerIndex index, FillerKind role, string station, int? decade, string market, Random random, ISet<string> exclude = null, double maxSeconds = 0)
        {
            var mem = index as InMemoryFillerIndex;
            if (mem != null)
            {
                return SelectFromMemory(mem, role, station, decade, market, random, exclude, maxSeconds, null);
            }
            return SelectUncached(index, role, station, decade, market, random, exclude, maxSeconds);
        }

        /// <summary>
        /// Fast path for non-seasonal bumper/ident picks with an optional cooldown tracker: avoids allocating a
        /// FilteredFillerIndex wrapper on every break while preserving the exact fresh-then-fallback tier order.
        /// </summary>
        internal static BumperSelection SelectWithCooldown(IFillerIndex index, FillerKind role, string station, int? decade, string market, Random random, ISet<string> exclude, double maxSeconds, IRecentClipTracker cooldown)
        {
            var mem = index as InMemoryFillerIndex;
            if (mem != null)
            {
                return SelectFromMemory(mem, role, station, decade, market, random, exclude, maxSeconds, cooldown);
            }
            return SeasonalFillerPicker.Pick(index, null, cooldown,
                idx => Select(idx, role, station, decade, market, random, exclude, maxSeconds));
        }

        private static BumperSelection SelectFromMemory(InMemoryFillerIndex mem, FillerKind role, string station, int? decade, string market, Random random, ISet<string> exclude, double maxSeconds, IRecentClipTracker cooldown)
        {
            random = random ?? new Random(0);
            var cached = GetCachedTiers(mem, role, station, decade, market, maxSeconds);
            if (cooldown != null)
            {
                var pick = PickFromTierSet(cached.ExactTiers, random, exclude, cooldown);
                if (pick.Tier != BumperTier.None)
                {
                    return pick;
                }
                pick = PickFromTierSet(cached.GenericTiers, random, exclude, cooldown);
                if (pick.Tier != BumperTier.None)
                {
                    return pick;
                }
            }
            var fallback = PickFromTierSet(cached.ExactTiers, random, exclude, null);
            if (fallback.Tier != BumperTier.None)
            {
                return fallback;
            }
            return PickFromTierSet(cached.GenericTiers, random, exclude, null);
        }

        private static CachedBumperTiers GetCachedTiers(InMemoryFillerIndex mem, FillerKind role, string station, int? decade, string market, double maxSeconds)
        {
            var stamp = mem.ContentStamp;
            if (!ReferenceEquals(_cachedIndex, mem) || !string.Equals(_cachedStamp, stamp, StringComparison.Ordinal) || _cachedTiers == null)
            {
                _cachedIndex = mem;
                _cachedStamp = stamp;
                _cachedTiers = new Dictionary<string, CachedBumperTiers>(StringComparer.Ordinal);
            }
            var wantedStation = ChannelAliasMatcher.Canonical(station);
            var wantedMarket = ChannelAliasMatcher.Normalize(market);
            var key = ((int)role).ToString(CultureInfo.InvariantCulture) + "|"
                + (wantedStation ?? string.Empty) + "|"
                + (decade.HasValue ? decade.Value.ToString(CultureInfo.InvariantCulture) : string.Empty) + "|"
                + (wantedMarket ?? string.Empty) + "|"
                + maxSeconds.ToString("R", CultureInfo.InvariantCulture);
            CachedBumperTiers cached;
            if (_cachedTiers.TryGetValue(key, out cached))
            {
                return cached;
            }

            var exact = new List<FillerClip>();
            var generic = new List<FillerClip>();
            bool genericBumpsCount = role == FillerKind.BumperOut || role == FillerKind.BumperIn;
            foreach (var c in RoleCandidates(mem, role))
            {
                if (c != null && c.Type == FillerClipType.Bump && !genericBumpsCount && role != FillerKind.Bump)
                {
                    continue;
                }
                if (c == null || c.DurationSeconds <= 0 || (maxSeconds > 0 && c.DurationSeconds > maxSeconds))
                {
                    continue;
                }
                if (wantedMarket != null && !string.IsNullOrEmpty(c.Market) && !string.Equals(c.Market, wantedMarket, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var kind = Classify(c);
                if (kind == role)
                {
                    exact.Add(c);
                }
                else if (kind == FillerKind.Bump && genericBumpsCount)
                {
                    generic.Add(c);
                }
            }

            cached = new CachedBumperTiers
            {
                ExactTiers = BuildTierArrays(exact, wantedStation, decade),
                GenericTiers = BuildTierArrays(generic, wantedStation, decade)
            };
            _cachedTiers[key] = cached;
            return cached;
        }

        private static FillerClip[][] BuildTierArrays(List<FillerClip> pool, string wantedStation, int? decade)
        {
            if (pool.Count == 0)
            {
                return null;
            }
            var stationClips = new List<FillerClip>();
            var sharedClips = new List<FillerClip>();
            var matches = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var c in pool)
            {
                if (string.IsNullOrEmpty(c.Channel))
                {
                    sharedClips.Add(c);
                }
                else if (wantedStation != null)
                {
                    bool match;
                    if (!matches.TryGetValue(c.Channel, out match))
                    {
                        match = StationMatches(c.Channel, wantedStation);
                        matches[c.Channel] = match;
                    }
                    if (match)
                    {
                        stationClips.Add(c);
                    }
                }
            }
            var exactStationClips = new List<FillerClip>();
            var affiliateStationClips = new List<FillerClip>();
            foreach (var c in stationClips)
            {
                if (wantedStation != null && StripMarket(ChannelAliasMatcher.Canonical(c.Channel)) == wantedStation)
                {
                    exactStationClips.Add(c);
                }
                else
                {
                    affiliateStationClips.Add(c);
                }
            }

            return new[]
            {
                SortTier(decade.HasValue ? exactStationClips.FindAll(c => c.Decade == decade) : null),
                SortTier(exactStationClips),
                SortTier(decade.HasValue ? affiliateStationClips.FindAll(c => c.Decade == decade) : null),
                SortTier(affiliateStationClips),
                SortTier(decade.HasValue ? sharedClips.FindAll(c => c.Decade == decade) : null),
                SortTier(sharedClips)
            };
        }

        private static FillerClip[] SortTier(List<FillerClip> list)
        {
            if (list == null || list.Count == 0)
            {
                return Array.Empty<FillerClip>();
            }
            var ordered = new List<FillerClip>(list);
            ordered.Sort((a, b) => string.CompareOrdinal(a.ItemId ?? a.FilePath ?? string.Empty, b.ItemId ?? b.FilePath ?? string.Empty));
            return ordered.ToArray();
        }

        private static BumperSelection PickFromTierSet(FillerClip[][] tierSet, Random random, ISet<string> exclude, IRecentClipTracker cooldown)
        {
            if (tierSet == null)
            {
                return new BumperSelection { Tier = BumperTier.None };
            }
            bool hasExclude = exclude != null && exclude.Count > 0;
            for (int t = 0; t < tierSet.Length; t++)
            {
                var tier = tierSet[t];
                if (tier.Length == 0)
                {
                    continue;
                }
                if (!hasExclude && cooldown == null)
                {
                    return new BumperSelection { Clip = tier[random.Next(tier.Length)], Tier = TierOrder[t] };
                }
                var buf = _pickBuf;
                if (buf == null)
                {
                    buf = new List<FillerClip>(tier.Length);
                    _pickBuf = buf;
                }
                else
                {
                    buf.Clear();
                }
                for (int i = 0; i < tier.Length; i++)
                {
                    var c = tier[i];
                    if (hasExclude && exclude.Contains(c.ItemId ?? string.Empty))
                    {
                        continue;
                    }
                    if (cooldown != null && cooldown.IsOnCooldown(c.ItemId))
                    {
                        continue;
                    }
                    buf.Add(c);
                }
                if (buf.Count > 0)
                {
                    return new BumperSelection { Clip = buf[random.Next(buf.Count)], Tier = TierOrder[t] };
                }
            }
            return new BumperSelection { Tier = BumperTier.None };
        }

        private static BumperSelection SelectUncached(IFillerIndex index, FillerKind role, string station, int? decade, string market, Random random, ISet<string> exclude = null, double maxSeconds = 0)
        {
            var none = new BumperSelection { Tier = BumperTier.None };
            if (index == null)
            {
                return none;
            }
            random = random ?? new Random(0);
            var wantedStation = ChannelAliasMatcher.Canonical(station);
            var wantedMarket = ChannelAliasMatcher.Normalize(market);

            var exact = new List<FillerClip>();
            var generic = new List<FillerClip>();
            bool genericBumpsCount = role == FillerKind.BumperOut || role == FillerKind.BumperIn;
            foreach (var c in RoleCandidates(index, role))
            {
                if (c != null && c.Type == FillerClipType.Bump && !genericBumpsCount && role != FillerKind.Bump)
                {
                    continue; // never matches, and classifying a generic bump by name is slow
                }
                if (c == null || c.DurationSeconds <= 0 || (maxSeconds > 0 && c.DurationSeconds > maxSeconds))
                {
                    continue;
                }
                if (exclude != null && exclude.Contains(c.ItemId ?? string.Empty))
                {
                    continue;
                }
                if (wantedMarket != null && !string.IsNullOrEmpty(c.Market) && !string.Equals(c.Market, wantedMarket, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var kind = Classify(c);
                if (kind == role)
                {
                    exact.Add(c);
                }
                else if (kind == FillerKind.Bump && genericBumpsCount)
                {
                    generic.Add(c);
                }
            }
            // A clip named for the right side of the break always beats a generic bump.
            var pool = exact.Count > 0 ? exact : generic;
            if (pool.Count == 0)
            {
                return none;
            }

            var stationClips = new List<FillerClip>();
            var sharedClips = new List<FillerClip>();
            var matches = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var c in pool)
            {
                if (string.IsNullOrEmpty(c.Channel))
                {
                    sharedClips.Add(c);
                }
                else if (wantedStation != null)
                {
                    bool match;
                    if (!matches.TryGetValue(c.Channel, out match))
                    {
                        match = StationMatches(c.Channel, wantedStation);
                        matches[c.Channel] = match;
                    }
                    if (match)
                    {
                        stationClips.Add(c);
                    }
                }
            }
            // Prefer the exact station over a network affiliate of it.
            stationClips = PreferExactStation(stationClips, wantedStation);

            var tiers = new[]
            {
                new KeyValuePair<BumperTier, List<FillerClip>>(BumperTier.StationDecade, decade.HasValue ? stationClips.FindAll(c => c.Decade == decade) : new List<FillerClip>()),
                new KeyValuePair<BumperTier, List<FillerClip>>(BumperTier.StationAnyDecade, stationClips),
                new KeyValuePair<BumperTier, List<FillerClip>>(BumperTier.GenericDecade, decade.HasValue ? sharedClips.FindAll(c => c.Decade == decade) : new List<FillerClip>()),
                new KeyValuePair<BumperTier, List<FillerClip>>(BumperTier.Generic, sharedClips)
            };
            foreach (var t in tiers)
            {
                if (t.Value.Count > 0)
                {
                    var ordered = new List<FillerClip>(t.Value);
                    ordered.Sort((a, b) => string.CompareOrdinal(a.ItemId ?? a.FilePath ?? string.Empty, b.ItemId ?? b.FilePath ?? string.Empty));
                    return new BumperSelection { Clip = ordered[random.Next(ordered.Count)], Tier = t.Key };
                }
            }
            return none;
        }

        /// <summary>
        /// Idents, sign-offs and bumpers only live in those clip types. Scanning the commercial library on every
        /// program was linear in filler-library size and dominated schedule builds.
        /// Query(Type=Bump) already returns PreBump, PostBump and generic Bump clips.
        /// </summary>
        private static IEnumerable<FillerClip> RoleCandidates(IFillerIndex index, FillerKind role)
        {
            if (role == FillerKind.Ident)
            {
                return index.Query(new FillerQuery { Type = FillerClipType.StationId });
            }
            if (role == FillerKind.SignOff)
            {
                return index.Query(new FillerQuery { Type = FillerClipType.SignOff });
            }
            if (role == FillerKind.BumperOut || role == FillerKind.BumperIn || role == FillerKind.Bump)
            {
                return index.Query(new FillerQuery { Type = FillerClipType.Bump });
            }
            return index.Query(new FillerQuery());
        }

        private static List<FillerClip> PreferExactStation(List<FillerClip> clips, string wantedStation)
        {
            if (clips.Count < 2 || wantedStation == null)
            {
                return clips;
            }
            var exact = clips.FindAll(c => StripMarket(ChannelAliasMatcher.Canonical(c.Channel)) == wantedStation);
            return exact.Count > 0 ? exact : clips;
        }

        private static string StripMarket(string channel)
        {
            if (channel == null)
            {
                return null;
            }
            int us = channel.IndexOf('_');
            if (us > 0 && us <= 4 && channel.Length > us + 1)
            {
                var rest = channel.Substring(us + 1);
                if (ChannelAliasMatcher.IsKnownStation(rest))
                {
                    return rest;
                }
            }
            return channel;
        }

        private static bool StationMatches(string clipChannel, string wantedStation)
        {
            var clip = ChannelAliasMatcher.Canonical(clipChannel);
            if (clip == null)
            {
                return false;
            }
            if (clip == wantedStation || StripMarket(clip) == wantedStation)
            {
                return true;
            }
            // a call sign also finds its network's clips: wcbs -> cbs
            var network = ChannelAliasMatcher.NetworkOf(wantedStation);
            if (network != null && (clip == network || StripMarket(clip) == network))
            {
                return true;
            }
            // network / call-sign affiliates and market-prefixed keys (ny_wnbc) through the shared alias matcher
            var keys = ChannelAliasMatcher.Resolve(wantedStation, new[] { clip });
            return keys.Count > 0;
        }
    }
}
