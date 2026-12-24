using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Session;
using global::Jellyfin.Data.Enums;
using RightBack.Core.Diagnostics;
using RightBack.Core.Encoding;
using RightBack.Core.Filler;
using RightBack.Core.LiveTv;
using RightBack.Core.Models;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Filler
{
    /// <summary>
    /// One run of an overnight filler check. Media files are only read. Clips are read one at a time by a low-priority ffmpeg,
    /// with a rest after each, and only while nobody is watching. The caller holds Plugin.FillerJobsLock.
    /// </summary>
    internal sealed class JellyfinFillerJobs
    {
        private const string Log = "filler-jobs";

        /// <summary>Change when clips have to be measured again.</summary>
        private const string LoudnessRules = "r128-300s";

        private static readonly TimeSpan IdlePoll = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan ReadTimeout = TimeSpan.FromMinutes(3);

        /// <summary>ffmpeg is frozen this long when someone starts watching. After that it is ended and the clip is read again later.</summary>
        private static readonly TimeSpan MaxFreeze = TimeSpan.FromSeconds(30);

        private readonly ILibraryManager _libraryManager;
        private readonly ISessionManager _sessionManager;
        private readonly Plugin _plugin;
        private readonly PluginConfiguration _config;
        private readonly RollingDebugLog _log;
        private readonly string _ffmpeg;
        private readonly DateTime _stopAt;
        private string _stoppedEarly;
        private bool _sessionErrorLogged;

        public JellyfinFillerJobs(ILibraryManager libraryManager, IMediaEncoder mediaEncoder, ISessionManager sessionManager, DateTime stopAt)
        {
            _libraryManager = libraryManager;
            _sessionManager = sessionManager;
            _plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            _config = _plugin.Configuration;
            _log = _plugin.DebugLog;
            _ffmpeg = new Detection.JellyfinFfmpegProber(mediaEncoder, null, _config.FfmpegPath, _log).ResolveFfmpegPath();
            _stopAt = stopAt;
        }

        // ---- Title cards ----

        public async Task CheckCardsAsync(CancellationToken ct, IProgress<double> progress)
        {
            // An unreadable file ends the run here. Starting over would put back tags that someone took off.
            var path = DataFile("filler-cards.json");
            var ledger = FillerJobLedger.Load(path);
            await ReadClipsAsync("Card check", FindClips(), ledger, path, PeriscopeCardDetector.Rules, async (item, signature) =>
            {
                bool? found = await HasCardAsync(item, ct).ConfigureAwait(false);
                if (found == null)
                {
                    return null;
                }
                var before = ledger.Find(item.Path);
                bool ours = before != null && before.Outcome == FillerJobOutcome.Tagged;
                var current = _libraryManager.GetItemById(item.Id) ?? item;
                bool tagged = HasTag(current, PeriscopeCardDetector.Tag);
                bool takenOff = ours && !tagged && before.Signature == signature;
                if (found.Value && !tagged && !takenOff)
                {
                    SetTags(current, current.Tags.Concat(new[] { PeriscopeCardDetector.Tag }));
                    _log.Info(Log, "Periscope Film card found, tagged " + PeriscopeCardDetector.Tag + ": " + current.Path, current.Id.ToString("N"));
                }
                else if (!found.Value && tagged && ours)
                {
                    SetTags(current, current.Tags.Where(t => !IsTag(t, PeriscopeCardDetector.Tag)));
                    _log.Info(Log, "The card is gone from the changed file, tag removed: " + current.Path, current.Id.ToString("N"));
                }
                return new FillerJobRecord { Outcome = found.Value ? FillerJobOutcome.Tagged : FillerJobOutcome.Nothing };
            }, ct, progress).ConfigureAwait(false);
        }

        /// <summary>Null when the look was interrupted.</summary>
        private async Task<bool?> HasCardAsync(BaseItem item, CancellationToken ct)
        {
            double seconds = Seconds(item);
            // A short clip is covered by the first look.
            bool both = seconds <= 0 || seconds > PeriscopeCardDetector.WindowSeconds;
            foreach (var fromEnd in both ? new[] { false, true } : new[] { false })
            {
                var temp = Path.Combine(Path.GetTempPath(), "wbrb-card-" + Guid.NewGuid().ToString("N") + ".gray");
                try
                {
                    var run = await ReadAsync(PeriscopeCardDetector.BuildArguments(item.Path, fromEnd, temp), ct).ConfigureAwait(false);
                    if (run == null)
                    {
                        return null;
                    }
                    if (run.ExitCode != 0 || !File.Exists(temp) || new FileInfo(temp).Length == 0)
                    {
                        throw new InvalidOperationException("No picture could be read. " + ErrorOf(run));
                    }
                    if (PeriscopeCardDetector.ContainsCard(File.ReadAllBytes(temp)))
                    {
                        return true;
                    }
                }
                finally
                {
                    try { File.Delete(temp); } catch (Exception) { }
                }
            }
            return false;
        }

        // ---- Show promos ----

        /// <summary>Works from names and Emby's metadata, so no media file is opened and every untagged clip is looked at each night.</summary>
        public async Task TagPromosAsync(CancellationToken ct, IProgress<double> progress)
        {
            var path = DataFile("filler-promos.json");
            var ledger = FillerJobLedger.Load(path);
            var clips = FindClips();
            var known = new KnownTitles(FindProgramTitles());
            int tagged = 0;
            try
            {
                for (int i = 0; i < clips.Count && tagged < _config.FillerJobsMaxClipsPerNight; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(100.0 * i / clips.Count);
                    string reason;
                    var title = clips[i].Tags.Any(ShowPromoCatalog.IsPromoTag) ? null : ShowPromoDetector.Detect(Candidate(clips[i]), known, out reason);
                    if (title == null)
                    {
                        continue;
                    }
                    if (!await WaitUntilIdleAsync(ct).ConfigureAwait(false))
                    {
                        break;
                    }
                    var item = _libraryManager.GetItemById(clips[i].Id);
                    var signature = FillerJobLedger.SignatureOf(clips[i].Path);
                    var before = ledger.Find(clips[i].Path);
                    // A tag that was set before and is gone now was taken off by someone.
                    if (item == null || signature == null || item.Tags.Any(ShowPromoCatalog.IsPromoTag) || (before != null && before.Signature == signature))
                    {
                        continue;
                    }
                    // Emby separates stored tags with "|".
                    var tag = ShowPromoCatalog.TagPrefix + ":" + title.Replace('|', ' ').Trim();
                    SetTags(item, item.Tags.Concat(new[] { tag }));
                    ledger.Set(new FillerJobRecord { Path = item.Path, Signature = signature, Outcome = FillerJobOutcome.Tagged, Reason = tag });
                    tagged++;
                    _log.Info(Log, "Tagged " + tag + ": " + item.Path, item.Id.ToString("N"));
                    await RestAsync(ct).ConfigureAwait(false);
                }
            }
            finally
            {
                if (tagged > 0)
                {
                    ledger.Save(path);
                    JellyfinFillerIndexService.Instance.Refresh(_libraryManager);
                }
            }
            Finish("Show promos: looked at " + clips.Count + " clip(s), tagged " + tagged + ".", progress);
        }

        private static ShowPromoCandidate Candidate(BaseItem item)
        {
            return new ShowPromoCandidate
            {
                Path = item.Path,
                Name = item.Name,
                Overview = item.Overview,
                Tags = item.Tags,
                InPromoFolder = FillerPathParser.Parse(item.Path).Type == FillerClipType.Promo,
                DurationSeconds = Seconds(item)
            };
        }

        /// <summary>Shows and movies of the server. In a filler library of the type "Movies" every commercial is a movie too, so that library is left out.</summary>
        private List<string> FindProgramTitles()
        {
            var types = new[] { BaseItemKind.Series, BaseItemKind.Movie };
            var filler = new HashSet<Guid>(_libraryManager.GetItemList(new InternalItemsQuery { Recursive = true, AncestorIds = new[] { FillerLibraryId() }, IncludeItemTypes = types })
                .Where(i => i != null).Select(i => i.Id));
            return _libraryManager.GetItemList(new InternalItemsQuery { Recursive = true, IncludeItemTypes = types, IsVirtualItem = false })
                .Where(i => i != null && !filler.Contains(i.Id) && !string.IsNullOrWhiteSpace(i.Name))
                .Select(i => i.Name)
                .ToList();
        }

        // ---- Loudness ----

        public async Task MeasureLoudnessAsync(CancellationToken ct, IProgress<double> progress)
        {
            await ReadClipsAsync("Loudness", FindClips(), _plugin.FillerLoudness, DataFile("filler-loudness.json"), LoudnessRules, async (item, signature) =>
            {
                var window = new LoudnessWindow(item.Path, 0, FillerLevelPlanner.MaxClipWindowSeconds, SegmentKind.Filler);
                var run = await ReadAsync(window.BuildArguments(null), ct).ConfigureAwait(false);
                if (run == null)
                {
                    return null;
                }
                if (run.ExitCode != 0 && (run.StdErr ?? string.Empty).IndexOf("does not contain any stream", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return new FillerJobRecord { Outcome = FillerJobOutcome.Nothing, Reason = "No audio track." };
                }
                var measured = run.ExitCode == 0 ? LoudnessMeasurement.Parse(run.StdErr) : null;
                if (measured == null)
                {
                    throw new InvalidOperationException("No loudness could be measured. " + ErrorOf(run));
                }
                double seconds = Seconds(item);
                return new FillerJobRecord
                {
                    Outcome = FillerJobOutcome.Measured,
                    Lufs = measured.Lufs,
                    PeakDb = measured.PeakDb,
                    MeasuredSeconds = seconds > 0 ? Math.Min(seconds, FillerLevelPlanner.MaxClipWindowSeconds) : (double?)null
                };
            }, ct, progress).ConfigureAwait(false);
        }

        // ---- Shared ----

        /// <param name="look">Reads one clip. Null means it was interrupted. Any exception counts as a failed attempt.</param>
        private async Task ReadClipsAsync(string name, List<BaseItem> clips, FillerJobLedger ledger, string ledgerPath, string rules,
            Func<BaseItem, string, Task<FillerJobRecord>> look, CancellationToken ct, IProgress<double> progress)
        {
            int done = 0;
            var counts = new Dictionary<FillerJobOutcome, int>();
            try
            {
                foreach (var item in clips)
                {
                    ct.ThrowIfCancellationRequested();
                    if (done >= _config.FillerJobsMaxClipsPerNight)
                    {
                        break;
                    }
                    var signature = FillerJobLedger.SignatureOf(item.Path);
                    if (signature == null || !ledger.NeedsLook(item.Path, signature, rules))
                    {
                        continue;
                    }
                    FillerJobRecord record = null;
                    while (record == null)
                    {
                        if (!await WaitUntilIdleAsync(ct).ConfigureAwait(false))
                        {
                            return;
                        }
                        // Taken for one clip at a time, so a break scan or a conversion gets its turn.
                        await Plugin.ScanLock.WaitAsync(ct).ConfigureAwait(false);
                        try
                        {
                            if (ShouldStop)
                            {
                                return;
                            }
                            signature = FillerJobLedger.SignatureOf(item.Path);
                            if (signature == null)
                            {
                                break;
                            }
                            record = await look(item, signature).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (!(ex is OperationCanceledException))
                        {
                            record = new FillerJobRecord { Outcome = FillerJobOutcome.Failed, Reason = ex.Message };
                        }
                        finally
                        {
                            Plugin.ScanLock.Release();
                        }
                    }
                    if (record == null)
                    {
                        continue;
                    }
                    record.Path = item.Path;
                    record.Signature = signature;
                    record.Rules = rules;
                    ledger.Set(record);
                    if (record.Outcome == FillerJobOutcome.Failed)
                    {
                        _log.Warn(Log, name + ": " + item.Path + ": " + record.Reason + " Attempt " + record.Attempts + " of " + FillerJobLedger.MaxAttempts + ".", item.Id.ToString("N"));
                    }
                    int n;
                    counts.TryGetValue(record.Outcome, out n);
                    counts[record.Outcome] = n + 1;
                    done++;
                    if (done % 20 == 0)
                    {
                        ledger.Save(ledgerPath);
                    }
                    progress?.Report(100.0 * done / Math.Min(clips.Count, _config.FillerJobsMaxClipsPerNight));
                    await RestAsync(ct).ConfigureAwait(false);
                }
            }
            finally
            {
                if (done > 0)
                {
                    ledger.Save(ledgerPath);
                }
                Finish(name + ": read " + done + " of " + clips.Count + " clip(s)" + string.Concat(counts.Select(c => ", " + c.Key.ToString().ToLowerInvariant() + " " + c.Value))
                    + ". The others were already done or are left for the next night.", progress);
            }
        }

        /// <summary>Runs ffmpeg on one clip. Null when someone started watching or ffmpeg cannot be started.</summary>
        private async Task<ProcessRunResult> ReadAsync(string arguments, CancellationToken ct)
        {
            var run = await LowPriorityProcess.RunAsync(_ffmpeg, arguments, ReadTimeout, belowNormal: true, ct, new ProcessPauseOptions
            {
                ShouldPause = IsAnyoneWatching,
                PollInterval = TimeSpan.FromSeconds(1),
                MaxPause = MaxFreeze
            }).ConfigureAwait(false);
            if (run.StartFailed)
            {
                _stoppedEarly = "ffmpeg could not be started";
                return null;
            }
            if (run.TimedOut)
            {
                throw new TimeoutException("Reading the clip took too long.");
            }
            return run.StoppedByPause ? null : run;
        }

        private List<BaseItem> FindClips() => JellyfinFillerIndexService.FindClips(_libraryManager, FillerLibraryId());

        private Guid FillerLibraryId()
        {
            var name = JellyfinFillerIndexService.LibraryName(_config);
            return JellyfinFillerIndexService.FindLibraryId(_libraryManager, name)
                ?? throw new InvalidOperationException("There is no library named '" + name + "'. Set the filler library name in the plugin settings.");
        }

        private string DataFile(string name)
        {
            return string.IsNullOrEmpty(_plugin.DataFolderPath)
                ? throw new InvalidOperationException("The plugin has no data folder.")
                : Path.Combine(_plugin.DataFolderPath, name);
        }

        private static double Seconds(BaseItem item) => (item.RunTimeTicks ?? 0) / (double)ChapterEntry.TicksPerSecond;

        private static bool HasTag(BaseItem item, string tag) => item.Tags.Any(t => IsTag(t, tag));

        private static bool IsTag(string a, string b) => string.Equals(a?.Trim(), b, StringComparison.OrdinalIgnoreCase);

        private static void SetTags(BaseItem item, IEnumerable<string> tags)
        {
            item.Tags = tags.ToArray();
            item.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        }

        private static string ErrorOf(ProcessRunResult run)
        {
            var text = (run.StdErr ?? string.Empty).Trim();
            return "ffmpeg ended with code " + run.ExitCode + ": " + text.Substring(Math.Max(0, text.Length - 300));
        }

        private bool ShouldStop => _stoppedEarly != null || DateTime.Now >= _stopAt;

        private Task RestAsync(CancellationToken ct) => Task.Delay(TimeSpan.FromSeconds(_config.FillerJobsPauseSeconds), ct);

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

        /// <summary>Waits while anyone is watching. False when the run has to end.</summary>
        private async Task<bool> WaitUntilIdleAsync(CancellationToken ct)
        {
            bool waited = false;
            while (!ShouldStop && IsAnyoneWatching())
            {
                if (!waited)
                {
                    _log.Info(Log, "Paused: someone is watching.");
                    waited = true;
                }
                await Task.Delay(IdlePoll, ct).ConfigureAwait(false);
            }
            if (waited && !ShouldStop)
            {
                _log.Info(Log, "Resumed.");
            }
            return !ShouldStop;
        }

        private void Finish(string summary, IProgress<double> progress)
        {
            if (_stoppedEarly == null && DateTime.Now >= _stopAt)
            {
                _stoppedEarly = "the stop hour was reached";
            }
            _log.Info(Log, summary + (_stoppedEarly == null ? string.Empty : " Stopped early: " + _stoppedEarly + "."));
            progress?.Report(100);
        }
    }
}
