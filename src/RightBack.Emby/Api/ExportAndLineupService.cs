using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization.Json;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Persistence;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Bridge;
using RightBack.Core.Lineup;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Emby.Api
{

    [Route("/RightBack/Export/FieldStation42", "GET", Summary = "Export saved break marks for FieldStation42")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackFs42Export : IReturn<Fs42BreakManifest>
    {
        [ApiMember(Name = "WriteFile", Description = "Also write <plugin data>/exports/fs42-breaks.json", DataType = "bool", ParameterType = "query")]
        public bool? WriteFile { get; set; }

        [ApiMember(Name = "PathFrom", Description = "Emby path prefix to replace, e.g. /media/", DataType = "string", ParameterType = "query")]
        public string PathFrom { get; set; }

        [ApiMember(Name = "PathTo", Description = "Replacement prefix on the FieldStation42 host, e.g. /mnt/Data/Media/", DataType = "string", ParameterType = "query")]
        public string PathTo { get; set; }
    }

    [Route("/RightBack/Lineup", "GET", Summary = "Resolve a local TV channel lineup from a ZIP code or DMA")]
    [Authenticated]
    public class GetRightBackLineup : IReturn<ChannelLineup>
    {
        public string Zip { get; set; }

        public int? Dma { get; set; }

        [ApiMember(Name = "Channels", Description = "Comma-separated reserved channel numbers to avoid", DataType = "string", ParameterType = "query")]
        public string Channels { get; set; }

        [ApiMember(Name = "Year", Description = "Optional calendar year for historical call signs and affiliations", DataType = "int", ParameterType = "query")]
        public int? Year { get; set; }
    }

    [Route("/RightBack/Lineup/ApplyYear", "POST", Summary = "Rename decade or era local channels to the historical call sign for a lineup year (admin, dry run by default)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackLineupApplyYear : IReturn<LineupYearApplyResult>
    {
        public int? Year { get; set; }

        public string Zip { get; set; }

        public int? Dma { get; set; }

        /// <summary>Default true. Send false to save the renamed channel names.</summary>
        public bool? DryRun { get; set; }
    }

    public class ExportAndLineupService : IService, IRequiresRequest
    {
        /// <summary>Shared ZIP/DMA table cache, keyed by (path, last write time UTC).</summary>
        private static readonly ZipToDmaTableCache ZipTableCache = MarketLineupHelper.ZipTableCache;

        private readonly ILibraryManager _libraryManager;
        private readonly IItemRepository _itemRepository;

        public IRequest Request { get; set; }

        public ExportAndLineupService(ILibraryManager libraryManager, IItemRepository itemRepository)
        {
            _libraryManager = libraryManager;
            _itemRepository = itemRepository;
        }

        public object Get(GetRightBackFs42Export request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var store = plugin.GetSnapshotStore();
            var mappings = new List<PathPrefixMapping>();
            if (!string.IsNullOrEmpty(request.PathFrom))
            {
                mappings.Add(new PathPrefixMapping(request.PathFrom, request.PathTo ?? string.Empty));
            }

            var label = string.IsNullOrWhiteSpace(plugin.Configuration.BreakChapterLabel) ? "WBRB Break" : plugin.Configuration.BreakChapterLabel.Trim();
            var chapters = new EmbyChapterStore(_itemRepository, _libraryManager);
            var manifest = new Fs42ManifestBuilder(store).Build(LookupItem, mappings, id => BreakChapters(chapters, id, label), label);

            plugin.DebugLog.Info("export", "FieldStation42 export: snapshot dir " + store.DirectoryPath + ", snapshot files " + manifest.SnapshotFileCount
                + ", entries " + manifest.Entries.Count + ", skipped " + manifest.Skipped.Count
                + (manifest.Skipped.Count > 0 ? " [" + string.Join("; ", manifest.Skipped) + "]" : string.Empty));

            if (request.WriteFile ?? false)
            {
                var dir = Path.Combine(plugin.DataFolderPath, "exports");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "fs42-breaks.json");
                var temp = path + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(Fs42BreakManifest)).WriteObject(stream, manifest);
                }
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(temp, path);
                plugin.DebugLog.Info("export", "Wrote FieldStation42 manifest: " + path + " (" + manifest.Entries.Count + " entries)");
            }
            else
            {
                plugin.DebugLog.Info("export", "FieldStation42 manifest built: " + manifest.Entries.Count + " entries, " + manifest.Skipped.Count + " skipped");
            }
            return manifest;
        }

        private Fs42ItemInfo LookupItem(string itemId)
        {
            var item = FindItem(itemId);
            if (item == null)
            {
                return null;
            }
            var path = item.Path;
            return new Fs42ItemInfo
            {
                MediaPath = path,
                Title = item.Name,
                DurationSeconds = Math.Round((item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond, 3),
                OriginalFiller = LiveTv.OriginalFillerHost.Applies(_libraryManager, item)
            };
        }

        private BaseItem FindItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                return null;
            }
            itemId = itemId.Trim();
            long id;
            Guid guid;
            if (itemId.Length < 32 && long.TryParse(itemId, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
            {
                return _libraryManager.GetItemById(id);
            }
            if (Guid.TryParse(itemId, out guid))
            {
                return _libraryManager.GetItemById(guid);
            }
            return null;
        }

        /// <summary>Current chapter positions (seconds) on the item that are plugin break marks.</summary>
        private static IList<double> BreakChapters(EmbyChapterStore chapters, string itemId, string label)
        {
            var result = new List<double>();
            var list = chapters.GetChapters(itemId);
            if (list == null)
            {
                return result;
            }
            foreach (var c in list)
            {
                if (c != null && !string.IsNullOrEmpty(c.Name) && c.Name.TrimStart().StartsWith(label, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(c.StartSeconds);
                }
            }
            return result;
        }

        public object Get(GetRightBackLineup request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;

            bool reloaded, fileMissing;
            Exception loadError;
            var table = ZipTableCache.Get(config.ZipDmaTablePath, out reloaded, out fileMissing, out loadError);
            if (reloaded)
            {
                if (loadError != null)
                {
                    plugin.DebugLog.Error("lineup", loadError);
                }
                else if (fileMissing)
                {
                    plugin.DebugLog.Warn("lineup", "ZIP-DMA table not found: " + config.ZipDmaTablePath);
                }
                else if (!string.IsNullOrWhiteSpace(config.ZipDmaTablePath))
                {
                    plugin.DebugLog.Info("lineup", "Loaded " + ZipTableCache.LastFileRows + " ZIP rows from " + config.ZipDmaTablePath);
                }
            }

            var zip = string.IsNullOrWhiteSpace(request.Zip) ? config.DefaultZipCode : request.Zip;
            int? dma = request.Dma;
            // The default DMA override only applies when the caller gave neither a zip nor a dma.
            if (!dma.HasValue && string.IsNullOrWhiteSpace(request.Zip) && !string.IsNullOrWhiteSpace(config.DefaultDmaOverride))
            {
                int parsed;
                if (int.TryParse(config.DefaultDmaOverride.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    dma = parsed;
                }
            }

            var reserved = new List<string>();
            if (!string.IsNullOrWhiteSpace(request.Channels))
            {
                foreach (var part in request.Channels.Split(','))
                {
                    reserved.Add(part.Trim());
                }
            }

            var lineup = new LineupResolver(table).Resolve(zip, dma, reserved, request.Year);
            plugin.DebugLog.Info("lineup", "Lineup zip=" + (zip ?? "-") + " dma=" + (lineup.DmaCode?.ToString(CultureInfo.InvariantCulture) ?? "-") + " year=" + (request.Year?.ToString(CultureInfo.InvariantCulture) ?? "-") + " stations=" + lineup.Stations.Count);
            return lineup;
        }

        public object Post(PostRightBackLineupApplyYear request)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration;
            if (!request.Year.HasValue)
            {
                return new LineupYearApplyResult
                {
                    DryRun = request.DryRun ?? true,
                    Notes = { "Year is required." }
                };
            }

            bool reloaded, fileMissing;
            Exception loadError;
            var table = ZipTableCache.Get(config.ZipDmaTablePath, out reloaded, out fileMissing, out loadError);
            if (reloaded && loadError != null)
            {
                plugin.DebugLog.Error("lineup", loadError);
            }

            var zip = string.IsNullOrWhiteSpace(request.Zip) ? config.DefaultZipCode : request.Zip;
            int? dma = request.Dma;
            if (!dma.HasValue && string.IsNullOrWhiteSpace(request.Zip) && !string.IsNullOrWhiteSpace(config.DefaultDmaOverride))
            {
                int parsed;
                if (int.TryParse(config.DefaultDmaOverride.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    dma = parsed;
                }
            }

            var lineup = new LineupResolver(table).Resolve(zip, dma, null);
            var dryRun = request.DryRun ?? true;
            if (!lineup.DmaCode.HasValue)
            {
                return new LineupYearApplyResult
                {
                    Year = request.Year.Value,
                    DryRun = dryRun,
                    Notes = { "No market could be resolved. Pass Zip or Dma, or set DefaultZipCode." }
                };
            }

            var channels = VirtualChannelStore.Parse(config.LiveTvChannelsJson);
            var result = LineupYearApplier.Apply(channels, lineup.DmaCode.Value, request.Year.Value, dryRun);
            if (!dryRun && result.Changes.Count > 0)
            {
                config.LiveTvChannelsJson = VirtualChannelStore.ToJson(channels);
                plugin.SaveConfiguration();
                CombinedLiveTvService.ClientCache.InvalidateAll();
                RightBack.Emby.LiveTv.EmbyGuideSync.SettingsChanged();
            }
            plugin.DebugLog.Info("lineup", "ApplyYear year=" + request.Year.Value + " dma=" + lineup.DmaCode.Value + " dryRun=" + dryRun + " changes=" + result.Changes.Count);
            return result;
        }
    }
}
