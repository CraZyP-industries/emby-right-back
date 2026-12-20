using System;
using System.Threading;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Emby.Encoding;
using RightBack.Emby.Filler;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/Filler/Audit", "GET", Summary = "Audit filler clips for universal MP4 compatibility (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackFillerAudit : IReturn<FillerAuditResponse>
    {
        public string Profile { get; set; }

        /// <summary>Default false: Emby metadata only. True runs ffprobe on unprobed items, up to MaxProbe.</summary>
        public bool? ProbeUnprobed { get; set; }

        public int? MaxProbe { get; set; }

        public int? Limit { get; set; }

        /// <summary>Default true: check MP4 faststart (cached header read). False skips the disk check.</summary>
        public bool? CheckFastStart { get; set; }
    }

    [Route("/RightBack/Filler/Convert", "POST", Summary = "Convert flagged filler clips to universal MP4 (admin, dry run by default)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackFillerConvert : IReturn<FillerConvertRunResult>
    {
        public string ItemId { get; set; }

        public string Profile { get; set; }

        public int? MaxItems { get; set; }

        /// <summary>Default true.</summary>
        public bool? DryRun { get; set; }

        /// <summary>Default false.</summary>
        public bool? Quarantine { get; set; }
    }

    public class FillerCompatService : IService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaSourceManager _mediaSources;
        private readonly IMediaEncoder _mediaEncoder;

        public FillerCompatService(ILibraryManager libraryManager, IMediaSourceManager mediaSources, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _mediaSources = mediaSources;
            _mediaEncoder = mediaEncoder;
        }

        public object Get(GetRightBackFillerAudit request)
        {
            var converter = new EmbyFillerConverter(_libraryManager, _mediaSources, _mediaEncoder);
            int maxProbe = Math.Max(0, Math.Min(500, request.MaxProbe ?? 50));
            int limit = Math.Max(1, Math.Min(5000, request.Limit ?? 100));
            return converter.AuditLibraryAsync(request.Profile, request.ProbeUnprobed ?? false, maxProbe, limit, CancellationToken.None, request.CheckFastStart ?? true)
                .GetAwaiter().GetResult();
        }

        public object Post(PostRightBackFillerConvert request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            bool dryRun = request.DryRun ?? true;
            bool quarantine = request.Quarantine ?? false;
            int maxItems = Math.Max(0, Math.Min(500, request.MaxItems ?? 5));
            if (!Plugin.ConvertLock.Wait(0))
            {
                return new FillerConvertRunResult { DryRun = dryRun, Summary = "Another filler convert run is active." };
            }
            try
            {
                if (!Plugin.ScanLock.Wait(TimeSpan.FromSeconds(5)))
                {
                    return new FillerConvertRunResult { DryRun = dryRun, Summary = "A break scan is running. Try again later." };
                }
                try
                {
                    var converter = new EmbyFillerConverter(_libraryManager, _mediaSources, _mediaEncoder);
                    var run = converter.ConvertAsync(request.ItemId, request.Profile, maxItems, dryRun, quarantine, CancellationToken.None)
                        .GetAwaiter().GetResult();
                    if (!dryRun && (run.ConvertedAndReplaced > 0 || run.Quarantined > 0))
                    {
                        EmbyFillerIndexService.Instance.Refresh(_libraryManager);
                        plugin.DebugLog.Info("filler-compat", "Filler index refreshed after conversion. Emby's next library scan will pick up renamed .mp4 files.");
                    }
                    return run;
                }
                finally
                {
                    Plugin.ScanLock.Release();
                }
            }
            finally
            {
                Plugin.ConvertLock.Release();
            }
        }
    }
}
