using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.Models;

namespace RightBack.Core.LiveTv
{
    /// <summary>What a virtual channel is showing right now, in the words a TV client uses (v1.6).</summary>
    public enum PlaybackSegmentKind
    {
        /// <summary>The show itself.</summary>
        Program = 0,

        /// <summary>A commercial in the middle of a show.</summary>
        CommercialBreak = 1,

        /// <summary>"We'll be right back" bumper that opens a break.</summary>
        BumperOut = 2,

        /// <summary>"Now back to our show" bumper that closes a break.</summary>
        BumperIn = 3,

        /// <summary>Station ident between programs.</summary>
        Ident = 4,

        /// <summary>Sign-off clips (anthem, speech, color bars) while the channel is off the air.</summary>
        SignOff = 5,

        /// <summary>Filler after the show that leads into the next program (the clock-pad before the next start).</summary>
        UpNext = 6
    }

    /// <summary>Live playback state of one channel at one instant. All values come from the schedule, so they are deterministic.</summary>
    public sealed class ChannelLiveState
    {
        public DateTime NowUtc { get; set; }

        public PlaybackSegmentKind SegmentKind { get; set; }

        /// <summary>The segment kind as text (Program, CommercialBreak, BumperOut, BumperIn, Ident, SignOff, UpNext).</summary>
        public string SegmentKindName => SegmentKind.ToString();

        /// <summary>True during a commercial, or the bumper that opens or closes a break.</summary>
        public bool IsInCommercialBreak { get; set; }

        /// <summary>Seconds until the next break in this program starts. Null during a break, sign-off, or when no more breaks follow in this program.</summary>
        public int? SecondsUntilNextBreak { get; set; }

        /// <summary>Seconds until the show comes back. Null when not in a break.</summary>
        public int? BreakSecondsRemaining { get; set; }

        /// <summary>Seconds until this program ends and the next one starts.</summary>
        public int ProgramSecondsRemaining { get; set; }

        /// <summary>0-100: how far into the program the clock is.</summary>
        public double ProgressPercent { get; set; }

        public string ProgramTitle { get; set; }

        public string ProgramSubTitle { get; set; }

        public DateTime ProgramStartUtc { get; set; }

        public DateTime ProgramEndUtc { get; set; }

        public string ActiveDaypart { get; set; }

        public string ActiveHoliday { get; set; }

        /// <summary>1-based position in the marathon block, or 0 when this program is not part of a marathon.</summary>
        public int MarathonEpisodeIndex { get; set; }

        /// <summary>Episodes in the marathon block, or 0 when not in a marathon.</summary>
        public int MarathonBlockSize { get; set; }

        public bool IsMarathon => MarathonBlockSize > 1;

        public string UpNextTitle { get; set; }

        public DateTime? UpNextStartUtc { get; set; }

        /// <summary>Ready-made one-line status: "Commercial Break · Back in 0:45", "Next Break in 4:12", "Off the air", "Up Next: Show".</summary>
        public string StatusText { get; set; }

        /// <summary>Ready-made badge for marathons and dayparts: "Nick at Nite · Marathon 2/3". Null when there is nothing to show.</summary>
        public string BadgeText { get; set; }
    }

    /// <summary>Pure calculator for <see cref="ChannelLiveState"/>: no clock, no host, no I/O.</summary>
    public static class ChannelLiveStateCalculator
    {
        /// <summary>The live state at nowUtc, or null when no program of the schedule is on at that moment.</summary>
        public static ChannelLiveState Compute(IList<BroadcastProgram> schedule, DateTime nowUtc)
        {
            if (schedule == null || schedule.Count == 0)
            {
                return null;
            }
            nowUtc = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            int index = -1;
            for (int i = 0; i < schedule.Count; i++)
            {
                var candidate = schedule[i];
                if (candidate != null && candidate.StartUtc <= nowUtc && nowUtc < candidate.EndUtc)
                {
                    index = i;
                    break;
                }
            }
            if (index < 0)
            {
                return null;
            }
            var p = schedule[index];
            double into = Math.Max(0, (nowUtc - p.StartUtc).TotalSeconds);
            double total = (p.EndUtc - p.StartUtc).TotalSeconds;
            var state = new ChannelLiveState
            {
                NowUtc = nowUtc,
                ProgramTitle = !string.IsNullOrEmpty(p.SeriesName) ? p.SeriesName : p.Title,
                ProgramSubTitle = !string.IsNullOrEmpty(p.SeriesName) ? p.EpisodeTitle ?? p.Title : null,
                ProgramStartUtc = p.StartUtc,
                ProgramEndUtc = p.EndUtc,
                ProgramSecondsRemaining = CeilSeconds((p.EndUtc - nowUtc).TotalSeconds),
                ProgressPercent = total > 0 ? Math.Round(Math.Max(0, Math.Min(100, into * 100.0 / total)), 1) : 0,
                ActiveDaypart = p.DaypartName,
                ActiveHoliday = p.ActiveHoliday,
                MarathonEpisodeIndex = p.IsMarathon ? p.MarathonIndex : 0,
                MarathonBlockSize = p.IsMarathon ? p.MarathonSize : 0
            };

            for (int n = index + 1; n < schedule.Count; n++)
            {
                var next = schedule[n];
                if (next != null && next.StartUtc >= p.EndUtc - TimeSpan.FromSeconds(1))
                {
                    state.UpNextTitle = !string.IsNullOrEmpty(next.SeriesName) ? next.SeriesName : next.Title;
                    state.UpNextStartUtc = next.StartUtc;
                    break;
                }
            }

            var segs = p.Segments;
            int cur = -1;
            for (int s = 0; s < segs.Count; s++)
            {
                if (segs[s].ChannelStartOffsetSeconds <= into + 1e-6 && into < segs[s].ChannelStartOffsetSeconds + segs[s].DurationSeconds - 1e-9)
                {
                    cur = s;
                    break;
                }
            }
            if (cur < 0)
            {
                cur = segs.Count - 1;
            }
            if (cur < 0)
            {
                state.SegmentKind = p.IsSignOff ? PlaybackSegmentKind.SignOff : PlaybackSegmentKind.Program;
                state.IsInCommercialBreak = false;
                Finish(state, p);
                return state;
            }

            var kind = Classify(p, cur);
            state.SegmentKind = kind;
            state.IsInCommercialBreak = kind == PlaybackSegmentKind.CommercialBreak || kind == PlaybackSegmentKind.BumperOut || kind == PlaybackSegmentKind.BumperIn;

            if (state.IsInCommercialBreak)
            {
                // The break lasts until the next piece of the show.
                for (int k = cur + 1; k < segs.Count; k++)
                {
                    if (segs[k].Kind == SegmentKind.Content)
                    {
                        state.BreakSecondsRemaining = CeilSeconds(segs[k].ChannelStartOffsetSeconds - into);
                        break;
                    }
                }
            }
            else if (kind == PlaybackSegmentKind.Program || kind == PlaybackSegmentKind.Ident)
            {
                // The next break is the first filler that sits between two pieces of the show.
                for (int k = cur + 1; k < segs.Count; k++)
                {
                    if (segs[k].Kind == SegmentKind.Filler && IsMidBreak(p, k))
                    {
                        state.SecondsUntilNextBreak = CeilSeconds(segs[k].ChannelStartOffsetSeconds - into);
                        break;
                    }
                }
            }
            Finish(state, p);
            return state;
        }

        /// <summary>The kind of segment number index inside a program.</summary>
        public static PlaybackSegmentKind Classify(BroadcastProgram p, int index)
        {
            var segs = p.Segments;
            var seg = segs[index];
            if (p.IsSignOff || seg.SignOffStep >= 0)
            {
                return PlaybackSegmentKind.SignOff;
            }
            if (seg.Kind == SegmentKind.Content)
            {
                return PlaybackSegmentKind.Program;
            }
            bool contentBefore = false;
            bool contentAfter = false;
            for (int i = 0; i < index; i++)
            {
                if (segs[i].Kind == SegmentKind.Content) { contentBefore = true; break; }
            }
            for (int i = index + 1; i < segs.Count; i++)
            {
                if (segs[i].Kind == SegmentKind.Content) { contentAfter = true; break; }
            }
            if (!contentBefore)
            {
                return seg.Role == FillerKind.SignOff ? PlaybackSegmentKind.SignOff : PlaybackSegmentKind.Ident;
            }
            if (!contentAfter)
            {
                return PlaybackSegmentKind.UpNext;
            }
            switch (seg.Role)
            {
                case FillerKind.BumperOut:
                case FillerKind.PreBump:
                    return PlaybackSegmentKind.BumperOut;
                case FillerKind.BumperIn:
                case FillerKind.PostBump:
                    return PlaybackSegmentKind.BumperIn;
                case FillerKind.Bump:
                    // A generic bump: before the commercials it opens the break, after them it closes it.
                    if (index > 0 && segs[index - 1].Kind == SegmentKind.Content)
                    {
                        return PlaybackSegmentKind.BumperOut;
                    }
                    if (index + 1 < segs.Count && segs[index + 1].Kind == SegmentKind.Content)
                    {
                        return PlaybackSegmentKind.BumperIn;
                    }
                    return PlaybackSegmentKind.CommercialBreak;
                default:
                    return PlaybackSegmentKind.CommercialBreak;
            }
        }

        private static bool IsMidBreak(BroadcastProgram p, int index)
        {
            var segs = p.Segments;
            bool before = false;
            bool after = false;
            for (int i = 0; i < index; i++)
            {
                if (segs[i].Kind == SegmentKind.Content) { before = true; break; }
            }
            for (int i = index + 1; i < segs.Count; i++)
            {
                if (segs[i].Kind == SegmentKind.Content) { after = true; break; }
            }
            return before && after;
        }

        private static void Finish(ChannelLiveState state, BroadcastProgram p)
        {
            switch (state.SegmentKind)
            {
                case PlaybackSegmentKind.CommercialBreak:
                case PlaybackSegmentKind.BumperOut:
                case PlaybackSegmentKind.BumperIn:
                    state.StatusText = state.BreakSecondsRemaining.HasValue ? "Commercial Break \u00b7 Back in " + Clock(state.BreakSecondsRemaining.Value) : "Commercial Break";
                    break;
                case PlaybackSegmentKind.SignOff:
                    state.StatusText = "Off the air";
                    break;
                case PlaybackSegmentKind.UpNext:
                    state.StatusText = string.IsNullOrEmpty(state.UpNextTitle) ? "Up Next" : "Up Next: " + state.UpNextTitle;
                    break;
                case PlaybackSegmentKind.Ident:
                    state.StatusText = state.SecondsUntilNextBreak.HasValue ? "Next Break in " + Clock(state.SecondsUntilNextBreak.Value) : "Station ID";
                    break;
                default:
                    state.StatusText = state.SecondsUntilNextBreak.HasValue ? "Next Break in " + Clock(state.SecondsUntilNextBreak.Value) : null;
                    break;
            }
            if (state.IsMarathon)
            {
                var lead = !string.IsNullOrWhiteSpace(state.ActiveDaypart) ? state.ActiveDaypart.Trim() : null;
                var m = "Marathon " + state.MarathonEpisodeIndex.ToString(CultureInfo.InvariantCulture) + "/" + state.MarathonBlockSize.ToString(CultureInfo.InvariantCulture);
                state.BadgeText = lead == null ? m : lead + " \u00b7 " + m;
            }
            else if (!string.IsNullOrWhiteSpace(state.ActiveHoliday))
            {
                state.BadgeText = state.ActiveHoliday.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(state.ActiveDaypart))
            {
                state.BadgeText = state.ActiveDaypart.Trim();
            }
        }

        /// <summary>m:ss, or h:mm:ss from one hour up.</summary>
        public static string Clock(int seconds)
        {
            if (seconds < 0)
            {
                seconds = 0;
            }
            int h = seconds / 3600;
            int m = seconds % 3600 / 60;
            int s = seconds % 60;
            return h > 0
                ? h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture)
                : m.ToString(CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture);
        }

        private static int CeilSeconds(double seconds)
        {
            return seconds <= 0 ? 0 : (int)Math.Ceiling(seconds - 1e-9);
        }
    }
}
