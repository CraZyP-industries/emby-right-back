using System;
using System.Collections.Concurrent;
using System.Globalization;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using RightBack.Core.LiveTv;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>
    /// Picture shape of library files from the stream details Emby already stored; no file is opened. Only the items on now and next
    /// are looked up, and answers are remembered for a few minutes.
    /// </summary>
    internal static class JellyfinPictureFormats
    {
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
        private const int MaxEntries = 2000;

        private sealed class Entry
        {
            public PictureFormat Format;
            public DateTime LoadedUtc;
        }

        private static readonly ConcurrentDictionary<string, Entry> Cache = new ConcurrentDictionary<string, Entry>(StringComparer.Ordinal);

        public static PictureFormat Get(ILibraryManager library, string itemId, string mediaPath)
        {
            var key = !string.IsNullOrEmpty(itemId) ? itemId : mediaPath;
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }
            var now = DateTime.UtcNow;
            Entry entry;
            if (Cache.TryGetValue(key, out entry) && now - entry.LoadedUtc < Ttl)
            {
                return entry.Format;
            }
            if (Cache.Count >= MaxEntries)
            {
                Cache.Clear();
            }
            var format = Load(library, itemId, mediaPath);
            Cache[key] = new Entry { Format = format, LoadedUtc = now };
            return format;
        }

        private static PictureFormat Load(ILibraryManager library, string itemId, string mediaPath)
        {
            try
            {
                Guid id;
                BaseItem item = Guid.TryParse(itemId, out id) ? library.GetItemById(id) : null;
                if (item == null && !string.IsNullOrEmpty(mediaPath))
                {
                    item = library.FindByPath(mediaPath, false);
                }
                MediaStream video = null;
                var streams = item?.GetMediaStreams();
                if (streams != null)
                {
                    foreach (var s in streams)
                    {
                        if (s != null && s.Type == MediaStreamType.Video)
                        {
                            video = s;
                            break;
                        }
                    }
                }
                return video == null ? null : PictureFormat.Resolve(video.AspectRatio, video.Width, video.Height, video.IsInterlaced);
            }
            catch (Exception ex)
            {
                Plugin.Instance?.DebugLog.Warn("combined-livetv", "Picture details failed for item " + itemId + ": " + ex.Message);
                return null;
            }
        }
    }
}
