using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/Holidays", "GET", Summary = "Holiday / seasonal override rules, the classic presets, and what is on right now for each channel")]
    [Authenticated]
    public class GetRightBackHolidays : IReturn<HolidaysResponse>
    {
    }

    [Route("/RightBack/LiveTv/Holidays/ApplyDefaults", "POST", Summary = "Add the classic US broadcast holiday presets (Halloween, Thanksgiving, Christmas, New Year's, Fourth of July) to the global holiday rules (admin)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackHolidaysApplyDefaults : IReturn<HolidayDefaultsResponse>
    {
        /// <summary>Default false: rules that already share a preset's name are left alone. True replaces them with the preset.</summary>
        public bool? Overwrite { get; set; }
    }

    public sealed class HolidayRuleDto
    {
        public string Name { get; set; }
        public int StartMonth { get; set; }
        public int StartDay { get; set; }
        public int EndMonth { get; set; }
        public int EndDay { get; set; }
        public bool WrapsYear { get; set; }
        public int Priority { get; set; }
        public bool Enabled { get; set; }
        public bool IsActiveToday { get; set; }
        public List<string> TagKeywords { get; set; } = new List<string>();
        public List<string> ProgramKeywords { get; set; } = new List<string>();
        public List<string> FillerKeywords { get; set; } = new List<string>();
        public string Summary { get; set; }
    }

    public sealed class HolidayChannelStatusDto
    {
        public string ChannelId { get; set; }
        public string Name { get; set; }
        public bool HasHolidayOverrides { get; set; }
        public string ActiveHoliday { get; set; }
    }

    public sealed class HolidaysResponse
    {
        public bool Enabled { get; set; }
        public string TimeZoneId { get; set; }
        public string LocalDate { get; set; }
        public List<HolidayRuleDto> GlobalRules { get; set; } = new List<HolidayRuleDto>();
        public List<HolidayRuleDto> Presets { get; set; } = new List<HolidayRuleDto>();
        public List<HolidayChannelStatusDto> Channels { get; set; } = new List<HolidayChannelStatusDto>();
    }

    public sealed class HolidayDefaultsResponse
    {
        /// <summary>Names of the rules that were added or replaced.</summary>
        public List<string> ChangedNames { get; set; } = new List<string>();

        /// <summary>The saved global HolidayOverridesJson.</summary>
        public string HolidayOverridesJson { get; set; }
    }

    public class HolidayService : IService
    {
        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(GetRightBackHolidays request)
        {
            var config = Config;
            var options = LiveTvScheduleSource.BuildOptions(config);
            var zone = VirtualChannelScheduler.ResolveZone(config.LiveTvTimeZoneId);
            var scheduler = new VirtualChannelScheduler(null, null, zone, options);
            var now = DateTime.UtcNow;
            var local = scheduler.ToLocal(now);
            var response = new HolidaysResponse
            {
                Enabled = config.EnableHolidayOverrides,
                TimeZoneId = zone.Id,
                LocalDate = local.ToString("yyyy-MM-dd")
            };
            foreach (var r in options.GlobalHolidayOverrides)
            {
                response.GlobalRules.Add(ToDto(r, local));
            }
            foreach (var r in HolidayPresets.Classic())
            {
                response.Presets.Add(ToDto(r, local));
            }
            foreach (var c in LiveTvScheduleSource.Channels(config))
            {
                if (!c.Enabled) continue;
                response.Channels.Add(new HolidayChannelStatusDto
                {
                    ChannelId = c.Id,
                    Name = c.Name,
                    HasHolidayOverrides = scheduler.HasHolidayOverrides(c),
                    ActiveHoliday = scheduler.ResolveHoliday(c, now)?.Name
                });
            }
            return response;
        }

        public object Post(PostRightBackHolidaysApplyDefaults request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;
            var rules = HolidayOverrideStore.Parse(config.HolidayOverridesJson);
            var changed = HolidayPresets.ApplyDefaults(rules, request.Overwrite == true);
            if (changed.Count > 0)
            {
                config.HolidayOverridesJson = HolidayOverrideStore.ToJson(rules);
                plugin.UpdateConfiguration(config);
            }
            plugin.DebugLog.Info("livetv", "Classic holiday presets applied: " + (changed.Count == 0 ? "none added" : string.Join(", ", changed)) + (request.Overwrite == true ? " (overwrite)" : string.Empty));
            return new HolidayDefaultsResponse { ChangedNames = changed, HolidayOverridesJson = config.HolidayOverridesJson };
        }

        private static HolidayRuleDto ToDto(HolidayOverrideRule r, DateTimeOffset local)
        {
            return new HolidayRuleDto
            {
                Name = r.Name,
                StartMonth = r.StartMonth,
                StartDay = r.StartDay,
                EndMonth = r.EndMonth,
                EndDay = r.EndDay,
                WrapsYear = r.WrapsYear,
                Priority = r.Priority,
                Enabled = r.Enabled,
                IsActiveToday = SeasonalOverrideMatcher.Matches(r, local),
                TagKeywords = r.TagKeywords ?? new List<string>(),
                ProgramKeywords = r.ProgramKeywords ?? new List<string>(),
                FillerKeywords = r.FillerKeywords ?? new List<string>(),
                Summary = r.Describe()
            };
        }
    }
}
