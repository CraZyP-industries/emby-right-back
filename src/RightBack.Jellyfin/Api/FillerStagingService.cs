using System;
using System.Threading;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using RightBack.Core.Filler;
using RightBack.Jellyfin.Filler;

namespace RightBack.Jellyfin.Api
{
    [Route("/RightBack/Filler/Staging/Preview", "GET", Summary = "Last filler staging preview report (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackFillerStagingPreview
    {
    }

    [Route("/RightBack/Filler/Staging/Scan", "POST", Summary = "Scan the filler staging inbox (admin, dry run by default)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackFillerStagingScan
    {
        public bool? DryRun { get; set; }
    }

    [Route("/RightBack/Filler/Staging/Apply", "POST", Summary = "Apply the last filler staging plan (admin, dry run by default)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackFillerStagingApply
    {
        public bool? DryRun { get; set; }
    }

    public class FillerStagingService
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
            return new JellyfinFillerStaging(_libraryManager, _mediaEncoder).Preview();
        }

        public object Post(PostRightBackFillerStagingScan request)
        {
            return Run(request.DryRun ?? true, apply: false);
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
                if (!Plugin.ScanLock.Wait(TimeSpan.FromSeconds(5)))
                {
                    return new FillerStagingReport { DryRun = dryRun, Summary = "A break scan is running. Try again later." };
                }
                try
                {
                    return new JellyfinFillerStaging(_libraryManager, _mediaEncoder)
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
                Plugin.StagingLock.Release();
            }
        }
    }
}
