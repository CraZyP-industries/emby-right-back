using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// One daypart / time block of a virtual channel (v1.3), for example "Saturday Morning Cartoons" (Sat 7-11) or
    /// "Late Night Sci-Fi" (22-4, which wraps past midnight). The first rule in the channel's list that matches the
    /// local time of a program slot wins. Stored inside the channel JSON as <c>dayparts</c>.
    /// </summary>
    [DataContract]
    public sealed class DaypartRule
    {
        [DataMember(Name = "name", Order = 0)]
        public string Name { get; set; }

        /// <summary>
        /// Days the block starts on, e.g. ["Saturday", "Sunday"] (full names, 3-letter names, "weekdays" and "weekend" work).
        /// Empty or missing means every day. For a block that wraps past midnight the day is the day it starts on:
        /// a Saturday 22-4 block still covers 01:30 on Sunday.
        /// </summary>
        [DataMember(Name = "daysOfWeek", Order = 1, EmitDefaultValue = false)]
        public List<string> DaysOfWeek { get; set; }

        /// <summary>Local start hour, 0-23.</summary>
        [DataMember(Name = "startHour", Order = 2)]
        public int StartHour { get; set; }

        /// <summary>Local end hour, 1-24 (24 = midnight). An end before the start wraps past midnight, e.g. 22 to 4.</summary>
        [DataMember(Name = "endHour", Order = 3)]
        public int EndHour { get; set; }

        [DataMember(Name = "includeGenres", Order = 4, EmitDefaultValue = false)]
        public List<string> IncludeGenres { get; set; }

        [DataMember(Name = "includeTags", Order = 5, EmitDefaultValue = false)]
        public List<string> IncludeTags { get; set; }

        [DataMember(Name = "includeStudios", Order = 6, EmitDefaultValue = false)]
        public List<string> IncludeStudios { get; set; }

        /// <summary>Optional commercial / bumper era for this block, e.g. "1990s". Overrides the channel decade.</summary>
        [DataMember(Name = "decade", Order = 7, EmitDefaultValue = false)]
        public string Decade { get; set; }

        /// <summary>Optional Episode, Movie or Mixed for this block. Blank = the channel's content type.</summary>
        [DataMember(Name = "contentType", Order = 8, EmitDefaultValue = false)]
        public string ContentType { get; set; }

        /// <summary>Optional guide label, shown in the XMLTV description. Blank = the rule name.</summary>
        [DataMember(Name = "blockLabel", Order = 9, EmitDefaultValue = false)]
        public string BlockLabel { get; set; }

        /// <summary>v1.5: episodes per marathon block while this daypart is on (2-6). Null = the channel's setting.</summary>
        [DataMember(Name = "marathonBlockSize", Order = 10, EmitDefaultValue = false)]
        public int? MarathonBlockSize { get; set; }

        /// <summary>Hours are in range and the block is not empty. Invalid rules never match.</summary>
        public bool IsValid => StartHour >= 0 && StartHour <= 23 && EndHour >= 1 && EndHour <= 24 && StartHour != EndHour;

        /// <summary>True when the block runs past midnight (end hour before start hour).</summary>
        public bool WrapsMidnight => IsValid && EndHour < StartHour;

        /// <summary>The label for the guide: BlockLabel, else Name.</summary>
        public string EffectiveLabel
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(BlockLabel))
                {
                    return BlockLabel.Trim();
                }
                return string.IsNullOrWhiteSpace(Name) ? null : Name.Trim();
            }
        }

        public bool HasContentFilters => HasValues(IncludeGenres) || HasValues(IncludeTags) || HasValues(IncludeStudios);

        public bool HasContentTypeOverride => !string.IsNullOrWhiteSpace(ContentType);

        /// <summary>True when this block plays movies (content type Movie or Mixed).</summary>
        public bool IncludesMovies => HasContentTypeOverride && !string.Equals(ContentType.Trim(), "Episode", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when this block plays episodes (content type Episode or Mixed).</summary>
        public bool IncludesEpisodes => HasContentTypeOverride && !string.Equals(ContentType.Trim(), "Movie", StringComparison.OrdinalIgnoreCase);

        /// <summary>Start year of the decade override, or null.</summary>
        public int? DecadeValue => Filler.FillerPathParser.ParseDecadeQuery(Decade);

        /// <summary>True when the day list is empty, or lists the day. Unrecognized day names never match.</summary>
        public bool AppliesOn(DayOfWeek day)
        {
            if (!HasValues(DaysOfWeek))
            {
                return true;
            }
            foreach (var d in DaysOfWeek)
            {
                DayOfWeek[] parsed = ParseDays(d);
                if (Array.IndexOf(parsed, day) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Human-readable time and days, e.g. "Sat 07:00-11:00" or "Every day 22:00-04:00".</summary>
        public string Describe()
        {
            string days;
            if (!HasValues(DaysOfWeek))
            {
                days = "Every day";
            }
            else
            {
                var parts = new List<string>();
                foreach (var d in DaysOfWeek)
                {
                    if (!string.IsNullOrWhiteSpace(d))
                    {
                        parts.Add(d.Trim().Length > 3 ? d.Trim().Substring(0, 3) : d.Trim());
                    }
                }
                days = string.Join("/", parts);
            }
            return days + " " + StartHour.ToString("00") + ":00-" + (EndHour % 24).ToString("00") + ":00";
        }

        internal static DayOfWeek[] ParseDays(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return new DayOfWeek[0];
            }
            switch (text.Trim().ToLowerInvariant())
            {
                case "sun": case "sunday": return new[] { DayOfWeek.Sunday };
                case "mon": case "monday": return new[] { DayOfWeek.Monday };
                case "tue": case "tues": case "tuesday": return new[] { DayOfWeek.Tuesday };
                case "wed": case "weds": case "wednesday": return new[] { DayOfWeek.Wednesday };
                case "thu": case "thur": case "thurs": case "thursday": return new[] { DayOfWeek.Thursday };
                case "fri": case "friday": return new[] { DayOfWeek.Friday };
                case "sat": case "saturday": return new[] { DayOfWeek.Saturday };
                case "weekday": case "weekdays": return new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
                case "weekend": case "weekends": return new[] { DayOfWeek.Saturday, DayOfWeek.Sunday };
                default: return new DayOfWeek[0];
            }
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
    }
}
