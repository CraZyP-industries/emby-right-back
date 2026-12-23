using System;
using System.Collections.Generic;
using System.Threading;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Services;
using RightBack.Core.Encoding;
using RightBack.Emby.Encoding;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LibraryOptimizer/Report", "GET", Summary = "Read the latest Library Optimizer audit report (read-only)")]
    [Authenticated]
    public class GetRightBackLibraryOptimizerReport : IReturn<LibraryAuditReport>
    {
        /// <summary>Set true to run a fresh read-only audit before returning the report.</summary>
        public bool? Refresh { get; set; }

        /// <summary>Optional maximum number of items returned (flagged items first). Default 500.</summary>
        public int? Limit { get; set; }

        /// <summary>Set true to include only flagged items in the Items list.</summary>
        public bool? FlaggedOnly { get; set; }
    }

    public class LibraryOptimizerService : IService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaSourceManager _mediaSources;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISessionManager _sessionManager;

        public LibraryOptimizerService(
            ILibraryManager libraryManager,
            IMediaSourceManager mediaSources,
            IMediaEncoder mediaEncoder,
            ISessionManager sessionManager)
        {
            _libraryManager = libraryManager;
            _mediaSources = mediaSources;
            _mediaEncoder = mediaEncoder;
            _sessionManager = sessionManager;
        }

        public object Get(GetRightBackLibraryOptimizerReport request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration ?? new PluginConfiguration();
            LibraryAuditReport report = null;

            if (request.Refresh == true)
            {
                var optimizer = new EmbyLibraryOptimizer(_libraryManager, _mediaSources, _mediaEncoder, _sessionManager);
                report = optimizer.AuditLibrariesAsync(config.LibraryOptimizerLibraries, CancellationToken.None)
                    .GetAwaiter().GetResult();
            }
            else
            {
                report = plugin.GetLibraryOptimizerReport();
                if (report == null)
                {
                    report = new LibraryAuditReport
                    {
                        GeneratedAtUtc = DateTime.UtcNow,
                        TargetVideoCodec = config.LibraryOptimizerVideoCodec,
                        Message = "No Library Optimizer audit report has been generated yet. Run the scheduled task or pass ?Refresh=true."
                    };
                }
            }

            int limit = Math.Max(1, Math.Min(5000, request.Limit ?? 500));
            bool flaggedOnly = request.FlaggedOnly == true;
            return FilterForApi(report, limit, flaggedOnly);
        }

        private static LibraryAuditReport FilterForApi(LibraryAuditReport source, int limit, bool flaggedOnly)
        {
            var copy = new LibraryAuditReport
            {
                GeneratedAtUtc = source.GeneratedAtUtc,
                LibrariesAudited = new List<string>(source.LibrariesAudited ?? new List<string>()),
                TargetVideoCodec = source.TargetVideoCodec,
                TotalFiles = source.TotalFiles,
                FlaggedFiles = source.FlaggedFiles,
                LegacyVideoCount = source.LegacyVideoCount,
                BloatedH264Count = source.BloatedH264Count,
                UnprobedCount = source.UnprobedCount,
                CorruptCount = source.CorruptCount,
                TotalBytes = source.TotalBytes,
                FlaggedBytes = source.FlaggedBytes,
                EstimatedSavingsBytes = source.EstimatedSavingsBytes,
                ByVideoCodec = new Dictionary<string, int>(source.ByVideoCodec ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase),
                ByAudioCodec = new Dictionary<string, int>(source.ByAudioCodec ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase),
                ByContainer = new Dictionary<string, int>(source.ByContainer ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase),
                ElapsedSeconds = source.ElapsedSeconds,
                Message = source.Message
            };

            var flagged = new List<LibraryAuditItem>();
            var others = new List<LibraryAuditItem>();
            foreach (var it in source.Items ?? new List<LibraryAuditItem>())
            {
                if (it == null) continue;
                if (it.IsFlaggedForConversion) flagged.Add(it);
                else if (!flaggedOnly) others.Add(it);
            }

            foreach (var it in flagged)
            {
                if (copy.Items.Count >= limit) break;
                copy.Items.Add(it);
            }
            foreach (var it in others)
            {
                if (copy.Items.Count >= limit) break;
                copy.Items.Add(it);
            }
            return copy;
        }
    }
}
