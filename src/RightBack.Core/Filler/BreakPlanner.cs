using System;
using System.Collections.Generic;
using RightBack.Core.Abstractions;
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

        /// <param name="cooldown">Optional 1-hour (configurable) commercial repeat cooldown shared across calls.</param>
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
            if (firstTier != null && tiers.Count > 0 && firstTier != tiers[0].Key)
            {
                plan.Notes.Add("Requested pool was empty or thin; fell back to " + firstTier + ".");
            }

            // Bumps
            FillerClip pre = null;
            FillerClip post = null;
            if (request.IncludeBumps)
            {
                pre = PickBump(channel, request.Decade, market, true, used);
                if (pre != null)
                {
                    used.Add(pre.ItemId ?? string.Empty);
                }
                post = PickBump(channel, request.Decade, market, false, used);
                double bumpSeconds = (pre?.DurationSeconds ?? 0) + (post?.DurationSeconds ?? 0);
                if (bumpSeconds > target + overshoot)
                {
                    plan.Notes.Add("Bumps skipped: longer than the break.");
                    if (pre != null) used.Remove(pre.ItemId ?? string.Empty);
                    pre = null;
                    post = null;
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

            while (middle.Count < clipSlots)
            {
                double remaining = budget - middleTotal;
                if (remaining <= 0.5)
                {
                    break;
                }
                var fit = new List<FillerClip>();
                var fitCooling = new List<FillerClip>();
                foreach (var c in pool)
                {
                    if (c.DurationSeconds > 0 && !used.Contains(c.ItemId ?? string.Empty) && c.DurationSeconds <= remaining)
                    {
                        if (OnCooldown(c))
                        {
                            fitCooling.Add(c);
                        }
                        else
                        {
                            fit.Add(c);
                        }
                    }
                }
                FillerClip pick = null;
                if (fit.Count > 0)
                {
                    pick = fit[_random.Next(fit.Count)];
                }
                else if (fitCooling.Count > 0 && !HasFreshUnused(pool, used))
                {
                    // Only fall back to cooldown clips when no fresh clip is left at all.
                    pick = LeastRecentlyUsed(fitCooling);
                    cooldownFallbacks++;
                }
                else if (fitCooling.Count > 0 && !AnyFreshFitsLater(pool, used, remaining))
                {
                    pick = LeastRecentlyUsed(fitCooling);
                    cooldownFallbacks++;
                }
                else
                {
                    // Final spot: allow a small overshoot to get close to the target.
                    double gapNow = Math.Abs(target - (bumpTotal + middleTotal));
                    FillerClip best = null;
                    var coolingOver = new List<FillerClip>();
                    foreach (var c in pool)
                    {
                        if (c.DurationSeconds <= 0 || used.Contains(c.ItemId ?? string.Empty))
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
                    if (!fresh && fit.Contains(pick))
                    {
                        // Another request took it between our check and our pick.
                        // Skip it for this break and pick again.
                        used.Add(pick.ItemId ?? string.Empty);
                        continue;
                    }
                }
                middle.Add(pick);
                used.Add(pick.ItemId ?? string.Empty);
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

        private List<FillerClip> Commercials(string channel, bool channelExact, int? decade, string market)
        {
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
            return list;
        }

        private FillerClip PickBump(string channel, int? decade, string market, bool pre, HashSet<string> used)
        {
            var wanted = pre ? FillerClipType.PreBump : FillerClipType.PostBump;
            var candidates = BumpCandidates(wanted, channel, decade, market, used);
            if (candidates.Count == 0)
            {
                candidates = BumpCandidates(FillerClipType.Bump, channel, decade, market, used, genericOnly: true);
            }
            if (candidates.Count == 0)
            {
                return null;
            }
            // Prefer matching decade when requested.
            if (decade.HasValue)
            {
                var sameDecade = candidates.FindAll(c => c.Decade == decade);
                if (sameDecade.Count > 0)
                {
                    candidates = sameDecade;
                }
            }
            return candidates[_random.Next(candidates.Count)];
        }

        private List<FillerClip> BumpCandidates(FillerClipType type, string channel, int? decade, string market, HashSet<string> used, bool genericOnly = false)
        {
            var result = new List<FillerClip>();
            foreach (var c in _index.Query(new FillerQuery()))
            {
                if (genericOnly ? c.Type != FillerClipType.Bump : c.Type != type)
                {
                    continue;
                }
                if (used.Contains(c.ItemId ?? string.Empty) || c.DurationSeconds <= 0)
                {
                    continue;
                }
                if (channel != null && !string.IsNullOrEmpty(c.Channel) && !ChannelMatches(c.Channel, channel, market))
                {
                    continue;
                }
                if (market != null && !string.IsNullOrEmpty(c.Market) && !string.Equals(c.Market, market, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                result.Add(c);
            }
            // Prefer channel-matched bumps over shared ones.
            if (channel != null)
            {
                var matched = result.FindAll(c => ChannelMatches(c.Channel, channel, market));
                if (matched.Count > 0)
                {
                    return matched;
                }
            }
            return result;
        }

        private bool ChannelMatches(string clipChannel, string channel, string market)
        {
            if (string.IsNullOrEmpty(clipChannel))
            {
                return false;
            }
            if (string.Equals(clipChannel, channel, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            var mem = _index as InMemoryFillerIndex;
            if (mem == null)
            {
                return false;
            }
            foreach (var k in mem.ResolveChannelKeys(channel, market))
            {
                if (string.Equals(k, clipChannel.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private bool OnCooldown(FillerClip c)
        {
            return _cooldown != null && c.Type == FillerClipType.Commercial && _cooldown.IsOnCooldown(c.ItemId);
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

        private static string Norm(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();
    }
}
