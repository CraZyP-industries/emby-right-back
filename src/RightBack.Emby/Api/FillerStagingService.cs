using System;
using System.Threading;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Filler;
using RightBack.Emby.Filler;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/Filler/Staging/Preview", "GET", Summary = "Last filler staging preview report (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackFillerStagingPreview : IReturn<FillerStagingReport>
    {
    }

    [Route("/RightBack/Filler/Staging/Scan", "POST", Summary = "Preview the filler staging inbox (admin). Always preview-only; never moves or copies.")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackFillerStagingScan : IReturn<FillerStagingReport>
    {
        /// <summary>Ignored for mutation. Scan is always preview-only.</summary>
        public bool? DryRun { get; set; }
    }

    [Route("/RightBack/Filler/Staging/Apply", "POST", Summary = "Apply filler staging moves and copies (admin, dry run by default)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackFillerStagingApply : IReturn<FillerStagingReport>
    {
        /// <summary>Default true. Moves and copies run only when DryRun is false.</summary>
        public bool? DryRun { get; set; }
    }

    public class FillerStagingService : IService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaEncoder _mediaEncoder;

        public FillerStagingService(ILibraryManager libraryManager, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _mediaEncoder = mediaEncoder;
        }

        public object Get(GetRightBackFillerStagingPreview request)
        {
            return new EmbyFillerStaging(_libraryManager, _mediaEncoder).Preview();
        }

        public object Post(PostRightBackFillerStagingScan request)
        {
            // Scan is always preview-only, even when the caller sends DryRun=false.
            return Run(dryRun: true, apply: false);
        }

        public object Post(PostRightBackFillerStagingApply request)
        {
            bool dryRun = request.DryRun ?? true;
            return Run(dryRun, apply: !dryRun);
        }

        private object Run(bool dryRun, bool apply)
        {
            if (!Plugin.StagingLock.Wait(0))
            {
                return new FillerStagingReport { DryRun = dryRun, Summary = "Another filler staging run is active." };
            }
            try
            {
                if (!Plugin.ConvertLock.Wait(TimeSpan.FromSeconds(5)))
                {
                    return new FillerStagingReport { DryRun = dryRun, Summary = "A filler convert run is active. Try again later." };
                }
                try
                {
                    if (!Plugin.ScanLock.Wait(TimeSpan.FromSeconds(5)))
                    {
                        return new FillerStagingReport { DryRun = dryRun, Summary = "A break scan is running. Try again later." };
                    }
                    try
                    {
                        return new EmbyFillerStaging(_libraryManager, _mediaEncoder)
                            .ScanAsync(dryRun, apply, CancellationToken.None)
                            .GetAwaiter().GetResult();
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
            finally
            {
                Plugin.StagingLock.Release();
            }
        }
    }
}
