using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.Abstractions;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// Builds one filled commercial break: optional pre-bump, commercials, optional post-bump.
    /// Pools fall back from channel+decade to channel, then shared+decade, then shared.
    /// </summary>
    public sealed class BreakPlanner
    {
        private sealed class ResolvedPool
        {
            public FillerClip[] Clips;
            public double[] Weights;
            public bool UniformWeights;
            public string FirstTier;
            public bool IgnoredMarket;
            public bool FellBackFromFirstTier;
        }

        private readonly IFillerIndex _index;
        private readonly Random _random;
        private readonly int _defaultSeconds;
        private readonly IRecentClipTracker _cooldown;
        private HashSet<string> _coolingNow;

        [ThreadStatic]
        private static FillerClip[] _fitBuf;
        [ThreadStatic]
        private static double[] _fitWeightBuf;
        [ThreadStatic]
        private static FillerClip[] _seasonBuf;
        [ThreadStatic]
        private static double[] _seasonWeightBuf;
        [ThreadStatic]
        private static HashSet<string> _usedBuf;
        [ThreadStatic]
        private static HashSet<string> _reservedBuf;
        [ThreadStatic]
        private static HashSet<string> _coolingNowBuf;
        [ThreadStatic]
        private static List<FillerClip> _coolingOverBuf;

        [ThreadStatic]
        private static IFillerIndex _cachedIndex;
        [ThreadStatic]
        private static int _cachedCount;
        [ThreadStatic]
        private static string _cachedStamp;
        [ThreadStatic]
        private static Dictionary<string, List<FillerClip>> _cachedCommercials;
        [ThreadStatic]
        private static Dictionary<string, ResolvedPool> _cachedPools;

        /// <param name="cooldown">Optional 1-hour (configurable) commercial repeat cooldown shared across calls.</param>
        /// <summary>v1.5: optional anti-repeat tracker for bumpers (the commercial cooldown is the constructor's tracker).</summary>
        public IRecentClipTracker BumperCooldown { get; set; }

        public BreakPlanner(IFillerIndex index, Random random = null, int defaultSeconds = 180, IRecentClipTracker cooldown = null)
        {
            _cooldown = cooldown;
            _index = index ?? throw new ArgumentNullException(nameof(index));
            _random = random ?? new Random();
            _defaultSeconds = defaultSeconds > 0 ? defaultSeconds : 180;
        }

        public BreakPlan Build(BreakRequest request)
        {
            request = request ?? new BreakRequest();
            double target = request.Seconds > 0 ? request.Seconds : _defaultSeconds;
            double overshoot = Math.Max(0, request.AllowOvershootSeconds);
            int maxClips = request.MaxClips > 0 ? request.MaxClips : 12;
            var channel = Norm(request.Channel);
            var market = Norm(request.Market);

            var plan = new BreakPlan { RequestedSeconds = target };
            var used = RentSet(ref _usedBuf);
            var resolved = GetResolvedPool(channel, request.Decade, market, request.EraWeight);
            var pool = resolved.Clips;
            var weights = resolved.Weights;

            if (resolved.IgnoredMarket)
            {
                plan.Notes.Add("No clips for market '" + market + "'; ignoring market.");
            }
            plan.FallbackUsed = resolved.FirstTier ?? "none";
            _coolingNow = SnapshotCooldown(pool);
            if (resolved.FellBackFromFirstTier)
            {
                plan.Notes.Add("Requested pool was empty or thin; fell back to " + resolved.FirstTier + ".");
            }

            // Bumps
            FillerClip pre = null;
            FillerClip post = null;
            bool hasSeasonKeywords = request.PreferKeywords != null && request.PreferKeywords.Count > 0;
            if (request.IncludeBumps)
            {
                BumperSelection outPick;
                BumperSelection inPick;
                if (!hasSeasonKeywords)
                {
                    outPick = BumperSelector.SelectWithCooldown(_index, FillerKind.BumperOut, channel, request.Decade, market, _random, used, 0, BumperCooldown);
                    pre = outPick.Clip;
                    if (pre != null)
                    {
                        used.Add(pre.ItemId ?? string.Empty);
                    }
                    inPick = BumperSelector.SelectWithCooldown(_index, FillerKind.BumperIn, channel, request.Decade, market, _random, used, 0, BumperCooldown);
                    post = inPick.Clip;
                }
                else
                {
                    outPick = SeasonalFillerPicker.Pick(_index, request.PreferKeywords, BumperCooldown,
                        idx => BumperSelector.SelectBumperOut(idx, channel, request.Decade, market, _random, used));
                    pre = outPick.Clip;
                    if (pre != null)
                    {
                        used.Add(pre.ItemId ?? string.Empty);
                    }
                    inPick = SeasonalFillerPicker.Pick(_index, request.PreferKeywords, BumperCooldown,
                        idx => BumperSelector.SelectBumperIn(idx, channel, request.Decade, market, _random, used));
                    post = inPick.Clip;
                }
                plan.BumperOutTier = outPick.Tier;
                plan.BumperInTier = inPick.Tier;
                double bumpSeconds = (pre?.DurationSeconds ?? 0) + (post?.DurationSeconds ?? 0);
                if (bumpSeconds > target + overshoot)
                {
                    plan.Notes.Add("Bumps skipped: longer than the break.");
                    if (pre != null) used.Remove(pre.ItemId ?? string.Empty);
                    pre = null;
                    post = null;
                    plan.BumperOutTier = BumperTier.None;
                    plan.BumperInTier = BumperTier.None;
                }
                else if (pre == null && post == null)
                {
                    plan.Notes.Add("No bumps found.");
                }
            }

            double bumpTotal = (pre?.DurationSeconds ?? 0) + (post?.DurationSeconds ?? 0);
            int cooldownFallbacks = 0;
            var reserved = RentSet(ref _reservedBuf);
            var middle = new List<FillerClip>();
            double middleTotal = 0;
            double budget = target - bumpTotal;
            int clipSlots = maxClips - (pre != null ? 1 : 0) - (post != null ? 1 : 0);
            var coolingOver = _coolingOverBuf ?? (_coolingOverBuf = new List<FillerClip>());
            coolingOver.Clear();
            if (hasSeasonKeywords && !PoolMatchesSeasonCached(pool, request.PreferKeywords))
            {
                request.PreferKeywords = null;
                hasSeasonKeywords = false;
            }

            while (middle.Count < clipSlots)
            {
                double remaining = budget - middleTotal;
                if (remaining <= 0.5)
                {
                    break;
                }
                int unusedFreshFits;
                int coolingFits;
                FillerClip pick = PickFreshFit(pool, weights, resolved.UniformWeights, used, remaining, hasSeasonKeywords ? request.PreferKeywords : null, out unusedFreshFits, out coolingFits);
                if (pick == null)
                {
                    if (coolingFits > 0 && !HasFreshUnused(pool, used))
                    {
                        // Only fall back to cooldown clips when no fresh clip is left at all.
                        pick = LeastRecentlyUsedFit(pool, used, remaining);
                        cooldownFallbacks++;
                    }
                    else if (coolingFits > 0 && !AnyFreshFitsLater(pool, used, remaining))
                    {
                        pick = LeastRecentlyUsedFit(pool, used, remaining);
                        cooldownFallbacks++;
                    }
                    else
                    {
                        // Final spot: allow a small overshoot to get close to the target.
                        double gapNow = Math.Abs(target - (bumpTotal + middleTotal));
                        FillerClip best = null;
                        coolingOver.Clear();
                        bool checkUsed = used.Count > 0;
                        for (int i = 0; i < pool.Length; i++)
                        {
                            var c = pool[i];
                            if (c.DurationSeconds <= 0)
                            {
                                continue;
                            }
                            if (checkUsed && used.Contains(c.ItemId ?? string.Empty))
                            {
                                continue;
                            }
                            if (c.DurationSeconds <= remaining + overshoot && c.DurationSeconds - remaining < gapNow)
                            {
                                if (OnCooldown(c))
                                {
                                    coolingOver.Add(c);
                                    continue;
                                }
                                if (best == null || c.DurationSeconds < best.DurationSeconds)
                                {
                                    best = c;
                                }
                            }
                        }
                        pick = best;
                        if (pick == null && coolingOver.Count > 0)
                        {
                            pick = LeastRecentlyUsed(coolingOver);
                            cooldownFallbacks++;
                        }
                    }
                }
                if (pick == null)
                {
                    break;
                }
                var pickId = pick.ItemId ?? string.Empty;
                if (_cooldown != null && pick.Type == FillerClipType.Commercial && !reserved.Contains(pickId))
                {
                    // Check cooldown and mark served in one locked step, so two breaks built at the
                    // same time can't both treat the same fresh commercial as available.
                    bool fresh = _cooldown.TryReserve(pick.ItemId);
                    reserved.Add(pickId);
                    if (!fresh && !OnCooldown(pick))
                    {
                        // Another request took it between our check and our pick.
                        // Skip it for this break and pick again.
                        used.Add(pickId);
                        continue;
                    }
                }
                middle.Add(pick);
                used.Add(pickId);
                middleTotal += pick.DurationSeconds;
            }

            if (pre != null)
            {
                plan.Clips.Add(pre);
            }
            plan.Clips.AddRange(middle);
            if (post != null)
            {
                plan.Clips.Add(post);
            }
            if (BumperCooldown != null)
            {
                var bumpIds = new List<string>(2);
                if (pre != null) bumpIds.Add(pre.ItemId);
                if (post != null) bumpIds.Add(post.ItemId);
                BumperCooldown.MarkServed(bumpIds);
            }
            plan.TotalSeconds = Math.Round(bumpTotal + middleTotal, 3);
            if (cooldownFallbacks > 0)
            {
                plan.Notes.Add("Cooldown: " + cooldownFallbacks + " commercial(s) were reused from the cooldown window because not enough fresh clips fit; least recently used first.");
            }
            if (_cooldown != null && middle.Count > 0)
            {
                List<string> served = null;
                foreach (var c in middle)
                {
                    if (c.Type == FillerClipType.Commercial && !reserved.Contains(c.ItemId ?? string.Empty))
                    {
                        if (served == null) served = new List<string>(middle.Count);
                        served.Add(c.ItemId);
                    }
                }
                if (served != null && served.Count > 0)
                {
                    _cooldown.MarkServed(served);
                }
            }
            if (pool.Length == 0)
            {
                plan.Notes.Add("No commercial clips available.");
            }
            return plan;
        }

        private static HashSet<string> RentSet(ref HashSet<string> slot)
        {
            if (slot == null)
            {
                slot = new HashSet<string>(StringComparer.Ordinal);
            }
            else
            {
                slot.Clear();
            }
            return slot;
        }

        private static string IndexStamp(IFillerIndex index)
        {
            var mem = index as InMemoryFillerIndex;
            return mem != null ? mem.ContentStamp : null;
        }

        private void EnsureThreadCache()
        {
            var stamp = IndexStamp(_index);
            if (!ReferenceEquals(_cachedIndex, _index) || _cachedCount != _index.Count || !string.Equals(_cachedStamp, stamp, StringComparison.Ordinal) || _cachedCommercials == null || _cachedPools == null)
            {
                _cachedIndex = _index;
                _cachedCount = _index.Count;
                _cachedStamp = stamp;
                _cachedCommercials = new Dictionary<string, List<FillerClip>>(StringComparer.Ordinal);
                _cachedPools = new Dictionary<string, ResolvedPool>(StringComparer.Ordinal);
            }
        }

        private ResolvedPool GetResolvedPool(string channel, int? decade, string market, double eraWeight)
        {
            EnsureThreadCache();
            var poolKey = (channel ?? string.Empty) + "|"
                + (decade.HasValue ? decade.Value.ToString(CultureInfo.InvariantCulture) : string.Empty) + "|"
                + (market ?? string.Empty) + "|"
                + eraWeight.ToString("R", CultureInfo.InvariantCulture);
            ResolvedPool cached;
            if (_cachedPools.TryGetValue(poolKey, out cached))
            {
                return cached;
            }

            // Commercial pools in fallback order.
            var tiers = new List<KeyValuePair<string, List<FillerClip>>>(4);
            if (channel != null)
            {
                if (decade.HasValue)
                {
                    tiers.Add(Tier("channel+decade" + (market != null ? "+market" : string.Empty), Commercials(channel, true, decade, market)));
                }
                tiers.Add(Tier("channel (any decade)", Commercials(channel, true, null, market)));
            }
            if (decade.HasValue)
            {
                tiers.Add(Tier("shared+decade", Commercials(null, false, decade, market)));
            }
            tiers.Add(Tier("shared (any decade)", Commercials(null, false, null, market)));

            // Market fallback: if a market was requested and nothing matched, retry without market.
            bool any = false;
            foreach (var t in tiers)
            {
                if (t.Value.Count > 0) { any = true; break; }
            }
            bool ignoredMarket = false;
            if (!any && market != null)
            {
                ignoredMarket = true;
                tiers.Clear();
                if (channel != null)
                {
                    if (decade.HasValue)
                    {
                        tiers.Add(Tier("channel+decade", Commercials(channel, true, decade, null)));
                    }
                    tiers.Add(Tier("channel (any decade)", Commercials(channel, true, null, null)));
                }
                if (decade.HasValue)
                {
                    tiers.Add(Tier("shared+decade", Commercials(null, false, decade, null)));
                }
                tiers.Add(Tier("shared (any decade)", Commercials(null, false, null, null)));
            }

            // Combined commercial pool: earlier tiers first, no duplicates.
            var pool = new List<FillerClip>();
            var poolIds = new HashSet<string>(StringComparer.Ordinal);
            string firstTier = null;
            foreach (var t in tiers)
            {
                int added = 0;
                foreach (var c in t.Value)
                {
                    if (c.DurationSeconds <= 0)
                    {
                        continue;
                    }
                    var id = c.ItemId ?? string.Empty;
                    if (poolIds.Add(id))
                    {
                        pool.Add(c);
                        added++;
                    }
                }
                if (added > 0 && firstTier == null)
                {
                    firstTier = t.Key;
                }
            }

            var clips = pool.ToArray();
            var weights = new double[clips.Length];
            bool uniform = true;
            double firstWeight = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                double w = WeightOf(clips[i], decade, eraWeight);
                weights[i] = w;
                if (i == 0)
                {
                    firstWeight = w;
                }
                else if (Math.Abs(w - firstWeight) > 1e-9)
                {
                    uniform = false;
                }
            }

            cached = new ResolvedPool
            {
                Clips = clips,
                Weights = weights,
                UniformWeights = uniform,
                FirstTier = firstTier,
                IgnoredMarket = ignoredMarket,
                FellBackFromFirstTier = firstTier != null && tiers.Count > 0 && firstTier != tiers[0].Key
            };
            _cachedPools[poolKey] = cached;
            return cached;
        }

        private static KeyValuePair<string, List<FillerClip>> Tier(string name, List<FillerClip> clips)
        {
            return new KeyValuePair<string, List<FillerClip>>(name, clips);
        }

        private List<FillerClip> Commercials(string channel, bool channelExact, int? decade, string market)
        {
            EnsureThreadCache();
            var cacheKey = (channel ?? string.Empty) + "|" + (channelExact ? "1" : "0") + "|"
                + (decade.HasValue ? decade.Value.ToString(CultureInfo.InvariantCulture) : "") + "|" + (market ?? string.Empty);
            List<FillerClip> cached;
            if (_cachedCommercials.TryGetValue(cacheKey, out cached))
            {
                return cached;
            }
            var q = new FillerQuery { Type = FillerClipType.Commercial, Decade = decade, Market = market };
            if (channel != null)
            {
                q.Channel = channel;
                q.ChannelExact = channelExact;
            }
            var list = new List<FillerClip>();
            foreach (var c in _index.Query(q))
            {
                if (channel == null && !string.IsNullOrEmpty(c.Channel))
                {
                    continue; // shared pool only
                }
                list.Add(c);
            }
            _cachedCommercials[cacheKey] = list;
            return list;
        }

        private HashSet<string> SnapshotCooldown(FillerClip[] pool)
        {
            var cooling = RentSet(ref _coolingNowBuf);
            if (_cooldown == null || pool == null || pool.Length == 0)
            {
                return cooling;
            }
            var schedTracker = _cooldown as ScheduleCooldownTracker;
            if (schedTracker != null && schedTracker.TryCopyCoolingIds(cooling))
            {
                return cooling;
            }
            for (int i = 0; i < pool.Length; i++)
            {
                var c = pool[i];
                if (c != null && c.Type == FillerClipType.Commercial && _cooldown.IsOnCooldown(c.ItemId))
                {
                    cooling.Add(c.ItemId ?? string.Empty);
                }
            }
            return cooling;
        }

        /// <summary>
        /// Picks a fresh clip that fits, using the same pool order, seasonal preference, weights and random draws as
        /// building the fit list and calling PickWeighted. One pass fills a reusable buffer instead of growing lists.
        /// </summary>
        private FillerClip PickFreshFit(FillerClip[] pool, double[] weights, bool poolUniform, HashSet<string> used, double remaining, IList<string> preferKeywords, out int freshFits, out int coolingFits)
        {
            freshFits = 0;
            coolingFits = 0;
            int seasonalFits = 0;
            bool seasonal = preferKeywords != null && preferKeywords.Count > 0;
            if (_fitBuf == null || _fitBuf.Length < pool.Length)
            {
                int cap = Math.Max(16, pool.Length);
                _fitBuf = new FillerClip[cap];
                _fitWeightBuf = new double[cap];
                _seasonBuf = new FillerClip[cap];
                _seasonWeightBuf = new double[cap];
            }
            bool checkUsed = used.Count > 0;
            bool checkCooling = _coolingNow != null && _coolingNow.Count > 0;
            for (int i = 0; i < pool.Length; i++)
            {
                var c = pool[i];
                if (c.DurationSeconds <= 0 || c.DurationSeconds > remaining)
                {
                    continue;
                }
                if (checkUsed && used.Contains(c.ItemId ?? string.Empty))
                {
                    continue;
                }
                if (checkCooling && c.Type == FillerClipType.Commercial && _coolingNow.Contains(c.ItemId ?? string.Empty))
                {
                    coolingFits++;
                    continue;
                }
                _fitBuf[freshFits] = c;
                if (!poolUniform)
                {
                    _fitWeightBuf[freshFits] = weights[i];
                }
                freshFits++;
                if (seasonal && SeasonalOverrideMatcher.ClipMatches(preferKeywords, c.Name, c.FilePath))
                {
                    _seasonBuf[seasonalFits] = c;
                    if (!poolUniform)
                    {
                        _seasonWeightBuf[seasonalFits] = weights[i];
                    }
                    seasonalFits++;
                }
            }
            if (freshFits == 0)
            {
                return null;
            }
            var chosenPool = seasonalFits > 0 ? _seasonBuf : _fitBuf;
            int poolCount = seasonalFits > 0 ? seasonalFits : freshFits;
            if (poolUniform)
            {
                return chosenPool[_random.Next(poolCount)];
            }
            var chosenWeights = seasonalFits > 0 ? _seasonWeightBuf : _fitWeightBuf;
            bool uniform = true;
            double total = 0;
            double firstWeight = chosenWeights[0];
            for (int i = 0; i < poolCount; i++)
            {
                double w = chosenWeights[i];
                total += w;
                if (Math.Abs(w - firstWeight) > 1e-9)
                {
                    uniform = false;
                }
            }
            if (uniform)
            {
                return chosenPool[_random.Next(poolCount)];
            }
            double roll = _random.NextDouble() * total;
            for (int i = 0; i < poolCount; i++)
            {
                roll -= chosenWeights[i];
                if (roll < 0)
                {
                    return chosenPool[i];
                }
            }
            return chosenPool[poolCount - 1];
        }

        private static double WeightOf(FillerClip clip, int? decade, double eraWeight)
        {
            double w = clip.Weight > 0 ? clip.Weight : 1.0;
            if (eraWeight > 1.0 && decade.HasValue && clip.Decade == decade)
            {
                w *= eraWeight;
            }
            return w;
        }

        private FillerClip LeastRecentlyUsedFit(FillerClip[] pool, HashSet<string> used, double remaining)
        {
            FillerClip best = null;
            DateTimeOffset bestTime = DateTimeOffset.MaxValue;
            bool checkUsed = used.Count > 0;
            for (int i = 0; i < pool.Length; i++)
            {
                var c = pool[i];
                if (c.DurationSeconds <= 0 || c.DurationSeconds > remaining)
                {
                    continue;
                }
                if (checkUsed && used.Contains(c.ItemId ?? string.Empty))
                {
                    continue;
                }
                if (!OnCooldown(c))
                {
                    continue;
                }
                var t = _cooldown?.LastServed(c.ItemId) ?? DateTimeOffset.MinValue;
                if (best == null || t < bestTime)
                {
                    best = c;
                    bestTime = t;
                }
            }
            return best;
        }

        private bool OnCooldown(FillerClip c)
        {
            return _coolingNow != null && _coolingNow.Count > 0 && c.Type == FillerClipType.Commercial && _coolingNow.Contains(c.ItemId ?? string.Empty);
        }

        private bool HasFreshUnused(FillerClip[] pool, HashSet<string> used)
        {
            for (int i = 0; i < pool.Length; i++)
            {
                var c = pool[i];
                if (!used.Contains(c.ItemId ?? string.Empty) && !OnCooldown(c))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>True if some fresh unused clip exists (it may be too long for this slot, but could fit... only used to decide fallback).</summary>
        private bool AnyFreshFitsLater(FillerClip[] pool, HashSet<string> used, double remaining)
        {
            // A fresh clip that is longer than the remaining time can't help fill this break.
            for (int i = 0; i < pool.Length; i++)
            {
                var c = pool[i];
                if (!used.Contains(c.ItemId ?? string.Empty) && !OnCooldown(c) && c.DurationSeconds <= remaining)
                {
                    return true;
                }
            }
            return false;
        }

        private FillerClip LeastRecentlyUsed(List<FillerClip> clips)
        {
            FillerClip best = null;
            DateTimeOffset bestTime = DateTimeOffset.MaxValue;
            foreach (var c in clips)
            {
                var t = _cooldown?.LastServed(c.ItemId) ?? DateTimeOffset.MinValue;
                if (best == null || t < bestTime)
                {
                    best = c;
                    bestTime = t;
                }
            }
            return best;
        }

        [ThreadStatic]
        private static string _seasonPoolKey;
        [ThreadStatic]
        private static bool _seasonPoolAny;

        private bool PoolMatchesSeasonCached(FillerClip[] pool, IList<string> keywords)
        {
            var key = _index.Count.ToString(CultureInfo.InvariantCulture) + "|" + string.Join("\n", keywords) + "|" + pool.Length.ToString(CultureInfo.InvariantCulture);
            if (_seasonPoolKey == key)
            {
                return _seasonPoolAny;
            }
            bool any = false;
            for (int i = 0; i < pool.Length; i++)
            {
                var c = pool[i];
                if (c != null && SeasonalOverrideMatcher.ClipMatches(keywords, c.Name, c.FilePath))
                {
                    any = true;
                    break;
                }
            }
            _seasonPoolKey = key;
            _seasonPoolAny = any;
            return any;
        }

        private static string Norm(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();
    }
}
