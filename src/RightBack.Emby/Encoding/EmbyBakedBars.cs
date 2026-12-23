using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;
using RightBack.Emby.LiveTv;

namespace RightBack.Emby.Encoding
{
    /// <summary>
    /// Finds videos with baked-in bars, tags the confirmed ones, and crops tagged videos. After a verified crop the
    /// original is removed. The rules are in RightBack.Core (BakedBarAnalyzer, BakedBarLedger, BakedBarCropper).
    /// </summary>
    public sealed class EmbyBakedBars
    {
        private const string Log = "baked-bars";
        private const int CheckFramesForTag = 48;

        // The last look before a crop. It costs little next to the encode.
        private const int CheckFramesForCrop = 120;

        private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMinutes(2);

        private readonly ILibraryManager _libraryManager;
        private readonly ILibraryMonitor _libraryMonitor;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly ISessionManager _sessionManager;
        private readonly Plugin _plugin;
        private readonly PluginConfiguration _config;
        private readonly RollingDebugLog _log;
        private readonly EmbyFfprobeRunner _ffprobe;
        private readonly string _ffmpeg;

        private BakedBarLedger _ledger;
        private DateTime _stopAt;
        private string _stoppedEarly;
        private bool _sessionErrorLogged;
        private int _scanned, _tagged, _planned, _cropped, _failed;

        public EmbyBakedBars(ILibraryManager libraryManager, ILibraryMonitor libraryMonitor, IMediaEncoder mediaEncoder, ISessionManager sessionManager)
        {
            _libraryManager = libraryManager;
            _libraryMonitor = libraryMonitor;
            _mediaEncoder = mediaEncoder;
            _sessionManager = sessionManager;
            _plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            _config = _plugin.Configuration;
            _log = _plugin.DebugLog;
            _ffprobe = new EmbyFfprobeRunner(mediaEncoder, _config, _log);
            _ffmpeg = new Detection.EmbyFfmpegProber(_mediaEncoder, null, _config.FfmpegPath, _log).ResolveFfmpegPath();
        }

        private double MinBar => _config.BakedBarsMinBarPercent / 100.0;

        private string ScanSettings => "min=" + _config.BakedBarsMinBarPercent.ToString(CultureInfo.InvariantCulture);

        private string CropSettings => ScanSettings + ";codec=" + _config.BakedBarsVideoCodec + ";visible=" + _config.BakedBarsOnlyVisible;

        private string LedgerPath => string.IsNullOrEmpty(_plugin.DataFolderPath)
            ? throw new InvalidOperationException("The plugin has no data folder.")
            : Path.Combine(_plugin.DataFolderPath, "baked-bars.json");

        private bool ShouldStop => _stoppedEarly != null || DateTime.Now >= _stopAt;

        public async Task RunAsync(CancellationToken ct, IProgress<double> progress)
        {
            _stopAt = BakedBarLedger.StopTime(DateTime.Now, _config.BakedBarsStopHour);
            // An unreadable file ends the run here. Starting over would crop videos again whose crop was undone.
            _ledger = BakedBarLedger.Load(LedgerPath);
            var videos = FindVideos(ct);
            try
            {
                await ScanAsync(videos, ct, progress).ConfigureAwait(false);
                if (_config.BakedBarsEnableCrop)
                {
                    await CropTaggedAsync(videos, ct, progress).ConfigureAwait(false);
                }
            }
            finally
            {
                _ledger.Save(LedgerPath);
            }
            if (_stoppedEarly == null && DateTime.Now >= _stopAt)
            {
                _stoppedEarly = "the stop hour was reached";
            }
            _log.Info(Log, "Baked-in bars: checked " + _scanned + ", tagged " + _tagged + ", "
                + (!_config.BakedBarsEnableCrop ? "cropping is off" : _config.BakedBarsDryRun ? "crops planned (dry run) " + _planned : "cropped " + _cropped)
                + ", failed " + _failed + "." + (_stoppedEarly == null ? string.Empty : " Stopped early: " + _stoppedEarly + "."));
            progress?.Report(100);
        }

        /// <summary>All plain video files in the chosen libraries (none chosen = all), without the Filler library.</summary>
        private List<BaseItem> FindVideos(CancellationToken ct)
        {
            var wanted = new HashSet<string>((_config.BakedBarsLibraries ?? new List<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
            var videos = new Dictionary<long, BaseItem>();
            var folders = _libraryManager.GetVirtualFolders() ?? new List<VirtualFolderInfo>();
            foreach (var missing in wanted.Where(n => !folders.Any(f => string.Equals(f?.Name?.Trim(), n, StringComparison.OrdinalIgnoreCase))))
            {
                _log.Warn(Log, "There is no library named '" + missing + "'.");
            }
            foreach (var folder in folders)
            {
                ct.ThrowIfCancellationRequested();
                var name = folder?.Name?.Trim();
                if (string.IsNullOrEmpty(name) || LibraryOptimizerAuditor.IsFillerLibrary(name, _config.FillerLibraryName) || (wanted.Count > 0 && !wanted.Contains(name)))
                {
                    continue;
                }
                var id = EmbyLibraryOptimizer.ResolveFolderId(_libraryManager, folder);
                if (!id.HasValue)
                {
                    continue;
                }
                foreach (var item in _libraryManager.GetItemList(new InternalItemsQuery
                {
                    Recursive = true,
                    AncestorIds = new[] { id.Value },
                    MediaTypes = new[] { MediaType.Video },
                    IsVirtualItem = false
                }))
                {
                    if (item != null && !item.IsFolder && BakedBarCropper.IsSupportedPath(item.Path))
                    {
                        videos[item.InternalId] = item;
                    }
                }
            }
            return videos.Values.ToList();
        }

        private async Task ScanAsync(List<BaseItem> videos, CancellationToken ct, IProgress<double> progress)
        {
            foreach (var item in videos)
            {
                ct.ThrowIfCancellationRequested();
                if (ShouldStop)
                {
                    return;
                }
                var signature = BakedBarLedger.SignatureOf(item.Path);
                if (signature == null)
                {
                    continue;
                }
                var record = _ledger.Find(item.Path, signature);
                if (record?.Tags != null)
                {
                    // A crop or an undo changed the file extension, so Emby made a new item without the old one's tags.
                    item.SetTags(record.Tags.Aggregate(item.Tags, (tags, tag) => BakedBarTags.Change(tags, tag, null)));
                    item.UpdateToRepository(ItemUpdateType.MetadataEdit);
                    record.Tags = null;
                }
                switch (BakedBarLedger.Decide(item.Tags, record, ScanSettings, CropSettings))
                {
                    case BakedBarAction.MarkCropped:
                        ChangeTags(item, BakedBarTags.Cropped, BakedBarTags.Confirmed);
                        break;
                    case BakedBarAction.ClearCropped:
                        ChangeTags(item, null, BakedBarTags.Cropped);
                        break;
                    case BakedBarAction.Scan when _scanned < _config.BakedBarsMaxScansPerNight:
                        if (!await WaitUntilIdleAsync(ct).ConfigureAwait(false))
                        {
                            return;
                        }
                        await ScanOneAsync(item, signature, ct).ConfigureAwait(false);
                        if (_scanned % 20 == 0)
                        {
                            _ledger.Save(LedgerPath);
                        }
                        progress?.Report(50.0 * _scanned / _config.BakedBarsMaxScansPerNight);
                        break;
                }
            }
        }

        private async Task ScanOneAsync(BaseItem item, string signature, CancellationToken ct)
        {
            _scanned++;
            BakedBarAnalysis analysis;
            try
            {
                var probe = await ProbeAsync(item.Path, ct).ConfigureAwait(false);
                if (probe == null)
                {
                    if (_stoppedEarly == null) Fail(item, signature, BakedBarOutcome.ScanFailed, "ffprobe could not read the file.", ScanSettings);
                    return;
                }
                if (probe.IsRotated)
                {
                    _ledger.Set(item.Path, signature, BakedBarOutcome.NoBars, "Rotated videos are not checked.", ScanSettings, DateTime.UtcNow);
                    return;
                }
                analysis = await AnalyzeAsync(item.Path, probe, CheckFramesForTag, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                Fail(item, signature, BakedBarOutcome.ScanFailed, ex.Message, ScanSettings);
                return;
            }
            if (_stoppedEarly != null)
            {
                return;
            }
            if (analysis.Verdict == BakedBarVerdict.Unreadable)
            {
                Fail(item, signature, BakedBarOutcome.ScanFailed, analysis.Reason, ScanSettings);
                return;
            }
            if (analysis.Verdict == BakedBarVerdict.Confirmed)
            {
                ChangeTags(item, BakedBarTags.Confirmed, null);
                _tagged++;
                _log.Info(Log, "Tagged " + item.Path + ". " + analysis.Reason, item.GetClientId());
            }
            else
            {
                _log.Debug(Log, item.Path + ": " + analysis.Reason, item.GetClientId());
            }
            _ledger.Set(item.Path, signature, analysis.Verdict == BakedBarVerdict.Confirmed ? BakedBarOutcome.Tagged : BakedBarOutcome.NoBars, analysis.Reason, ScanSettings, DateTime.UtcNow);
        }

        private async Task CropTaggedAsync(List<BaseItem> videos, CancellationToken ct, IProgress<double> progress)
        {
            int started = 0;
            foreach (var video in videos)
            {
                ct.ThrowIfCancellationRequested();
                if (ShouldStop || started >= _config.BakedBarsMaxCropsPerNight)
                {
                    return;
                }
                // The tag may have been removed since the list was read, and this must be the current answer.
                var item = _libraryManager.GetItemById(video.InternalId);
                if (item == null || !BakedBarTags.Has(item.Tags, BakedBarTags.Confirmed))
                {
                    continue;
                }
                var signature = BakedBarLedger.SignatureOf(item.Path);
                if (signature == null || BakedBarLedger.Decide(item.Tags, _ledger.Find(item.Path, signature), ScanSettings, CropSettings) != BakedBarAction.Crop)
                {
                    continue;
                }
                if (!await WaitUntilIdleAsync(ct).ConfigureAwait(false))
                {
                    return;
                }
                await Plugin.FileReplaceLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    // Waiting for the lock can take hours, and the file may be a different one by then.
                    if (ShouldStop || BakedBarLedger.SignatureOf(item.Path) != signature)
                    {
                        continue;
                    }
                    if (await CropOneAsync(item, signature, ct).ConfigureAwait(false))
                    {
                        started++;
                    }
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    started++;
                    Fail(item, signature, BakedBarOutcome.CropFailed, ex.Message, CropSettings);
                }
                finally
                {
                    Plugin.FileReplaceLock.Release();
                    _ledger.Save(LedgerPath);
                }
                progress?.Report(50 + 50.0 * started / _config.BakedBarsMaxCropsPerNight);
            }
        }

        /// <summary>Returns true when the video counts toward the nightly limit.</summary>
        private async Task<bool> CropOneAsync(BaseItem item, string signature, CancellationToken ct)
        {
            var path = item.Path;
            var probe = await ProbeAsync(path, ct).ConfigureAwait(false);
            if (probe == null)
            {
                if (_stoppedEarly == null) Fail(item, signature, BakedBarOutcome.CropFailed, "ffprobe could not read the file.", CropSettings);
                return false;
            }
            var unsupported = BakedBarCropper.UnsupportedReason(probe);
            if (unsupported != null)
            {
                Decline(item, signature, unsupported);
                return false;
            }
            var analysis = await AnalyzeAsync(path, probe, CheckFramesForCrop, ct).ConfigureAwait(false);
            if (_stoppedEarly != null)
            {
                return false;
            }
            if (analysis.Verdict == BakedBarVerdict.Unreadable)
            {
                Fail(item, signature, BakedBarOutcome.CropFailed, analysis.Reason, CropSettings);
                return false;
            }
            if (analysis.Verdict != BakedBarVerdict.Confirmed)
            {
                Decline(item, signature, "The closer look before the crop did not confirm the bars. " + analysis.Reason);
                return false;
            }
            double aspect = (double)probe.Width / probe.Height * probe.SarNum / probe.SarDen;
            if (_config.BakedBarsOnlyVisible && !BakedBarAnalyzer.ChangesA16By9Screen(analysis.Bars, aspect))
            {
                Decline(item, signature, "Cropping would not change the picture on a 16:9 screen.");
                return false;
            }

            var area = analysis.Bars.Picture.ToPixels(probe.Width, probe.Height);
            var options = new BakedBarCropOptions { VideoCodec = _config.BakedBarsVideoCodec, Crf = _config.BakedBarsCrf };
            var paths = BakedBarCropper.Plan(path, DateTime.UtcNow);
            if (paths.FinalPath != path && File.Exists(paths.FinalPath))
            {
                Fail(item, signature, BakedBarOutcome.CropFailed, "A different file already exists at " + paths.FinalPath + ".", CropSettings);
                return false;
            }
            var args = BakedBarCropper.BuildCropArguments(probe, area, options, paths);
            if (_config.BakedBarsDryRun)
            {
                _planned++;
                _log.Info(Log, "Dry run, nothing changed. Would crop " + path + " from " + probe.Width + "x" + probe.Height + " to " + area.Width + "x" + area.Height
                    + ": " + FillerFormatAuditor.Quote(_ffmpeg) + " " + args, item.GetClientId());
                return true;
            }
            if (!HasRoom(path, probe.FileSizeBytes))
            {
                _stoppedEarly = "not enough free disk space next to " + path;
                return false;
            }

            try
            {
                var timeout = TimeSpan.FromSeconds(Math.Max(1800, probe.DurationSeconds * 12));
                var encode = await LowPriorityProcess.RunAsync(_ffmpeg, args, timeout, belowNormal: true, ct, new ProcessPauseOptions
                {
                    ShouldPause = IsAnyoneWatching,
                    OnChange = paused => _log.Info(Log, paused ? "Crop paused: someone is watching." : "Crop resumed.", item.GetClientId())
                }).ConfigureAwait(false);
                if (encode.StartFailed || encode.StoppedByPause)
                {
                    _stoppedEarly = encode.StartFailed ? "ffmpeg could not be started" : "someone was watching for too long";
                    return false;
                }
                if (encode.TimedOut || encode.ExitCode != 0)
                {
                    var error = (encode.StdErr ?? string.Empty).Trim();
                    Fail(item, signature, BakedBarOutcome.CropFailed, encode.TimedOut
                        ? "The crop took too long."
                        : "ffmpeg ended with code " + encode.ExitCode + ": " + error.Substring(Math.Max(0, error.Length - 300)), CropSettings);
                    return true;
                }

                var result = await ProbeAsync(paths.TempPath, ct).ConfigureAwait(false);
                var verdict = BakedBarCropper.Verify(result, probe, area, options);
                if (verdict.Ok)
                {
                    // Bars that are left would make RightBack TV crop the picture a second time.
                    var left = await AnalyzeAsync(paths.TempPath, result, BakedBarAnalyzer.SearchFrames, ct).ConfigureAwait(false);
                    if (left.Verdict != BakedBarVerdict.NotConfirmed)
                    {
                        verdict = FillerConvertVerification.Fail("The cropped file still shows bars or cannot be read. " + left.Reason);
                    }
                }
                if (_stoppedEarly != null)
                {
                    return false;
                }
                if (!verdict.Ok)
                {
                    Fail(item, signature, BakedBarOutcome.CropFailed, verdict.Reason, CropSettings);
                    return true;
                }
                // Not limited by the stop hour: the work is done and only the swap is left.
                while (IsAnyoneWatching())
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                }
                var current = _libraryManager.GetItemById(item.InternalId);
                if (BakedBarLedger.SignatureOf(path) != signature || current == null || !BakedBarTags.Has(current.Tags, BakedBarTags.Confirmed))
                {
                    _log.Warn(Log, path + " or its tag changed during the crop. The cropped copy was discarded.", item.GetClientId());
                    return true;
                }

                // Verification already passed. The original is deleted only after the cropped file is in its final path.
                var swap = BakedBarCropper.ReplaceAndRemoveOriginal(paths);
                if (!swap.Success)
                {
                    Fail(item, signature, BakedBarOutcome.CropFailed, swap.Message, CropSettings);
                    return true;
                }
                _cropped++;
                var tags = BakedBarTags.Change(current.Tags, BakedBarTags.Cropped, BakedBarTags.Confirmed);
                _ledger.Set(paths.FinalPath, BakedBarLedger.SignatureOf(paths.FinalPath), BakedBarOutcome.CropResult, analysis.Reason, CropSettings, DateTime.UtcNow,
                    paths.FinalPath == path ? null : tags);
                _ledger.Save(LedgerPath);
                _log.Info(Log, "Cropped " + path + " from " + probe.Width + "x" + probe.Height + " to " + area.Width + "x" + area.Height + ". Original removed.", item.GetClientId());
                ChangeTags(current, BakedBarTags.Cropped, BakedBarTags.Confirmed);
                _libraryMonitor.ReportFileSystemChanged(paths.FinalPath);
                return true;
            }
            finally
            {
                TryDelete(paths.TempPath);
            }
        }

        /// <summary>Puts back an original left by an earlier crop. New crops delete the original. The caller holds BakedBarsLock.</summary>
        public LibrarySwapResult Restore(BaseItem item)
        {
            // Files cropped by an older or lost record are still restored by name.
            var result = BakedBarCropper.Restore(item.Path);
            if (!result.Success)
            {
                return result;
            }
            var ledger = BakedBarLedger.Load(LedgerPath);
            ledger.Set(result.FinalPath, BakedBarLedger.SignatureOf(result.FinalPath), BakedBarOutcome.OriginalOfCrop, "The crop was undone.", CropSettings, DateTime.UtcNow,
                result.FinalPath == item.Path ? null : BakedBarTags.Change(item.Tags, null, BakedBarTags.Cropped));
            ledger.Save(LedgerPath);
            ChangeTags(item, null, BakedBarTags.Cropped);
            _log.Info(Log, result.Message, item.GetClientId());
            _libraryMonitor.ReportFileSystemChanged(result.FinalPath);
            return result;
        }

        private async Task<MediaProbeInfo> ProbeAsync(string path, CancellationToken ct)
        {
            var probe = await _ffprobe.ProbeAsync(path, ProbeTimeout, ct).ConfigureAwait(false);
            if (probe.ProbeToolMissing)
            {
                _stoppedEarly = "ffprobe could not be started";
                return null;
            }
            return probe.ProbeFailed || !probe.FileExists || !probe.HasVideo || probe.Width <= 0 || probe.Height <= 0 ? null : probe;
        }

        private async Task<BakedBarAnalysis> AnalyzeAsync(string path, MediaProbeInfo probe, int checkFrames, CancellationToken ct)
        {
            var temp = Path.Combine(Path.GetTempPath(), "wbrb-bars-" + Guid.NewGuid().ToString("N") + ".rgb");
            int size = checked(probe.Width * probe.Height * 3);
            try
            {
                return await BakedBarAnalyzer.AnalyzeAsync(probe.DurationSeconds, MinBar, checkFrames, async time =>
                {
                    TryDelete(temp);
                    var run = await LowPriorityProcess.RunAsync(_ffmpeg, BakedBarCropper.BuildFrameArguments(path, time, temp), ProbeTimeout, belowNormal: true, ct).ConfigureAwait(false);
                    if (run.StartFailed)
                    {
                        _stoppedEarly = "ffmpeg could not be started";
                        return null;
                    }
                    if (run.ExitCode != 0 || !File.Exists(temp) || new FileInfo(temp).Length != size)
                    {
                        return null;
                    }
                    return new RgbFrame(File.ReadAllBytes(temp), probe.Width, probe.Height);
                }).ConfigureAwait(false);
            }
            finally
            {
                TryDelete(temp);
            }
        }

        private static void ChangeTags(BaseItem item, string add, string remove)
        {
            item.SetTags(BakedBarTags.Change(item.Tags, add, remove));
            item.UpdateToRepository(ItemUpdateType.MetadataEdit);
        }

        private void Fail(BaseItem item, string signature, BakedBarOutcome outcome, string reason, string settings)
        {
            _failed++;
            var record = _ledger.Set(item.Path, signature, outcome, reason, settings, DateTime.UtcNow);
            _log.Warn(Log, item.Path + ": " + reason + " Attempt " + record.Attempts + " of " + BakedBarLedger.MaxAttempts + ".", item.GetClientId());
        }

        private void Decline(BaseItem item, string signature, string reason)
        {
            _ledger.Set(item.Path, signature, BakedBarOutcome.CropDeclined, reason, CropSettings, DateTime.UtcNow);
            _log.Info(Log, "Not cropping " + item.Path + ". " + reason, item.GetClientId());
        }

        private bool IsAnyoneWatching()
        {
            string error;
            var watching = LibraryOptimizerPlayback.IsAnyoneWatching(LiveTvStreamLimiter.Active,
                () => _sessionManager?.Sessions?.Select(s => s != null && s.NowPlayingItem != null), out error);
            if (error != null && !_sessionErrorLogged)
            {
                _log.Warn(Log, "Could not read Emby sessions (" + error + "); treating this as someone watching.");
            }
            _sessionErrorLogged = error != null;
            return watching;
        }

        /// <summary>Waits while anyone is watching. False when the stop hour comes first.</summary>
        private async Task<bool> WaitUntilIdleAsync(CancellationToken ct)
        {
            while (IsAnyoneWatching())
            {
                if (ShouldStop)
                {
                    return false;
                }
                await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            }
            return !ShouldStop;
        }

        /// <summary>The original stays until the cropped file is verified, so the crop needs its own space. Unknown free space does not block.</summary>
        private static bool HasRoom(string path, long originalBytes)
        {
            try
            {
                return new DriveInfo(Path.GetDirectoryName(path)).AvailableFreeSpace > originalBytes * 1.5;
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception)
            {
            }
        }
    }
}
