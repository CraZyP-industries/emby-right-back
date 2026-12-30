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

        /// <summary>Canonical brand, for example "abc", "pbs", "disney_channel", "paramount_plus". Null when unknown.</summary>
        public string Brand { get; set; }

        public string Source { get; set; }
    }

    /// <summary>
    /// Built-in series origins and studio-to-brand maps. Edit the tables in this file to change the interpretation
    /// of PBS-appropriate shows and streaming originals. Title keys are stored normalized
    /// (<see cref="SeriesTitleNormalizer"/>).
    /// </summary>
    public static class SeriesOriginCatalog
    {
        private static readonly Dictionary<string, SeriesOrigin> ByTitle = new Dictionary<string, SeriesOrigin>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> StudioBrands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static SeriesOriginCatalog()
        {
            // Network primetime: stays on the original broadcast network.
            Add(SeriesCarriageKind.NetworkPrimetime, "abc",
                "Full House", "Roseanne", "Family Matters", "The Drew Carey Show", "Drew Carey Show",
                "Step by Step", "The Adventures of Ozzie and Harriet", "Ozzie and Harriet", "Ozzie & Harriet",
                "Kung Fu", "Happy Days", "Laverne and Shirley", "Who's the Boss", "Growing Pains",
                "Home Improvement", "Boy Meets World", "Perfect Strangers", "Dinosaurs", "Ellen");
            Add(SeriesCarriageKind.NetworkPrimetime, "nbc",
                "Night Court", "seaQuest DSV", "seaQuest", "Little House on the Prairie", "Little House",
                "I Dream of Jeannie", "Cheers", "Friends", "Seinfeld", "The Cosby Show", "Cosby Show",
                "Family Ties", "The Golden Girls", "Golden Girls", "Saved by the Bell", "Knight Rider",
                "Miami Vice", "Highway to Heaven", "Quantum Leap");
            Add(SeriesCarriageKind.NetworkPrimetime, "cbs",
                "The Beverly Hillbillies", "Beverly Hillbillies", "The Dick Van Dyke Show", "Dick Van Dyke Show",
                "Leave It to Beaver", "MASH", "M*A*S*H", "The Twilight Zone", "Twilight Zone",
                "Murder She Wrote", "Murder, She Wrote", "Gunsmoke", "Hawaii Five-O", "Magnum PI", "Magnum, P.I.",
                "Touched by an Angel", "Everybody Loves Raymond", "The Andy Griffith Show", "Andy Griffith Show");
            Add(SeriesCarriageKind.NetworkPrimetime, "fox",
                "The X-Files", "X-Files", "The Simpsons", "Simpsons", "Married with Children",
                "Beverly Hills 90210", "Melrose Place", "In Living Color", "Cops", "America's Most Wanted",
                "Power Rangers", "Mighty Morphin Power Rangers", "Mighty Morphin' Power Rangers");
            Add(SeriesCarriageKind.NetworkPrimetime, "cw",
                "Gossip Girl", "Smallville", "Supernatural", "Jane the Virgin");

            // First-run syndication: any commercial channel.
            Add(SeriesCarriageKind.FirstRunSyndication, "syndication",
                "Hercules", "Hercules The Legendary Journeys", "Hercules: The Legendary Journeys",
                "Xena", "Xena Warrior Princess", "Xena: Warrior Princess",
                "Star Trek The Next Generation", "Star Trek: The Next Generation", "Star Trek TNG", "TNG",
                "Star Trek Deep Space Nine", "Star Trek: Deep Space Nine", "DS9",
                "Teenage Mutant Ninja Turtles", "TMNT", "G.I. Joe", "GI Joe", "G.I. Joe A Real American Hero",
                "American Gladiators", "Baywatch", "Wheel of Fortune", "Jeopardy", "Jeopardy!",
                "Star Trek", "The Outer Limits", "Friday the 13th The Series",
                "Teen Wolf", "Alfred Hitchcock Presents", "Top Gear");

            // PBS / public television.
            Add(SeriesCarriageKind.PublicTelevision, "pbs",
                "Sesame Street", "Mister Rogers Neighborhood", "Mister Rogers' Neighborhood", "Mr Rogers Neighborhood",
                "Arthur", "Barney and Friends", "Reading Rainbow", "The Magic School Bus", "Magic School Bus",
                "Nature", "Nova", "Masterpiece", "Masterpiece Theatre", "Masterpiece Theater",
                "Washington Week", "PBS NewsHour", "NewsHour", "Frontline", "American Experience",
                "This Old House", "The Joy of Painting", "Joy of Painting", "Antiques Roadshow",
                "Where in the World is Carmen Sandiego", "Where in Time is Carmen Sandiego",
                "The Electric Company", "Electric Company", "Zoom", "Cyberchase", "Curious George",
                "Wild Kratts", "Odd Squad", "Daniel Tiger's Neighborhood", "Daniel Tigers Neighborhood");

            // Cable originals.
            Add(SeriesCarriageKind.CableOriginal, "disney_channel",
                "DuckTales", "Duck Tales", "Muppet Babies", "Kim Possible", "Lizzie McGuire",
                "That's So Raven", "Hannah Montana", "Phineas and Ferb", "Gravity Falls", "Good Luck Charlie",
                "The Suite Life of Zack and Cody", "Suite Life of Zack and Cody", "Even Stevens",
                "Recess", "Doug", "TaleSpin", "Chip n Dale Rescue Rangers", "Chip 'n Dale Rescue Rangers",
                "Darkwing Duck", "Gargoyles", "Goof Troop");
            Add(SeriesCarriageKind.CableOriginal, "nickelodeon",
                "Nickelodeon Arcade", "Nick Arcade", "Rugrats", "Doug Nick", "The Ren and Stimpy Show",
                "Ren and Stimpy", "SpongeBob SquarePants", "Spongebob Squarepants", "Hey Arnold",
                "The Amanda Show", "All That", "Kenan and Kel", "iCarly", "Drake and Josh",
                "Star Trek Prodigy", "Star Trek: Prodigy");
            Add(SeriesCarriageKind.CableOriginal, "cartoon_network",
                "Dexter's Laboratory", "Dexters Laboratory", "The Powerpuff Girls", "Powerpuff Girls",
                "Johnny Bravo", "Courage the Cowardly Dog", "Ed Edd n Eddy", "Ed, Edd n Eddy",
                "Samurai Jack", "Foster's Home for Imaginary Friends");
            Add(SeriesCarriageKind.CableOriginal, "mtv",
                "The Real World", "Real World", "Beavis and Butt-Head", "Beavis and Butthead", "TRL", "Daria");

            // Streaming originals: only the owning brand's channel.
            Add(SeriesCarriageKind.StreamingOriginal, "paramount_plus",
                "Star Trek Lower Decks", "Star Trek: Lower Decks", "Lower Decks",
                "Star Trek Picard", "Star Trek: Picard", "Star Trek Discovery", "Star Trek: Discovery",
                "Halo", "Evil");
            Add(SeriesCarriageKind.StreamingOriginal, "disney_plus",
                "The Mandalorian", "Mandalorian", "WandaVision", "Loki", "Andor", "The Book of Boba Fett");
            Add(SeriesCarriageKind.StreamingOriginal, "netflix",
                "Stranger Things", "The Crown", "House of Cards", "Orange is the New Black");
            Add(SeriesCarriageKind.StreamingOriginal, "hulu",
                "The Handmaid's Tale", "Handmaids Tale", "Only Murders in the Building");

            MapStudio("abc", "abc", "american broadcasting company", "abc television");
            MapStudio("nbc", "nbc", "national broadcasting company", "nbc television");
            MapStudio("cbs", "cbs", "cbs television", "columbia broadcasting");
            MapStudio("fox", "fox", "fox broadcasting", "fox television", "20th television", "20th century fox television");
            MapStudio("cw", "cw", "the cw", "cw television");
            MapStudio("pbs", "pbs", "pbs kids", "public broadcasting", "wnet", "american public television");
            MapStudio("disney_channel", "disney channel", "disney television animation", "disney junior", "disney xd", "walt disney television", "disney");
            MapStudio("disney_plus", "disney+", "disney plus");
            MapStudio("nickelodeon", "nickelodeon", "nick jr", "nicktoons", "nick");
            MapStudio("cartoon_network", "cartoon network", "adult swim", "cartoon network studios");
            MapStudio("paramount_plus", "paramount+", "paramount plus");
            MapStudio("netflix", "netflix");
            MapStudio("hulu", "hulu");
            MapStudio("hbo", "hbo", "hbo max", "max");
            MapStudio("mtv", "mtv");
            MapStudio("syndication", "syndication", "first-run syndication", "first run syndication");
        }

        public static SeriesOrigin FindByTitle(string seriesName, string title)
        {
            SeriesOrigin origin;
            var seriesKey = SeriesTitleNormalizer.Normalize(seriesName);
            if (seriesKey.Length > 0 && ByTitle.TryGetValue(seriesKey, out origin))
            {
                return Clone(origin, "catalog-series");
            }
            var titleKey = SeriesTitleNormalizer.Normalize(title);
            if (titleKey.Length > 0 && ByTitle.TryGetValue(titleKey, out origin))
            {
                return Clone(origin, "catalog-title");
            }
            return null;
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

        public static IReadOnlyDictionary<string, SeriesOrigin> Entries => ByTitle;

        private static void Add(SeriesCarriageKind kind, string brand, params string[] titles)
        {
            foreach (var title in titles)
            {
                var key = SeriesTitleNormalizer.Normalize(title);
                if (key.Length == 0)
                {
                    continue;
                }
                ByTitle[key] = new SeriesOrigin { Kind = kind, Brand = brand, Source = "catalog" };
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
            return new SeriesOrigin { Kind = origin.Kind, Brand = origin.Brand, Source = source };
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
