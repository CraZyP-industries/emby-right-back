using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;

namespace RightBack.Jellyfin.LiveTv
{
    /// <summary>Loads one movie or episode and its saved WBRB Break marks for on-demand playback.</summary>
    internal static class OnDemandItemLoader
    {
        public static LiveTvContentItem Load(ILibraryManager library, IChapterManager chapters, string itemId, string breakLabel, out List<ChapterEntry> chapterEntries)
        {
            chapterEntries = new List<ChapterEntry>();
            if (library == null || string.IsNullOrWhiteSpace(itemId) || !Guid.TryParse(itemId.Trim(), out var id))
            {
                return null;
            }
            var item = library.GetItemById(id);
            if (item == null || item.IsFolder || string.IsNullOrEmpty(item.Path))
            {
                return null;
            }
            if (!(item is Movie) && !(item is Episode))
            {
                return null;
            }
            double duration = (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond;
            if (duration <= 1)
            {
                return null;
            }
            var content = new LiveTvContentItem
            {
                ItemId = item.Id.ToString("D"),
                Title = item.Name,
                MediaPath = item.Path,
                DurationSeconds = duration,
                IsMovie = item is Movie,
                ProductionYear = item.ProductionYear ?? item.PremiereDate?.Year,
                PremiereDate = item.PremiereDate,
                Studios = ToList(item.Studios),
                ProviderIds = CopyProviderIds(item.ProviderIds),
                Tags = ToList(item.Tags)
            };
            var ep = item as Episode;
            if (ep != null)
            {
                content.SeriesName = ep.SeriesName;
                content.EpisodeTitle = ep.Name;
                var series = OriginalFillerHost.SeriesOf(library, ep);
                if (series != null)
                {
                    content.SeriesTags = ToList(series.Tags);
                }
                content.SeasonTags = ToList(OriginalFillerHost.SeasonOf(library, ep)?.Tags);
            }
            OriginalFillerPolicy.Stamp(content);
            var prefix = string.IsNullOrWhiteSpace(breakLabel) ? BreakMark.DefaultLabel : breakLabel.Trim();
            try
            {
                foreach (var ch in chapters.GetChapters(item.Id) ?? new List<ChapterInfo>())
                {
                    if (ch == null)
                    {
                        continue;
                    }
                    chapterEntries.Add(new ChapterEntry(ch.StartPositionTicks, ch.Name));
                    if (ch.Name != null && ch.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        content.BreakSeconds.Add(ch.StartPositionTicks / (double)ChapterEntry.TicksPerSecond);
                    }
                }
            }
            catch (Exception)
            {
            }
            return content;
        }

        private static Dictionary<string, string> CopyProviderIds(IDictionary<string, string> values)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (values == null)
            {
                return map;
            }
            foreach (var kv in values)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                {
                    map[kv.Key] = kv.Value;
                }
            }
            return map;
        }

        private static List<string> ToList(IEnumerable<string> values)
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
    }
}
