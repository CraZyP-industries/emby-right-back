using System;
using System.Collections.Generic;
using RightBack.Core.Models;
using RightBack.Core.Weather;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// Decides which opt-in broadcast overlays belong on one Live TV segment.
    /// Existing channel-bug rules stay in <see cref="ChannelBugFilterBuilder"/>.
    /// </summary>
    public static class BroadcastOverlayPlanner
    {
        public static LiveTvOverlayPlan Plan(
            LiveTvOverlaySettings settings,
            ChannelBugConfig bug,
            BroadcastSegment segment,
            IList<BroadcastSegment> queue,
            int queueIndex,
            double seekSeconds,
            double durationSeconds,
            LocalWeatherSnapshot weather,
            Func<string, bool> fileExists = null)
        {
            var plan = new LiveTvOverlayPlan();
            settings = settings ?? LiveTvOverlaySettings.Default;
            var kind = segment != null ? segment.Kind : SegmentKind.Content;
            plan.ApplyBug = ChannelBugFilterBuilder.ShouldApply(bug, kind, fileExists);

            if (!settings.Enabled || segment == null || segment.IsSynthetic)
            {
                return plan;
            }

            bool content = kind == SegmentKind.Content;
            bool returning = IsReturnFromBreak(queue, queueIndex);
            double intoSegment = Math.Max(0, seekSeconds - segment.StartOffsetSeconds);
            double intoProgram = segment.ChannelStartOffsetSeconds + intoSegment;
            bool intro = content && (intoProgram < settings.NowNextSeconds || (returning && intoSegment < settings.NowNextSeconds));

            if (settings.EnableNowNextLowerThird && content && intro)
            {
                double already = returning ? intoSegment : intoProgram;
                double remain = settings.NowNextSeconds - already;
                if (remain > 0.2)
                {
                    plan.ApplyNowNext = true;
                    plan.NowNextHideAfterSeconds = Math.Min(remain, durationSeconds);
                    plan.NowTitle = FirstNonBlank(segment.Title, "Now");
                    plan.NextTitle = FindNextTitle(queue, queueIndex);
                }
            }

            if (settings.EnableWeatherTicker && weather != null && (content || IsBumper(segment)))
            {
                double window = settings.WeatherTickerSeconds;
                double already = content ? (returning ? intoSegment : intoProgram) : 0;
                bool show = !content || intoProgram < window || (returning && intoSegment < window);
                double remain = content ? window - already : Math.Min(window, durationSeconds);
                if (show && remain > 0.2)
                {
                    plan.ApplyWeatherTicker = true;
                    plan.WeatherHideAfterSeconds = Math.Min(remain, durationSeconds);
                    plan.WeatherIsAlert = IsAlert(weather);
                    plan.WeatherText = BuildWeatherText(weather, plan.WeatherIsAlert);
                }
            }

            return plan;
        }

        public static string BuildWeatherText(LocalWeatherSnapshot weather, bool alert)
        {
            if (weather == null)
            {
                return "WEATHER UNAVAILABLE";
            }
            var loc = string.IsNullOrWhiteSpace(weather.LocationLabel) ? "LOCAL" : weather.LocationLabel.Trim().ToUpperInvariant();
            var unit = string.IsNullOrWhiteSpace(weather.TemperatureUnit) ? "F" : weather.TemperatureUnit.Trim();
            var cond = string.IsNullOrWhiteSpace(weather.ShortConditions) ? "FORECAST UNAVAILABLE" : weather.ShortConditions.Trim().ToUpperInvariant();
            string body;
            if (weather.CurrentTemperature.HasValue)
            {
                body = loc + "  " + weather.CurrentTemperature.Value + " " + unit + "  " + Truncate(cond, 28);
            }
            else
            {
                body = loc + "  " + Truncate(cond, 36);
            }
            return alert ? "ALERT  " + body : "WEATHER  " + body;
        }

        public static bool IsAlert(LocalWeatherSnapshot weather)
        {
            var text = ((weather != null ? weather.ShortConditions : null) ?? string.Empty)
                + " " + ((weather != null ? weather.StatusMessage : null) ?? string.Empty);
            text = text.ToLowerInvariant();
            return text.IndexOf("warning", StringComparison.Ordinal) >= 0
                || text.IndexOf("watch", StringComparison.Ordinal) >= 0
                || text.IndexOf("tornado", StringComparison.Ordinal) >= 0
                || text.IndexOf("hurricane", StringComparison.Ordinal) >= 0
                || text.IndexOf("blizzard", StringComparison.Ordinal) >= 0
                || text.IndexOf("thunder", StringComparison.Ordinal) >= 0
                || text.IndexOf("alert", StringComparison.Ordinal) >= 0;
        }

        private static bool IsReturnFromBreak(IList<BroadcastSegment> queue, int index)
        {
            if (queue == null || index <= 0 || index >= queue.Count)
            {
                return false;
            }
            var prev = queue[index - 1];
            var cur = queue[index];
            return prev != null && cur != null && prev.Kind == SegmentKind.Filler && cur.Kind == SegmentKind.Content;
        }

        private static bool IsBumper(BroadcastSegment segment)
        {
            if (segment == null || segment.Kind != SegmentKind.Filler)
            {
                return false;
            }
            return segment.Role == FillerKind.BumperIn || segment.Role == FillerKind.BumperOut || segment.Role == FillerKind.Bump;
        }

        private static string FindNextTitle(IList<BroadcastSegment> queue, int index)
        {
            if (queue == null)
            {
                return "Up Next";
            }
            string currentId = index >= 0 && index < queue.Count && queue[index] != null ? queue[index].ItemId : null;
            for (int i = index + 1; i < queue.Count; i++)
            {
                var s = queue[i];
                if (s == null || s.Kind != SegmentKind.Content || s.IsSynthetic)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(currentId) && string.Equals(s.ItemId, currentId, StringComparison.Ordinal))
                {
                    continue;
                }
                return FirstNonBlank(s.Title, "Up Next");
            }
            return "Up Next";
        }

        private static string FirstNonBlank(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max)
            {
                return s ?? string.Empty;
            }
            return s.Substring(0, Math.Max(1, max - 3)).TrimEnd() + "...";
        }
    }
}
