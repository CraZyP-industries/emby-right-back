using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Resolves a title's first-run home. Catalog first, then provider ids as a stable key,
    /// then every studio name together with the air year. Studio-list order is ignored.
    /// </summary>
    public static class SeriesOriginResolver
    {
        private static readonly HashSet<string> LaterHomes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "youtube", "abc_family", "disney_channel", "usa_network", "tv_land"
        };

        public static SeriesOrigin Resolve(LiveTvContentItem item)
        {
            if (item == null)
            {
                return Unknown("missing-item");
            }

            int? year = StationEraCatalog.AirYear(item);
            var catalog = SeriesOriginCatalog.FindByTitle(item.SeriesName, item.Title, item.ProductionYear ?? year);
            if (catalog != null)
            {
                catalog.Source = string.IsNullOrEmpty(catalog.Source) ? "catalog" : catalog.Source;
                return catalog;
            }

            var brands = CollectBrands(item, year);
            if (brands.Count == 0)
            {
                return Unknown(HasProviderId(item) ? "provider-id-only" : "unknown");
            }

            var chosen = ChooseBrand(brands);
            if (chosen == null)
            {
                return Unknown("ambiguous-studios");
            }

            return new SeriesOrigin
            {
                Kind = KindForBrand(chosen),
                Brand = chosen,
                Brands = new List<string> { chosen },
                Source = "studio-and-year"
            };
        }

        public static string MatchKey(LiveTvContentItem item)
        {
            if (item == null)
            {
                return string.Empty;
            }
            string provider = FirstProviderId(item);
            if (!string.IsNullOrEmpty(provider))
            {
                return "provider:" + provider;
            }
            var title = SeriesTitleNormalizer.Normalize(!string.IsNullOrWhiteSpace(item.SeriesName) ? item.SeriesName : item.Title);
            int? year = item.ProductionYear ?? StationEraCatalog.AirYear(item);
            return "title:" + title + "|" + (year.HasValue ? year.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
        }

        private static List<string> CollectBrands(LiveTvContentItem item, int? year)
        {
            var brands = new List<string>();
            AddBrands(brands, item.SeriesStudios, year);
            AddBrands(brands, item.Studios, year);
            return brands;
        }

        private static void AddBrands(List<string> brands, List<string> studios, int? year)
        {
            if (studios == null)
            {
                return;
            }
            foreach (var studio in studios)
            {
                var brand = SeriesOriginCatalog.BrandFromStudio(studio);
                if (string.IsNullOrEmpty(brand) || !NetworkEraCatalog.ExistedAt(brand, year))
                {
                    continue;
                }
                if (!Contains(brands, brand))
                {
                    brands.Add(brand);
                }
            }
        }

        private static string ChooseBrand(List<string> brands)
        {
            var broadcast = Filter(brands, IsBroadcast);
            if (broadcast.Count == 1)
            {
                return broadcast[0];
            }
            if (broadcast.Count > 1)
            {
                return null;
            }

            var syndication = Filter(brands, b => string.Equals(b, "syndication", StringComparison.OrdinalIgnoreCase));
            if (syndication.Count == 1 && brands.Count == 1)
            {
                return syndication[0];
            }

            var primary = new List<string>();
            foreach (var brand in brands)
            {
                if (!LaterHomes.Contains(brand) && !Contains(primary, brand))
                {
                    primary.Add(brand);
                }
            }
            if (primary.Count == 1)
            {
                return primary[0];
            }
            if (primary.Count == 0 && brands.Count == 1)
            {
                return brands[0];
            }
            if (syndication.Count == 1)
            {
                return "syndication";
            }
            return null;
        }

        private static List<string> Filter(List<string> brands, Func<string, bool> keep)
        {
            var kept = new List<string>();
            foreach (var brand in brands)
            {
                if (keep(brand))
                {
                    kept.Add(brand);
                }
            }
            return kept;
        }

        private static bool IsBroadcast(string brand)
        {
            return string.Equals(brand, "abc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "nbc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "cbs", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "fox", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "cw", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "upn", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "wb", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "pbs", StringComparison.OrdinalIgnoreCase);
        }

        private static SeriesCarriageKind KindForBrand(string brand)
        {
            if (string.Equals(brand, "pbs", StringComparison.OrdinalIgnoreCase))
            {
                return SeriesCarriageKind.PublicTelevision;
            }
            if (IsBroadcast(brand) && !string.Equals(brand, "pbs", StringComparison.OrdinalIgnoreCase))
            {
                return SeriesCarriageKind.NetworkPrimetime;
            }
            if (string.Equals(brand, "syndication", StringComparison.OrdinalIgnoreCase))
            {
                return SeriesCarriageKind.FirstRunSyndication;
            }
            if (string.Equals(brand, "paramount_plus", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "disney_plus", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "netflix", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "hulu", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "peacock", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "apple_tv", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "prime_video", StringComparison.OrdinalIgnoreCase)
                || string.Equals(brand, "hbo_max", StringComparison.OrdinalIgnoreCase))
            {
                return SeriesCarriageKind.StreamingOriginal;
            }
            return SeriesCarriageKind.CableOriginal;
        }

        private static SeriesOrigin Unknown(string source)
        {
            return new SeriesOrigin { Kind = SeriesCarriageKind.Unknown, Source = source };
        }

        private static bool HasProviderId(LiveTvContentItem item)
        {
            return !string.IsNullOrEmpty(FirstProviderId(item));
        }

        private static string FirstProviderId(LiveTvContentItem item)
        {
            if (item == null || item.ProviderIds == null)
            {
                return null;
            }
            foreach (var key in new[] { "Tvdb", "Imdb", "Tmdb", "TvRage" })
            {
                string value;
                if (item.ProviderIds.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value))
                {
                    return key.ToLowerInvariant() + ":" + value.Trim();
                }
            }
            foreach (var kv in item.ProviderIds)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                {
                    return kv.Key.Trim().ToLowerInvariant() + ":" + kv.Value.Trim();
                }
            }
            return null;
        }

        private static bool Contains(List<string> brands, string brand)
        {
            foreach (var item in brands)
            {
                if (string.Equals(item, brand, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
