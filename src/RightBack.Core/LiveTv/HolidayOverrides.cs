using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// v1.5: a holiday / seasonal date-range override. While the LOCAL date (in the schedule time zone) is inside the range,
    /// matching programs are played first and matching commercials / bumpers / idents are preferred. A range may wrap the
    /// year (for example Dec 24 - Jan 2). Stored as JSON (global setting LiveTvHolidayOverridesJson, or per channel in the
    /// channel's holidayOverrides list).
    /// </summary>
    [DataContract]
    public sealed class HolidayOverrideRule
    {
        [DataMember(Name = "name", Order = 0)]
        public string Name { get; set; }

        [DataMember(Name = "startMonth", Order = 1)]
        public int StartMonth { get; set; }

        [DataMember(Name = "startDay", Order = 2)]
        public int StartDay { get; set; }

        [DataMember(Name = "endMonth", Order = 3)]
        public int EndMonth { get; set; }

        [DataMember(Name = "endDay", Order = 4)]
        public int EndDay { get; set; }

        /// <summary>Matches a program's tags (and its series tags), case-insensitive, by substring.</summary>
        [DataMember(Name = "tagKeywords", Order = 5, EmitDefaultValue = false)]
        public List<string> TagKeywords { get; set; }

        /// <summary>Matches a program's title, series name, episode title and genres, case-insensitive, by substring.</summary>
        [DataMember(Name = "programKeywords", Order = 6, EmitDefaultValue = false)]
        public List<string> ProgramKeywords { get; set; }

        /// <summary>Matches commercial / bumper / ident clips by name or path, case-insensitive, by substring.</summary>
        [DataMember(Name = "fillerKeywords", Order = 7, EmitDefaultValue = false)]
        public List<string> FillerKeywords { get; set; }

        /// <summary>Higher wins when several rules are active on the same day. Default 0.</summary>
        [DataMember(Name = "priority", Order = 8)]
        public int Priority { get; set; }

        private bool _enabled = true;
        private bool _enabledSet;

        [DataMember(Name = "enabled", Order = 9)]
        public bool Enabled
        {
            get { return _enabledSet ? _enabled : true; }
            set { _enabled = value; _enabledSet = true; }
        }

        /// <summary>True when the month / day numbers are real calendar values (Feb 29 allowed).</summary>
        public bool IsValid => ValidMonthDay(StartMonth, StartDay) && ValidMonthDay(EndMonth, EndDay);

        /// <summary>True when the range runs over New Year (for example Dec 24 - Jan 2).</summary>
        public bool WrapsYear => IsValid && StartKey > EndKey;

        public int StartKey => StartMonth * 100 + StartDay;

        public int EndKey => EndMonth * 100 + EndDay;

        public bool HasKeywords => HasValues(TagKeywords) || HasValues(ProgramKeywords);

        public bool HasFillerKeywords => HasValues(FillerKeywords);

        /// <summary>Number of calendar days the range covers in a non-leap year (used to prefer the narrower of two rules).</summary>
        public int SpanDays
        {
            get
            {
                if (!IsValid)
                {
                    return int.MaxValue;
                }
                int s = DayOfYear(StartMonth, StartDay);
                int e = DayOfYear(EndMonth, EndDay);
                return e >= s ? e - s + 1 : 365 - s + e + 1;
            }
        }

        public string Describe()
        {
            return (Name ?? "Holiday") + ": " + MonthName(StartMonth) + " " + StartDay + " - " + MonthName(EndMonth) + " " + EndDay;
        }

        public static bool ValidMonthDay(int month, int day)
        {
            if (month < 1 || month > 12 || day < 1)
            {
                return false;
            }
            // Leap day is allowed: a Feb 29 rule just never matches in a non-leap year (see SeasonalOverrideMatcher).
            return day <= DateTime.DaysInMonth(2024, month);
        }

        internal static bool HasValues(List<string> list)
        {
            if (list == null)
            {
                return false;
            }
            foreach (var s in list)
            {
                if (!string.IsNullOrWhiteSpace(s))
                {
                    return true;
                }
            }
            return false;
        }

        private static int DayOfYear(int month, int day)
        {
            // Non-leap reference year so Feb 29 counts as Mar 1 for span math.
            if (month == 2 && day == 29)
            {
                return new DateTime(2023, 3, 1).DayOfYear;
            }
            return new DateTime(2023, month, day).DayOfYear;
        }

        private static string MonthName(int m)
        {
            return m >= 1 && m <= 12 ? CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(m) : "?";
        }
    }

    /// <summary>Reads and writes the holiday rule list as JSON.</summary>
    public static class HolidayOverrideStore
    {
        public static List<HolidayOverrideRule> Parse(string json)
        {
            var result = new List<HolidayOverrideRule>();
            if (string.IsNullOrWhiteSpace(json))
            {
                return result;
            }
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(List<HolidayOverrideRule>));
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    var list = serializer.ReadObject(ms) as List<HolidayOverrideRule>;
                    if (list != null)
                    {
                        foreach (var r in list)
                        {
                            if (r != null)
                            {
                                result.Add(r);
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                return new List<HolidayOverrideRule>();
            }
            return result;
        }

        public static string ToJson(IEnumerable<HolidayOverrideRule> rules)
        {
            var serializer = new DataContractJsonSerializer(typeof(List<HolidayOverrideRule>));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, new List<HolidayOverrideRule>(rules ?? new List<HolidayOverrideRule>()));
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    /// <summary>Picks the holiday rule that is on for a local date, and narrows a program pool to the matching programs.</summary>
    public static class SeasonalOverrideMatcher
    {
        /// <summary>
        /// True when the local calendar date is inside the rule's range. The month/day pair is compared as month*100+day, so
        /// year-wrapping ranges (Dec 24 - Jan 2) work, and a Feb 29 start or end simply means "from Mar 1" / "through Feb 28"
        /// in a non-leap year.
        /// </summary>
        public static bool Matches(HolidayOverrideRule rule, DateTimeOffset local)
        {
            return Matches(rule, local.Month, local.Day);
        }

        public static bool Matches(HolidayOverrideRule rule, int month, int day)
        {
            if (rule == null || !rule.Enabled || !rule.IsValid)
            {
                return false;
            }
            int key = month * 100 + day;
            if (!rule.WrapsYear)
            {
                return key >= rule.StartKey && key <= rule.EndKey;
            }
            return key >= rule.StartKey || key <= rule.EndKey;
        }

        /// <summary>
        /// The winning active rule: highest Priority; on a tie the narrower date range (more specific); on a tie the channel's own
        /// rule over a global one, then the rule listed first. Channel rules and global rules are both considered.
        /// </summary>
        public static HolidayOverrideRule Resolve(IList<HolidayOverrideRule> channelRules, IList<HolidayOverrideRule> globalRules, DateTimeOffset local)
        {
            HolidayOverrideRule best = null;
            Consider(channelRules, local, ref best);
            Consider(globalRules, local, ref best);
            return best;
        }

        public static HolidayOverrideRule Resolve(IList<HolidayOverrideRule> rules, DateTimeOffset local)
        {
            return Resolve(rules, null, local);
        }

        public static HolidayOverrideRule Resolve(VirtualChannelDefinition channel, IList<HolidayOverrideRule> globalRules, DateTimeOffset local)
        {
            if (channel != null && !channel.HolidayOverridesAllowed)
            {
                return null;
            }
            return Resolve(channel?.HolidayOverrides, globalRules, local);
        }

        private static void Consider(IList<HolidayOverrideRule> rules, DateTimeOffset local, ref HolidayOverrideRule best)
        {
            if (rules == null)
            {
                return;
            }
            foreach (var r in rules)
            {
                if (!Matches(r, local))
                {
                    continue;
                }
                if (best == null || r.Priority > best.Priority || (r.Priority == best.Priority && r.SpanDays < best.SpanDays))
                {
                    best = r;
                }
            }
        }

        public static bool HasAnyRules(VirtualChannelDefinition channel, IList<HolidayOverrideRule> globalRules)
        {
            if (channel != null && !channel.HolidayOverridesAllowed)
            {
                return false;
            }
            return AnyEnabledValid(channel?.HolidayOverrides) || AnyEnabledValid(globalRules);
        }

        private static bool AnyEnabledValid(IList<HolidayOverrideRule> rules)
        {
            if (rules == null)
            {
                return false;
            }
            foreach (var r in rules)
            {
                if (r != null && r.Enabled && r.IsValid)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>True when the program matches the rule's tag or program keywords.</summary>
        public static bool ItemMatches(HolidayOverrideRule rule, LiveTvContentItem item)
        {
            if (rule == null || item == null)
            {
                return false;
            }
            if (HolidayOverrideRule.HasValues(rule.TagKeywords) && AnyContains(rule.TagKeywords, item.Tags, item.SeriesTags))
            {
                return true;
            }
            if (HolidayOverrideRule.HasValues(rule.ProgramKeywords)
                && (AnyContains(rule.ProgramKeywords, item.Genres, item.SeriesGenres)
                    || AnyContainsText(rule.ProgramKeywords, item.Title, item.SeriesName, item.EpisodeTitle)))
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// The pool to play while the rule is on: the programs that match the rule's keywords, or the normal pool unchanged when none
        /// match (graceful fallback: a channel with no holiday media keeps playing its normal programming).
        /// </summary>
        public static HolidayPoolResult SelectPool(HolidayOverrideRule rule, IList<LiveTvContentItem> normalPool)
        {
            var result = new HolidayPoolResult { Rule = rule };
            var normal = new List<LiveTvContentItem>(normalPool ?? new List<LiveTvContentItem>());
            if (rule == null || !rule.HasKeywords)
            {
                result.Items = normal;
                result.FellBack = rule != null;
                return result;
            }
            var matched = new List<LiveTvContentItem>();
            foreach (var i in normal)
            {
                if (ItemMatches(rule, i))
                {
                    matched.Add(i);
                }
            }
            result.MatchedCount = matched.Count;
            if (matched.Count == 0)
            {
                result.Items = normal;
                result.FellBack = true;
            }
            else
            {
                result.Items = matched;
            }
            return result;
        }

        /// <summary>True when a filler clip's name or path matches any of the keywords.</summary>
        public static bool ClipMatches(IList<string> keywords, string name, string path)
        {
            return AnyContainsText(keywords, name, path);
        }

        private static bool AnyContains(IList<string> keywords, IList<string> a, IList<string> b)
        {
            return AnyContainsList(keywords, a) || AnyContainsList(keywords, b);
        }

        private static bool AnyContainsList(IList<string> keywords, IList<string> values)
        {
            if (keywords == null || values == null)
            {
                return false;
            }
            foreach (var v in values)
            {
                if (AnyContainsText(keywords, v))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool AnyContainsText(IList<string> keywords, params string[] texts)
        {
            if (keywords == null || texts == null)
            {
                return false;
            }
            foreach (var k in keywords)
            {
                if (string.IsNullOrWhiteSpace(k))
                {
                    continue;
                }
                var kw = k.Trim();
                foreach (var t in texts)
                {
                    if (!string.IsNullOrEmpty(t) && t.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    public sealed class HolidayPoolResult
    {
        public HolidayOverrideRule Rule { get; set; }
        public List<LiveTvContentItem> Items { get; set; } = new List<LiveTvContentItem>();
        public int MatchedCount { get; set; }

        /// <summary>True when the rule is on but nothing in the pool matched, so the normal pool is used.</summary>
        public bool FellBack { get; set; }
    }

    /// <summary>Classic US broadcast seasonal presets (Halloween, Thanksgiving, Christmas, New Year's, Fourth of July).</summary>
    public static class HolidayPresets
    {
        public static List<HolidayOverrideRule> Classic()
        {
            return new List<HolidayOverrideRule>
            {
                Make("Halloween", 10, 25, 10, 31, 10, "halloween", "horror", "spooky", "haunted", "trick or treat"),
                Make("Thanksgiving", 11, 20, 11, 30, 10, "thanksgiving", "turkey day"),
                Make("Christmas", 12, 15, 12, 26, 10, "christmas", "xmas", "santa", "holiday"),
                Make("New Year's", 12, 31, 1, 2, 20, "new year", "new-year", "nye"),
                Make("Fourth of July", 7, 1, 7, 4, 10, "fourth of july", "4th of july", "july 4", "independence day", "patriotic")
            };
        }

        /// <summary>
        /// Adds the classic presets to the list. Rules that share a name (case-insensitive) are left alone, or replaced when
        /// overwrite is true. Returns the names that were added or replaced.
        /// </summary>
        public static List<string> ApplyDefaults(IList<HolidayOverrideRule> rules, bool overwrite)
        {
            var changed = new List<string>();
            if (rules == null)
            {
                return changed;
            }
            foreach (var preset in Classic())
            {
                int existing = rules.Count;
                for (int i = 0; i < rules.Count; i++)
                {
                    if (rules[i] != null && string.Equals((rules[i].Name ?? string.Empty).Trim(), preset.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        existing = i;
                        break;
                    }
                }
                if (existing == rules.Count)
                {
                    rules.Add(preset);
                    changed.Add(preset.Name);
                }
                else if (overwrite)
                {
                    rules[existing] = preset;
                    changed.Add(preset.Name);
                }
            }
            return changed;
        }

        private static HolidayOverrideRule Make(string name, int sm, int sd, int em, int ed, int priority, params string[] keywords)
        {
            var k = new List<string>(keywords);
            return new HolidayOverrideRule
            {
                Name = name,
                StartMonth = sm,
                StartDay = sd,
                EndMonth = em,
                EndDay = ed,
                Priority = priority,
                Enabled = true,
                TagKeywords = new List<string>(k),
                ProgramKeywords = new List<string>(k),
                FillerKeywords = new List<string>(k)
            };
        }
    }
}
