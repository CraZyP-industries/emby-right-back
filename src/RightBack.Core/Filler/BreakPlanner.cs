using System;
using System.Collections.Generic;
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
        private readonly IFillerIndex _index;
        private readonly Random _random;
        private readonly int _defaultSeconds;
        private readonly IRecentClipTracker _cooldown;
        private HashSet<string> _coolingNow;
        private FillerClip[] _fitBuf;
        private FillerClip[] _seasonBuf;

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
            var used = new HashSet<string>(StringComparer.Ordinal);

            // Commercial pools in fallback order.
            var tiers = new List<KeyValuePair<string, List<FillerClip>>>();
            if (channel != null)
            {
                if (request.Decade.HasValue)
                {
                    tiers.Add(Tier("channel+decade" + (market != null ? "+market" : string.Empty), Commercials(channel, true, request.Decade, market)));
                }
                tiers.Add(Tier("channel (any decade)", Commercials(channel, true, null, market)));
            }
            if (request.Decade.HasValue)
            {
                tiers.Add(Tier("shared+decade", Commercials(null, false, request.Decade, market)));
            }
            tiers.Add(Tier("shared (any decade)", Commercials(null, false, null, market)));

            // Market fallback: if a market was requested and nothing matched, retry without market.
            bool any = false;
            foreach (var t in tiers)
            {
                if (t.Value.Count > 0) { any = true; break; }
            }
            if (!any && market != null)
            {
                plan.Notes.Add("No clips for market '" + market + "'; ignoring market.");
                tiers.Clear();
                if (channel != null)
                {
                    if (request.Decade.HasValue)
                    {
                        tiers.Add(Tier("channel+decade", Commercials(channel, true, request.Decade, null)));
                    }
                    tiers.Add(Tier("channel (any decade)", Commercials(channel, true, null, null)));
                }
                if (request.Decade.HasValue)
                {
                    tiers.Add(Tier("shared+decade", Commercials(null, false, request.Decade, null)));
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
            plan.FallbackUsed = firstTier ?? "none";
            _coolingNow = SnapshotCooldown(pool);
            if (firstTier != null && tiers.Count > 0 && firstTier != tiers[0].Key)
            {
                plan.Notes.Add("Requested pool was empty or thin; fell back to " + firstTier + ".");
            }

            // Bumps
            FillerClip pre = null;
            FillerClip post = null;
            if (request.IncludeBumps)
            {
                var outPick = SeasonalFillerPicker.Pick(_index, request.PreferKeywords, BumperCooldown,
                    idx => BumperSelector.SelectBumperOut(idx, channel, request.Decade, market, _random, used));
                pre = outPick.Clip;
                if (pre != null)
                {
                    used.Add(pre.ItemId ?? string.Empty);
                }
                var inPick = SeasonalFillerPicker.Pick(_index, request.PreferKeywords, BumperCooldown,
                    idx => BumperSelector.SelectBumperIn(idx, channel, request.Decade, market, _random, used));
                post = inPick.Clip;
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
            var reserved = new HashSet<string>(StringComparer.Ordinal);
            var middle = new List<FillerClip>();
            double middleTotal = 0;
            double budget = target - bumpTotal;
            int clipSlots = maxClips - (pre != null ? 1 : 0) - (post != null ? 1 : 0);
            var coolingOver = new List<FillerClip>();
            // Unused clips stay in pool order so each slot's fit list matches a full-pool scan that skipped used ids.
            var unused = new List<FillerClip>(pool);
            if (request.PreferKeywords != null && request.PreferKeywords.Count > 0 && !PoolMatchesSeasonCached(pool, request.PreferKeywords))
            {
                request.PreferKeywords = null;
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
                FillerClip pick = PickFreshFit(unused, remaining, request, out unusedFreshFits, out coolingFits);
                if (pick == null)
                {
                    if (coolingFits > 0 && !HasFreshUnused(pool, used))
                    {
                        // Only fall back to cooldown clips when no fresh clip is left at all.
                        pick = LeastRecentlyUsedFit(unused, remaining);
                        cooldownFallbacks++;
                    }
                    else if (coolingFits > 0 && !AnyFreshFitsLater(pool, used, remaining))
                    {
                        pick = LeastRecentlyUsedFit(unused, remaining);
                        cooldownFallbacks++;
                    }
                    else
                    {
                        // Final spot: allow a small overshoot to get close to the target.
                        double gapNow = Math.Abs(target - (bumpTotal + middleTotal));
                        FillerClip best = null;
                        coolingOver.Clear();
                        foreach (var c in unused)
                        {
                            if (c.DurationSeconds <= 0)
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
                if (_cooldown != null && pick.Type == FillerClipType.Commercial && !reserved.Contains(pick.ItemId ?? string.Empty))
                {
                    // Check cooldown and mark served in one locked step, so two breaks built at the
                    // same time can't both treat the same fresh commercial as available.
                    bool fresh = _cooldown.TryReserve(pick.ItemId);
                    reserved.Add(pick.ItemId ?? string.Empty);
                    if (!fresh && !OnCooldown(pick))
                    {
                        // Another request took it between our check and our pick.
                        // Skip it for this break and pick again.
                        used.Add(pick.ItemId ?? string.Empty);
                        unused.Remove(pick);
                        continue;
                    }
                }
                middle.Add(pick);
                used.Add(pick.ItemId ?? string.Empty);
                unused.Remove(pick);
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
                var bumpIds = new List<string>();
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
                var served = new List<string>();
                foreach (var c in middle)
                {
                    if (c.Type == FillerClipType.Commercial)
                    {
                        served.Add(c.ItemId);
                    }
                }
                // Clips were reserved when picked; mark any not reserved (e.g. custom trackers) now.
                served.RemoveAll(id => reserved.Contains(id ?? string.Empty));
                if (served.Count > 0)
                {
                    _cooldown.MarkServed(served);
                }
            }
            if (pool.Count == 0)
            {
                plan.Notes.Add("No commercial clips available.");
            }
            return plan;
        }

        private static KeyValuePair<string, List<FillerClip>> Tier(string name, List<FillerClip> clips)
        {
            return new KeyValuePair<string, List<FillerClip>>(name, clips);
        }

        [ThreadStatic]
        private static IFillerIndex _cachedIndex;
        [ThreadStatic]
        private static int _cachedCount;
        [ThreadStatic]
        private static Dictionary<string, List<FillerClip>> _cachedCommercials;

        private List<FillerClip> Commercials(string channel, bool channelExact, int? decade, string market)
        {
            var cacheKey = (channel ?? string.Empty) + "|" + (channelExact ? "1" : "0") + "|"
                + (decade.HasValue ? decade.Value.ToString() : "") + "|" + (market ?? string.Empty);
            if (!ReferenceEquals(_cachedIndex, _index) || _cachedCount != _index.Count || _cachedCommercials == null)
            {
                _cachedIndex = _index;
                _cachedCount = _index.Count;
                _cachedCommercials = new Dictionary<string, List<FillerClip>>(StringComparer.Ordinal);
            }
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

        private HashSet<string> SnapshotCooldown(List<FillerClip> pool)
        {
            var cooling = new HashSet<string>(StringComparer.Ordinal);
            if (_cooldown == null || pool == null)
            {
                return cooling;
            }
            foreach (var c in pool)
            {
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
        private FillerClip PickFreshFit(List<FillerClip> unused, double remaining, BreakRequest request, out int freshFits, out int coolingFits)
        {
            freshFits = 0;
            coolingFits = 0;
            int seasonalFits = 0;
            bool seasonal = request.PreferKeywords != null && request.PreferKeywords.Count > 0;
            if (_fitBuf == null || _fitBuf.Length < unused.Count)
            {
                _fitBuf = new FillerClip[Math.Max(16, unused.Count)];
                _seasonBuf = new FillerClip[Math.Max(16, unused.Count)];
            }
            foreach (var c in unused)
            {
                if (c.DurationSeconds <= 0 || c.DurationSeconds > remaining)
                {
                    continue;
                }
                if (OnCooldown(c))
                {
                    coolingFits++;
                    continue;
                }
                _fitBuf[freshFits++] = c;
                if (seasonal && SeasonalOverrideMatcher.ClipMatches(request.PreferKeywords, c.Name, c.FilePath))
                {
                    _seasonBuf[seasonalFits++] = c;
                }
            }
            if (freshFits == 0)
            {
                return null;
            }
            var pool = seasonalFits > 0 ? _seasonBuf : _fitBuf;
            int poolCount = seasonalFits > 0 ? seasonalFits : freshFits;
            bool uniform = true;
            double total = 0;
            double firstWeight = WeightOf(pool[0], request);
            for (int i = 0; i < poolCount; i++)
            {
                double w = WeightOf(pool[i], request);
                total += w;
                if (Math.Abs(w - firstWeight) > 1e-9)
                {
                    uniform = false;
                }
            }
            if (uniform)
            {
                return pool[_random.Next(poolCount)];
            }
            double roll = _random.NextDouble() * total;
            for (int i = 0; i < poolCount; i++)
            {
                roll -= WeightOf(pool[i], request);
                if (roll < 0)
                {
                    return pool[i];
                }
            }
            return pool[poolCount - 1];
        }

        private static double WeightOf(FillerClip clip, BreakRequest request)
        {
            double w = clip.Weight > 0 ? clip.Weight : 1.0;
            if (request.EraWeight > 1.0 && request.Decade.HasValue && clip.Decade == request.Decade)
            {
                w *= request.EraWeight;
            }
            return w;
        }

        private FillerClip LeastRecentlyUsedFit(List<FillerClip> unused, double remaining)
        {
            FillerClip best = null;
            DateTimeOffset bestTime = DateTimeOffset.MaxValue;
            foreach (var c in unused)
            {
                if (c.DurationSeconds <= 0 || c.DurationSeconds > remaining || !OnCooldown(c))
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
            return _coolingNow != null && c.Type == FillerClipType.Commercial && _coolingNow.Contains(c.ItemId ?? string.Empty);
        }

        private bool HasFreshUnused(List<FillerClip> pool, HashSet<string> used)
        {
            foreach (var c in pool)
            {
                if (!used.Contains(c.ItemId ?? string.Empty) && !OnCooldown(c))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>True if some fresh unused clip exists (it may be too long for this slot, but could fit... only used to decide fallback).</summary>
        private bool AnyFreshFitsLater(List<FillerClip> pool, HashSet<string> used, double remaining)
        {
            // A fresh clip that is longer than the remaining time can't help fill this break.
            foreach (var c in pool)
            {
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

        private bool PoolMatchesSeasonCached(List<FillerClip> pool, IList<string> keywords)
        {
            var key = _index.Count.ToString() + "|" + string.Join("\n", keywords) + "|" + pool.Count.ToString();
            if (_seasonPoolKey == key)
            {
                return _seasonPoolAny;
            }
            bool any = false;
            foreach (var c in pool)
            {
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
