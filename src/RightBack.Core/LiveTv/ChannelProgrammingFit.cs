using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.Filler;
using RightBack.Core.Lineup;

namespace RightBack.Core.LiveTv
{
    /// <summary>Resolved programming identity of a virtual channel.</summary>
    public sealed class ChannelProgrammingIdentity
    {
        /// <summary>generic, broadcast, independent, pbs, or cable.</summary>
        public string Kind { get; set; }

        /// <summary>Canonical brand such as abc, fox, pbs, disney_channel. Null for generic channels.</summary>
        public string Brand { get; set; }

        public bool ApplyFit { get; set; }

        public bool IsPbs => string.Equals(Kind, "pbs", StringComparison.OrdinalIgnoreCase);

        public bool IsCommercial => ApplyFit && !IsPbs;
    }

    /// <summary>How many library items fit a channel after programming rules.</summary>
    public sealed class ChannelFitReport
    {
        public string ChannelId { get; set; }

        public string ChannelName { get; set; }

        public string Brand { get; set; }

        public int FittingItemCount { get; set; }

        public int LibraryItemCount { get; set; }

        public bool Thin { get; set; }

        public string Note { get; set; }
    }

    /// <summary>
    /// Keeps each branded channel on programming it would really air.
    /// Rules are documented in docs/CHANNEL-PROGRAMMING-FIT.md and can be adjusted in
    /// <see cref="SeriesOriginCatalog"/>.
    /// </summary>
    public static class ChannelProgrammingFit
    {
        public const int ThinItemThreshold = 8;

        private static readonly HashSet<string> BroadcastNetworks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "abc", "nbc", "cbs", "fox", "cw", "upn", "wb", "dumont", "paramount"
        };

        private static readonly HashSet<string> IndependentNetworks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ind", "mnt", "independent", "fox5plus"
        };

        private static readonly HashSet<string> StreamingBrands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "paramount_plus", "disney_plus", "netflix", "hulu", "peacock", "apple_tv", "prime_video", "hbo_max"
        };

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ChannelProgrammingIdentity> IdentityCache
            = new System.Collections.Concurrent.ConcurrentDictionary<string, ChannelProgrammingIdentity>(StringComparer.Ordinal);

        private static readonly Dictionary<string, string[]> CableBrandFamilies = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "disney_channel", new[] { "disney_channel", "disney", "disney_plus", "disney_junior", "disney_xd" } },
            { "nickelodeon", new[] { "nickelodeon", "nick", "nick_jr", "nicktoons" } },
            { "cartoon_network", new[] { "cartoon_network", "adult_swim" } },
            { "mtv", new[] { "mtv" } },
            { "vh1", new[] { "vh1" } }
        };

        public static bool AppliesTo(VirtualChannelDefinition channel)
        {
            return Resolve(channel).ApplyFit;
        }

        public static bool IsPbs(VirtualChannelDefinition channel)
        {
            return Resolve(channel).IsPbs;
        }

        public static ChannelProgrammingIdentity Resolve(VirtualChannelDefinition channel)
        {
            var identity = new ChannelProgrammingIdentity { Kind = "generic", ApplyFit = false };
            if (channel == null)
            {
                return identity;
            }
            var cacheKey = (channel.Id ?? string.Empty) + "|" + (channel.Name ?? string.Empty) + "|" + (channel.StationAlias ?? string.Empty)
                + "|" + (channel.Tier ?? string.Empty) + "|" + (channel.Number ?? string.Empty) + "|" + (channel.EraId ?? string.Empty);
            ChannelProgrammingIdentity cached;
            if (IdentityCache.TryGetValue(cacheKey, out cached) && cached != null)
            {
                return cached;
            }

            var era = StationEraCatalog.FindForChannel(channel);
            if (era != null)
            {
                identity.Kind = era.IsStreaming ? "streaming" : (string.Equals(era.Brand, "ind", StringComparison.OrdinalIgnoreCase) || string.Equals(era.Brand, "mnt", StringComparison.OrdinalIgnoreCase) ? "independent" : "broadcast");
                identity.Brand = era.Brand;
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }

            if (LooksLikeFoxFivePlus(channel))
            {
                identity.Kind = "independent";
                identity.Brand = "fox5plus";
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }

            string brand = CanonicalBrand(channel.StationAlias)
                ?? StreamingBrand(channel.StationAlias)
                ?? BrandFromName(channel.Name)
                ?? BrandFromCableId(channel.Id)
                ?? BrandFromCallSign(channel.StationAlias)
                ?? BrandFromCallSign(FirstToken(channel.Name))
                ?? BrandFromCallSign(channel.Id);

            if (IsPublicTelevisionBrand(brand))
            {
                identity.Kind = "pbs";
                identity.Brand = string.Equals(brand, "pbs", StringComparison.OrdinalIgnoreCase) ? "pbs" : brand;
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }
            if (!string.IsNullOrEmpty(brand) && BroadcastNetworks.Contains(brand))
            {
                identity.Kind = "broadcast";
                identity.Brand = brand;
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }
            if (!string.IsNullOrEmpty(brand) && IndependentNetworks.Contains(brand))
            {
                identity.Kind = "independent";
                identity.Brand = "ind";
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }
            if (!string.IsNullOrEmpty(brand) && StreamingBrands.Contains(brand))
            {
                identity.Kind = "streaming";
                identity.Brand = brand;
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }
            if (!string.IsNullOrEmpty(brand) && IsCableBrand(brand))
            {
                identity.Kind = "cable";
                identity.Brand = ChannelAliasMatcher.Canonical(brand) ?? brand;
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }

            var tier = channel.EffectiveTier;
            if (tier == "local")
            {
                identity.Kind = "independent";
                identity.Brand = "ind";
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }
            if (tier == "cable")
            {
                identity.Kind = "cable";
                identity.Brand = ChannelAliasMatcher.Canonical(channel.Id) ?? channel.Id;
                identity.ApplyFit = true;
                return Remember(cacheKey, identity);
            }
            return Remember(cacheKey, identity);
        }

        private static ChannelProgrammingIdentity Remember(string cacheKey, ChannelProgrammingIdentity identity)
        {
            IdentityCache[cacheKey] = identity;
            return identity;
        }

        public static SeriesOrigin ResolveOrigin(LiveTvContentItem item)
        {
            if (item == null)
            {
                return new SeriesOrigin { Kind = SeriesCarriageKind.Unknown, Source = "missing-item" };
            }
            return SeriesOriginResolver.Resolve(item);
        }

        public static bool Fits(VirtualChannelDefinition channel, LiveTvContentItem item)
        {
            var identity = Resolve(channel);
            if (!identity.ApplyFit)
            {
                return item != null;
            }
            if (item == null)
            {
                return false;
            }
            var owner = ChannelMatchStore.Find(item);
            if (owner != null)
            {
                return string.Equals(channel.Id, owner.ChannelId, StringComparison.OrdinalIgnoreCase);
            }
            var era = StationEraCatalog.FindForChannel(channel);
            if (era != null)
            {
                return EraFits(era, item);
            }

            var origin = ResolveOrigin(item);
            if (identity.IsPbs)
            {
                return origin.Kind == SeriesCarriageKind.PublicTelevision
                    || string.Equals(origin.Brand, "pbs", StringComparison.OrdinalIgnoreCase);
            }

            if (origin.Kind == SeriesCarriageKind.PublicTelevision
                || string.Equals(origin.Brand, "pbs", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (AlsoOnChannel(identity, origin))
            {
                return true;
            }

            if (origin.Kind == SeriesCarriageKind.StreamingOriginal)
            {
                return BrandFamilyContainsAny(identity.Brand, origin);
            }

            if (origin.Kind == SeriesCarriageKind.NetworkPrimetime)
            {
                if (identity.Kind == "broadcast" && NetworkBrandFitsAny(identity.Brand, origin))
                {
                    return true;
                }
                // UPN and WB originals now live on the old-branding channels 9.2 and 11.1.
                return false;
            }

            if (origin.Kind == SeriesCarriageKind.CableOriginal)
            {
                if (identity.Kind == "cable")
                {
                    if (BrandFamilyContainsAny(identity.Brand, origin))
                    {
                        return true;
                    }
                    // Genre cable (TV Land, USA, ...) may carry another cable brand's show when it is not a kids/music exclusive.
                    return GenreCableAllowsUnknownBrand(identity.Brand) && !IsKidsOrMusicBrand(origin.Brand);
                }
                // Cable and premium originals stay off local broadcast channels.
                return false;
            }

            if (origin.Kind == SeriesCarriageKind.FirstRunSyndication)
            {
                if (identity.Kind == "cable" && IsBrandedKidsOrMusicCable(identity.Brand))
                {
                    return BrandFamilyContainsAny(identity.Brand, origin);
                }
                return identity.IsCommercial;
            }

            // Theatrical movies usually have no first-aired network. That is not a mismatch.
            // They may air on movie channels and on independent channels that carry movies.
            // They stay off network affiliates, PBS, kids, music, and streaming channels.
            if (item.IsMovie && origin.Kind == SeriesCarriageKind.Unknown)
            {
                return UnknownMovieFits(identity, channel);
            }

            // Unknown series stay off every branded channel until the owner picks one.
            return false;
        }

        /// <summary>
        /// Unknown-origin movies fit a movie-only channel, or an independent channel whose content type includes movies.
        /// Network, PBS, kids, music, and streaming channels are excluded even when they are set to movies.
        /// </summary>
        private static bool UnknownMovieFits(ChannelProgrammingIdentity identity, VirtualChannelDefinition channel)
        {
            if (identity == null || channel == null || !channel.IncludesMovies)
            {
                return false;
            }
            if (identity.IsPbs || identity.Kind == "streaming" || identity.Kind == "broadcast")
            {
                return false;
            }
            if (identity.Kind == "cable" && IsBrandedKidsOrMusicCable(identity.Brand))
            {
                return false;
            }
            if (string.Equals((channel.ContentType ?? string.Empty).Trim(), "Movie", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return identity.Kind == "independent";
        }

        public static List<LiveTvContentItem> FilterItems(VirtualChannelDefinition channel, IList<LiveTvContentItem> items)
        {
            var kept = new List<LiveTvContentItem>();
            if (items == null)
            {
                return kept;
            }
            if (!AppliesTo(channel))
            {
                foreach (var item in items)
                {
                    if (item != null)
                    {
                        kept.Add(item);
                    }
                }
                return kept;
            }
            foreach (var item in items)
            {
                if (Fits(channel, item))
                {
                    kept.Add(item);
                }
            }
            return kept;
        }

        public static ChannelFitReport Measure(VirtualChannelDefinition channel, IList<LiveTvContentItem> libraryItems, IList<LiveTvContentItem> fittingItems)
        {
            var identity = Resolve(channel);
            int fitting = fittingItems != null ? fittingItems.Count : 0;
            int library = libraryItems != null ? libraryItems.Count : 0;
            var report = new ChannelFitReport
            {
                ChannelId = channel != null ? channel.Id : null,
                ChannelName = channel != null ? channel.Name : null,
                Brand = identity.Brand,
                FittingItemCount = fitting,
                LibraryItemCount = library,
                Thin = identity.ApplyFit && fitting < ThinItemThreshold
            };
            if (report.Thin)
            {
                report.Note = (channel != null ? channel.Id : "channel") + ": thin programming, "
                    + fitting.ToString(CultureInfo.InvariantCulture) + " fitting item(s) of "
                    + library.ToString(CultureInfo.InvariantCulture)
                    + "; repeating fitting content instead of borrowing unfitting shows.";
            }
            return report;
        }

        /// <summary>
        /// Hides a PBS channel from client lineups when the library has no fitting PBS title.
        /// The saved channel stays enabled, with the same id and number, and comes back on the next refresh
        /// after a fitting title is added. Other branded channels use the same hide rule.
        /// </summary>
        public static void ApplyEmptyPbsHide(VirtualChannelDefinition channel, int fittingItemCount)
        {
            ApplyEmptyProgrammingHide(channel, fittingItemCount);
        }

        /// <summary>
        /// Marks a branded channel when nothing in the library fits it. By default the channel stays
        /// listed and plays a stand-by screen. <see cref="VirtualChannelDefinition.HideWhenEmpty"/> hides it instead.
        /// The saved channel stays enabled, keeps its id and number, and returns to real programming
        /// on the next refresh after a fitting title is added. Generic channels are left unchanged.
        /// Unfitting shows are never borrowed to fill the gap.
        /// </summary>
        public static void ApplyEmptyProgrammingHide(VirtualChannelDefinition channel, int fittingItemCount)
        {
            if (channel == null || !AppliesTo(channel))
            {
                return;
            }
            channel.HiddenForEmptyPbs = false;
            if (!channel.Enabled)
            {
                channel.StandbyScreen = false;
                return;
            }
            if (fittingItemCount > 0)
            {
                if (IsEmptyProgrammingReason(channel.AvailabilityReason))
                {
                    channel.AvailabilityReason = null;
                }
                if (!ChannelMediaGate.HasThreshold(channel) || channel.MediaThresholdSatisfied)
                {
                    channel.StandbyScreen = false;
                }
                return;
            }
            if (ChannelMediaGate.HasThreshold(channel) && channel.MediaGateEvaluated && !channel.MediaThresholdSatisfied)
            {
                channel.StandbyScreen = true;
                return;
            }
            channel.HiddenForEmptyPbs = channel.HideWhenEmpty;
            channel.StandbyScreen = true;
            channel.MediaGateEvaluated = true;
            channel.AvailabilityReason = IsPbs(channel)
                ? ChannelMediaGate.ReasonNoFittingPbs
                : ChannelMediaGate.ReasonNoFittingProgramming;
            channel.ObservedItemCount = 0;
        }

        private static bool IsEmptyProgrammingReason(string reason)
        {
            return string.Equals(reason, ChannelMediaGate.ReasonNoFittingPbs, StringComparison.Ordinal)
                || string.Equals(reason, ChannelMediaGate.ReasonNoFittingProgramming, StringComparison.Ordinal);
        }

        public static string Signature(VirtualChannelDefinition channel)
        {
            var identity = Resolve(channel);
            if (!identity.ApplyFit)
            {
                return "fit=0";
            }
            return "fit=1;kind=" + (identity.Kind ?? string.Empty) + ";brand=" + (identity.Brand ?? string.Empty);
        }

        /// <summary>PBS, NET, and MHz Worldview are public television: no ordinary commercials or network shows.</summary>
        public static bool IsPublicTelevisionBrand(string brand)
        {
            return string.Equals(brand, "pbs", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "net", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "mhz_worldview", StringComparison.OrdinalIgnoreCase);
        }

        public static string CanonicalBrand(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            var canonical = ChannelAliasMatcher.Canonical(value) ?? value.Trim().ToLowerInvariant();
            canonical = canonical.Replace("-", "_").Replace(" ", "_");
            if (canonical == "pbs" || canonical == "net" || canonical == "mhz_worldview"
                || BroadcastNetworks.Contains(canonical) || IndependentNetworks.Contains(canonical) || IsCableBrand(canonical))
            {
                return canonical == "nick" ? "nickelodeon" : canonical;
            }
            if (canonical == "sci_fi" || canonical == "scifi")
            {
                return "syfy";
            }
            return null;
        }

        private static string BrandFromName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }
            int open = name.LastIndexOf('(');
            int close = name.LastIndexOf(')');
            if (open >= 0 && close > open)
            {
                var inside = CanonicalBrand(name.Substring(open + 1, close - open - 1));
                if (inside != null)
                {
                    return inside;
                }
            }
            return CanonicalBrand(name);
        }

        private static string BrandFromCableId(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }
            var preset = CableChannelCatalog.FindById(id);
            if (preset != null)
            {
                return CanonicalBrand(preset.StationAlias) ?? CanonicalBrand(preset.Id);
            }
            return CanonicalBrand(id);
        }

        private static string BrandFromCallSign(string callSign)
        {
            if (string.IsNullOrWhiteSpace(callSign))
            {
                return null;
            }
            var token = FirstToken(callSign);
            var mapped = ChannelAliasMatcher.NetworkOf(token);
            if (!string.IsNullOrEmpty(mapped))
            {
                return mapped;
            }
            // Holiday and other custom channels are not call signs. Looking them up
            // would load the station-history catalog on the first guide filter.
            if (!LooksLikeCallSign(token))
            {
                return CanonicalBrand(token);
            }
            try
            {
                var station = StationHistoryCatalog.Default.FindStationByCallSign(token);
                if (station != null && station.History != null && station.History.Count > 0)
                {
                    var current = station.History[station.History.Count - 1];
                    return CanonicalBrand(current != null ? current.Network : null);
                }
            }
            catch (Exception)
            {
            }
            return CanonicalBrand(token);
        }

        private static bool LooksLikeCallSign(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }
            var s = token.Trim();
            if (s.EndsWith("-TV", StringComparison.OrdinalIgnoreCase) || s.EndsWith("-DT", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 3);
            }
            else if (s.EndsWith("TV", StringComparison.OrdinalIgnoreCase) && s.Length > 4)
            {
                s = s.Substring(0, s.Length - 2);
            }
            if (s.Length < 3 || s.Length > 4)
            {
                return false;
            }
            char first = char.ToUpperInvariant(s[0]);
            if (first != 'K' && first != 'W')
            {
                return false;
            }
            for (int i = 1; i < s.Length; i++)
            {
                if (!char.IsLetterOrDigit(s[i]))
                {
                    return false;
                }
            }
            return true;
        }


        private static string FirstToken(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            var trimmed = value.Trim();
            int space = trimmed.IndexOfAny(new[] { ' ', '(' });
            return space > 0 ? trimmed.Substring(0, space) : trimmed;
        }

        private static bool IsCableBrand(string brand)
        {
            if (string.IsNullOrWhiteSpace(brand))
            {
                return false;
            }
            var canonical = ChannelAliasMatcher.Canonical(brand) ?? brand;
            return CableChannelCatalog.FindById(canonical.Replace("_", "-")) != null
                || CableBrandFamilies.ContainsKey(canonical)
                || canonical == "usa_network" || canonical == "tnt" || canonical == "tbs" || canonical == "syfy"
                || canonical == "discovery" || canonical == "hbo" || canonical == "tv_land" || canonical == "espn"
                || canonical == "comedy_central";
        }

        private static bool IsBrandedKidsOrMusicCable(string brand)
        {
            return !string.IsNullOrEmpty(brand) && CableBrandFamilies.ContainsKey(brand);
        }

        private static bool IsKidsOrMusicBrand(string brand)
        {
            if (string.IsNullOrWhiteSpace(brand))
            {
                return false;
            }
            if (CableBrandFamilies.ContainsKey(brand))
            {
                return true;
            }
            foreach (var kv in CableBrandFamilies)
            {
                foreach (var member in kv.Value)
                {
                    if (string.Equals(member, brand, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return string.Equals(brand, "disney_plus", StringComparison.OrdinalIgnoreCase);
        }

        private static bool GenreCableAllowsUnknownBrand(string channelBrand)
        {
            return !IsBrandedKidsOrMusicCable(channelBrand);
        }

        private static bool AlsoOnChannel(ChannelProgrammingIdentity identity, SeriesOrigin origin)
        {
            if (identity == null || origin == null || origin.AlsoOnBrands == null)
            {
                return false;
            }
            foreach (var brand in origin.AlsoOnBrands)
            {
                if (BrandFamilyContains(identity.Brand, brand) || NetworkBrandFits(identity.Brand, brand))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool BrandFamilyContainsAny(string channelBrand, SeriesOrigin origin)
        {
            if (origin == null)
            {
                return false;
            }
            if (BrandFamilyContains(channelBrand, origin.Brand))
            {
                return true;
            }
            if (origin.Brands != null)
            {
                foreach (var brand in origin.Brands)
                {
                    if (BrandFamilyContains(channelBrand, brand))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool NetworkBrandFitsAny(string channelBrand, SeriesOrigin origin)
        {
            if (origin == null)
            {
                return false;
            }
            if (NetworkBrandFits(channelBrand, origin.Brand))
            {
                return true;
            }
            if (origin.Brands != null)
            {
                foreach (var brand in origin.Brands)
                {
                    if (NetworkBrandFits(channelBrand, brand))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// UPN and The WB no longer exist. Their successor is The CW, which inherited both networks in 2006.
        /// A CW affiliate may air UPN or WB originals. In New York, those originals air on 9.2 UPN 9
        /// and 11.1 WB11.
        /// </summary>
        public static string SuccessorBrand(string brand)
        {
            if (string.Equals(brand, "upn", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "wb", StringComparison.OrdinalIgnoreCase))
            {
                return "cw";
            }
            return brand;
        }

        private static bool EraFits(StationEraChannel era, LiveTvContentItem item)
        {
            var origin = ResolveOrigin(item);
            if (era.IsStreaming)
            {
                return StreamingEraFits(era, origin);
            }

            if (origin.Kind == SeriesCarriageKind.PublicTelevision
                || origin.Kind == SeriesCarriageKind.CableOriginal
                || origin.Kind == SeriesCarriageKind.StreamingOriginal
                || HasNonLocalBrand(origin))
            {
                return false;
            }

            int? year = StationEraCatalog.AirYear(item);
            if (item.IsMovie)
            {
                int endYear;
                if (!year.HasValue || !StationEraCatalog.TryYear(era.End, out endYear))
                {
                    return false;
                }
                return year.Value <= endYear;
            }

            if (origin.Kind == SeriesCarriageKind.NetworkPrimetime)
            {
                if (!OriginHasBrand(origin, era.Brand) && !(string.Equals(era.Brand, "mnt", StringComparison.OrdinalIgnoreCase) && OriginHasBrand(origin, "mnt")))
                {
                    return false;
                }
                // A missing year still belongs on the matching network era. A known year must fall inside it.
                return !year.HasValue || StationEraCatalog.YearInEra(era, year.Value);
            }

            if (origin.Kind == SeriesCarriageKind.FirstRunSyndication)
            {
                return year.HasValue && StationEraCatalog.YearInEra(era, year.Value);
            }
            return false;
        }

        private static bool StreamingEraFits(StationEraChannel era, SeriesOrigin origin)
        {
            if (origin == null)
            {
                return false;
            }
            if (OriginHasBrand(origin, era.Brand))
            {
                return true;
            }
            if (string.Equals(era.Brand, "paramount_plus", StringComparison.OrdinalIgnoreCase)
                && (OriginHasBrand(origin, "paramount_plus") || string.Equals(origin.Brand, "paramount_plus", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
            return origin.Kind == SeriesCarriageKind.StreamingOriginal && OriginHasBrand(origin, era.Brand);
        }

        private static bool LooksLikeFoxFivePlus(VirtualChannelDefinition channel)
        {
            if (channel == null)
            {
                return false;
            }
            if (string.Equals(channel.StationAlias, "fox5plus", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            var name = channel.Name ?? string.Empty;
            return name.IndexOf("Fox 5+", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string StreamingBrand(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            var canonical = value.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_").Replace("+", "_plus");
            if (canonical == "disney+" || canonical == "disney_plus")
            {
                return "disney_plus";
            }
            return StreamingBrands.Contains(canonical) ? canonical : null;
        }

        private static bool OriginHasBrand(SeriesOrigin origin, string brand)
        {
            if (origin.MatchesBrand(brand))
            {
                return true;
            }
            return string.Equals(origin.Brand, brand, StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasNonLocalBrand(SeriesOrigin origin)
        {
            if (origin == null)
            {
                return false;
            }
            if (IsNonLocalBrand(origin.Brand))
            {
                return true;
            }
            if (origin.Brands == null)
            {
                return false;
            }
            foreach (var brand in origin.Brands)
            {
                if (IsNonLocalBrand(brand))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsNonLocalBrand(string brand)
        {
            if (string.IsNullOrWhiteSpace(brand))
            {
                return false;
            }
            if (BroadcastNetworks.Contains(brand)
                || IndependentNetworks.Contains(brand)
                || string.Equals(brand, "syndication", StringComparison.OrdinalIgnoreCase)
                || IsPublicTelevisionBrand(brand))
            {
                return false;
            }
            return true;
        }

        private static bool NetworkBrandFits(string channelBrand, string originBrand)
        {
            if (string.IsNullOrWhiteSpace(channelBrand) || string.IsNullOrWhiteSpace(originBrand))
            {
                return false;
            }
            if (string.Equals(channelBrand, originBrand, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return string.Equals(channelBrand, "cw", StringComparison.OrdinalIgnoreCase)
                && string.Equals(SuccessorBrand(originBrand), "cw", StringComparison.OrdinalIgnoreCase);
        }

        private static bool BrandFamilyContains(string channelBrand, string originBrand)
        {
            if (string.IsNullOrWhiteSpace(channelBrand) || string.IsNullOrWhiteSpace(originBrand))
            {
                return false;
            }
            if (string.Equals(channelBrand, originBrand, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string[] family;
            if (CableBrandFamilies.TryGetValue(channelBrand, out family))
            {
                foreach (var member in family)
                {
                    if (string.Equals(member, originBrand, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            // Disney+ originals may air on Disney Channel.
            if (string.Equals(channelBrand, "disney_channel", StringComparison.OrdinalIgnoreCase)
                && string.Equals(originBrand, "disney_plus", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

    }
}
