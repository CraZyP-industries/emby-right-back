using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.LiveTv;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/LiveTv/Proxy/Sources", "GET", Summary = "List M3U renumbering proxy sources (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackM3uProxySources
    {
    }

    [Route("/RightBack/LiveTv/Proxy/Catalog", "GET", Summary = "List curated free legal US FAST/IPTV catalog with enabled status")]
    [Authenticated]
    public class GetRightBackM3uProxyCatalog
    {
    }

    [Route("/RightBack/LiveTv/Proxy/m3u", "GET", Summary = "Renumbered copy of an upstream M3U playlist")]
    [Authenticated]
    public class GetRightBackM3uProxyM3u
    {
        public string Source { get; set; }
        public bool? HideOffline { get; set; }
    }

    [Route("/RightBack/LiveTv/Proxy/Preview", "GET", Summary = "Preview M3U proxy renumbering (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackM3uProxyPreview
    {
        public string Source { get; set; }
        public bool? HideOffline { get; set; }
    }

    [Route("/RightBack/LiveTv/Proxy/Channels", "GET", Summary = "List proxy channels with detected language, source, and language-filter counts (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackM3uProxyChannels
    {
        public string Source { get; set; }
    }

    [Route("/RightBack/LiveTv/Proxy/Channels/DetectLanguage", "POST", Summary = "Detect and persist language tags for untagged proxy channels (admin)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackM3uProxyDetectLanguage
    {
        public string Source { get; set; }
    }

    [Route("/RightBack/LiveTv/Proxy/Channels/Language", "POST", Summary = "Set or clear a per-channel language tag override (admin)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackM3uProxyChannelLanguage
    {
        public string SourceId { get; set; }
        public string Key { get; set; }
        public string Language { get; set; }
    }

    public sealed class M3uProxySourceDto
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string SourceUrl { get; set; }
        public string EpgUrl { get; set; }
        public string ReservePreset { get; set; }
        public int MinChannelNumber { get; set; }
        public int Offset { get; set; }
        public int RangeSize { get; set; }
        public int RangeStart { get; set; }
        public int RangeEnd { get; set; }
        public bool ShiftAll { get; set; }
        public List<string> ReservedNumbers { get; set; }
        public bool Enabled { get; set; }
        public bool FromCatalog { get; set; }
        public bool HasCustomOverride { get; set; }
        public string ProxyPath { get; set; }
    }

    public sealed class M3uProxySourcesResponse
    {
        public List<M3uProxySourceDto> Sources { get; set; } = new List<M3uProxySourceDto>();
        public List<string> ActiveVirtualChannelNumbers { get; set; } = new List<string>();
    }

    public sealed class FastIptvCatalogItemDto
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Caveat { get; set; }
        public string ReservePreset { get; set; }
        public int Offset { get; set; }
        public string ChannelBand { get; set; }
        public bool ShiftAll { get; set; }
        public string SourceUrl { get; set; }
        public string EpgUrl { get; set; }
        public bool EnabledInCatalog { get; set; }
        public bool HasCustomOverride { get; set; }
        public bool EffectivelyEnabled { get; set; }
        public string ProxyPath { get; set; }
    }

    public sealed class FastIptvCatalogResponse
    {
        public int TotalSources { get; set; }
        public int EnabledCount { get; set; }
        public List<FastIptvCatalogItemDto> Catalog { get; set; } = new List<FastIptvCatalogItemDto>();
    }

    public sealed class M3uProxyPreviewResponse
    {
        public string Source { get; set; }
        public int TotalChannels { get; set; }
        public int ShiftedChannels { get; set; }
        public int UnnumberedAssigned { get; set; }
        public int ReservedCount { get; set; }
        public int OfflineExcludedCount { get; set; }
        public int RangeStart { get; set; }
        public int RangeEnd { get; set; }
        public int RangeDroppedCount { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();
        public bool ServedFromCache { get; set; }
        public List<M3uRenumberedEntry> Mappings { get; set; } = new List<M3uRenumberedEntry>();
        public int LanguageExcludedCount { get; set; }
        public ChannelLanguageCountSummary LanguageCounts { get; set; }
        public string Error { get; set; }
    }

    public sealed class M3uProxyChannelDto
    {
        public string SourceId { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
        public string TvgId { get; set; }
        public string Number { get; set; }
        public string Group { get; set; }
        public string Language { get; set; }
        public string LanguageLabel { get; set; }
        public string LanguageSource { get; set; }
        public int LanguageConfidence { get; set; }
        public bool Included { get; set; }
        public bool HasOverride { get; set; }
        public bool OverrideEnabled { get; set; }
    }

    public sealed class M3uProxyChannelsResponse
    {
        public List<M3uProxyChannelDto> Channels { get; set; } = new List<M3uProxyChannelDto>();
        public ChannelLanguageCountSummary LanguageCounts { get; set; } = new ChannelLanguageCountSummary();
        public string Error { get; set; }
    }

    public sealed class M3uProxyDetectLanguageResponse
    {
        public int Tagged { get; set; }
        public int SkippedUserOverride { get; set; }
        public int SkippedPlaylist { get; set; }
        public int Unknown { get; set; }
        public List<M3uProxyChannelDto> Channels { get; set; } = new List<M3uProxyChannelDto>();
        public ChannelLanguageCountSummary LanguageCounts { get; set; } = new ChannelLanguageCountSummary();
        public string Error { get; set; }
    }

    /// <summary>Fetches upstream M3U playlists and XMLTV guides, serving renumbered copies that keep reserved channel numbers free.</summary>
    public class M3uProxyService : IService, IRequiresRequest
    {
        public IRequest Request { get; set; }

        private sealed class CacheEntry
        {
            public string Url;
            public string Content;
            public DateTime FetchedUtc;
        }

        private sealed class ParsedEpgCacheEntry
        {
            public string Xml;
            public XmltvLanguageParseResult Parsed;
        }

        private static readonly object CacheSync = new object();
        private static readonly Dictionary<string, CacheEntry> Cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, CacheEntry> XmltvCache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ParsedEpgCacheEntry> ParsedEpgCache = new Dictionary<string, ParsedEpgCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan XmltvFreshFor = TimeSpan.FromMinutes(15);
        private const int MaxBytes = 50 * 1024 * 1024;
        private const int MaxXmltvBytes = 100 * 1024 * 1024;

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        internal static List<string> ActiveNumbers(PluginConfiguration config)
        {
            // v1.2: every enabled WBRB virtual channel (locals 1-99, 101/102, cable presets 201-214 or the user's own numbers,
            // custom channels) plus disabled cable channels, so no FAST/IPTV proxy channel can ever land on one of them.
            return VirtualChannelNumbering.ActiveNumbers(VirtualChannelStore.Parse(config.LiveTvChannelsJson));
        }

        public object Get(GetRightBackM3uProxyCatalog request)
        {
            var config = Config;
            var enabledCatalogIds = FastIptvCatalog.ParseEnabledIds(config.EnabledCatalogSourceIds);
            var customById = new Dictionary<string, M3uProxySource>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in M3uProxySourceStore.Parse(config.M3uProxySourcesJson))
            {
                customById[c.Id] = c;
            }

            var response = new FastIptvCatalogResponse();
            foreach (var entry in FastIptvCatalog.All)
            {
                M3uProxySource custom;
                bool hasCustom = customById.TryGetValue(entry.Id, out custom);
                bool inCatalog = enabledCatalogIds.Contains(entry.Id);
                bool effectiveEnabled = hasCustom ? custom.Enabled : inCatalog;
                if (effectiveEnabled) response.EnabledCount++;

                response.Catalog.Add(new FastIptvCatalogItemDto
                {
                    Id = entry.Id,
                    Name = entry.Name,
                    Description = entry.Description,
                    Caveat = entry.Caveat,
                    ReservePreset = entry.ReservePreset,
                    Offset = hasCustom ? custom.Offset : entry.Offset,
                    ChannelBand = (hasCustom ? custom.Offset : entry.Offset) + "-" + ((hasCustom ? custom.Offset : entry.Offset) + (hasCustom ? custom.EffectiveRangeSize : M3uProxySource.DefaultRangeSize) - 1),
                    ShiftAll = hasCustom ? custom.ShiftAll : entry.ShiftAll,
                    SourceUrl = M3uProxySourceStore.MaskUrl(hasCustom ? custom.SourceUrl : entry.SourceUrl),
                    EpgUrl = M3uProxySourceStore.MaskUrl(hasCustom && !string.IsNullOrWhiteSpace(custom.EpgUrl) ? custom.EpgUrl : entry.EpgUrl),
                    EnabledInCatalog = inCatalog,
                    HasCustomOverride = hasCustom,
                    EffectivelyEnabled = effectiveEnabled,
                    ProxyPath = "/RightBack/LiveTv/Proxy/m3u?source=" + Uri.EscapeDataString(entry.Id)
                });
            }
            response.TotalSources = response.Catalog.Count;
            return response;
        }

        public object Get(GetRightBackM3uProxySources request)
        {
            var config = Config;
            var response = new M3uProxySourcesResponse { ActiveVirtualChannelNumbers = ActiveNumbers(config) };
            foreach (var eff in FastIptvCatalog.ResolveEffectiveSources(config.M3uProxySourcesJson, config.EnabledCatalogSourceIds))
            {
                var s = eff.Source;
                response.Sources.Add(new M3uProxySourceDto
                {
                    Id = s.Id,
                    Name = s.Name,
                    SourceUrl = M3uProxySourceStore.MaskUrl(s.SourceUrl),
                    EpgUrl = M3uProxySourceStore.MaskUrl(s.EpgUrl),
                    ReservePreset = string.IsNullOrWhiteSpace(s.ReservePreset) ? "broadcast" : s.ReservePreset,
                    MinChannelNumber = s.EffectiveMinChannelNumber,
                    Offset = s.Offset,
                    RangeSize = s.EffectiveRangeSize,
                    RangeStart = s.EffectiveRangeStart,
                    RangeEnd = s.EffectiveRangeEnd,
                    ShiftAll = s.ShiftAll,
                    ReservedNumbers = s.ReservedNumbers,
                    Enabled = s.Enabled,
                    FromCatalog = eff.FromCatalog,
                    HasCustomOverride = eff.HasCustomOverride,
                    ProxyPath = "/RightBack/LiveTv/Proxy/m3u?source=" + Uri.EscapeDataString(s.Id)
                });
            }
            return response;
        }

        public object Get(GetRightBackM3uProxyM3u request)
        {
            M3uProxySource source;
            string content;
            bool cached;
            string error;
            int status;
            if (!TryGetRewritten(request.Source, request.HideOffline, out source, out content, out cached, out error, out status))
            {
                return new StreamingHttpResult("{\"error\":\"" + error + "\"}", "application/json", status);
            }
            var config = Config;
            if (config.EnableMpegTsHlsRemux && source != null)
            {
                string token = IncomingApiKey();
                content = MpegTsHlsRemux.RewritePlaylist(content, source.Id, BaseUrl(), true, token, !string.IsNullOrWhiteSpace(token));
            }
            return new StreamingHttpResult(content, "audio/x-mpegurl; charset=utf-8");
        }

        /// <summary>Looks up one rewritten proxy channel's upstream URL. The caller never supplies the URL.</summary>
        internal static bool TryResolveChannelStream(string sourceId, string channelNumber, out string streamUrl, out string error, out int status)
        {
            streamUrl = null;
            M3uProxySource source;
            string content;
            bool cached;
            if (!TryGetRewritten(sourceId, null, out source, out content, out cached, out error, out status))
            {
                return false;
            }
            streamUrl = MpegTsHlsRemux.FindUpstreamUrl(content, channelNumber);
            if (string.IsNullOrWhiteSpace(streamUrl))
            {
                error = "Unknown proxy channel.";
                status = 404;
                return false;
            }
            return true;
        }

        public object Get(GetRightBackM3uProxyPreview request)
        {
            M3uProxySource source;
            string content;
            bool cached;
            string error;
            int status;
            var response = new M3uProxyPreviewResponse { Source = request.Source };
            if (!TryGetRewritten(request.Source, request.HideOffline, out source, out content, out cached, out error, out status, response))
            {
                response.Error = error;
            }
            return response;
        }

        public object Get(GetRightBackM3uProxyChannels request)
        {
            return ListChannels(request != null ? request.Source : null);
        }

        public object Post(PostRightBackM3uProxyDetectLanguage request)
        {
            return DetectAndTagAll(request != null ? request.Source : null);
        }

        public object Post(PostRightBackM3uProxyChannelLanguage request)
        {
            var response = new M3uProxyChannelsResponse();
            if (request == null || string.IsNullOrWhiteSpace(request.Key))
            {
                response.Error = "Missing channel key.";
                return response;
            }
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var store = LanguageTags(config);
            store.SetUserOverride(request.SourceId, request.Key, request.Language, DateTime.UtcNow);
            config.ProxyChannelLanguageTagsJson = ChannelLanguageTagStore.Serialize(store);
            plugin?.SaveConfiguration();
            CombinedLiveTvService.InvalidateClientCache();
            return ListChannels(request.SourceId);
        }

        internal static ChannelLanguageFilterSettings LanguageSettings(PluginConfiguration config)
        {
            config = config ?? new PluginConfiguration();
            return new ChannelLanguageFilterSettings
            {
                EnglishOnly = config.ProxyLanguageEnglishOnly,
                AllowedLanguages = config.ProxyLanguageAllowedLanguages ?? string.Empty,
                IncludeUnknown = config.ProxyLanguageIncludeUnknown
            };
        }

        internal static ChannelLanguageOverrideMap LanguageOverrides(PluginConfiguration config)
        {
            return ChannelLanguageOverrideMap.Parse(config != null ? config.ProxyChannelOverridesJson : null);
        }

        internal static ChannelLanguageTagStore LanguageTags(PluginConfiguration config)
        {
            return ChannelLanguageTagStore.Parse(config != null ? config.ProxyChannelLanguageTagsJson : null);
        }

        internal static string LoadEpgXml(M3uProxySource source, bool fetchIfMissing)
        {
            if (source == null || !source.HasSafeEpgUrl)
            {
                return null;
            }
            if (fetchIfMissing)
            {
                bool cached;
                string error;
                return FetchXmltvCached(source.EpgUrl, out cached, out error);
            }
            return GetCachedXmltvIfPresent(source.EpgUrl);
        }

        internal static XmltvLanguageParseResult LoadEpgParsed(M3uProxySource source, bool fetchIfMissing)
        {
            return ParseEpgCached(source != null ? source.EpgUrl : null, LoadEpgXml(source, fetchIfMissing));
        }

        internal static XmltvLanguageParseResult ParseEpgCached(string epgUrl, string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return XmltvLanguageParseResult.Empty;
            }
            string key = string.IsNullOrWhiteSpace(epgUrl) ? xml : epgUrl.Trim();
            lock (CacheSync)
            {
                ParsedEpgCacheEntry cached;
                if (ParsedEpgCache.TryGetValue(key, out cached) && cached != null && object.ReferenceEquals(cached.Xml, xml))
                {
                    return cached.Parsed ?? XmltvLanguageParseResult.Empty;
                }
            }
            var parsed = ChannelLanguageDetector.ParseXmltv(xml);
            lock (CacheSync)
            {
                ParsedEpgCache[key] = new ParsedEpgCacheEntry { Xml = xml, Parsed = parsed };
            }
            return parsed;
        }

        internal static Dictionary<string, string> LoadEpgLanguages(M3uProxySource source, bool fetchIfMissing)
        {
            return LoadEpgParsed(source, fetchIfMissing).Languages;
        }

        internal static Dictionary<string, string> LoadEpgText(M3uProxySource source, bool fetchIfMissing)
        {
            return LoadEpgParsed(source, fetchIfMissing).Text;
        }

        internal static ChannelLanguagePlaylistResult ApplyLanguageFilter(string m3u, M3uProxySource source, PluginConfiguration config, bool fetchEpg)
        {
            var settings = LanguageSettings(config);
            var overrides = LanguageOverrides(config);
            var tags = LanguageTags(config);
            bool needEpg = fetchEpg || settings.IsActive || overrides.Count > 0 || tags.Count > 0;
            var parsed = LoadEpgParsed(source, needEpg);
            return ChannelLanguageFilter.ApplyToPlaylist(m3u, source != null ? source.Id : null, parsed.Languages, parsed.Text, tags, settings, overrides);
        }

        internal static ChannelLanguagePlaylistResult ApplyLanguageFilter(string m3u, M3uProxySource source, PluginConfiguration config, XmltvLanguageParseResult parsed)
        {
            var settings = LanguageSettings(config);
            var overrides = LanguageOverrides(config);
            var tags = LanguageTags(config);
            parsed = parsed ?? XmltvLanguageParseResult.Empty;
            return ChannelLanguageFilter.ApplyToPlaylist(m3u, source != null ? source.Id : null, parsed.Languages, parsed.Text, tags, settings, overrides);
        }

        internal static M3uProxyDetectLanguageResponse DetectAndTagAll(string sourceId)
        {
            var plugin = Plugin.Instance;
            var config = plugin?.Configuration ?? new PluginConfiguration();
            var store = LanguageTags(config);
            var response = new M3uProxyDetectLanguageResponse();
            foreach (var eff in FastIptvCatalog.ResolveEffectiveSources(config.M3uProxySourcesJson, config.EnabledCatalogSourceIds))
            {
                var src = eff.Source;
                if (src == null || !src.Enabled) continue;
                if (!string.IsNullOrWhiteSpace(sourceId) && !string.Equals(src.Id, sourceId.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                bool cached;
                string error;
                string raw = FetchUpstreamCached(src, out cached, out error);
                if (raw == null)
                {
                    if (response.Error == null) response.Error = error;
                    continue;
                }
                var rewritten = M3uProxyRewriter.Rewrite(raw, src, ActiveNumbers(config));
                LogRewriteWarnings(rewritten);
                var entries = M3uProxyRewriter.ParseEntries(rewritten.RewrittenM3u);
                var parsed = LoadEpgParsed(src, true);
                var tagged = ChannelLanguageTags.DetectAndTag(
                    src.Id,
                    entries,
                    parsed.Languages,
                    parsed.Text,
                    store,
                    DateTime.UtcNow);
                store = tagged.Store;
                response.Tagged += tagged.Tagged;
                response.SkippedUserOverride += tagged.SkippedUserOverride;
                response.SkippedPlaylist += tagged.SkippedPlaylist;
                response.Unknown += tagged.Unknown;
            }
            config.ProxyChannelLanguageTagsJson = ChannelLanguageTagStore.Serialize(store);
            plugin?.SaveConfiguration();
            CombinedLiveTvService.InvalidateClientCache();
            var listed = ListChannels(sourceId);
            response.Channels = listed.Channels;
            response.LanguageCounts = listed.LanguageCounts;
            if (response.Error == null) response.Error = listed.Error;
            return response;
        }

        internal static M3uProxyChannelsResponse ListChannels(string sourceId)
        {
            var config = Config;
            var response = new M3uProxyChannelsResponse();
            var inspected = new List<ChannelLanguageInspected>();
            foreach (var eff in FastIptvCatalog.ResolveEffectiveSources(config.M3uProxySourcesJson, config.EnabledCatalogSourceIds))
            {
                var src = eff.Source;
                if (src == null || !src.Enabled) continue;
                if (!string.IsNullOrWhiteSpace(sourceId) && !string.Equals(src.Id, sourceId.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                bool cached;
                string error;
                string raw = FetchUpstreamCached(src, out cached, out error);
                if (raw == null)
                {
                    if (response.Error == null) response.Error = error;
                    continue;
                }
                var rewritten = M3uProxyRewriter.Rewrite(raw, src, ActiveNumbers(config));
                LogRewriteWarnings(rewritten);
                var filtered = ApplyLanguageFilter(rewritten.RewrittenM3u, src, config, true);
                inspected.AddRange(filtered.Channels);
                foreach (var ch in filtered.Channels)
                {
                    response.Channels.Add(new M3uProxyChannelDto
                    {
                        SourceId = ch.SourceId,
                        Key = ch.Key,
                        Name = ch.Name,
                        TvgId = ch.TvgId,
                        Number = ch.Number,
                        Group = ch.Group,
                        Language = ch.Language,
                        LanguageLabel = ch.LanguageLabel,
                        LanguageSource = ch.LanguageSource,
                        LanguageConfidence = ch.LanguageConfidence,
                        Included = ch.Included,
                        HasOverride = ch.HasOverride,
                        OverrideEnabled = ch.OverrideEnabled
                    });
                }
            }
            response.LanguageCounts = ChannelLanguageFilter.Summarize(inspected);
            return response;
        }

        private static bool TryGetRewritten(
            string id,
            bool? hideOfflineOverride,
            out M3uProxySource source,
            out string rewritten,
            out bool cached,
            out string error,
            out int status,
            M3uProxyPreviewResponse preview = null)
        {
            source = null;
            rewritten = null;
            cached = false;
            error = null;
            status = 200;
            var config = Config;
            if (string.IsNullOrWhiteSpace(id))
            {
                error = "Missing source id.";
                status = 400;
                return false;
            }
            foreach (var eff in FastIptvCatalog.ResolveEffectiveSources(config.M3uProxySourcesJson, config.EnabledCatalogSourceIds))
            {
                if (string.Equals(eff.Source.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    source = eff.Source;
                    break;
                }
            }
            if (source == null || !source.Enabled)
            {
                error = "Unknown or disabled proxy source.";
                status = 404;
                return false;
            }
            string upstream = FetchUpstreamCached(source, out cached, out error);
            if (upstream == null)
            {
                status = 502;
                return false;
            }
            var active = ActiveNumbers(config);
            bool hideOffline = hideOfflineOverride.HasValue ? hideOfflineOverride.Value : config.AutoHideOfflineStreams;
            Func<M3uParsedEntry, bool> offlineFilter = null;
            if (hideOffline && Plugin.Instance != null)
            {
                var tracker = Plugin.Instance.GetStreamHealthTracker();
                string offlineSourceId = source?.Id;
                offlineFilter = e => tracker.IsOffline(offlineSourceId, e.TvgId, string.IsNullOrWhiteSpace(e.Name) ? e.TvgName : e.Name, e.StreamUrl);
            }

            var result = M3uProxyRewriter.Rewrite(upstream, source, active, offlineFilter);
            LogRewriteWarnings(result);
            var language = ApplyLanguageFilter(result.RewrittenM3u, source, config, true);
            rewritten = language.FilteredM3u;
            if (preview != null)
            {
                preview.TotalChannels = result.TotalChannels;
                preview.ShiftedChannels = result.ShiftedChannels;
                preview.UnnumberedAssigned = result.UnnumberedAssigned;
                preview.ReservedCount = result.ReservedCount;
                preview.OfflineExcludedCount = result.OfflineExcludedCount;
                preview.RangeStart = result.RangeStart;
                preview.RangeEnd = result.RangeEnd;
                preview.RangeDroppedCount = result.RangeDroppedCount;
                preview.Warnings = result.Warnings ?? new List<string>();
                preview.LanguageExcludedCount = language.ExcludedCount;
                preview.LanguageCounts = language.Summary;
                preview.ServedFromCache = cached;
                for (int i = 0; i < result.RenumberedEntries.Count && i < 25; i++)
                {
                    preview.Mappings.Add(result.RenumberedEntries[i]);
                }
            }
            return true;
        }

        /// <summary>Returns upstream M3U text, using a 5-minute cache and falling back to the last good copy on failure.</summary>
        internal static string FetchUpstreamCached(M3uProxySource source, out bool cached, out string error)
        {
            cached = false;
            error = null;
            CacheEntry entry;
            lock (CacheSync)
            {
                Cache.TryGetValue(source.Id, out entry);
            }
            if (entry != null && entry.Url == source.SourceUrl && DateTime.UtcNow - entry.FetchedUtc < FreshFor)
            {
                cached = true;
                return entry.Content;
            }
            try
            {
                string text = DownloadText(source.SourceUrl, MaxBytes, 30000);
                if (string.IsNullOrWhiteSpace(text) || text.IndexOf("#EXTINF", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    throw new InvalidDataException("Upstream response is not an M3U playlist.");
                }
                lock (CacheSync)
                {
                    Cache[source.Id] = new CacheEntry { Url = source.SourceUrl, Content = text, FetchedUtc = DateTime.UtcNow };
                }
                return text;
            }
            catch (Exception ex)
            {
                Plugin.Instance?.DebugLog.Warn("m3u-proxy", "Fetch failed for source " + source.Id + ": " + ex.Message);
                if (entry != null && entry.Url == source.SourceUrl)
                {
                    cached = true;
                    return entry.Content;
                }
                error = "Could not fetch upstream playlist.";
                return null;
            }
        }

        /// <summary>Returns upstream XMLTV text (decompressing .xml.gz automatically), using a 15-minute cache.</summary>
        internal static string FetchXmltvCached(string epgUrl, out bool cached, out string error)
        {
            cached = false;
            error = null;
            if (!M3uProxySource.IsSafeHttpUrl(epgUrl))
            {
                error = "Invalid EPG URL.";
                return null;
            }
            string key = epgUrl.Trim();
            CacheEntry entry;
            lock (CacheSync)
            {
                XmltvCache.TryGetValue(key, out entry);
            }
            if (entry != null && DateTime.UtcNow - entry.FetchedUtc < XmltvFreshFor)
            {
                cached = true;
                return entry.Content;
            }
            try
            {
                string xml = DownloadText(key, MaxXmltvBytes, 20000);
                if (string.IsNullOrWhiteSpace(xml) || xml.IndexOf("<tv", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    throw new InvalidDataException("Upstream response is not valid XMLTV.");
                }
                lock (CacheSync)
                {
                    XmltvCache[key] = new CacheEntry { Url = key, Content = xml, FetchedUtc = DateTime.UtcNow };
                }
                return xml;
            }
            catch (Exception ex)
            {
                Plugin.Instance?.DebugLog.Warn("xmltv-proxy", "EPG fetch failed for " + M3uProxySourceStore.MaskUrl(key) + ": " + ex.Message);
                if (entry != null)
                {
                    cached = true;
                    return entry.Content;
                }
                error = ex.Message;
                return null;
            }
        }

        /// <summary>Returns already-cached XMLTV text without triggering a blocking network download.</summary>
        internal static string GetCachedXmltvIfPresent(string epgUrl)
        {
            if (string.IsNullOrWhiteSpace(epgUrl)) return null;
            lock (CacheSync)
            {
                CacheEntry entry;
                return XmltvCache.TryGetValue(epgUrl.Trim(), out entry) ? entry.Content : null;
            }
        }

        internal static void LogRewriteWarnings(M3uProxyRewriteResult result)
        {
            if (result == null || result.Warnings == null)
            {
                return;
            }
            foreach (var warning in result.Warnings)
            {
                if (!string.IsNullOrWhiteSpace(warning))
                {
                    Plugin.Instance?.DebugLog.Warn("m3u-proxy", warning);
                }
            }
        }

        private string BaseUrl()
        {
            try
            {
                var url = Request?.AbsoluteUri;
                if (!string.IsNullOrEmpty(url))
                {
                    return PublicRequestUrl.FromAbsoluteUri(url, RequestHeader("X-Forwarded-Proto"), RequestHeader("X-Forwarded-Host"));
                }
            }
            catch (Exception)
            {
            }
            return string.Empty;
        }

        private string IncomingApiKey()
        {
            try
            {
                return Request?.QueryString?["api_key"];
            }
            catch (Exception)
            {
                return null;
            }
        }

        private string RequestHeader(string name)
        {
            try
            {
                var headers = Request?.Headers;
                return headers == null ? null : headers[name];
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string DownloadText(string url, int maxBytes, int timeoutMs)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.UserAgent = "RightBack-M3U-Proxy/1.1";
            request.AllowAutoRedirect = true;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                var buffer = new byte[81920];
                int n;
                while (stream != null && (n = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ms.Write(buffer, 0, n);
                    if (ms.Length > maxBytes)
                    {
                        throw new InvalidDataException("Upstream response exceeds maximum allowed size.");
                    }
                }
                return XmltvMerger.DecompressIfGzipped(ms.ToArray(), maxBytes).TrimStart('\uFEFF');
            }
        }
    }
}
