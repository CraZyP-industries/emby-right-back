using System;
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
    [Route("/RightBack/LibraryOptimizer/Report", "GET", Summary = "Read the latest Library Optimizer audit report (read-only). Administrators get the file list; other users get totals only")]
    [Authenticated]
    public class GetRightBackLibraryOptimizerReport : IReturn<LibraryAuditReport>
    {
        /// <summary>Set true to run a fresh read-only audit before returning the report. Administrators only (403 otherwise).</summary>
        public bool? Refresh { get; set; }

        /// <summary>Optional maximum number of items returned (flagged items first). Default 500.</summary>
        public int? Limit { get; set; }

        /// <summary>Set true to include only flagged items in the Items list.</summary>
        public bool? FlaggedOnly { get; set; }
    }

    public class LibraryOptimizerService : IService, IRequiresRequest
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaSourceManager _mediaSources;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISessionManager _sessionManager;

        // A constructor parameter, because Emby does not fill IAuthorizationContext properties.
        private readonly IAuthorizationContext _authorization;

        public IRequest Request { get; set; }

        public LibraryOptimizerService(
            ILibraryManager libraryManager,
            IMediaSourceManager mediaSources,
            IMediaEncoder mediaEncoder,
            ISessionManager sessionManager,
            IAuthorizationContext authorization)
        {
            _libraryManager = libraryManager;
            _mediaSources = mediaSources;
            _mediaEncoder = mediaEncoder;
            _sessionManager = sessionManager;
            _authorization = authorization;
        }

        public object Get(GetRightBackLibraryOptimizerReport request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration ?? new PluginConfiguration();
            LibraryAuditReport report = null;
            bool isAdmin = AdminRequest.IsAdmin(_authorization, Request);

            if (request.Refresh == true)
            {
                if (!isAdmin)
                {
                    return new StreamingHttpResult("{\"error\":\"Only administrators can refresh the report.\"}", "application/json", 403);
                }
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
                        Message = "No Library Optimizer audit report has been generated yet. Run the scheduled task, or pass ?Refresh=true as an administrator."
                    };
                }
            }

            int limit = Math.Max(1, Math.Min(5000, request.Limit ?? 500));
            bool flaggedOnly = request.FlaggedOnly == true;
            return report.ForApi(isAdmin, limit, flaggedOnly);
        }
    }
}
