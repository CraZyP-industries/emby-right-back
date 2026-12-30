using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using RightBack.Core.LiveTv;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>Reads item, series, and season tags for <see cref="OriginalFillerPolicy"/>.</summary>
    internal static class OriginalFillerHost
    {
        public static OriginalFillerScanItem ToScanItem(ILibraryManager library, BaseItem item)
        {
            var scan = new OriginalFillerScanItem();
            if (item == null)
            {
                return scan;
            }
            scan.Tags = ToList(item.Tags);
            var episode = item as Episode;
            if (episode != null)
            {
                scan.SeriesTags = TagsOf(SeriesOf(library, episode));
                scan.SeasonTags = TagsOf(SeasonOf(library, episode));
            }
            return scan;
        }

        public static bool Applies(ILibraryManager library, BaseItem item)
        {
            if (item == null)
            {
                return false;
            }
            List<string> seriesTags = null;
            List<string> seasonTags = null;
            var episode = item as Episode;
            if (episode != null)
            {
                seriesTags = TagsOf(SeriesOf(library, episode));
                seasonTags = TagsOf(SeasonOf(library, episode));
            }
            return OriginalFillerPolicy.Applies(ToList(item.Tags), seriesTags, seasonTags);
        }

        public static void Stamp(LiveTvContentItem content, BaseItem item, BaseItem series, BaseItem season)
        {
            if (content == null)
            {
                return;
            }
            content.Tags = ToList(item != null ? item.Tags : null);
            content.SeriesTags = TagsOf(series);
            content.SeasonTags = TagsOf(season);
            OriginalFillerPolicy.Stamp(content);
        }

        public static BaseItem SeriesOf(ILibraryManager library, Episode episode)
        {
            if (episode == null)
            {
                return null;
            }
            try
            {
                if (episode.SeriesId != Guid.Empty && library != null)
                {
                    var byId = library.GetItemById(episode.SeriesId);
                    if (byId != null)
                    {
                        return byId;
                    }
                }
            }
            catch (Exception)
            {
            }
            try
            {
                return episode.Series;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static BaseItem SeasonOf(Episode episode)
        {
            return SeasonOf(null, episode);
        }

        public static BaseItem SeasonOf(ILibraryManager library, Episode episode)
        {
            if (episode == null)
            {
                return null;
            }
            try
            {
                var season = episode.Season;
                if (season != null)
                {
                    return season;
                }
            }
            catch (Exception)
            {
            }
            try
            {
                if (library != null && episode.SeasonId != Guid.Empty)
                {
                    return library.GetItemById(episode.SeasonId);
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        public static List<string> ToList(IEnumerable<string> values)
        {
            var list = new List<string>();
            if (values == null)
            {
                return list;
            }
            foreach (var v in values)
            {
                if (!string.IsNullOrWhiteSpace(v))
                {
                    list.Add(v);
                }
            }
            return list;
        }

        private static List<string> TagsOf(BaseItem item)
        {
            return item == null ? new List<string>() : ToList(item.Tags);
        }
    }
}
