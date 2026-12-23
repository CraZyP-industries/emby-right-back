using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RightBack.Core.Filler
{
    /// <summary>What is known about one clip without opening the file.</summary>
    public sealed class ShowPromoCandidate
    {
        public string Path { get; set; }

        /// <summary>Emby's title. Often the file name, sometimes corrected by hand.</summary>
        public string Name { get; set; }

        public string Overview { get; set; }

        public IEnumerable<string> Tags { get; set; }

        /// <summary>The clip sits in a promos folder.</summary>
        public bool InPromoFolder { get; set; }

        public double DurationSeconds { get; set; }
    }

    /// <summary>
    /// Titles of real shows and movies: everything in the Emby library, then the titles of the built-in promo list.
    /// </summary>
    public sealed class KnownTitles
    {
        private static readonly Regex YearSuffix = new Regex(@"\s*\((?:19|20)\d\d\)\s*$", RegexOptions.CultureInvariant);

        private readonly Dictionary<string, string> _titles = new Dictionary<string, string>(StringComparer.Ordinal);

        public KnownTitles(IEnumerable<string> libraryTitles)
        {
            foreach (var title in libraryTitles ?? new string[0])
            {
                Add(title, title);
                Add(YearSuffix.Replace(title ?? string.Empty, string.Empty), title);
            }
            foreach (var title in ShowPromoCatalog.BuiltInTitles)
            {
                var key = ShowPromoCatalog.Normalize(title);
                if (!_titles.ContainsKey(key))
                {
                    _titles[key] = title;
                }
            }
        }

        private void Add(string name, string title)
        {
            var key = ShowPromoCatalog.Normalize(name);
            if (key.Length == 0)
            {
                return;
            }
            string other;
            if (_titles.TryGetValue(key, out other) && ShowPromoCatalog.Normalize(other) != ShowPromoCatalog.Normalize(title))
            {
                // Two shows with this name, such as "Battlestar Galactica (1978)" and "(2003)". Better no answer than the wrong one.
                _titles[key] = null;
                return;
            }
            _titles[key] = title;
        }

        /// <summary>The title as the library spells it, or null when it is unknown or ambiguous.</summary>
        public string Find(string text)
        {
            string title;
            return _titles.TryGetValue(ShowPromoCatalog.Normalize(text), out title) ? title : null;
        }
    }

    /// <summary>
    /// Decides from names and metadata whether a clip promotes exactly one TV show or movie. A tagged clip leaves the ordinary
    /// breaks, so every doubt ends in "no": compilations, blocks, station promos and product ads are never tagged.
    /// A name has to say "promo", "trailer" or similar, and either name a known show or movie, or say itself that it is
    /// about one ("movie promo", "series premiere").
    /// </summary>
    public static class ShowPromoDetector
    {
        /// <summary>Longer clips are reels, not one promo.</summary>
        public const double MaxSeconds = 240;

        private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

        private static readonly Regex Extension = new Regex(@"(?:_512kb)?(?:\.ia)?\.[a-z0-9]{2,5}$", Options);
        private static readonly Regex SiteIdPrefix = new Regex(@"^(?=\S*[\d_]|\S*[a-z][A-Z]\S*[a-z][A-Z])[\w-]{11}\s+-\s+", RegexOptions.CultureInvariant);
        private static readonly Regex SiteIdSuffix = new Regex(@"-(?=[\w-]*\d)(?=[\w-]*[a-z])(?=[\w-]*[A-Z])[\w-]{11}$", RegexOptions.CultureInvariant);
        private static readonly Regex Brackets = new Regex(@"\([^()]*\)|\[[^\[\]]*\]", Options);
        private static readonly Regex Holiday = new Regex(@"(?:fourth|4th)[\s_-]+of[\s_-]+july|new[\s_-]+year'?s?(?:[\s_-]+(?:eve|day))?", Options);
        private static readonly Regex Token = new Regex(@"(?:\p{L}[.*]){2,}(?:\p{L}(?![\p{L}\p{N}]))?|[\p{L}\p{M}\p{N}]+(?:['’][\p{L}\p{N}]+)*|&|\s-\s|[|｜⧸/]", RegexOptions.CultureInvariant);
        private static readonly Regex Camel = new Regex(@"(?<=\p{Ll})(?=[\p{Lu}\d])|(?<=\d)(?=\p{Lu})", RegexOptions.CultureInvariant);
        private static readonly Regex EpisodeCode = new Regex(@"^s\d{1,2}e\d{1,3}$", Options);
        private static readonly Regex CallSign = new Regex(@"^[WK][A-Z]{2,3}$", RegexOptions.CultureInvariant);
        private static readonly Regex Number = new Regex(@"^\d+(?:s|st|nd|rd|th|am|pm|p|i|k|fps)?$", Options);
        private static readonly Regex Year = new Regex(@"^(?:19|20)\d\d$", Options);
        private static readonly Regex OverviewPromo = new Regex(@"\b(?:promo|trailer|teaser|preview|(?:promotional|tv) (?:spot|clip|ad|announcement))\b[^.;\n]{0,25}? (?:for|of) (?<rest>[^.;,\n()]{2,80})", Options);

        private static readonly string[][] Cues = Phrases("promo", "promotional", "trailer", "teaser", "preview", "tv spot", "sneak peek", "coming soon", "coming attraction",
            "next time on", "next week on", "next on");

        /// <summary>Words that say a promo is about one show or movie, even when its title is not known here.</summary>
        private static readonly string[][] OneProgram = Phrases("trailer", "movie", "film", "sitcom", "miniseries", "mini series", "tv series",
            "series premiere", "series finale", "series return", "season premiere", "season finale");

        private static readonly string[][] Several = Phrases("promos", "trailers", "previews", "teasers", "commercials", "ads", "bumpers", "bumps", "ids", "id's", "idents",
            "promotions", "specials", "movies", "shows", "compilation", "compilations", "collection", "montage", "marathon", "marathons", "lineup", "line up", "block", "blocks",
            "capture", "countdown", "double feature", "triple feature", "promo reel", "anuncios", "comerciales", "station id", "news");

        private static readonly string[][] Products = Phrases("toy", "toys", "doll", "dolls", "game", "games", "figure", "figures", "playset", "cereal", "burger", "burgers", "pizza", "taco",
            "mcdonald's", "mcdonalds", "wendy's", "wendys", "kfc", "pepsi", "coke", "cola", "soda", "beer", "candy", "snack", "restaurant", "vhs", "dvd", "blu ray", "bluray", "video",
            "videos", "videocassette", "cassette", "videotape", "soundtrack", "album", "cd", "record", "records", "book", "books", "magazine", "glasses", "cup", "cups", "sweepstakes", "contest",
            "giveaway", "store", "stores", "sale", "insurance", "bank", "car", "cars", "truck", "trucks", "blockbuster", "happy meal", "theme park", "tickets", "tour", "trailer park", "theater", "theatre", "concession", "concessions", "lobby", "intermission", "drive in", "800");

        /// <summary>Words around a title that are not part of it: networks, dates and broadcast terms.</summary>
        private static readonly string[][] Noise = Phrases("nick at nite", "tv land", "sci fi", "usa network", "cartoon network", "comedy central", "disney channel", "nbc", "abc", "cbs", "fox", "pbs",
            "upn", "wb", "cw", "hbo", "showtime", "cinemax", "tnt", "tbs", "tcm", "amc", "syfy", "nickelodeon", "bet", "mtv", "vh1", "itv", "bbc", "bbc1", "bbc2", "channel", "network", "tv",
            "show", "series", "sitcom", "movie", "film", "comedy", "drama", "premiere", "finale", "season", "episode", "return", "returns", "encore", "presentation", "primetime", "celebration",
            "interstitial", "special", "clip", "spot", "ad", "commercial", "short", "long", "official", "original", "theatrical", "final", "new", "guest star", "guest stars", "time slot change", "classic", "vintage", "retro", "rare", "trimmed",
            "hd", "hq", "sd", "uhd", "full", "version", "for", "on", "at", "from", "by", "this", "next", "week", "tonight", "tomorrow", "tonight's", "today", "coming", "soon", "only",
            "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday", "mon", "tue", "wed", "thu", "fri", "sat", "sun", "mondays", "tuesdays", "wednesdays", "thursdays",
            "fridays", "saturdays", "sundays", "night", "nights", "morning", "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november",
            "december", "jan", "feb", "mar", "apr", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec", "halloween", "christmas", "xmas", "thanksgiving", "easter", "holiday");

        /// <summary>Not enough for a title on their own.</summary>
        private static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a", "an", "the", "of", "in", "and", "&", "to", "with", "your", "our", "you", "we", "is", "are", "all", "more", "free", "great", "big", "best", "weekend", "week", "summer", "winter",
            "fall", "spring", "upcoming", "station", "sports", "sport", "weather", "cartoon", "cartoons", "kids", "family", "guest", "host", "star", "stars", "feature", "late", "early", "afternoon",
            "local", "news", "home", "it", "party", "event", "month", "day", "time", "action", "horror", "western", "mystery", "adventure", "thriller", "science", "fiction", "generic", "various", "unknown", "misc", "watch"
        };

        private sealed class Word
        {
            public string Text;
            public int Segment;
            public bool Noise;
        }

        /// <summary>The promoted title, or null. <paramref name="reason"/> says why.</summary>
        public static string Detect(ShowPromoCandidate clip, KnownTitles known, out string reason)
        {
            var listed = ShowPromoCatalog.TitleFromPath(clip.Path);
            if (listed != null)
            {
                reason = "In the reviewed list.";
                return listed;
            }
            if (clip.DurationSeconds > MaxSeconds)
            {
                reason = "Too long for a single promo.";
                return null;
            }

            bool hinted = clip.InPromoFolder || (clip.Tags ?? new string[0]).Any(t => Words(t).Any(w => Is(w, "promo") || Is(w, "trailer")));
            var fileName = (clip.Path ?? string.Empty).Replace('\\', '/').Split('/').Last();
            var names = new List<string> { Extension.Replace(fileName, string.Empty) };
            if (!string.IsNullOrWhiteSpace(clip.Name) && !names.Contains(clip.Name.Trim()))
            {
                names.Add(clip.Name.Trim());
            }

            string title = null;
            reason = "The name does not promote one known show or movie.";
            foreach (var name in names)
            {
                bool several;
                string why;
                var found = FromName(name, hinted, known, out several, out why);
                if (several)
                {
                    reason = why;
                    return null;
                }
                if (found == null)
                {
                    continue;
                }
                if (title != null && ShowPromoCatalog.Normalize(title) != ShowPromoCatalog.Normalize(found))
                {
                    reason = "The file name and the Emby title name different programs.";
                    return null;
                }
                if (title == null)
                {
                    title = found;
                    reason = why;
                }
            }
            if (title == null && (title = FromOverview(clip.Overview, known)) != null)
            {
                reason = "The description says what it promotes.";
            }
            return title;
        }

        private static string FromName(string name, bool hinted, KnownTitles known, out bool several, out string reason)
        {
            several = false;
            reason = null;
            // archive.org style: <collection>__<file>. The collection says nothing about one file.
            int at = name.LastIndexOf("__", StringComparison.Ordinal);
            if (at >= 0 && name.Substring(at + 2).Any(char.IsLetter))
            {
                name = name.Substring(at + 2);
            }
            name = Extension.Replace(name, m => m.Value.StartsWith("_512", StringComparison.Ordinal) ? string.Empty : m.Value);
            name = SiteIdSuffix.Replace(SiteIdPrefix.Replace(name, string.Empty), string.Empty);
            name = Holiday.Replace(name, " ");
            var asideWords = Tokenize(string.Join(" ", Brackets.Matches(name).Cast<Match>().Select(m => m.Value)));
            name = Brackets.Replace(name, " ");

            var words = Tokenize(name);
            MarkNoise(words);
            var texts = words.Select(w => w.Text).ToList();
            var aside = asideWords.Select(w => w.Text).ToList();
            if (!hinted && !Contains(texts, Cues) && !Contains(aside, Cues))
            {
                return null;
            }
            // Tells "Battlestar Galactica (1978)" from "(2003)".
            var year = aside.FirstOrDefault(t => Year.IsMatch(t));

            // The words between the cues, e.g. [Movie] Promo [Meet the Parents Comedy Film] Trailer [WB WPIX 11].
            var parts = new List<int[]>();
            int start = 0;
            for (int i = 0; i < words.Count;)
            {
                int length = Math.Max(MatchLength(texts, i, Cues), EpisodeCode.IsMatch(texts[i]) ? 1 : 0);
                // "Trailer Park Boys Promo": this trailer belongs to the title.
                int titled = length == 0 ? 0 : Enumerable.Range(1, words.Count - i).Reverse().FirstOrDefault(n => n > length && known.Find(Join(words, i, i + n)) != null);
                if (titled > 0)
                {
                    i += titled;
                    continue;
                }
                if (length == 0)
                {
                    i++;
                    continue;
                }
                parts.Add(new[] { start, i });
                i += length;
                start = i;
            }
            parts.Add(new[] { start, words.Count });

            string match = null;
            int from = 0, to = 0;
            var open = new Queue<int[]>(parts);
            while (open.Count > 0)
            {
                int i, j;
                var part = open.Dequeue();
                var t = LongestKnown(words, part[0], part[1], known, year, out i, out j);
                if (t == null || words.Skip(i).Take(j - i).All(w => w.Noise || Generic.Contains(w.Text)) && match != null)
                {
                    continue;
                }
                // "Full House - Family Matters Promo"
                open.Enqueue(new[] { part[0], i });
                open.Enqueue(new[] { j, part[1] });
                if (match != null && ShowPromoCatalog.Normalize(match) != ShowPromoCatalog.Normalize(t))
                {
                    several = true;
                    reason = "Names more than one show or movie.";
                    return null;
                }
                if (match == null)
                {
                    match = t;
                    from = i;
                    to = j;
                }
            }

            bool titleInBrackets = false;
            if (match == null && words.All(w => w.Noise || MatchLength(new List<string> { w.Text }, 0, Cues) > 0))
            {
                // "1996 WGNT Promo (Star Trek: Deep Space Nine)"
                MarkNoise(asideWords);
                match = LongestKnown(asideWords, 0, asideWords.Count, known, year, out from, out to);
                titleInBrackets = match != null;
            }
            if (titleInBrackets)
            {
                var outside = words;
                words = asideWords;
                asideWords = outside;
                texts = words.Select(w => w.Text).ToList();
                aside = asideWords.Select(w => w.Text).ToList();
            }
            else if (aside.Any(t => EpisodeCode.IsMatch(t)))
            {
                // The rest is an episode title, such as "S5E06 Living Doll".
                aside = aside.Where(t => EpisodeCode.IsMatch(t)).ToList();
            }

            // Words of the title itself do not count: "New Kids on the Block", "Toy Story".
            var rest = texts.Take(from).Concat(texts.Skip(to)).ToList();
            if (Contains(rest, Several) || Contains(aside, Several))
            {
                several = true;
                reason = "A compilation or a block, not one promo.";
                return null;
            }
            if (Contains(rest, Products) || Contains(aside, Products))
            {
                return null;
            }
            // "Trailer" is a movie word, but not in "U-Haul Trailer Commercial".
            var movieWords = texts.Any(t => Is(t, "commercial")) ? rest.Where(t => !Is(t, "trailer")).ToList() : rest;
            bool oneProgram = Contains(movieWords, OneProgram) || Contains(aside, OneProgram) || texts.Concat(aside).Any(t => EpisodeCode.IsMatch(t));
            if (match != null)
            {
                // "Halloween Promo" is about the day, "Halloween Movie Promo" about the movie.
                bool plainWord = words.Skip(from).Take(to - from).All(w => w.Noise || Generic.Contains(w.Text));
                reason = "Names a known show or movie.";
                return plainWord && !oneProgram ? null : match;
            }
            if (!oneProgram)
            {
                return null;
            }
            foreach (var part in parts)
            {
                var t = UnknownTitle(words, part[0], part[1], known, out several);
                if (several)
                {
                    reason = "Names more than one show or movie.";
                    return null;
                }
                if (t != null)
                {
                    reason = "The name says it promotes one show or movie.";
                    return t;
                }
            }
            return null;
        }

        /// <summary>The longest known title that has only noise, or other " - " separated text, on both sides.</summary>
        private static string LongestKnown(List<Word> words, int start, int end, KnownTitles known, string year, out int from, out int to)
        {
            from = to = 0;
            string best = null;
            for (int i = start; i < end; i++)
            {
                if (i > start && words[i].Segment == words[i - 1].Segment && !AllNoise(words, SegmentStart(words, i, start), i))
                {
                    continue;
                }
                for (int j = end; j > i && (best == null || j - i > to - from); j--)
                {
                    if (j < end && words[j].Segment == words[j - 1].Segment && !AllNoise(words, j, SegmentEnd(words, j, end)))
                    {
                        continue;
                    }
                    var text = Join(words, i, j);
                    var t = (year == null ? null : known.Find(text + " " + year)) ?? known.Find(text);
                    if (t != null)
                    {
                        best = t;
                        from = i;
                        to = j;
                        break;
                    }
                }
            }
            return best;
        }

        private static string UnknownTitle(List<Word> words, int start, int end, KnownTitles known, out bool several)
        {
            several = false;
            while (end > start && words[end - 1].Noise) end--;
            if (end <= start)
            {
                return null;
            }
            // Text before the last " - " is a network, a holiday or a collection.
            start = SegmentStart(words, end - 1, start);
            while (start < end && words[start].Noise) start++;
            if (end - start < 1 || end - start > 8 || words.Skip(start).Take(end - start).All(w => w.Noise || Generic.Contains(w.Text)))
            {
                return null;
            }
            for (int i = start + 1; i < end - 1; i++)
            {
                if ((Is(words[i].Text, "and") || words[i].Text == "&") && (known.Find(Join(words, start, i)) != null || known.Find(Join(words, i + 1, end)) != null))
                {
                    several = true;
                    return null;
                }
            }
            var title = Join(words, start, end);
            return title.Count(char.IsLetter) >= 3 ? title : null;
        }

        private static string FromOverview(string overview, KnownTitles known)
        {
            foreach (Match m in OverviewPromo.Matches(overview ?? string.Empty))
            {
                var words = Tokenize(m.Groups["rest"].Value);
                MarkNoise(words);
                var texts = words.Select(w => w.Text).ToList();
                if (Contains(texts, Products))
                {
                    continue;
                }
                for (int start = 0; start < words.Count && (start == 0 || words[start - 1].Noise || Is(texts[start - 1], "the")); start++)
                {
                    for (int end = words.Count; end > start; end--)
                    {
                        // After the title only broadcast words may follow: "Nature" is not in "Nature Valley bars".
                        if (end < words.Count && !words[end].Noise)
                        {
                            break;
                        }
                        var title = known.Find(Join(words, start, end));
                        if (title != null && !words.Skip(start).Take(end - start).All(w => w.Noise || Generic.Contains(w.Text)))
                        {
                            return title;
                        }
                    }
                }
            }
            return null;
        }

        private static List<Word> Tokenize(string text)
        {
            var words = new List<Word>();
            int segment = 0;
            // An underscore is a letter to \b and \w, but a space in file names.
            foreach (Match m in Token.Matches((text ?? string.Empty).Replace('_', ' ')))
            {
                var t = m.Value;
                if (t.Trim() == "-" || t == "|" || t == "｜" || t == "⧸" || t == "/")
                {
                    segment++;
                    continue;
                }
                // TheGreenSlime1968Trailer, but not MacGyver.
                foreach (var piece in Camel.Matches(t).Count >= 2 ? Camel.Split(t) : new[] { t })
                {
                    words.Add(new Word { Text = piece, Segment = segment });
                }
            }
            return words;
        }

        private static List<string> Words(string text) => Tokenize(text).Select(w => w.Text).ToList();

        private static void MarkNoise(List<Word> words)
        {
            var texts = words.Select(w => w.Text).ToList();
            bool shouting = !texts.Any(t => t.Any(char.IsLower));
            for (int i = 0; i < words.Count; i++)
            {
                int n = MatchLength(texts, i, Noise);
                for (int k = 0; k < n; k++)
                {
                    words[i + k].Noise = true;
                }
                if (Number.IsMatch(texts[i]) || (!shouting && CallSign.IsMatch(texts[i])))
                {
                    words[i].Noise = true;
                }
            }
        }

        private static bool AllNoise(List<Word> words, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (!words[i].Noise)
                {
                    return false;
                }
            }
            return true;
        }

        private static int SegmentStart(List<Word> words, int i, int min)
        {
            while (i > min && words[i - 1].Segment == words[i].Segment) i--;
            return i;
        }

        private static int SegmentEnd(List<Word> words, int i, int max)
        {
            while (i < max - 1 && words[i + 1].Segment == words[i].Segment) i++;
            return i + 1;
        }

        private static string Join(List<Word> words, int start, int end) => string.Join(" ", words.Skip(start).Take(end - start).Select(w => w.Text));

        private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string[][] Phrases(params string[] phrases) => phrases.Select(p => p.Split(' ')).ToArray();

        private static bool Contains(List<string> words, string[][] phrases)
        {
            for (int i = 0; i < words.Count; i++)
            {
                if (MatchLength(words, i, phrases) > 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Number of words of the longest phrase at this place, or 0.</summary>
        private static int MatchLength(List<string> words, int at, string[][] phrases)
        {
            int best = 0;
            foreach (var p in phrases)
            {
                if (p.Length <= best || at + p.Length > words.Count)
                {
                    continue;
                }
                int k = 0;
                while (k < p.Length && Is(words[at + k].Replace('’', '\''), p[k])) k++;
                if (k == p.Length)
                {
                    best = k;
                }
            }
            return best;
        }
    }
}
