using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Entities;
using RightBack.Core.Encoding;
using RightBack.Core.Filler;
using RightBack.Emby.Detection;
using RightBack.Emby.Encoding;

namespace RightBack.Emby.Filler
{
    /// <summary>Emby scan/apply for filler staging. Dry-run by default. Convert stays separate.</summary>
    public sealed class EmbyFillerStaging
    {
        private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMinutes(2);

        private readonly ILibraryManager _libraryManager;
        private readonly IMediaEncoder _mediaEncoder;

        public EmbyFillerStaging(ILibraryManager libraryManager, IMediaEncoder mediaEncoder)
        {
            _libraryManager = libraryManager;
            _mediaEncoder = mediaEncoder;
        }

        public FillerStagingReport Preview()
        {
            var plugin = Plugin.Instance;
            var dir = ReportDirectory(plugin);
            return FillerStagingReport.ReadLatest(dir) ?? new FillerStagingReport { DryRun = true, Summary = "No staging preview yet." };
        }

        public async Task<FillerStagingReport> ScanAsync(bool? dryRun, bool apply, CancellationToken ct)
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Plugin is not loaded.");
            var config = plugin.Configuration ?? new PluginConfiguration();
            var libraryRoot = FillerLibraryRoot(_libraryManager, config);
            var settings = config.GetFillerStagingSettings(libraryRoot, ReportDirectory(plugin));
            if (dryRun.HasValue)
            {
                settings.DryRun = dryRun.Value;
            }
            if (!apply)
            {
                settings.DryRun = true;
            }

            var ffprobe = new EmbyFfprobeRunner(_mediaEncoder, config, plugin.DebugLog);
            var ffmpeg = new EmbyFfmpegProber(_mediaEncoder, null, config.FfmpegPath, plugin.DebugLog).ResolveFfmpegPath();

            bool dryRunNow = !apply || settings.DryRun;
            FillerStagingReport importReport = null;
            if (!string.IsNullOrEmpty(libraryRoot) && FillerStagingPaths.IsReadOnlyLocation(libraryRoot, settings, allowWriteProbe: !dryRunNow))
            {
                var readOnlyFiles = FillerStagingScanner.ListReadOnlyDropFiles(libraryRoot, settings);
                importReport = FillerStagingScanner.ImportFromReadOnly(readOnlyFiles, settings, apply && !settings.DryRun);
            }

            var inbox = FillerStagingPaths.ResolveInboxPath(settings);
            if (!string.IsNullOrEmpty(inbox) && !FillerStagingPaths.IsReadOnlyLocation(inbox, settings, allowWriteProbe: !dryRunNow) && apply && !settings.DryRun)
            {
                try
                {
                    Directory.CreateDirectory(inbox);
                }
                catch (Exception)
                {
                }
            }
            var files = FillerStagingScanner.ListVideoFiles(inbox);
            var clips = new List<FillerStagingClipInput>();
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var probe = await ffprobe.ProbeAsync(file, ProbeTimeout, ct).ConfigureAwait(false);
                double? mean = null;
                if (probe != null && probe.HasAudio)
                {
                    mean = await MeasureMeanVolumeAsync(ffmpeg, file, ct).ConfigureAwait(false);
                }
                clips.Add(new FillerStagingClipInput { Path = file, Probe = probe, MeanVolumeDb = mean });
            }

            var report = FillerStagingScanner.MergeReports(importReport, FillerStagingScanner.Run(clips, settings, apply && !settings.DryRun));
            if (!string.IsNullOrWhiteSpace(settings.ReportDirectory))
            {
                try
                {
                    FillerStagingReport.WritePreview(settings.ReportDirectory, report);
                }
                catch (Exception)
                {
                }
            }
            if (apply && !settings.DryRun && (report.Moved > 0 || report.Copied > 0))
            {
                EmbyFillerIndexService.Instance.Refresh(_libraryManager);
            }
            plugin.DebugLog?.Info("filler-staging", report.Summary);
            return report;
        }

        internal static string ReportDirectory(Plugin plugin)
        {
            if (plugin == null || string.IsNullOrEmpty(plugin.DataFolderPath))
            {
                return string.Empty;
            }
            return Path.Combine(plugin.DataFolderPath, "filler-staging");
        }

        internal static string FillerLibraryRoot(ILibraryManager libraryManager, PluginConfiguration config)
        {
            var name = EmbyFillerIndexService.LibraryName(config);
            try
            {
                foreach (var vf in libraryManager.GetVirtualFolders() ?? new List<VirtualFolderInfo>())
                {
                    if (vf?.Locations == null || !string.Equals(vf.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    foreach (var loc in vf.Locations)
                    {
                        if (!string.IsNullOrWhiteSpace(loc))
                        {
                            return loc.TrimEnd('/', '\\');
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            return string.Empty;
        }

        private static async Task<double?> MeasureMeanVolumeAsync(string ffmpeg, string path, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(ffmpeg))
            {
                return null;
            }
            var run = await LowPriorityProcess.RunAsync(ffmpeg, FillerStagingSilence.BuildArguments(path), ProbeTimeout, belowNormal: true, ct).ConfigureAwait(false);
            if (run.StartFailed || run.TimedOut)
            {
                return null;
            }
            return FillerStagingSilence.ParseMeanVolumeDb(run.StdErr);
        }
    }
}
