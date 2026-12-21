using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Filler;
using RightBack.Core.Models;
using RightBack.Emby.Filler;

namespace RightBack.Emby.Api
{
    [Route("/Filler/Clips", "GET", Summary = "List filler clips")]
    [Authenticated]
    public class GetFillerClips : IReturn<FillerClipsResponse>
    {
        [ApiMember(Name = "Channel", Description = "Channel/network key, e.g. nbc", DataType = "string", ParameterType = "query")]
        public string Channel { get; set; }

        [ApiMember(Name = "Type", Description = "commercial, bump, prebump, postbump, signoff, offair, stationid, promo", DataType = "string", ParameterType = "query")]
        public string Type { get; set; }

        [ApiMember(Name = "Decade", Description = "Decade, e.g. 1980, 1980s, 80s", DataType = "string", ParameterType = "query")]
        public string Decade { get; set; }

        [ApiMember(Name = "Market", Description = "Optional market tag, e.g. nyc", DataType = "string", ParameterType = "query")]
        public string Market { get; set; }

        [ApiMember(Name = "MaxDuration", Description = "Only clips up to this many seconds", DataType = "float", ParameterType = "query")]
        public double? MaxDuration { get; set; }

        [ApiMember(Name = "Refresh", Description = "Rebuild the index first", DataType = "bool", ParameterType = "query")]
        public bool? Refresh { get; set; }
    }

    [Route("/Filler/Break", "GET", Summary = "Build a filled commercial break")]
    [Authenticated]
    public class GetFillerBreak : IReturn<FillerBreakResponse>
    {
        [ApiMember(Name = "Seconds", Description = "Wanted break length in seconds, e.g. 180", DataType = "int", ParameterType = "query")]
        public int? Seconds { get; set; }

        [ApiMember(Name = "Channel", Description = "Channel/network key, e.g. nbc", DataType = "string", ParameterType = "query")]
        public string Channel { get; set; }

        [ApiMember(Name = "Decade", Description = "Decade, e.g. 1980, 1980s, 80s", DataType = "string", ParameterType = "query")]
        public string Decade { get; set; }

        [ApiMember(Name = "Bumps", Description = "Include network bumps (default true)", DataType = "bool", ParameterType = "query")]
        public bool? Bumps { get; set; }

        [ApiMember(Name = "Market", Description = "Optional local market override", DataType = "string", ParameterType = "query")]
        public string Market { get; set; }

        [ApiMember(Name = "Refresh", Description = "Rebuild the index first", DataType = "bool", ParameterType = "query")]
        public bool? Refresh { get; set; }
    }

    public class FillerClipDto
    {
        /// <summary>Standard Emby item ID (BaseItem.GetClientId()).</summary>
        public string ItemId { get; set; }

        public string Name { get; set; }

        public string Type { get; set; }

        /// <summary>v1.3 role: commercial, bumperin, bumperout, ident, signoff, promo, bump (generic), offair or unknown.</summary>
        public string Role { get; set; }

        public string Channel { get; set; }

        public int? Decade { get; set; }

        public string DecadeLabel { get; set; }

        public string Market { get; set; }

        public double DurationSeconds { get; set; }
    }

    public class FillerClipsResponse
    {
        public int Count { get; set; }

        public int IndexTotal { get; set; }

        public string LibraryName { get; set; }

        public string IndexStatus { get; set; }

        public Dictionary<string, int> ByChannel { get; set; } = new Dictionary<string, int>();

        public Dictionary<string, int> ByType { get; set; } = new Dictionary<string, int>();

        public Dictionary<string, int> ByDecade { get; set; } = new Dictionary<string, int>();

        public List<FillerClipDto> Clips { get; set; } = new List<FillerClipDto>();

        public bool IsStub { get; set; }
    }

    public class FillerBreakResponse
    {
        /// <summary>Standard Emby item IDs, in play order.</summary>
        public List<string> ItemIds { get; set; } = new List<string>();

        public List<FillerClipDto> Clips { get; set; } = new List<FillerClipDto>();

        public int RequestedSeconds { get; set; }

        public double TotalSeconds { get; set; }

        public string FallbackUsed { get; set; }

        public List<string> Notes { get; set; } = new List<string>();

        public bool IsStub { get; set; }
    }

    /// <summary>
    /// Filler endpoints for Nostalgex / FieldStation42 (Nostalgex #364 contract), backed by the
    /// live Emby Filler library index.
    /// </summary>
    public class FillerService : IService, IRequiresRequest
    {
        private readonly ILibraryManager _libraryManager;

        public IRequest Request { get; set; }

        /// <summary>Optional; injected by the host. Used to tell admin callers from regular users.</summary>
        public IAuthorizationContext AuthorizationContext { get; set; }

        /// <summary>
        /// True for admin users and for API keys (no user attached), which are admin-level.
        /// If the caller cannot be determined, treat it as non-admin (forced refresh is then rate-limited).
        /// </summary>
        private bool IsAdminRequest()
        {
            try
            {
                var auth = AuthorizationContext?.GetAuthorizationInfo(Request);
                if (auth == null)
                {
                    return false;
                }
                if (auth.User == null)
                {
                    return true;
                }
                return auth.User.Policy != null && auth.User.Policy.IsAdministrator;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public FillerService(ILibraryManager libraryManager)
        {
            _libraryManager = libraryManager;
        }

        public object Get(GetFillerClips request)
        {
            var svc = EmbyFillerIndexService.Instance;
            var index = svc.GetIndex(_libraryManager, request.Refresh ?? false, IsAdminRequest());
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();

            var clips = index.Query(new FillerQuery
            {
                Channel = request.Channel,
                Type = InMemoryFillerIndex.ParseType(request.Type),
                Decade = FillerPathParser.ParseDecadeQuery(request.Decade),
                Market = request.Market,
                MaxDurationSeconds = request.MaxDuration
            });
            var summary = index.GetSummary();

            var response = new FillerClipsResponse
            {
                IndexTotal = summary.Total,
                LibraryName = config.FillerLibraryName,
                IndexStatus = svc.LastStatus,
                ByChannel = summary.ByChannel,
                ByType = summary.ByType,
                ByDecade = summary.ByDecade,
                IsStub = false
            };
            foreach (var c in clips)
            {
                response.Clips.Add(ToDto(c));
            }
            response.Count = response.Clips.Count;
            Plugin.Instance?.DebugLog.Info("filler", "/Filler/Clips returned " + response.Count + " of " + summary.Total + " clip(s)");
            return response;
        }

        public object Get(GetFillerBreak request)
        {
            var svc = EmbyFillerIndexService.Instance;
            var index = svc.GetIndex(_libraryManager, request.Refresh ?? false, IsAdminRequest());
            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            int seconds = request.Seconds.HasValue && request.Seconds.Value > 0
                ? request.Seconds.Value
                : (config.DefaultBreakSeconds > 0 ? config.DefaultBreakSeconds : 180);

            InMemoryRecentClipTracker tracker = null;
            if (Plugin.Instance != null)
            {
                tracker = Plugin.Instance.RecentClips;
                // Only touch the shared tracker when the configured cooldown actually changed.
                tracker.SetCooldownIfChanged(TimeSpan.FromMinutes(Math.Max(0, config.CommercialCooldownMinutes)));
            }
            var plan = new BreakPlanner(index, null, config.DefaultBreakSeconds, tracker).Build(new BreakRequest
            {
                Seconds = seconds,
                Channel = request.Channel,
                Decade = FillerPathParser.ParseDecadeQuery(request.Decade),
                Bumps = request.Bumps ?? true,
                Market = request.Market
            });

            var response = new FillerBreakResponse
            {
                ItemIds = plan.ItemIds,
                RequestedSeconds = (int)plan.RequestedSeconds,
                TotalSeconds = plan.TotalSeconds,
                FallbackUsed = plan.FallbackUsed,
                Notes = plan.Notes,
                IsStub = false
            };
            foreach (var c in plan.Clips)
            {
                response.Clips.Add(ToDto(c));
            }
            Plugin.Instance?.DebugLog.Info("filler", "/Filler/Break " + seconds + "s channel=" + (request.Channel ?? "-")
                + " -> " + plan.Clips.Count + " clip(s), " + plan.TotalSeconds + "s, pool " + plan.FallbackUsed);
            return response;
        }

        internal static FillerClipDto ToDto(FillerClip clip)
        {
            return new FillerClipDto
            {
                ItemId = clip.ItemId,
                Name = clip.Name,
                Type = InMemoryFillerIndex.TypeName(clip.Type),
                Role = clip.Role.ToString().ToLowerInvariant(),
                Channel = clip.Channel,
                Decade = clip.Decade,
                DecadeLabel = clip.DecadeLabel,
                Market = clip.Market,
                DurationSeconds = clip.DurationSeconds
            };
        }
    }
}
