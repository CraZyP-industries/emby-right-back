using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;
using RightBack.Core.LiveTv;
using RightBack.Jellyfin.Api;

namespace RightBack.Jellyfin.Tasks
{
    /// <summary>
    /// Low-priority periodic Emby scheduled task that verifies proxied FAST/IPTV streams,
    /// tracks consecutive failures, marks dead streams Offline, and restores newly-online streams.
    /// </summary>
    public class StreamHealthCheckTask : IScheduledTask
    {
        public string Name => "We'll Be Right Back: Stream Health Check";

        public string Key => "RightBackStreamHealthCheck";

        public string Description => "Periodically probes enabled FAST/IPTV proxy streams to track online/offline status, auto-hide dead streams when enabled, and restore recovered streams.";

        public string Category => "We'll Be Right Back";

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            int hours = Plugin.Instance?.Configuration?.StreamHealthCheckIntervalHours ?? 6;
            hours = Math.Max(1, Math.Min(168, hours));
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfoType.IntervalTrigger,
                    IntervalTicks = TimeSpan.FromHours(hours).Ticks
                }
            };
        }

        public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var log = plugin?.DebugLog;

            if (!config.EnablePeriodicStreamHealthCheck)
            {
                log?.Info("stream-health", "Periodic stream health check is disabled in plugin settings; skipping.");
                progress?.Report(100);
                return;
            }

            if (!await Plugin.StreamHealthLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                log?.Info("stream-health", "A stream health check is already running; skipping overlapping trigger.");
                progress?.Report(100);
                return;
            }

            try
            {
                var effectiveSources = FastIptvCatalog.ResolveEffectiveSources(config.M3uProxySourcesJson, config.EnabledCatalogSourceIds);
                var targets = new List<StreamCheckTarget>();
                int sourcesLoaded = 0;

                foreach (var eff in effectiveSources)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var src = eff.Source;
                    if (src == null || !src.Enabled) continue;

                    bool cached;
                    string error;
                    string m3u = M3uProxyService.FetchUpstreamCached(src, out cached, out error);
                    if (m3u == null)
                    {
                        log?.Warn("stream-health", "Skipping source " + src.Id + ": " + (error ?? "fetch failed"));
                        continue;
                    }
                    sourcesLoaded++;
                    foreach (var entry in M3uProxyRewriter.ParseEntries(m3u))
                    {
                        if (!string.IsNullOrWhiteSpace(entry.StreamUrl))
                        {
                            targets.Add(new StreamCheckTarget
                            {
                                SourceId = src.Id,
                                ChannelName = entry.Name,
                                TvgId = entry.TvgId,
                                StreamUrl = entry.StreamUrl
                            });
                        }
                    }
                }

                var tracker = plugin != null ? plugin.GetStreamHealthTracker() : new StreamHealthTracker();
                var prober = new HttpStreamHealthProber(TimeSpan.FromSeconds(8));
                var summary = await tracker.CheckStreamsAsync(
                    targets,
                    prober,
                    config.StreamHealthFailureThreshold,
                    config.StreamHealthMaxConcurrency,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                tracker.PruneStaleRecords(TimeSpan.FromDays(14));
                plugin?.SaveStreamHealthTracker();
                Api.CombinedLiveTvService.ClientCache.InvalidateAll();
                Api.CombinedLiveTvService.TriggerBackgroundWarmup();

                string summaryText = string.Format(
                    "Checked {0} stream(s) across {1} source(s) in {2}ms: {3} online, {4} offline ({5} newly offline, {6} recovered), {7} unknown.",
                    summary.TotalChecked, sourcesLoaded, summary.DurationMs,
                    summary.Online, summary.Offline, summary.NewlyOffline, summary.NewlyRecovered, summary.Unknown);

                if (plugin != null)
                {
                    plugin.LastStreamHealthSummary = summaryText;
                    plugin.LastStreamHealthUtc = DateTime.UtcNow;
                }
                log?.Info("stream-health", summaryText);
                progress?.Report(100);
            }
            finally
            {
                Plugin.StreamHealthLock.Release();
            }
        }
    }
}
