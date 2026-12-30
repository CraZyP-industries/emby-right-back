using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>How cable preset channel numbers are chosen.</summary>
    public enum CableNumberingMode
    {
        /// <summary>200-299 (201-214 by default). Completely clear of the 1-99 locals. The default.</summary>
        Digital = 0,

        /// <summary>Classic US cable dial slots (25 Nick, 33 MTV, ...). A slot used by a home-market local moves to the next free number.</summary>
        ClassicCable = 1,

        /// <summary>Non-adjacent UHF channels 14, 16, 18, ... for a CRT analog RF modulator. Skips home-market UHF locals and their neighbours.</summary>
        CrtUhf = 2
    }

    /// <summary>One selectable classic cable channel (tier "cable").</summary>
    public sealed class CableChannelPreset
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }

        /// <summary>Default number in <see cref="CableNumberingMode.Digital"/> mode (201-214).</summary>
        public int DefaultDigitalNumber { get; set; }

        /// <summary>National Classic Cable dial slot, used in <see cref="CableNumberingMode.ClassicCable"/> mode when the home market has no provider entry (see <see cref="CableMarketCatalog"/>).</summary>
        public int DefaultClassicCableNumber { get; set; }

        /// <summary>Episode, Movie or Mixed.</summary>
        public string ContentType { get; set; } = "Episode";

        /// <summary>Filler station alias used to pick commercials.</summary>
        public string StationAlias { get; set; }

        /// <summary>Commercial era, for example "1990".</summary>
        public string DefaultDecade { get; set; }

        public int BreakTargetSeconds { get; set; } = 90;
        public List<string> IncludeGenres { get; set; } = new List<string>();
        public List<string> IncludeTags { get; set; } = new List<string>();

        /// <summary>v1.3: default classic-TV dayparts (Nick at Nite, Weekend Movie Matinee, ...). Null when the preset has none.</summary>
        public List<DaypartRule> Dayparts { get; set; }

        public string Tier => "cable";
    }

    /// <summary>The number a preset got and why.</summary>
    public sealed class CableChannelAssignment
    {
        public CableChannelPreset Preset { get; set; }
        public string Number { get; set; }

        /// <summary>The number the mode wanted before any collision handling (the user's number for custom overrides).</summary>
        public string PreferredNumber { get; set; }

        /// <summary>True when <see cref="Number"/> differs from <see cref="PreferredNumber"/> because of a collision.</summary>
        public bool Shifted { get; set; }

        /// <summary>True when the user supplied the number.</summary>
        public bool IsCustom { get; set; }

        public string Note { get; set; }
    }

    public sealed class CableApplyResult
    {
        public List<VirtualChannelDefinition> Channels { get; set; } = new List<VirtualChannelDefinition>();
        public List<CableChannelAssignment> Assignments { get; set; } = new List<CableChannelAssignment>();
        public List<string> Notes { get; set; } = new List<string>();
        public List<string> AddedIds { get; set; } = new List<string>();
        public List<string> UpdatedIds { get; set; } = new List<string>();
        public List<string> RemovedIds { get; set; } = new List<string>();
        public List<string> SkippedIds { get; set; } = new List<string>();
    }

    /// <summary>
    /// Classic US cable channel presets (tier "cable") with market-aware, user-adjustable numbering (v1.2).
    ///
    /// Numbering never collides with the home market's local broadcast numbers (from the ZIP/DMA lineup resolver or
    /// from channels already configured). Resolution is deterministic: user overrides claim their numbers first, then
    /// presets in catalog order take their mode default, and a collision moves the preset to the next free number.
    /// </summary>
    public static class CableChannelCatalog
    {
        public const int DigitalBandStart = 200;
        public const int DigitalBandEnd = 299;
        public const int UhfFirst = 14;
        public const int UhfLast = 69;

        private static readonly List<CableChannelPreset> Presets = new List<CableChannelPreset>
        {
            P("mtv", "MTV", 201, 33, "Episode", "mtv", "1990", 60, "Music TV: music videos, concerts and music shows.", "Music", "Musical", "Concert"),
            P("vh1", "VH1", 202, 50, "Episode", "vh1", "1990", 60, "Pop culture and music-era shows.", "Music", "Musical", "Reality"),
            P("nickelodeon", "Nickelodeon", 203, 25, "Episode", "nickelodeon", "1990", 90, "Kids and family cartoons and live-action shows.", "Animation", "Children", "Kids", "Family"),
            P("cartoon-network", "Cartoon Network", 204, 42, "Episode", "cartoon_network", "1990", 90, "Cartoons all day.", "Animation", "Anime"),
            P("disney-channel", "Disney Channel", 205, 52, "Episode", "disney_channel", "1990", 90, "Family and kids shows.", "Family", "Children", "Kids", "Animation"),
            P("comedy-central", "Comedy Central", 206, 40, "Episode", "comedy_central", "1990", 90, "Sitcoms and comedy.", "Comedy", "Sitcom"),
            P("usa-network", "USA Network", 207, 30, "Episode", "usa_network", "1990", 120, "Drama, crime and mystery series.", "Drama", "Crime", "Mystery"),
            P("tnt", "TNT", 208, 36, "Mixed", "tnt", "1990", 120, "Drama, action and crime series and movies.", "Drama", "Action", "Crime", "Adventure"),
            P("tbs", "TBS", 209, 35, "Mixed", "tbs", "1990", 90, "Comedy series and movies.", "Comedy", "Sitcom", "Family"),
            P("syfy", "Sci-Fi (Syfy)", 210, 45, "Mixed", "syfy", "1990", 90, "Science fiction, fantasy and horror.", "Science Fiction", "Sci-Fi", "Sci-Fi & Fantasy", "Fantasy", "Horror"),
            P("discovery", "Discovery Channel", 211, 48, "Episode", "discovery", "1990", 120, "Documentaries, nature and science.", "Documentary", "Nature", "Science", "History", "Reality"),
            P("classic-movies", "Classic Movies", 212, 55, "Movie", "hbo", "1980", 150, "Classic movies, HBO-style. Movies only.", "Drama", "Comedy", "Action", "Thriller", "Romance"),
            P("classic-sports", "Classic Sports", 213, 58, "Mixed", "espn", "1980", 120, "Sports and sports documentaries, ESPN-style.", "Sport", "Sports", "Documentary"),
            P("tv-land", "TV Land / Nick at Nite", 214, 60, "Episode", "tv_land", "1980", 90, "Classic sitcoms and family TV.", "Comedy", "Sitcom", "Family")
        };

        private static CableChannelPreset P(string id, string name, int digital, int classic, string type, string alias, string decade, int breakSeconds, string desc, params string[] genres)
        {
            return new CableChannelPreset
            {
                Id = id,
                Name = name,
                DefaultDigitalNumber = digital,
                DefaultClassicCableNumber = classic,
                ContentType = type,
                StationAlias = alias,
                DefaultDecade = decade,
                BreakTargetSeconds = breakSeconds,
                Description = desc,
                IncludeGenres = new List<string>(genres),
                Dayparts = DaypartPresets.ForCablePreset(id)
            };
        }

        /// <summary>All presets in catalog order (copies, safe to modify).</summary>
        public static List<CableChannelPreset> All
        {
            get
            {
                var list = new List<CableChannelPreset>();
                foreach (var p in Presets)
                {
                    list.Add(Clone(p));
                }
                return list;
            }
        }

        public static CableChannelPreset FindById(string id)
        {
            var key = VirtualChannelStore.Slug(id);
            foreach (var p in Presets)
            {
                if (string.Equals(p.Id, key, StringComparison.OrdinalIgnoreCase))
                {
                    return Clone(p);
                }
            }
            return null;
        }

        public static bool IsPresetId(string id)
        {
            return FindById(id) != null;
        }

        /// <summary>Parses "digital", "classic-cable" / "classic", "crt-uhf" / "crt". Blank or unknown gives Digital.</summary>
        public static CableNumberingMode ParseMode(string value)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant().Replace("_", "-").Replace(" ", "-");
            if (v == "classic-cable" || v == "classiccable" || v == "classic" || v == "cable")
            {
                return CableNumberingMode.ClassicCable;
            }
            if (v == "crt-uhf" || v == "crtuhf" || v == "crt" || v == "uhf")
            {
                return CableNumberingMode.CrtUhf;
            }
            return CableNumberingMode.Digital;
        }

        public static string ModeToString(CableNumberingMode mode)
        {
            switch (mode)
            {
                case CableNumberingMode.ClassicCable: return "classic-cable";
                case CableNumberingMode.CrtUhf: return "crt-uhf";
                default: return "digital";
            }
        }

        /// <summary>
        /// Picks numbers for the selected presets (unknown ids are ignored, duplicates count once). Results come back in catalog order.
        /// </summary>
        /// <param name="selectedPresetIds">Preset ids to number.</param>
        /// <param name="mode">Numbering mode.</param>
        /// <param name="reservedLocalNumbers">Numbers that must not be used: home-market locals, other configured channels. "4.1" reserves 4.</param>
        /// <param name="customNumbers">Optional preset id -> number overrides. A valid override is used unless it collides with a reserved number, in which case it moves to the next free number.</param>
        /// <param name="provider">Optional home-market cable provider (v1.2.1). In ClassicCable mode its real channel numbers replace the national dial; null uses the National Classic Cable dial.</param>
        public static List<CableChannelAssignment> Resolve(IEnumerable<string> selectedPresetIds, CableNumberingMode mode, IEnumerable<string> reservedLocalNumbers, IDictionary<string, string> customNumbers = null, CableProviderLineup provider = null)
        {
            var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedPresetIds != null)
            {
                foreach (var id in selectedPresetIds)
                {
                    var p = FindById(id);
                    if (p != null)
                    {
                        selected.Add(p.Id);
                    }
                }
            }

            var reservedMajors = new HashSet<int>();
            var uhfLocals = new HashSet<int>();
            if (reservedLocalNumbers != null)
            {
                foreach (var n in reservedLocalNumbers)
                {
                    AddReserved(reservedMajors, n);
                }
            }
            foreach (var m in reservedMajors)
            {
                if (m >= UhfFirst && m <= UhfLast)
                {
                    uhfLocals.Add(m);
                }
            }
            for (int reserved = StationEraCatalog.ReservedStreamingStart; reserved <= StationEraCatalog.ReservedStreamingEnd; reserved++)
            {
                reservedMajors.Add(reserved);
            }

            var custom = NormalizeCustom(customNumbers);
            var taken = new HashSet<int>();
            var result = new Dictionary<string, CableChannelAssignment>(StringComparer.OrdinalIgnoreCase);

            // Pass 1: user overrides claim their numbers first.
            for (int i = 0; i < Presets.Count; i++)
            {
                var p = Presets[i];
                string typed;
                if (!selected.Contains(p.Id) || !custom.TryGetValue(p.Id, out typed))
                {
                    continue;
                }
                int major;
                VirtualChannelNumbering.TryParseMajor(typed, out major);
                string chosen = typed;
                bool shifted = false;
                string note = null;
                if (reservedMajors.Contains(major) || taken.Contains(major))
                {
                    int next = NextFreeSimple(major, reservedMajors, taken);
                    chosen = next.ToString(CultureInfo.InvariantCulture);
                    shifted = true;
                    note = "Your number " + typed + " is used by a local or another channel; moved to " + chosen + ".";
                    taken.Add(next);
                }
                else
                {
                    taken.Add(major);
                }
                result[p.Id] = new CableChannelAssignment { Preset = Clone(p), Number = chosen, PreferredNumber = typed, Shifted = shifted, IsCustom = true, Note = note };
            }

            // Pass 2: everyone else takes the mode default, moving on collision.
            for (int i = 0; i < Presets.Count; i++)
            {
                var p = Presets[i];
                if (!selected.Contains(p.Id) || result.ContainsKey(p.Id))
                {
                    continue;
                }
                int preferred = PreferredFor(p, i, mode, provider);
                int chosen;
                string note = null;
                if (mode == CableNumberingMode.CrtUhf)
                {
                    chosen = NextFreeUhf(preferred, reservedMajors, uhfLocals, taken);
                    if (chosen == 0)
                    {
                        chosen = NextFreeDigital(p.DefaultDigitalNumber, reservedMajors, taken);
                        note = "No free non-adjacent UHF slot left; used digital number " + chosen + ".";
                    }
                }
                else if (mode == CableNumberingMode.ClassicCable)
                {
                    chosen = NextFreeSimple(preferred, reservedMajors, taken);
                }
                else
                {
                    chosen = NextFreeDigital(preferred, reservedMajors, taken);
                }
                taken.Add(chosen);
                bool shifted = chosen != preferred;
                if (shifted && note == null)
                {
                    note = "Slot " + preferred + " is used by a local channel or neighbour of one; moved to " + chosen + ".";
                }
                result[p.Id] = new CableChannelAssignment
                {
                    Preset = Clone(p),
                    Number = chosen.ToString(CultureInfo.InvariantCulture),
                    PreferredNumber = preferred.ToString(CultureInfo.InvariantCulture),
                    Shifted = shifted,
                    Note = note
                };
            }

            var list = new List<CableChannelAssignment>();
            foreach (var p in Presets)
            {
                CableChannelAssignment a;
                if (result.TryGetValue(p.Id, out a))
                {
                    list.Add(a);
                }
            }
            return list;
        }

        /// <summary>
        /// Builds ready-to-use cable channels (tier "cable", enabled, genre filters set, FallbackToAllWhenEmpty on) with
        /// market-aware numbers. See <see cref="Resolve"/> for how numbers are chosen.
        /// </summary>
        public static List<VirtualChannelDefinition> BuildChannels(IEnumerable<string> selectedPresetIds, CableNumberingMode mode, IEnumerable<string> reservedLocalNumbers, IDictionary<string, string> customNumbers = null, CableProviderLineup provider = null)
        {
            return ToChannels(Resolve(selectedPresetIds, mode, reservedLocalNumbers, customNumbers, provider), true);
        }

        public static List<VirtualChannelDefinition> ToChannels(IEnumerable<CableChannelAssignment> assignments, bool fallbackToAllWhenEmpty)
        {
            var list = new List<VirtualChannelDefinition>();
            foreach (var a in assignments)
            {
                list.Add(ToChannel(a.Preset, a.Number, fallbackToAllWhenEmpty));
            }
            return list;
        }

        public static VirtualChannelDefinition ToChannel(CableChannelPreset p, string number, bool fallbackToAllWhenEmpty)
        {
            return new VirtualChannelDefinition
            {
                Id = p.Id,
                Number = number,
                Name = p.Name,
                ContentType = p.ContentType,
                StationAlias = p.StationAlias,
                Decade = p.DefaultDecade,
                BreakTargetSeconds = p.BreakTargetSeconds,
                Tier = "cable",
                IncludeGenres = p.IncludeGenres != null && p.IncludeGenres.Count > 0 ? new List<string>(p.IncludeGenres) : null,
                IncludeTags = p.IncludeTags != null && p.IncludeTags.Count > 0 ? new List<string>(p.IncludeTags) : null,
                FallbackToAllWhenEmpty = fallbackToAllWhenEmpty,
                Dayparts = DaypartPresets.ForCablePreset(p.Id),
                Enabled = true
            };
        }

        /// <summary>
        /// Merges cable channels into an existing channel list without touching locals or custom channels.
        /// Existing cable channels with the same id are updated in place, new ones are appended. A non-cable channel
        /// that already uses a preset id is left alone and reported in SkippedIds. With removeUnselected, cable channels
        /// of catalog presets that are not selected are removed (nothing else is ever removed).
        /// Reserved numbers for the new numbering = home-market locals + every existing channel that is not being replaced.
        /// </summary>
        public static CableApplyResult Apply(IEnumerable<VirtualChannelDefinition> existing, IEnumerable<string> selectedPresetIds, CableNumberingMode mode, IEnumerable<string> marketLocalNumbers, IDictionary<string, string> customNumbers, bool removeUnselected, bool fallbackToAllWhenEmpty = true, CableProviderLineup provider = null)
        {
            var result = new CableApplyResult();
            var current = new List<VirtualChannelDefinition>(existing ?? new List<VirtualChannelDefinition>());
            var selected = new List<string>();
            var selectedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedPresetIds != null)
            {
                foreach (var id in selectedPresetIds)
                {
                    var p = FindById(id);
                    if (p != null && selectedSet.Add(p.Id))
                    {
                        selected.Add(p.Id);
                    }
                }
            }

            // A non-cable channel owning a preset id blocks that preset.
            var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in current)
            {
                if (c != null && selectedSet.Contains(c.Id ?? string.Empty) && c.EffectiveTier != "cable")
                {
                    blocked.Add(c.Id);
                    result.SkippedIds.Add(c.Id);
                    result.Notes.Add("Channel '" + c.Id + "' already exists as a " + c.EffectiveTier + " channel; preset skipped.");
                }
            }

            var reserved = new List<string>();
            if (marketLocalNumbers != null)
            {
                reserved.AddRange(marketLocalNumbers);
            }
            foreach (var c in current)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Number))
                {
                    continue;
                }
                bool replaced = selectedSet.Contains(c.Id ?? string.Empty) && !blocked.Contains(c.Id);
                bool removed = removeUnselected && !selectedSet.Contains(c.Id ?? string.Empty) && c.EffectiveTier == "cable" && IsPresetId(c.Id);
                if (!replaced && !removed)
                {
                    reserved.Add(c.Number.Trim());
                }
            }

            var toNumber = new List<string>();
            foreach (var id in selected)
            {
                if (!blocked.Contains(id))
                {
                    toNumber.Add(id);
                }
            }
            result.Assignments = Resolve(toNumber, mode, reserved, customNumbers, provider);
            foreach (var a in result.Assignments)
            {
                if (!string.IsNullOrEmpty(a.Note))
                {
                    result.Notes.Add(a.Preset.Name + ": " + a.Note);
                }
            }
            var built = new Dictionary<string, VirtualChannelDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in result.Assignments)
            {
                built[a.Preset.Id] = ToChannel(a.Preset, a.Number, fallbackToAllWhenEmpty);
            }

            var merged = new List<VirtualChannelDefinition>();
            var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in current)
            {
                if (c == null)
                {
                    continue;
                }
                VirtualChannelDefinition replacement;
                if (c.Id != null && built.TryGetValue(c.Id, out replacement) && c.EffectiveTier == "cable")
                {
                    // v1.3: re-applying presets keeps the user's bumper / ident switches, filler pools, M3U group, sign-off window and edited dayparts.
                    replacement.GroupTitle = c.GroupTitle;
                    replacement.EnableBumpers = c.EnableBumpers;
                    replacement.EnableIdents = c.EnableIdents;
                    replacement.FillerPools = c.FillerPools;
                    replacement.SignOffStartHour = c.SignOffStartHour;
                    replacement.SignOffEndHour = c.SignOffEndHour;
                    if (c.Dayparts != null)
                    {
                        replacement.Dayparts = c.Dayparts;
                    }
                    merged.Add(replacement);
                    placed.Add(c.Id);
                    result.UpdatedIds.Add(c.Id);
                    continue;
                }
                if (removeUnselected && c.EffectiveTier == "cable" && IsPresetId(c.Id) && !selectedSet.Contains(c.Id))
                {
                    result.RemovedIds.Add(c.Id);
                    continue;
                }
                merged.Add(c);
            }
            foreach (var a in result.Assignments)
            {
                if (!placed.Contains(a.Preset.Id))
                {
                    merged.Add(built[a.Preset.Id]);
                    result.AddedIds.Add(a.Preset.Id);
                }
            }
            result.Channels = merged;
            return result;
        }

        // ---- numbering internals ----

        private static int PreferredFor(CableChannelPreset p, int index, CableNumberingMode mode, CableProviderLineup provider)
        {
            switch (mode)
            {
                case CableNumberingMode.ClassicCable: return CableMarketCatalog.NumberFor(provider, p);
                case CableNumberingMode.CrtUhf: return UhfFirst + 2 * index;
                default: return p.DefaultDigitalNumber;
            }
        }

        private static int NextFreeSimple(int start, HashSet<int> reserved, HashSet<int> taken)
        {
            int n = Math.Max(1, start);
            while ((reserved.Contains(n) || taken.Contains(n)) && n < 99999)
            {
                n++;
            }
            return n;
        }

        private static int NextFreeDigital(int start, HashSet<int> reserved, HashSet<int> taken)
        {
            int n = Math.Max(DigitalBandStart, start);
            for (; n <= DigitalBandEnd; n++)
            {
                if (!reserved.Contains(n) && !taken.Contains(n)) return n;
            }
            for (n = DigitalBandStart; n < start && n <= DigitalBandEnd; n++)
            {
                if (!reserved.Contains(n) && !taken.Contains(n)) return n;
            }
            return NextFreeSimple(DigitalBandEnd + 1, reserved, taken);
        }

        /// <summary>
        /// Next UHF channel, stepping by 2 so cable channels are never next to each other, skipping reserved
        /// numbers and any channel next to a UHF local (+/-1, because adjacent channels interfere on RF). Returns 0 when UHF runs out.
        /// </summary>
        private static int NextFreeUhf(int start, HashSet<int> reserved, HashSet<int> uhfLocals, HashSet<int> taken)
        {
            for (int n = Math.Max(UhfFirst, start); n <= UhfLast; n += 2)
            {
                if (reserved.Contains(n) || taken.Contains(n) || taken.Contains(n - 1) || taken.Contains(n + 1))
                {
                    continue;
                }
                if (uhfLocals.Contains(n - 1) || uhfLocals.Contains(n + 1))
                {
                    continue;
                }
                return n;
            }
            return 0;
        }

        private static Dictionary<string, string> NormalizeCustom(IDictionary<string, string> custom)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (custom == null)
            {
                return map;
            }
            foreach (var kv in custom)
            {
                var p = FindById(kv.Key);
                var n = NormalizeNumber(kv.Value);
                if (p != null && n != null)
                {
                    map[p.Id] = n;
                }
            }
            return map;
        }

        /// <summary>Accepts "33" or "33.1" (1-99999). Returns null for anything else.</summary>
        public static string NormalizeNumber(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }
            var s = value.Trim();
            var sb = new StringBuilder();
            bool dot = false;
            foreach (var ch in s)
            {
                if (ch >= '0' && ch <= '9')
                {
                    sb.Append(ch);
                }
                else if (ch == '.' && !dot && sb.Length > 0)
                {
                    dot = true;
                    sb.Append(ch);
                }
                else
                {
                    return null;
                }
            }
            var text = sb.ToString().TrimEnd('.');
            int major;
            if (!VirtualChannelNumbering.TryParseMajor(text, out major) || major < 1 || major > 99999)
            {
                return null;
            }
            return text;
        }

        private static void AddReserved(HashSet<int> reserved, string spec)
        {
            if (string.IsNullOrWhiteSpace(spec))
            {
                return;
            }
            var s = spec.Trim();
            int dash = s.IndexOf('-');
            if (dash > 0 && dash < s.Length - 1)
            {
                int lo, hi;
                if (int.TryParse(s.Substring(0, dash).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out lo)
                    && int.TryParse(s.Substring(dash + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out hi))
                {
                    if (lo > hi) { var t = lo; lo = hi; hi = t; }
                    if (hi - lo > 1000) hi = lo + 1000;
                    for (int n = lo; n <= hi; n++) reserved.Add(n);
                    return;
                }
            }
            int major;
            if (VirtualChannelNumbering.TryParseMajor(s, out major))
            {
                reserved.Add(major);
            }
        }

        private static CableChannelPreset Clone(CableChannelPreset p)
        {
            return new CableChannelPreset
            {
                Id = p.Id,
                Name = p.Name,
                Description = p.Description,
                DefaultDigitalNumber = p.DefaultDigitalNumber,
                DefaultClassicCableNumber = p.DefaultClassicCableNumber,
                ContentType = p.ContentType,
                StationAlias = p.StationAlias,
                DefaultDecade = p.DefaultDecade,
                BreakTargetSeconds = p.BreakTargetSeconds,
                IncludeGenres = new List<string>(p.IncludeGenres ?? new List<string>()),
                IncludeTags = new List<string>(p.IncludeTags ?? new List<string>()),
                Dayparts = DaypartPresets.ForCablePreset(p.Id)
            };
        }
    }
}
