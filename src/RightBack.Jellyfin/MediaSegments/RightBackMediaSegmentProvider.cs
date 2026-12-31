using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model;
using MediaBrowser.Model.MediaSegments;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.MediaSegments
{
    /// <summary>
    /// Publishes saved WBRB break marks as Jellyfin Commercial Media Segments.
    /// Each mark becomes a near-zero-length 1 ms Commercial marker.
    /// Reads chapters already stored by the break scanner. Does not run ffmpeg during a library scan.
    /// Commercial skip = None: commercial breaks are never skippable.
    /// </summary>
    public sealed class RightBackMediaSegmentProvider : IMediaSegmentProvider
    {
        public const string ProviderName = "We'll Be Right Back";

        private readonly IChapterManager _chapters;
        private readonly ILibraryManager _libraryManager;

        public RightBackMediaSegmentProvider(IChapterManager chapters, ILibraryManager libraryManager)
        {
            _chapters = chapters;
            _libraryManager = libraryManager;
        }

        public string Name => ProviderName;

        public ValueTask<bool> Supports(BaseItem item)
        {
            var supported = item is Video && !item.IsFolder && !string.IsNullOrEmpty(item.Path);
            return new ValueTask<bool>(supported);
        }

        public Task<IReadOnlyList<MediaSegmentDto>> GetMediaSegments(MediaSegmentGenerationRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = _libraryManager.GetItemById(request.ItemId);
            if (item == null)
            {
                return Task.FromResult<IReadOnlyList<MediaSegmentDto>>(Array.Empty<MediaSegmentDto>());
            }
            if (OriginalFillerHost.Applies(_libraryManager, item))
            {
                return Task.FromResult<IReadOnlyList<MediaSegmentDto>>(Array.Empty<MediaSegmentDto>());
            }

            var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
            var prefix = string.IsNullOrWhiteSpace(config.BreakChapterLabel) ? BreakMark.DefaultLabel : config.BreakChapterLabel;
            var chapters = new List<ChapterEntry>();
            foreach (var chapter in _chapters.GetChapters(item.Id) ?? Array.Empty<MediaBrowser.Model.Entities.ChapterInfo>())
            {
                chapters.Add(JellyfinChapterStore.FromJellyfin(chapter));
            }

            double? runtime = item.RunTimeTicks.HasValue ? item.RunTimeTicks.Value / (double)ChapterEntry.TicksPerSecond : (double?)null;
            var planned = BreakSegmentPlanner.Plan(chapters, prefix, runtime);
            var segments = new List<MediaSegmentDto>(planned.Count);
            foreach (var segment in planned)
            {
                segments.Add(new MediaSegmentDto
                {
                    Id = Guid.NewGuid(),
                    ItemId = item.Id,
                    Type = MediaSegmentType.Commercial,
                    StartTicks = segment.StartTicks,
                    EndTicks = segment.EndTicks
                });
            }
            return Task.FromResult<IReadOnlyList<MediaSegmentDto>>(segments);
        }

        public Task CleanupExtractedData(Guid itemId, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
