using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using RightBack.Core.Abstractions;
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

        public InMemoryFillerIndex()
        {
        }

        public Func<IFillerIndex, BreakRequest, BreakPlan> BreakBuilder { get; set; }

        public int Count => Volatile.Read(ref _clips).Length;

        public IReadOnlyList<FillerClip> All => Volatile.Read(ref _clips);

        public void ReplaceAll(IEnumerable<FillerClip> clips)
        {
            var list = new List<FillerClip>();
            if (clips != null)
            {
                foreach (var c in clips)
                {
                    if (c != null)
                    {
                        list.Add(c);
                    }
                }
            }
            Interlocked.Exchange(ref _clips, list.ToArray());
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
            if (string.IsNullOrWhiteSpace(query.Channel) && string.IsNullOrWhiteSpace(query.Market)
                && !query.Type.HasValue && !query.Decade.HasValue && !query.MaxDurationSeconds.HasValue)
            {
                // Only when no show-specific promo is present; otherwise fall through so promos stay out of ordinary breaks.
                bool anyShowPromo = false;
                foreach (var c in snapshot)
                {
                    if (ShowPromoCatalog.IsTagged(c))
                    {
                        anyShowPromo = true;
                        break;
                    }
                }
                if (!anyShowPromo)
                {
                    return snapshot;
                }
            }
            var result = new List<FillerClip>();
            var channel = Norm(query.Channel);
            var market = Norm(query.Market);
            var channelKeys = channel == null ? null : ResolveChannelKeys(snapshot, query.Channel, query.Market);

            foreach (var c in snapshot)
            {
                // Show-specific promos never play in ordinary breaks; the scheduler places them right before their program.
                if (ShowPromoCatalog.IsTagged(c))
                {
                    continue;
                }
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
            return result;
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
