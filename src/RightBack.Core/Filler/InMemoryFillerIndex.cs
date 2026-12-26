using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using RightBack.Core.Abstractions;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// In-memory filler index. Readers see an immutable snapshot; ReplaceAll swaps the snapshot
    /// atomically, so readers never wait on a refresh.
    /// </summary>
    public sealed class InMemoryFillerIndex : IFillerIndex
    {
        private FillerClip[] _clips = new FillerClip[0];
        private FillerClip[] _ordinary = new FillerClip[0];
        private FillerClip[] _promos = new FillerClip[0];
        private readonly object _querySync = new object();
        private ConcurrentDictionary<string, FillerClip[]> _queryCache = new ConcurrentDictionary<string, FillerClip[]>(StringComparer.Ordinal);
        private static readonly List<FillerClip> EmptyClips = new List<FillerClip>(0);
        private Dictionary<string, List<FillerClip>> _promosByTitle = new Dictionary<string, List<FillerClip>>(StringComparer.Ordinal);
        private string _contentStamp = "0";

        public InMemoryFillerIndex()
        {
        }

        public Func<IFillerIndex, BreakRequest, BreakPlan> BreakBuilder { get; set; }

        public int Count => Volatile.Read(ref _clips).Length;

        /// <summary>Stable stamp of the current clip set. Unchanged when a refresh rebuilds the same library.</summary>
        public string ContentStamp => _contentStamp ?? "0";

        public IReadOnlyList<FillerClip> All => Volatile.Read(ref _clips);

        /// <summary>Show-specific promo clips from the current snapshot.</summary>
        public IReadOnlyList<FillerClip> PromoClips => Volatile.Read(ref _promos);

        public void ReplaceAll(IEnumerable<FillerClip> clips)
        {
            var list = new List<FillerClip>();
            var ordinary = new List<FillerClip>();
            var promos = new List<FillerClip>();
            var byTitle = new Dictionary<string, List<FillerClip>>(StringComparer.Ordinal);
            if (clips != null)
            {
                foreach (var c in clips)
                {
                    if (c != null)
                    {
                        list.Add(c);
                        if (ShowPromoCatalog.IsTagged(c))
                        {
                            promos.Add(c);
                            if (c.DurationSeconds > 0)
                            {
                                var title = ShowPromoCatalog.Normalize(c.PromotedTitle);
                                if (title.Length > 0)
                                {
                                    List<FillerClip> bucket;
                                    if (!byTitle.TryGetValue(title, out bucket))
                                    {
                                        bucket = new List<FillerClip>();
                                        byTitle[title] = bucket;
                                    }
                                    bucket.Add(c);
                                }
                            }
                        }
                        else
                        {
                            ordinary.Add(c);
                        }
                    }
                }
            }
            foreach (var bucket in byTitle.Values)
            {
                bucket.Sort((a, b) => string.CompareOrdinal(a.ItemId ?? string.Empty, b.ItemId ?? string.Empty));
            }
            var stamp = StampOf(list);
            lock (_querySync)
            {
                Interlocked.Exchange(ref _clips, list.ToArray());
                Interlocked.Exchange(ref _ordinary, ordinary.ToArray());
                Interlocked.Exchange(ref _promos, promos.ToArray());
                _queryCache = new ConcurrentDictionary<string, FillerClip[]>(StringComparer.Ordinal);
                Interlocked.Exchange(ref _promosByTitle, byTitle);
                _contentStamp = stamp;
            }
        }

        /// <summary>Promo clips whose normalized title matches the program, already sorted by item id.</summary>
        internal List<FillerClip> PromosFor(LiveTvContentItem program)
        {
            if (program == null)
            {
                return EmptyClips;
            }
            var map = Volatile.Read(ref _promosByTitle);
            if (map == null || map.Count == 0)
            {
                return EmptyClips;
            }
            List<FillerClip> matches = null;
            AddPromoMatches(ref matches, map, program.SeriesName);
            if (string.IsNullOrEmpty(program.SeriesName) || program.IsMovie)
            {
                AddPromoMatches(ref matches, map, program.Title);
            }
            if (matches == null || matches.Count == 0)
            {
                return EmptyClips;
            }
            if (matches.Count > 1)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var unique = new List<FillerClip>(matches.Count);
                foreach (var clip in matches)
                {
                    if (seen.Add(clip.ItemId ?? string.Empty))
                    {
                        unique.Add(clip);
                    }
                }
                unique.Sort((a, b) => string.CompareOrdinal(a.ItemId ?? string.Empty, b.ItemId ?? string.Empty));
                return unique;
            }
            return matches;
        }

        private static void AddPromoMatches(ref List<FillerClip> matches, Dictionary<string, List<FillerClip>> map, string title)
        {
            if (string.IsNullOrEmpty(title))
            {
                return;
            }
            var key = ShowPromoCatalog.Normalize(title);
            List<FillerClip> bucket;
            if (key.Length == 0 || map == null || !map.TryGetValue(key, out bucket) || bucket == null)
            {
                return;
            }
            if (matches == null)
            {
                matches = new List<FillerClip>(bucket.Count);
            }
            matches.AddRange(bucket);
        }

        public IReadOnlyList<FillerClip> FindClips(string channel, FillerKind? kind, int? decade)
        {
            var q = new FillerQuery { Channel = channel, Decade = decade };
            if (kind.HasValue)
            {
                q.Type = new FillerClip { Kind = kind.Value }.Type;
            }
            return Query(q);
        }

        public IReadOnlyList<FillerClip> Query(FillerQuery query)
        {
            query = query ?? new FillerQuery();
            var snapshot = Volatile.Read(ref _clips);
            var ordinary = Volatile.Read(ref _ordinary);
            var cache = _queryCache;
            if (string.IsNullOrWhiteSpace(query.Channel) && string.IsNullOrWhiteSpace(query.Market)
                && !query.Type.HasValue && !query.Decade.HasValue && !query.MaxDurationSeconds.HasValue)
            {
                // Promos stay out of ordinary breaks; the scheduler places them right before their program.
                return ordinary.Length == snapshot.Length ? (IReadOnlyList<FillerClip>)snapshot : ordinary;
            }
            var cacheKey = QueryKey(query);
            FillerClip[] cached;
            if (cache.TryGetValue(cacheKey, out cached))
            {
                return cached;
            }
            var result = new List<FillerClip>();
            var channel = Norm(query.Channel);
            var market = Norm(query.Market);
            var channelKeys = channel == null ? null : ResolveChannelKeys(snapshot, query.Channel, query.Market);

            foreach (var c in ordinary)
            {
                if (channel != null)
                {
                    bool same = string.Equals(c.Channel, channel, StringComparison.OrdinalIgnoreCase)
                        || ChannelIn(channelKeys, c.Channel);
                    bool shared = string.IsNullOrEmpty(c.Channel);
                    if (!same && (query.ChannelExact || !shared))
                    {
                        continue;
                    }
                }
                if (query.Type.HasValue && !TypeMatches(c.Type, query.Type.Value))
                {
                    continue;
                }
                if (query.Decade.HasValue && c.Decade != query.Decade)
                {
                    continue;
                }
                if (market != null && !string.Equals(c.Market, market, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (query.MaxDurationSeconds.HasValue && c.DurationSeconds > query.MaxDurationSeconds.Value)
                {
                    continue;
                }
                result.Add(c);
            }
            var array = result.ToArray();
            cache.TryAdd(cacheKey, array);
            FillerClip[] stored;
            return cache.TryGetValue(cacheKey, out stored) ? stored : array;
        }

        private static string StampOf(List<FillerClip> clips)
        {
            unchecked
            {
                int hash = 17;
                foreach (var c in clips)
                {
                    hash = hash * 31 + VirtualChannelScheduler.StableHash(c.ItemId);
                    hash = hash * 31 + (int)Math.Round(c.DurationSeconds * 1000);
                    hash = hash * 31 + (int)c.Type;
                }
                return clips.Count.ToString(CultureInfo.InvariantCulture) + ":" + hash.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static string QueryKey(FillerQuery query)
        {
            return (query.Channel ?? string.Empty) + "|" + (query.ChannelExact ? "1" : "0") + "|"
                + (query.Type.HasValue ? ((int)query.Type.Value).ToString(CultureInfo.InvariantCulture) : "") + "|"
                + (query.Decade.HasValue ? query.Decade.Value.ToString(CultureInfo.InvariantCulture) : "") + "|"
                + (query.Market ?? string.Empty) + "|"
                + (query.MaxDurationSeconds.HasValue ? query.MaxDurationSeconds.Value.ToString("0.###", CultureInfo.InvariantCulture) : "");
        }

        /// <summary>Indexed channel keys (lower case) that match a requested channel or network name.</summary>
        public List<string> ResolveChannelKeys(string requested, string market = null)
        {
            return ResolveChannelKeys(Volatile.Read(ref _clips), requested, market);
        }

        private static List<string> ResolveChannelKeys(FillerClip[] snapshot, string requested, string market)
        {
            var channels = new List<string>();
            foreach (var c in snapshot)
            {
                if (!string.IsNullOrEmpty(c.Channel))
                {
                    channels.Add(c.Channel);
                }
            }
            return ChannelAliasMatcher.Resolve(requested, channels, market);
        }

        private static bool ChannelIn(List<string> keys, string channel)
        {
            if (keys == null || keys.Count == 0 || string.IsNullOrEmpty(channel))
            {
                return false;
            }
            foreach (var k in keys)
            {
                if (string.Equals(k, channel.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Asking for Bump also returns PreBump and PostBump clips.</summary>
        internal static bool TypeMatches(FillerClipType actual, FillerClipType wanted)
        {
            if (actual == wanted)
            {
                return true;
            }
            return wanted == FillerClipType.Bump && (actual == FillerClipType.PreBump || actual == FillerClipType.PostBump);
        }

        public FillerSummary GetSummary()
        {
            var s = new FillerSummary();
            foreach (var c in Volatile.Read(ref _clips))
            {
                s.Total++;
                Bump(s.ByChannel, string.IsNullOrEmpty(c.Channel) ? "shared" : c.Channel);
                Bump(s.ByType, TypeName(c.Type));
                Bump(s.ByDecade, c.Decade.HasValue ? c.Decade.Value.ToString(CultureInfo.InvariantCulture) + "s" : "unknown");
            }
            return s;
        }

        public static string TypeName(FillerClipType t)
        {
            switch (t)
            {
                case FillerClipType.Commercial: return "commercial";
                case FillerClipType.Bump: return "bump";
                case FillerClipType.PreBump: return "prebump";
                case FillerClipType.PostBump: return "postbump";
                case FillerClipType.SignOff: return "signoff";
                case FillerClipType.OffAir: return "offair";
                case FillerClipType.StationId: return "stationid";
                case FillerClipType.Promo: return "promo";
                default: return "unknown";
            }
        }

        public static FillerClipType? ParseType(string type)
        {
            if (string.IsNullOrWhiteSpace(type))
            {
                return null;
            }
            switch (type.Trim().ToLowerInvariant().Replace("_", "").Replace("-", ""))
            {
                case "commercial":
                case "commercials": return FillerClipType.Commercial;
                case "bump":
                case "bumps": return FillerClipType.Bump;
                case "prebump":
                case "pre": return FillerClipType.PreBump;
                case "postbump":
                case "post": return FillerClipType.PostBump;
                case "signoff": return FillerClipType.SignOff;
                case "offair": return FillerClipType.OffAir;
                case "stationid": return FillerClipType.StationId;
                case "promo":
                case "promos": return FillerClipType.Promo;
                default: return FillerClipType.Unknown;
            }
        }

        public BreakPlan BuildBreak(BreakRequest request)
        {
            var builder = BreakBuilder;
            if (builder != null)
            {
                return builder(this, request);
            }
            return new BreakPlanner(this).Build(request);
        }

        private static void Bump(Dictionary<string, int> d, string key)
        {
            int n;
            d.TryGetValue(key, out n);
            d[key] = n + 1;
        }

        private static string Norm(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();
    }
}
