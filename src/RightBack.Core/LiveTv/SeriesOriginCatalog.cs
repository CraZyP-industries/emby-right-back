using System;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>How a series first reached viewers. Used by <see cref="ChannelProgrammingFit"/>.</summary>
    public enum SeriesCarriageKind
    {
        Unknown = 0,
        NetworkPrimetime = 1,
        FirstRunSyndication = 2,
        PublicTelevision = 3,
        CableOriginal = 4,
        StreamingOriginal = 5
    }

    /// <summary>Resolved first-run home of a series.</summary>
    public sealed class SeriesOrigin
    {
        public SeriesCarriageKind Kind { get; set; }

        /// <summary>Primary canonical brand, for example "abc", "pbs", "disney_channel", "paramount_plus".</summary>
        public string Brand { get; set; }

        /// <summary>Every original network or brand. A primetime show may list more than one, for example CBS and ABC.</summary>
        public List<string> Brands { get; set; } = new List<string>();

        /// <summary>Extra channels that may carry a Disney-produced or otherwise brand-owned title.</summary>
        public List<string> AlsoOnBrands { get; set; } = new List<string>();

        public int? MinYear { get; set; }

        public int? MaxYear { get; set; }

        public string Source { get; set; }

        public bool MatchesBrand(string brand)
        {
            if (string.IsNullOrWhiteSpace(brand))
            {
                return false;
            }
            if (ContainsBrand(Brands, brand) || ContainsBrand(AlsoOnBrands, brand))
            {
                return true;
            }
            return string.Equals(Brand, brand, StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsBrand(List<string> brands, string brand)
        {
            if (brands == null)
            {
                return false;
            }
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

    /// <summary>
    /// Built-in series origins and studio-to-brand maps. Edit the tables in this file to change the interpretation
    /// of PBS-appropriate shows and streaming originals. Title keys are stored normalized
    /// (<see cref="SeriesTitleNormalizer"/>). Year-ranged rows disambiguate reused titles.
    /// </summary>
    public static class SeriesOriginCatalog
    {
        private static readonly Dictionary<string, List<SeriesOrigin>> ByTitle = new Dictionary<string, List<SeriesOrigin>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> StudioBrands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static SeriesOriginCatalog()
        {
            // Network series. Saturday-morning network cartoons use the same original-network rule.
            AddYears(SeriesCarriageKind.NetworkPrimetime, 1964, 1966, new[] { "abc" }, null,
                "The Addams Family", "Addams Family");
            // Hanna-Barbera animated series. ABC Saturday morning, September 12, 1992 – November 6, 1993;
            // it stayed on ABC until January 1995. Not first-run syndication.
            AddYears(SeriesCarriageKind.NetworkPrimetime, 1992, 1995, new[] { "abc" }, null,
                "The Addams Family", "Addams Family");
            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "abc" },
                "Full House", "Roseanne", "The Drew Carey Show", "Drew Carey Show",
                "The Adventures of Ozzie and Harriet", "Ozzie and Harriet", "Ozzie & Harriet",
                "Kung Fu", "Happy Days", "Laverne and Shirley", "Who's the Boss", "Growing Pains",
                "Home Improvement", "Boy Meets World", "Perfect Strangers", "Dinosaurs", "Ellen",
                "Baby Talk");
            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "abc", "cbs" },
                "Family Matters", "Step by Step");
            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "cbs", "abc" },
                "Leave It to Beaver");
            AddYears(SeriesCarriageKind.NetworkPrimetime, 1984, 1991, new[] { "cbs" }, null,
                "Muppet Babies");
            AddYears(SeriesCarriageKind.CableOriginal, 2018, 2022, new[] { "disney_channel" }, new[] { "disney_junior" },
                "Muppet Babies");

            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "nbc" },
                "Night Court", "seaQuest DSV", "seaQuest", "Little House on the Prairie", "Little House",
                "I Dream of Jeannie", "Cheers", "Friends", "Seinfeld", "The Cosby Show", "Cosby Show",
                "Family Ties", "The Golden Girls", "Golden Girls", "Saved by the Bell", "Knight Rider",
                "Miami Vice", "Highway to Heaven", "Quantum Leap",
                "Star Trek", "Star Trek The Original Series", "Star Trek: The Original Series", "Star Trek TOS",
                "Star Trek The Animated Series", "Star Trek: The Animated Series", "Star Trek TAS");
            // NBC 1985-89, ABC 1989-90, then first-run syndication on The Disney Afternoon. Disney-produced.
            Add(SeriesCarriageKind.FirstRunSyndication, new[] { "syndication", "nbc", "abc" }, new[] { "disney_channel" },
                "Adventures of the Gummi Bears", "Disney's Adventures of the Gummi Bears", "Gummi Bears");

            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "cbs" },
                "The Beverly Hillbillies", "Beverly Hillbillies", "The Dick Van Dyke Show", "Dick Van Dyke Show",
                "MASH", "M*A*S*H", "Murder She Wrote", "Murder, She Wrote", "Gunsmoke", "Hawaii Five-O",
                "Magnum PI", "Magnum, P.I.", "Touched by an Angel", "Everybody Loves Raymond",
                "The Andy Griffith Show", "Andy Griffith Show", "The Dukes of Hazzard", "Dukes of Hazzard");
            // CBS 1955-60 and 1962-65, NBC 1960-62. One series, two original networks.
            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "cbs", "nbc" },
                "Alfred Hitchcock Presents", "The Alfred Hitchcock Hour", "Alfred Hitchcock Hour");
            AddYears(SeriesCarriageKind.NetworkPrimetime, 1959, 1964, new[] { "cbs" }, null,
                "The Twilight Zone", "Twilight Zone");
            AddYears(SeriesCarriageKind.FirstRunSyndication, 1985, 1989, new[] { "syndication" }, null,
                "The Twilight Zone", "Twilight Zone");
            AddYears(SeriesCarriageKind.NetworkPrimetime, 2002, 2003, new[] { "upn" }, null,
                "The Twilight Zone", "Twilight Zone");

            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "fox" },
                "The X-Files", "X-Files", "The Simpsons", "Simpsons", "Married with Children",
                "Beverly Hills 90210", "Melrose Place", "In Living Color", "Cops", "America's Most Wanted",
                "Power Rangers", "Mighty Morphin Power Rangers", "Mighty Morphin' Power Rangers");
            AddYears(SeriesCarriageKind.NetworkPrimetime, 2003, 2009, new[] { "fox", "cw" }, null,
                "Teenage Mutant Ninja Turtles", "TMNT", "Teenage Mutant Ninja Turtles 2003");

            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "cw" },
                "Gossip Girl", "Jane the Virgin");
            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "wb", "cw" },
                "Smallville", "Supernatural");
            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "wb" },
                "Superman The Animated Series", "Superman: The Animated Series");
            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "upn" },
                "Star Trek Voyager", "Star Trek: Voyager",
                "Star Trek Enterprise", "Star Trek: Enterprise");

            // First-run syndication: any commercial channel.
            Add(SeriesCarriageKind.FirstRunSyndication, new[] { "syndication" },
                "Hercules", "Hercules The Legendary Journeys", "Hercules: The Legendary Journeys",
                "Xena", "Xena Warrior Princess", "Xena: Warrior Princess",
                "Star Trek The Next Generation", "Star Trek: The Next Generation", "Star Trek TNG", "Star Trek: TNG", "TNG",
                "Star Trek Deep Space Nine", "Star Trek: Deep Space Nine", "DS9",
                "G.I. Joe", "GI Joe", "G.I. Joe A Real American Hero",
                "American Gladiators", "Baywatch", "Wheel of Fortune", "Jeopardy", "Jeopardy!",
                "The Outer Limits", "Friday the 13th The Series", "The Centurions", "Centurions",
                "Lucky Luke");
            AddYears(SeriesCarriageKind.FirstRunSyndication, 1987, 1996, new[] { "syndication" }, null,
                "Teenage Mutant Ninja Turtles", "TMNT", "Teenage Mutant Ninja Turtles 1987");
            AddYears(SeriesCarriageKind.FirstRunSyndication, 1986, 1990, new[] { "syndication" }, null,
                "Teen Wolf");
            AddYears(SeriesCarriageKind.FirstRunSyndication, 1987, 1990, new[] { "syndication" }, new[] { "disney_channel" },
                "DuckTales", "Duck Tales");
            AddYears(SeriesCarriageKind.CableOriginal, 2017, 2021, new[] { "disney_channel" }, new[] { "disney_xd" },
                "DuckTales", "Duck Tales");
            Add(SeriesCarriageKind.FirstRunSyndication, new[] { "syndication" }, new[] { "disney_channel" },
                "TaleSpin", "Chip n Dale Rescue Rangers", "Chip 'n Dale Rescue Rangers",
                "Darkwing Duck", "Gargoyles", "Goof Troop");

            // PBS / public television.
            Add(SeriesCarriageKind.PublicTelevision, new[] { "pbs" },
                "Sesame Street", "Mister Rogers Neighborhood", "Mister Rogers' Neighborhood", "Mr Rogers Neighborhood",
                "Arthur", "Barney and Friends", "Reading Rainbow", "The Magic School Bus", "Magic School Bus",
                "Nature", "Nova", "Masterpiece", "Masterpiece Theatre", "Masterpiece Theater",
                "Washington Week", "PBS NewsHour", "NewsHour", "Frontline", "American Experience",
                "This Old House", "The Joy of Painting", "Joy of Painting", "Antiques Roadshow",
                "Where in the World is Carmen Sandiego", "Where in Time is Carmen Sandiego",
                "The Electric Company", "Electric Company", "Zoom", "Cyberchase", "Curious George",
                "Wild Kratts", "Odd Squad", "Daniel Tiger's Neighborhood", "Daniel Tigers Neighborhood");

            // Cable originals.
            Add(SeriesCarriageKind.CableOriginal, new[] { "disney_channel" },
                "Kim Possible", "Lizzie McGuire", "That's So Raven", "Hannah Montana", "Phineas and Ferb",
                "Gravity Falls", "Good Luck Charlie", "The Suite Life of Zack and Cody",
                "Suite Life of Zack and Cody", "Even Stevens");
            Add(SeriesCarriageKind.NetworkPrimetime, new[] { "abc" }, new[] { "disney_channel" },
                "Recess");
            Add(SeriesCarriageKind.CableOriginal, new[] { "nickelodeon" },
                "Nickelodeon Arcade", "Nick Arcade", "Rugrats", "Doug", "Doug Nick", "The Ren and Stimpy Show",
                "Ren and Stimpy", "SpongeBob SquarePants", "Spongebob Squarepants", "Hey Arnold",
                "The Amanda Show", "All That", "Kenan and Kel", "iCarly", "Drake and Josh");
            Add(SeriesCarriageKind.CableOriginal, new[] { "cartoon_network" },
                "Dexter's Laboratory", "Dexters Laboratory", "The Powerpuff Girls", "Powerpuff Girls",
                "Johnny Bravo", "Courage the Cowardly Dog", "Ed Edd n Eddy", "Ed, Edd n Eddy",
                "Samurai Jack", "Foster's Home for Imaginary Friends",
                "Batman The Brave and the Bold", "Batman: The Brave and the Bold",
                "Neon Genesis Evangelion", "Evangelion");
            Add(SeriesCarriageKind.CableOriginal, new[] { "syfy" },
                "Dominion Tank Police", "Dominion");
            Add(SeriesCarriageKind.CableOriginal, new[] { "mtv" },
                "The Real World", "Real World", "Beavis and Butt-Head", "Beavis and Butthead", "TRL", "Daria");
            AddYears(SeriesCarriageKind.CableOriginal, 2011, 2017, new[] { "mtv" }, null,
                "Teen Wolf");
            Add(SeriesCarriageKind.CableOriginal, new[] { "hbo" },
                "Boardwalk Empire", "Tales from the Crypt", "Tales From the Crypt");

            // Streaming originals: only the owning brand's channel.
            Add(SeriesCarriageKind.StreamingOriginal, new[] { "paramount_plus" },
                "Star Trek Lower Decks", "Star Trek: Lower Decks", "Lower Decks",
                "Star Trek Picard", "Star Trek: Picard", "Star Trek Discovery", "Star Trek: Discovery",
                "Star Trek Short Treks", "Star Trek: Short Treks", "Short Treks",
                "Star Trek Strange New Worlds", "Star Trek: Strange New Worlds", "Strange New Worlds",
                "Star Trek Prodigy", "Star Trek: Prodigy",
                "Halo", "Evil");
            Add(SeriesCarriageKind.StreamingOriginal, new[] { "disney_plus" },
                "The Mandalorian", "Mandalorian", "WandaVision", "Loki", "Andor", "The Book of Boba Fett");
            Add(SeriesCarriageKind.StreamingOriginal, new[] { "netflix" },
                "Stranger Things", "The Crown", "House of Cards", "Orange is the New Black");
            Add(SeriesCarriageKind.StreamingOriginal, new[] { "hulu" },
                "The Handmaid's Tale", "Handmaids Tale", "Only Murders in the Building");

            // US airings of the 2002 Top Gear series were cable (Discovery, later BBC America), not local broadcast.
            Add(SeriesCarriageKind.CableOriginal, new[] { "discovery" },
                "Top Gear", "Top Gear 2002");

            MapStudio("abc", "abc", "american broadcasting company", "abc television");
            MapStudio("nbc", "nbc", "national broadcasting company", "nbc television");
            MapStudio("cbs", "cbs", "cbs television", "columbia broadcasting");
            MapStudio("fox", "fox", "fox broadcasting", "fox television", "20th television", "20th century fox television");
            MapStudio("cw", "cw", "the cw", "cw television");
            MapStudio("upn", "upn");
            MapStudio("wb", "wb", "the wb", "wb television");
            MapStudio("pbs", "pbs", "pbs kids", "public broadcasting", "wnet", "american public television");
            MapStudio("disney_channel", "disney channel", "disney television animation", "disney junior", "disney xd", "walt disney television", "disney");
            MapStudio("disney_plus", "disney+", "disney plus");
            MapStudio("nickelodeon", "nickelodeon", "nick jr", "nicktoons", "nick");
            MapStudio("cartoon_network", "cartoon network", "adult swim", "cartoon network studios");
            MapStudio("paramount_plus", "paramount+", "paramount plus", "cbs all access");
            MapStudio("netflix", "netflix");
            MapStudio("hulu", "hulu");
            MapStudio("hbo", "hbo", "hbo max", "max");
            MapStudio("hbo_max", "hbo max", "max");
            MapStudio("peacock", "peacock");
            MapStudio("apple_tv", "apple tv", "apple tv+", "appletv");
            MapStudio("prime_video", "prime video", "amazon prime video", "amazon");
            MapStudio("mtv", "mtv");
            MapStudio("syfy", "syfy", "sci-fi", "sci fi", "sci-fi channel", "sci fi channel", "the sci-fi channel");
            MapStudio("discovery", "discovery", "discovery channel");
            MapStudio("bbc", "bbc", "bbc america");
            MapStudio("syndication", "syndication", "first-run syndication", "first run syndication");
            MapStudio("youtube", "youtube");
            MapStudio("abc_family", "abc family", "freeform");
            MapStudio("usa_network", "usa network", "usa");
        }

        public static SeriesOrigin FindByTitle(string seriesName, string title)
        {
            return FindByTitle(seriesName, title, null);
        }

        public static SeriesOrigin FindByTitle(string seriesName, string title, int? year)
        {
            var seriesHit = FindKey(SeriesTitleNormalizer.Normalize(seriesName), year);
            if (seriesHit != null)
            {
                return Clone(seriesHit, "catalog-series");
            }
            var titleHit = FindKey(SeriesTitleNormalizer.Normalize(title), year);
            return titleHit != null ? Clone(titleHit, "catalog-title") : null;
        }

        public static string BrandFromStudio(string studio)
        {
            if (string.IsNullOrWhiteSpace(studio))
            {
                return null;
            }
            var key = SeriesTitleNormalizer.Normalize(studio);
            string brand;
            if (StudioBrands.TryGetValue(studio.Trim(), out brand) || StudioBrands.TryGetValue(key, out brand))
            {
                return brand;
            }
            string best = null;
            int bestLen = 0;
            foreach (var kv in StudioBrands)
            {
                var candidate = SeriesTitleNormalizer.Normalize(kv.Key);
                if (candidate.Length < 3 || candidate.Length <= bestLen)
                {
                    continue;
                }
                if (key == candidate || ContainsWholePhrase(key, candidate))
                {
                    best = kv.Value;
                    bestLen = candidate.Length;
                }
            }
            return best;
        }

        public static IEnumerable<SeriesOrigin> AllEntries
        {
            get
            {
                foreach (var list in ByTitle.Values)
                {
                    foreach (var origin in list)
                    {
                        yield return origin;
                    }
                }
            }
        }

        private static SeriesOrigin FindKey(string key, int? year)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }
            List<SeriesOrigin> list;
            if (!ByTitle.TryGetValue(key, out list) || list == null || list.Count == 0)
            {
                return null;
            }
            if (year.HasValue)
            {
                SeriesOrigin ranged = null;
                SeriesOrigin open = null;
                foreach (var origin in list)
                {
                    if (origin.MinYear.HasValue || origin.MaxYear.HasValue)
                    {
                        if ((!origin.MinYear.HasValue || year.Value >= origin.MinYear.Value)
                            && (!origin.MaxYear.HasValue || year.Value <= origin.MaxYear.Value))
                        {
                            ranged = origin;
                        }
                    }
                    else if (open == null)
                    {
                        open = origin;
                    }
                }
                return ranged ?? open;
            }
            if (list.Count == 1)
            {
                return list[0];
            }
            // No year: use the earliest incarnation so a reused title stays classified.
            SeriesOrigin earliest = list[0];
            foreach (var origin in list)
            {
                int originYear = origin.MinYear ?? int.MaxValue;
                int earliestYear = earliest.MinYear ?? int.MaxValue;
                if (originYear < earliestYear)
                {
                    earliest = origin;
                }
            }
            return earliest;
        }

        private static void Add(SeriesCarriageKind kind, string[] brands, params string[] titles)
        {
            Add(kind, brands, null, titles);
        }

        private static void Add(SeriesCarriageKind kind, string[] brands, string[] alsoOn, params string[] titles)
        {
            AddYears(kind, null, null, brands, alsoOn, titles);
        }

        private static void AddYears(SeriesCarriageKind kind, int? minYear, int? maxYear, string[] brands, string[] alsoOn, params string[] titles)
        {
            foreach (var title in titles)
            {
                var key = SeriesTitleNormalizer.Normalize(title);
                if (key.Length == 0)
                {
                    continue;
                }
                List<SeriesOrigin> list;
                if (!ByTitle.TryGetValue(key, out list))
                {
                    list = new List<SeriesOrigin>();
                    ByTitle[key] = list;
                }
                var brandList = brands != null ? new List<string>(brands) : new List<string>();
                list.Add(new SeriesOrigin
                {
                    Kind = kind,
                    Brand = brandList.Count > 0 ? brandList[0] : null,
                    Brands = brandList,
                    AlsoOnBrands = alsoOn != null ? new List<string>(alsoOn) : new List<string>(),
                    MinYear = minYear,
                    MaxYear = maxYear,
                    Source = "catalog"
                });
            }
        }

        private static void MapStudio(string brand, params string[] names)
        {
            foreach (var name in names)
            {
                StudioBrands[name] = brand;
                var normalized = SeriesTitleNormalizer.Normalize(name);
                if (normalized.Length > 0)
                {
                    StudioBrands[normalized] = brand;
                }
            }
        }

        private static SeriesOrigin Clone(SeriesOrigin origin, string source)
        {
            return new SeriesOrigin
            {
                Kind = origin.Kind,
                Brand = origin.Brand,
                Brands = origin.Brands != null ? new List<string>(origin.Brands) : new List<string>(),
                AlsoOnBrands = origin.AlsoOnBrands != null ? new List<string>(origin.AlsoOnBrands) : new List<string>(),
                MinYear = origin.MinYear,
                MaxYear = origin.MaxYear,
                Source = source
            };
        }

        private static bool ContainsWholePhrase(string haystack, string phrase)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(phrase))
            {
                return false;
            }
            int start = 0;
            while (start <= haystack.Length - phrase.Length)
            {
                int at = haystack.IndexOf(phrase, start, StringComparison.Ordinal);
                if (at < 0)
                {
                    return false;
                }
                bool leftOk = at == 0 || haystack[at - 1] == ' ';
                int end = at + phrase.Length;
                bool rightOk = end == haystack.Length || haystack[end] == ' ';
                if (leftOk && rightOk)
                {
                    return true;
                }
                start = at + 1;
            }
            return false;
        }
    }
}
