using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Default classic-TV dayparts (v1.3) for the cable presets and for local broadcast channels. They are only defaults:
    /// they are written into the channel JSON, where every rule stays editable, and a channel with no dayparts plays as in v1.2.
    /// Genre lists are best effort: a block whose genres match nothing in a small library plays the channel's normal programming.
    /// </summary>
    public static class DaypartPresets
    {
        private static readonly string[] KidsGenres = { "Animation", "Children", "Kids", "Family" };
        private static readonly string[] SitcomGenres = { "Comedy", "Sitcom", "Family" };

        /// <summary>Saturday morning cartoons, prime time and late night for a local broadcast channel (tier "local").</summary>
        public static List<DaypartRule> ForLocal()
        {
            return new List<DaypartRule>
            {
                Rule("Saturday Morning Cartoons", 7, 11, KidsGenres, null, null, "Saturday Morning Cartoons", "Saturday"),
                Rule("Prime Time", 20, 23, new[] { "Drama", "Comedy", "Sitcom", "Crime", "Mystery", "Action", "Adventure" }, null, null, "Prime Time"),
                Rule("Late Night", 23, 2, new[] { "Comedy", "Talk", "Talk Show", "Late Night" }, null, null, "Late Night")
            };
        }

        /// <summary>Default dayparts of a cable preset id (for example "nickelodeon"), or null when the preset has none.</summary>
        public static List<DaypartRule> ForCablePreset(string presetId)
        {
            switch ((presetId ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "nickelodeon":
                    return new List<DaypartRule>
                    {
                        Rule("Daytime Kids", 6, 21, KidsGenres, null, null, "Daytime Kids"),
                        Rule("Nick at Nite", 21, 5, SitcomGenres, null, null, "Nick at Nite")
                    };
                case "cartoon-network":
                    return new List<DaypartRule>
                    {
                        Rule("Daytime Animation", 6, 22, new[] { "Animation", "Children", "Kids" }, null, null, "Daytime Animation"),
                        Rule("Late Night / Adult Animation", 22, 5, new[] { "Animation", "Anime", "Comedy" }, null, null, "Late Night Adult Animation")
                    };
                case "tnt":
                case "tbs":
                case "usa-network":
                    return new List<DaypartRule>
                    {
                        Rule("Weekend Movie Matinee", 13, 18, null, null, "Movie", "Weekend Movie Matinee", "Saturday", "Sunday")
                    };
                default:
                    return null;
            }
        }

        /// <summary>Default dayparts for a channel by tier: local channels get the broadcast set, cable presets their own, custom channels none (null).</summary>
        public static List<DaypartRule> ForChannel(VirtualChannelDefinition channel)
        {
            if (channel == null)
            {
                return null;
            }
            switch (channel.EffectiveTier)
            {
                case "local": return ForLocal();
                case "cable": return ForCablePreset(channel.Id);
                default: return null;
            }
        }

        /// <summary>
        /// Adds default dayparts to channels. Channels that already have dayparts are left alone unless overwrite is true.
        /// Returns the ids of the channels that changed. Channels without a default (custom channels, MTV, ...) are untouched.
        /// </summary>
        public static List<string> ApplyDefaults(IEnumerable<VirtualChannelDefinition> channels, bool overwrite)
        {
            var changed = new List<string>();
            if (channels == null)
            {
                return changed;
            }
            foreach (var c in channels)
            {
                if (c == null)
                {
                    continue;
                }
                bool has = c.Dayparts != null && c.Dayparts.Count > 0;
                if (has && !overwrite)
                {
                    continue;
                }
                var defaults = ForChannel(c);
                if (defaults == null)
                {
                    continue;
                }
                c.Dayparts = defaults;
                changed.Add(c.Id);
            }
            return changed;
        }

        /// <summary>One line per block for the settings page and the API, e.g. "Prime Time: Every day 20:00-23:00".</summary>
        public static List<string> Summarize(IEnumerable<DaypartRule> rules)
        {
            var list = new List<string>();
            if (rules == null)
            {
                return list;
            }
            foreach (var r in rules)
            {
                if (r != null)
                {
                    list.Add((string.IsNullOrWhiteSpace(r.Name) ? "Block" : r.Name.Trim()) + ": " + r.Describe() + (r.IsValid ? string.Empty : " (invalid hours, ignored)"));
                }
            }
            return list;
        }

        private static DaypartRule Rule(string name, int start, int end, string[] genres, string decade, string contentType, string label, params string[] days)
        {
            return new DaypartRule
            {
                Name = name,
                StartHour = start,
                EndHour = end,
                DaysOfWeek = days != null && days.Length > 0 ? new List<string>(days) : null,
                IncludeGenres = genres != null ? new List<string>(genres) : null,
                Decade = decade,
                ContentType = contentType,
                BlockLabel = label
            };
        }
    }
}
