using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;
using RightBack.Core.Models;

namespace RightBack.Emby.Encoding
{
    public enum FillerConvertOutcome
    {
        Skipped = 0,
        DryRunPlanned = 1,
        ConvertedAndReplaced = 2,
        Quarantined = 3,
        FailedKeptOriginal = 4
    }

    public sealed class FillerCompatItem
    {
        public string ItemId { get; set; }

        public string Name { get; set; }

        public string Path { get; set; }

        public BaseItem Item { get; set; }
    }

    public sealed class FillerConvertItemResult
    {
        public string ItemId { get; set; }

        public string Path { get; set; }

        public string AuditStatus { get; set; }

        public string Outcome { get; set; }

        public string TargetPath { get; set; }

        public string PlannedCommand { get; set; }

        public string Message { get; set; }

        public List<string> Reasons { get; set; } = new List<string>();
    }

    public sealed class FillerConvertRunResult
    {
        public bool DryRun { get; set; }

        public string Profile { get; set; }

        public bool Quarantine { get; set; }

        public int Considered { get; set; }

        public int Skipped { get; set; }

        public int DryRunPlanned { get; set; }

        public int ConvertedAndReplaced { get; set; }

        public int Quarantined { get; set; }

        public int FailedKeptOriginal { get; set; }

        public List<FillerConvertItemResult> Items { get; set; } = new List<FillerConvertItemResult>();

        public string Summary { get; set; }
    }

    public sealed class FillerAuditItemDto
    {
        public string ItemId { get; set; }

        public string Path { get; set; }

        public string Status { get; set; }

        public string Container { get; set; }

        public string VideoCodec { get; set; }

        public string PixelFormat { get; set; }

        public string AudioCodec { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }

        public double DurationSeconds { get; set; }

        public List<string> Reasons { get; set; } = new List<string>();
    }

    public sealed class FillerAuditResponse
    {
        public string Profile { get; set; }

        public string LibraryName { get; set; }

        public int Total { get; set; }

        public int UniversalOk { get; set; }

        public int NeedsRemux { get; set; }

        public int NeedsReencode { get; set; }

        public int Unprobed { get; set; }

        public int Corrupt { get; set; }

        public int FfprobeRuns { get; set; }

        public Dictionary<string, int> ByContainer { get; set; }

        public Dictionary<string, int> ByVideoCodec { get; set; }

        public Dictionary<string, int> ByAudioCodec { get; set; }

        public List<FillerAuditItemDto> Items { get; set; } = new List<FillerAuditItemDto>();

        public double ElapsedSeconds { get; set; }

        public string Message { get; set; }
    }

    /// <summary>
    /// Audits and safely converts filler clips to universal MP4.
    /// A converted file replaces the original only after ffprobe + FillerConvertVerifier pass.
    /// On any failure the temp file is deleted and the original is left untouched.
    /// </summary>
    public sealed class EmbyFillerConverter
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IMediaSourceManager _mediaSources;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly Plugin _plugin;
        private readonly PluginConfiguration _config;
        private readonly RollingDebugLog _log;
        private readonly EmbyFfprobeRunner _ffprobe;

        public EmbyFillerConverter(ILibraryManager libraryManager, IMediaSourceManager mediaSources, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _mediaSources = mediaSources;
            _mediaEncoder = mediaEncoder;
            _plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            _config = _plugin.Configuration ?? new PluginConfiguration();
            _log = _plugin.DebugLog;
            _ffprobe = new EmbyFfprobeRunner(mediaEncoder, _config, _log);
        }

        public string LibraryName => string.IsNullOrWhiteSpace(_config.FillerLibraryName) ? "Filler" : _config.FillerLibraryName.Trim();

        public string QuarantineRoot => string.IsNullOrWhiteSpace(_config.FillerQuarantineFolder)
            ? Path.Combine(_plugin.DataFolderPath ?? string.Empty, "quarantine")
            : _config.FillerQuarantineFolder;

        private TimeSpan ProbeTimeout => TimeSpan.FromMinutes(2);

        private TimeSpan ConvertTimeout => TimeSpan.FromMinutes(Math.Max(1, _config.PerItemTimeoutMinutes));

        /// <summary>Lists video items in the filler library, plus the library root folders.</summary>
        public List<FillerCompatItem> ListFillerItems(out List<string> roots)
        {
            roots = new List<string>();
            var result = new List<FillerCompatItem>();
            var name = LibraryName;
            long? folderId = null;
            foreach (var vf in _libraryManager.GetVirtualFolders() ?? new List<MediaBrowser.Model.Entities.VirtualFolderInfo>())
            {
                if (vf == null || !string.Equals(vf.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (vf.Locations != null)
                {
                    roots.AddRange(vf.Locations);
                }
                var idText = !string.IsNullOrEmpty(vf.ItemId) ? vf.ItemId : vf.Id;
                long id;
                if (long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                {
                    folderId = id;
                }
                else
                {
                    Guid g;
                    if (Guid.TryParse(idText, out g))
                    {
                        var folder = _libraryManager.GetItemById(g);
                        if (folder != null) folderId = folder.InternalId;
                    }
                }
                break;
            }
            if (!folderId.HasValue)
            {
                return result;
            }
            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                AncestorIds = new[] { folderId.Value },
                MediaTypes = new[] { MediaBrowser.Model.Entities.MediaType.Video },
                IsVirtualItem = false
            });
            foreach (var item in items)
            {
                if (item == null || item.IsFolder || string.IsNullOrEmpty(item.Path) || FillerFileSwapPlanner.IsWorkingFile(item.Path)
                    || RightBack.Core.Filler.FillerStagingPaths.IsExcludedFromIndex(item.Path))
                {
                    continue;
                }
                result.Add(new FillerCompatItem { ItemId = item.GetClientId(), Name = item.Name, Path = item.Path, Item = item });
            }
            result.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        public FillerCompatItem FindById(string itemId)
        {
            List<string> roots;
            foreach (var c in ListFillerItems(out roots))
            {
                if (string.Equals(c.ItemId, itemId?.Trim(), StringComparison.Ordinal))
                {
                    return c;
                }
            }
            return null;
        }

        /// <summary>Reads Emby's stored stream metadata without running ffprobe.</summary>
        public MediaProbeInfo FromEmby(FillerCompatItem clip)
        {
            var info = new MediaProbeInfo { Path = clip.Path, Source = "emby" };
            try
            {
                var fi = new FileInfo(clip.Path);
                info.FileExists = fi.Exists;
                if (fi.Exists)
                {
                    info.FileSizeBytes = fi.Length;
                    info.FileLastWriteUtcTicks = fi.LastWriteTimeUtc.Ticks;
                }
            }
            catch (Exception)
            {
            }
            var item = clip.Item;
            if (item == null)
            {
                return info;
            }
            info.Container = item.Container;
            info.DurationSeconds = (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond;
            try
            {
                var streams = _mediaSources?.GetMediaStreams(item.InternalId);
                if (streams != null)
                {
                    foreach (var s in streams)
                    {
                        if (s == null || s.IsExternal)
                        {
                            continue;
                        }
                        if (!info.HasVideo && s.Type == MediaBrowser.Model.Entities.MediaStreamType.Video)
                        {
                            info.HasVideo = true;
                            info.HasStreamMetadata = true;
                            info.VideoCodec = s.Codec;
                            info.PixelFormat = s.PixelFormat;
                            info.IsInterlaced = s.IsInterlaced;
                            info.Width = s.Width ?? 0;
                            info.Height = s.Height ?? 0;
                        }
                        else if (!info.HasAudio && s.Type == MediaBrowser.Model.Entities.MediaStreamType.Audio)
                        {
                            info.HasAudio = true;
                            info.AudioCodec = s.Codec;
                            info.AudioChannels = s.Channels;
                            info.AudioSampleRate = s.SampleRate;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _log?.Warn("filler-compat", "Could not read Emby streams: " + ex.Message, clip.ItemId);
            }
            return info;
        }

        /// <summary>Sets HasFastStart for MP4 files on disk (fast header walk). Returns true when it was checked.</summary>
        internal static bool CheckFastStart(string path, MediaProbeInfo probe)
        {
            if (probe == null || !probe.FileExists || probe.FileSizeBytes == 0 || string.IsNullOrEmpty(path))
            {
                return false;
            }
            if (!path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".m4v", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            probe.HasFastStart = (probe.FileSizeBytes >= 0 && probe.FileLastWriteUtcTicks != 0
                ? Mp4FastStartCache.GetOrCheckFile(path, probe.FileSizeBytes, probe.FileLastWriteUtcTicks)
                : Mp4FastStartCache.GetOrCheckFile(path)).HasFastStart;
            return true;
        }

        /// <summary>Audits a probed clip and runs the MP4 faststart check when applicable.</summary>
        internal static FillerAuditResult AuditWithFastStart(string path, string itemId, MediaProbeInfo probe, FillerEncodingProfile profile, bool checkFastStart = true)
        {
            var audit = FillerFormatAuditor.Audit(probe, profile, itemId);
            if (checkFastStart && NeedsFastStartCheck(audit.Status) && CheckFastStart(path, probe))
            {
                audit = FillerFormatAuditor.Audit(probe, profile, itemId);
            }
            return audit;
        }

        /// <summary>Audits one clip. Uses ffprobe when Emby has no metadata and allowFfprobe is true.</summary>
        public async Task<KeyValuePair<FillerAuditResult, MediaProbeInfo>> AuditAsync(FillerCompatItem clip, FillerEncodingProfile profile, bool allowFfprobe, CancellationToken ct, bool checkFastStart = true)
        {
            var probe = FromEmby(clip);
            var audit = FillerFormatAuditor.Audit(probe, profile, clip.ItemId);
            if (audit.Status == FillerAuditStatus.Unprobed && allowFfprobe && probe.FileExists && probe.FileSizeBytes != 0)
            {
                probe = await _ffprobe.ProbeAsync(clip.Path, ProbeTimeout, ct).ConfigureAwait(false);
                audit = FillerFormatAuditor.Audit(probe, profile, clip.ItemId);
            }
            if (checkFastStart && NeedsFastStartCheck(audit.Status) && CheckFastStart(clip.Path, probe))
            {
                audit = FillerFormatAuditor.Audit(probe, profile, clip.ItemId);
            }
            return new KeyValuePair<FillerAuditResult, MediaProbeInfo>(audit, probe);
        }

        /// <summary>Only MP4 clips that are UniversalOk or NeedsRemux can change because of faststart; re-encoding writes +faststart anyway.</summary>
        internal static bool NeedsFastStartCheck(FillerAuditStatus status)
        {
            return status == FillerAuditStatus.UniversalOk || status == FillerAuditStatus.NeedsRemux;
        }

        private static readonly object CacheFileLock = new object();
        private static bool _cacheLoaded;

        private string FastStartCachePath => Path.Combine(_plugin.DataFolderPath ?? string.Empty, "faststart-cache.json");

        /// <summary>Loads the saved faststart cache once per server run.</summary>
        private void EnsureFastStartCacheLoaded()
        {
            if (_cacheLoaded)
            {
                return;
            }
            lock (CacheFileLock)
            {
                if (_cacheLoaded)
                {
                    return;
                }
                Mp4FastStartCache.LoadFromFile(FastStartCachePath);
                _cacheLoaded = true;
            }
        }

        private void SaveFastStartCacheIfChanged()
        {
            if (Mp4FastStartCache.UnsavedMisses <= 0)
            {
                return;
            }
            lock (CacheFileLock)
            {
                if (!Mp4FastStartCache.SaveToFile(FastStartCachePath))
                {
                    _log?.Warn("filler-compat", "Could not save faststart cache.");
                }
            }
        }

        private sealed class AuditWork
        {
            public FillerCompatItem Clip;
            public MediaProbeInfo Probe;
            public FillerAuditResult Audit;
        }

        public async Task<FillerAuditResponse> AuditLibraryAsync(string profileName, bool probeUnprobed, int maxProbe, int limit, CancellationToken ct, bool checkFastStart = true)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var profile = FillerCompatProfiles.Resolve(string.IsNullOrWhiteSpace(profileName) ? _config.FillerConvertProfile : profileName);
            if (checkFastStart)
            {
                EnsureFastStartCacheLoaded();
            }
            List<string> roots;
            var clips = ListFillerItems(out roots);
            var summary = new FillerAuditSummary();
            var response = new FillerAuditResponse { Profile = profile.Name, LibraryName = LibraryName };
            int probed = 0;
            var work = new List<AuditWork>(clips.Count);

            // Pass 1: one FromEmby read per clip, plus optional ffprobe for unprobed clips.
            foreach (var clip in clips)
            {
                ct.ThrowIfCancellationRequested();
                var probe = FromEmby(clip);
                var audit = FillerFormatAuditor.Audit(probe, profile, clip.ItemId);
                if (probeUnprobed && audit.Status == FillerAuditStatus.Unprobed && probed < maxProbe
                    && probe.FileExists && probe.FileSizeBytes != 0)
                {
                    probed++;
                    probe = await _ffprobe.ProbeAsync(clip.Path, ProbeTimeout, ct).ConfigureAwait(false);
                    audit = FillerFormatAuditor.Audit(probe, profile, clip.ItemId);
                }
                work.Add(new AuditWork { Clip = clip, Probe = probe, Audit = audit });
            }

            // Pass 2: bounded parallel faststart header checks for MP4/M4V clips that can change.
            if (checkFastStart)
            {
                var toCheck = new List<AuditWork>();
                foreach (var w in work)
                {
                    var path = w.Clip.Path ?? string.Empty;
                    bool mp4 = path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".m4v", StringComparison.OrdinalIgnoreCase);
                    if (mp4 && w.Probe != null && w.Probe.FileExists && w.Probe.FileSizeBytes > 0 && NeedsFastStartCheck(w.Audit.Status))
                    {
                        toCheck.Add(w);
                    }
                }
                System.Threading.Tasks.Parallel.ForEach(toCheck, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, w =>
                {
                    var r = w.Probe.FileLastWriteUtcTicks != 0
                        ? Mp4FastStartCache.GetOrCheckFile(w.Clip.Path, w.Probe.FileSizeBytes, w.Probe.FileLastWriteUtcTicks)
                        : Mp4FastStartCache.GetOrCheckFile(w.Clip.Path);
                    w.Probe.HasFastStart = r.HasFastStart;
                });
                foreach (var w in toCheck)
                {
                    if (w.Probe.HasFastStart == false)
                    {
                        w.Audit = FillerFormatAuditor.Audit(w.Probe, profile, w.Clip.ItemId);
                    }
                }
                SaveFastStartCacheIfChanged();
            }

            var flagged = new List<FillerAuditItemDto>();
            var ok = new List<FillerAuditItemDto>();
            foreach (var w in work)
            {
                summary.Add(w.Audit, w.Probe);
                var dto = ToDto(w.Clip, w.Audit);
                if (w.Audit.Status == FillerAuditStatus.UniversalOk) ok.Add(dto); else flagged.Add(dto);
            }
            response.Total = summary.Total;
            response.UniversalOk = summary.UniversalOk;
            response.NeedsRemux = summary.NeedsRemux;
            response.NeedsReencode = summary.NeedsReencode;
            response.Unprobed = summary.Unprobed;
            response.Corrupt = summary.Corrupt;
            response.FfprobeRuns = probed;
            response.ByContainer = summary.ByContainer;
            response.ByVideoCodec = summary.ByVideoCodec;
            response.ByAudioCodec = summary.ByAudioCodec;
            limit = limit <= 0 ? 100 : limit;
            foreach (var d in flagged)
            {
                if (response.Items.Count >= limit) break;
                response.Items.Add(d);
            }
            foreach (var d in ok)
            {
                if (response.Items.Count >= limit) break;
                response.Items.Add(d);
            }
            sw.Stop();
            response.ElapsedSeconds = Math.Round(sw.Elapsed.TotalSeconds, 3);
            if (clips.Count == 0)
            {
                response.Message = "No video items found in library '" + LibraryName + "'.";
            }
            _log?.Info("filler-compat", "Audit (" + profile.Name + "): total " + response.Total + ", ok " + response.UniversalOk + ", remux " + response.NeedsRemux
                + ", reencode " + response.NeedsReencode + ", unprobed " + response.Unprobed + ", corrupt " + response.Corrupt
                + (checkFastStart ? ", faststart cache hits " + Mp4FastStartCache.Hits + ", misses " + Mp4FastStartCache.Misses : ", faststart check off"));
            return response;
        }

        private static FillerAuditItemDto ToDto(FillerCompatItem clip, FillerAuditResult a)
        {
            return new FillerAuditItemDto
            {
                ItemId = clip.ItemId,
                Path = clip.Path,
                Status = a.Status.ToString(),
                Container = a.Container,
                VideoCodec = a.VideoCodec,
                PixelFormat = a.PixelFormat,
                AudioCodec = a.AudioCodec,
                Width = a.Width,
                Height = a.Height,
                DurationSeconds = Math.Round(a.DurationSeconds, 3),
                Reasons = a.Reasons
            };
        }

        /// <summary>
        /// Converts up to maxItems clips that need work (or one item). Dry run plans only.
        /// Caller must hold Plugin.ConvertLock and Plugin.ScanLock.
        /// </summary>
        public async Task<FillerConvertRunResult> ConvertAsync(string itemId, string profileName, int maxItems, bool dryRun, bool quarantine, CancellationToken ct)
        {
            var profile = FillerCompatProfiles.Resolve(string.IsNullOrWhiteSpace(profileName) ? _config.FillerConvertProfile : profileName);
            EnsureFastStartCacheLoaded();
            var run = new FillerConvertRunResult { DryRun = dryRun, Profile = profile.Name, Quarantine = quarantine };
            var clips = new List<FillerCompatItem>();
            List<string> roots;
            var all = ListFillerItems(out roots);
            if (!string.IsNullOrWhiteSpace(itemId))
            {
                var one = FindById(itemId);
                if (one != null) clips.Add(one);
            }
            else
            {
                clips = all;
            }
            string libraryRoot = roots.Count > 0 ? roots[0] : null;
            int worked = 0;
            _log?.Info("filler-compat", "Convert run started: profile " + profile.Name + ", dryRun " + dryRun + ", quarantine " + quarantine + ", maxItems " + maxItems + ", clips " + clips.Count);

            foreach (var clip in clips)
            {
                ct.ThrowIfCancellationRequested();
                if (maxItems > 0 && worked >= maxItems)
                {
                    break;
                }
                run.Considered++;
                var item = new FillerConvertItemResult { ItemId = clip.ItemId, Path = clip.Path };
                try
                {
                    // Always confirm with ffprobe before deciding to convert or quarantine.
                    var pair = await AuditAsync(clip, profile, allowFfprobe: true, ct).ConfigureAwait(false);
                    var audit = pair.Key;
                    var probe = pair.Value;
                    if (audit.Status == FillerAuditStatus.Unprobed && probe.FileExists && probe.FileSizeBytes != 0)
                    {
                        probe = await _ffprobe.ProbeAsync(clip.Path, ProbeTimeout, ct).ConfigureAwait(false);
                        audit = AuditWithFastStart(clip.Path, clip.ItemId, probe, profile);
                    }
                    item.AuditStatus = audit.Status.ToString();
                    item.Reasons = audit.Reasons;

                    if (audit.Status == FillerAuditStatus.UniversalOk)
                    {
                        Set(item, FillerConvertOutcome.Skipped, "Already universal MP4.");
                    }
                    else if (audit.Status == FillerAuditStatus.Unprobed)
                    {
                        Set(item, FillerConvertOutcome.Skipped, "Could not get stream metadata; left untouched.");
                    }
                    else if (audit.Status == FillerAuditStatus.Corrupt)
                    {
                        worked++;
                        await HandleCorrupt(clip, item, dryRun, quarantine, libraryRoot).ConfigureAwait(false);
                    }
                    else if (audit.Status == FillerAuditStatus.NeedsReencode && profile.NeverReencode)
                    {
                        Set(item, FillerConvertOutcome.Skipped, "DirectEmby never re-encodes; left untouched.");
                    }
                    else
                    {
                        worked++;
                        await ConvertOne(clip, probe, audit, profile, item, dryRun, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Set(item, FillerConvertOutcome.FailedKeptOriginal, "Error: " + ex.Message + "; original left untouched.");
                    _log?.Error("filler-compat", ex, clip.ItemId);
                }
                Count(run, item);
                run.Items.Add(item);
            }

            run.Summary = "Filler convert (" + profile.Name + ", " + (dryRun ? "dry run" : "apply") + "): considered " + run.Considered
                + ", skipped " + run.Skipped + ", planned " + run.DryRunPlanned + ", converted " + run.ConvertedAndReplaced
                + ", quarantined " + run.Quarantined + ", failed " + run.FailedKeptOriginal;
            SaveFastStartCacheIfChanged();
            _plugin.LastFillerConvertSummary = run.Summary;
            _log?.Info("filler-compat", run.Summary);
            return run;
        }

        private Task HandleCorrupt(FillerCompatItem clip, FillerConvertItemResult item, bool dryRun, bool quarantine, string libraryRoot)
        {
            if (!quarantine)
            {
                Set(item, FillerConvertOutcome.Skipped, "Corrupt; quarantine is off, left in place.");
                return Task.CompletedTask;
            }
            if (!File.Exists(clip.Path))
            {
                Set(item, FillerConvertOutcome.Skipped, "Corrupt: file is missing; nothing to quarantine.");
                return Task.CompletedTask;
            }
            var target = FillerFileSwapPlanner.PlanQuarantinePath(clip.Path, libraryRoot, QuarantineRoot);
            item.TargetPath = target;
            if (dryRun)
            {
                Set(item, FillerConvertOutcome.DryRunPlanned, "Dry run: would move corrupt file to quarantine.");
                return Task.CompletedTask;
            }
            var q = FillerFileSwapPlanner.Quarantine(clip.Path, libraryRoot, QuarantineRoot);
            item.TargetPath = q.QuarantinePath ?? target;
            if (q.Success)
            {
                Set(item, FillerConvertOutcome.Quarantined, q.Message);
                _log?.Warn("filler-compat", "Quarantined corrupt filler: " + clip.Path + " -> " + q.QuarantinePath, clip.ItemId);
            }
            else
            {
                Set(item, FillerConvertOutcome.FailedKeptOriginal, q.Message);
            }
            return Task.CompletedTask;
        }

        private async Task ConvertOne(FillerCompatItem clip, MediaProbeInfo probe, FillerAuditResult audit, FillerEncodingProfile profile, FillerConvertItemResult item, bool dryRun, CancellationToken ct)
        {
            var paths = FillerFileSwapPlanner.Plan(clip.Path);
            item.TargetPath = paths.FinalPath;
            var ffmpeg = new Detection.EmbyFfmpegProber(_mediaEncoder, null, _config.FfmpegPath, _log).ResolveFfmpegPath();
            // v1.7.0: GPU encode (NVENC -> QSV -> VAAPI, per LiveTvHardwareAccelMode) when a GPU is present; libx264 otherwise.
            // The size rules do not change: the CPU filters run first, so a clip is never upscaled. Remuxes never use the GPU.
            RightBack.Core.LiveTv.HardwareAccelResolution gpu = null;
            if (_config.FillerConvertUseHardwareAccel && audit.Status != FillerAuditStatus.NeedsRemux)
            {
                try
                {
                    gpu = RightBack.Core.LiveTv.HardwareAccelProbe.Shared.Resolve(ffmpeg, _config.LiveTvHardwareAccelMode, _config.LiveTvVaapiDevicePath);
                }
                catch (Exception ex)
                {
                    _log?.Warn("filler-compat", "GPU probe failed, using libx264: " + ex.Message, clip.ItemId);
                }
                if (gpu != null && gpu.EffectiveMode == RightBack.Core.LiveTv.HardwareAccelMode.Software)
                {
                    gpu = null;
                }
            }
            var loudness = _config.GetFillerLoudnessSettings();
            var args = FillerFormatAuditor.BuildConvertArguments(probe, audit, profile, paths.TempPath, gpu, loudness);
            item.PlannedCommand = FillerFormatAuditor.Quote(ffmpeg) + " " + args;

            if (!paths.OriginalIsMp4 && File.Exists(paths.FinalPath))
            {
                Set(item, FillerConvertOutcome.FailedKeptOriginal, "A different file already exists at " + paths.FinalPath + "; not overwriting.");
                return;
            }
            if (dryRun)
            {
                Set(item, FillerConvertOutcome.DryRunPlanned, "Dry run: would " + (audit.Status == FillerAuditStatus.NeedsRemux ? "remux" : "re-encode") + " to " + paths.FinalPath + ".");
                return;
            }

            TryDelete(paths.TempPath);
            var enc = await LowPriorityProcess.RunAsync(ffmpeg, args, ConvertTimeout, belowNormal: true, ct).ConfigureAwait(false);
            if (gpu != null && (enc.StartFailed || enc.TimedOut || enc.ExitCode != 0) && !ct.IsCancellationRequested)
            {
                // Clean fallback: the GPU encode failed, so redo this one clip with libx264.
                _log?.Warn("filler-compat", "GPU encode (" + RightBack.Core.LiveTv.HardwareAccelPlanner.FormatMode(gpu.EffectiveMode) + ") failed; retrying with libx264.", clip.ItemId);
                TryDelete(paths.TempPath);
                args = FillerFormatAuditor.BuildConvertArguments(probe, audit, profile, paths.TempPath, null, loudness);
                item.PlannedCommand = FillerFormatAuditor.Quote(ffmpeg) + " " + args;
                enc = await LowPriorityProcess.RunAsync(ffmpeg, args, ConvertTimeout, belowNormal: true, ct).ConfigureAwait(false);
            }
            if (enc.StartFailed || enc.TimedOut || enc.ExitCode != 0)
            {
                TryDelete(paths.TempPath);
                var why = enc.StartFailed ? enc.Error : enc.TimedOut ? "ffmpeg timed out" : "ffmpeg exit " + enc.ExitCode + ": " + Tail(enc.StdErr);
                Set(item, FillerConvertOutcome.FailedKeptOriginal, why + "; original left untouched.");
                _log?.Warn("filler-compat", item.Message, clip.ItemId);
                return;
            }

            bool exists = File.Exists(paths.TempPath);
            long size = exists ? new FileInfo(paths.TempPath).Length : 0;
            var tempProbe = exists && size > 0 ? await _ffprobe.ProbeAsync(paths.TempPath, ProbeTimeout, ct).ConfigureAwait(false) : null;
            if (tempProbe != null)
            {
                // The temp name ends in .mp4, so container check uses the extension; also require ffprobe to say mp4.
                var fmt = (tempProbe.Container ?? string.Empty).ToLowerInvariant();
                if (fmt.Length > 0 && !fmt.Contains("mp4"))
                {
                    tempProbe.Path = "temp.notmp4";
                }
            }
            if (tempProbe != null && exists && size > 0)
            {
                tempProbe.HasFastStart = Mp4FastStartChecker.CheckFile(paths.TempPath).HasFastStart;
            }
            var verdict = FillerConvertVerifier.Verify(exists, size, tempProbe, probe);
            if (!verdict.Ok)
            {
                TryDelete(paths.TempPath);
                Set(item, FillerConvertOutcome.FailedKeptOriginal, "Verification failed: " + verdict.Reason + " Original left untouched.");
                _log?.Warn("filler-compat", item.Message, clip.ItemId);
                return;
            }

            var swap = FillerFileSwapPlanner.Swap(paths);
            if (!swap.Success)
            {
                TryDelete(paths.TempPath);
                Set(item, FillerConvertOutcome.FailedKeptOriginal, swap.Message);
                _log?.Warn("filler-compat", swap.Message, clip.ItemId);
                return;
            }
            Set(item, FillerConvertOutcome.ConvertedAndReplaced, (audit.Status == FillerAuditStatus.NeedsRemux ? "Remuxed" : "Re-encoded") + ": " + swap.Message);
            _log?.Info("filler-compat", item.Message + " " + paths.FinalPath, clip.ItemId);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
            }
        }

        private static string Tail(string s)
        {
            s = (s ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length > 300 ? s.Substring(s.Length - 300) : s;
        }

        private static void Set(FillerConvertItemResult item, FillerConvertOutcome outcome, string message)
        {
            item.Outcome = outcome.ToString();
            item.Message = message;
        }

        private static void Count(FillerConvertRunResult run, FillerConvertItemResult item)
        {
            switch (item.Outcome)
            {
                case "Skipped": run.Skipped++; break;
                case "DryRunPlanned": run.DryRunPlanned++; break;
                case "ConvertedAndReplaced": run.ConvertedAndReplaced++; break;
                case "Quarantined": run.Quarantined++; break;
                default: run.FailedKeptOriginal++; break;
            }
        }
    }
}
