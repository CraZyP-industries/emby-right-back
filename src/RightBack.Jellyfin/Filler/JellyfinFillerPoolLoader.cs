using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using global::Jellyfin.Data.Enums;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Filler
{
    /// <summary>Looks up the tags and collections that channel filler pools name.</summary>
    internal static class JellyfinFillerPoolLoader
    {
        /// <summary>Notes the collections of the Filler library's clips, and returns the tagged or collected clips of other libraries.</summary>
        public static List<FillerClip> Load(ILibraryManager libraryManager, FillerPoolLookup lookup, List<FillerClip> fillerClips)
        {
            var outside = new List<FillerClip>();
            var byId = new Dictionary<string, FillerClip>(StringComparer.Ordinal);
            foreach (var c in fillerClips)
            {
                byId[c.ItemId] = c;
            }

            if (lookup.Tags.Count > 0)
            {
                var tags = new string[lookup.Tags.Count];
                lookup.Tags.CopyTo(tags);
                foreach (var item in libraryManager.GetItemList(new InternalItemsQuery
                {
                    Recursive = true,
                    Tags = tags,
                    MediaTypes = new[] { global::Jellyfin.Data.Enums.MediaType.Video },
                    IsVirtualItem = false
                }))
                {
                    ClipFor(item, byId, outside);
                }
            }

            if (lookup.Collections.Count > 0)
            {
                foreach (var item in libraryManager.GetItemList(new InternalItemsQuery { Recursive = true, IncludeItemTypes = new[] { BaseItemKind.BoxSet } }))
                {
                    var name = item?.Name?.Trim();
                    var collection = item as Folder;
                    if (collection == null || string.IsNullOrEmpty(name) || !lookup.Collections.Contains(name))
                    {
                        continue;
                    }
                    foreach (var member in LiveTvScheduleSource.GetMembers(libraryManager, collection, false))
                    {
                        AddMember(libraryManager, member, name, byId, outside);
                    }
                }
            }
            return outside;
        }

        private static void AddMember(ILibraryManager libraryManager, BaseItem member, string collection, Dictionary<string, FillerClip> byId, List<FillerClip> outside)
        {
            if (member is Folder)
            {
                foreach (var inner in libraryManager.GetItemList(new InternalItemsQuery
                {
                    Recursive = true,
                    AncestorIds = new[] { member.Id },
                    MediaTypes = new[] { global::Jellyfin.Data.Enums.MediaType.Video },
                    IsVirtualItem = false
                }))
                {
                    ClipFor(inner, byId, outside)?.Collections.Add(collection);
                }
                return;
            }
            ClipFor(member, byId, outside)?.Collections.Add(collection);
        }

        private static FillerClip ClipFor(BaseItem item, Dictionary<string, FillerClip> byId, List<FillerClip> outside)
        {
            if (item == null || item.IsFolder || string.IsNullOrEmpty(item.Path) || item.MediaType != global::Jellyfin.Data.Enums.MediaType.Video)
            {
                return null;
            }
            FillerClip clip;
            if (!byId.TryGetValue(item.Id.ToString("N"), out clip))
            {
                clip = JellyfinFillerIndexService.ToClip(item);
                byId[clip.ItemId] = clip;
                outside.Add(clip);
            }
            return clip;
        }
    }
}
