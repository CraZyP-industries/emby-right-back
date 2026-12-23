using System;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Services;
using RightBack.Emby.Encoding;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/BakedBars/Restore", "POST", Summary = "Undo a baked-in bar crop only when a kept original from an earlier crop is still next to the file. New crops delete the original.")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackBakedBarsRestore : IReturn<BakedBarsRestoreResult>
    {
        [ApiMember(Name = "ItemId", Description = "Emby item id of the cropped video", IsRequired = true, DataType = "string", ParameterType = "query", Verb = "POST")]
        public string ItemId { get; set; }
    }

    public sealed class BakedBarsRestoreResult
    {
        public bool Restored { get; set; }

        public string Message { get; set; }
    }

    public class BakedBarsService : IService
    {
        private readonly ILibraryManager _libraryManager;
        private readonly ILibraryMonitor _libraryMonitor;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISessionManager _sessionManager;

        public BakedBarsService(ILibraryManager libraryManager, ILibraryMonitor libraryMonitor, IMediaEncoder mediaEncoder, ISessionManager sessionManager)
        {
            _libraryManager = libraryManager;
            _libraryMonitor = libraryMonitor;
            _mediaEncoder = mediaEncoder;
            _sessionManager = sessionManager;
        }

        public object Post(PostRightBackBakedBarsRestore request)
        {
            long id;
            var item = long.TryParse(request.ItemId, out id) ? _libraryManager.GetItemById(id) : null;
            if (item == null || string.IsNullOrEmpty(item.Path))
            {
                return new BakedBarsRestoreResult { Message = "No such video." };
            }
            // Both locks: the running task keeps its own copy of the records, and the optimizer may be converting this file.
            if (!Plugin.BakedBarsLock.Wait(0))
            {
                return new BakedBarsRestoreResult { Message = "The baked-in bars task is running. Try again when it is done." };
            }
            try
            {
                if (!Plugin.FileReplaceLock.Wait(0))
                {
                    return new BakedBarsRestoreResult { Message = "The Library Optimizer is converting a file. Try again later." };
                }
                try
                {
                    var result = new EmbyBakedBars(_libraryManager, _libraryMonitor, _mediaEncoder, _sessionManager).Restore(item);
                    return new BakedBarsRestoreResult { Restored = result.Success, Message = result.Message };
                }
                finally
                {
                    Plugin.FileReplaceLock.Release();
                }
            }
            finally
            {
                Plugin.BakedBarsLock.Release();
            }
        }
    }
}
