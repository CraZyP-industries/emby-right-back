using System;

namespace RightBack.Core.Models
{
    /// <summary>Feature flags reported by GET /RightBack/Capabilities.</summary>
    public sealed class CapabilitiesFeatures
    {
        public bool BreakChapters { get; set; } = true;

        public bool FillerIndex { get; set; } = true;

        public bool FillerBreak { get; set; } = true;

        public bool Lineup { get; set; } = true;

        public bool FieldStation42Export { get; set; } = true;

        public bool FillerFormatAudit { get; set; } = true;

        public bool FillerFormatConvert { get; set; } = true;

        public bool DebugEndpointsEnabled { get; set; }

        /// <summary>True when the optional Xtream Codes API is turned on and ready. The username and password are never reported.</summary>
        public bool XtreamApi { get; set; }

        /// <summary>Live TV stream profiles are available via ?profile= (crt, hd-crt, low-power).</summary>
        public bool LiveTvStreamProfiles { get; set; } = true;

        /// <summary>True when Live TV HLS timeshift / live rewind is enabled.</summary>
        public bool LiveTvTimeshift { get; set; }

        /// <summary>Configured rewind window in minutes. 0 when timeshift is off.</summary>
        public int LiveTvTimeshiftWindowMinutes { get; set; }

        /// <summary>Filler staging scan and apply. Dry-run by default. Convert stays host-specific.</summary>
        public bool FillerStaging { get; set; } = true;

        /// <summary>True when opt-in on-demand live-style broadcast playback is enabled.</summary>
        public bool OnDemandBroadcast { get; set; }

        /// <summary>True when opt-in break-mark sharing with the other host is enabled.</summary>
        public bool BreakMarkSharing { get; set; }

        /// <summary>True when opt-in combined-source M3U/XMLTV merge is enabled.</summary>
        public bool CombinedSourceMerge { get; set; }

        /// <summary>True when opt-in MPEG-TS to HLS remux of proxy streams is enabled.</summary>
        public bool MpegTsHlsRemux { get; set; }
    }

    /// <summary>Endpoint paths reported by GET /RightBack/Capabilities. Paths only, never server file paths.</summary>
    public sealed class CapabilitiesEndpoints
    {
        public string Capabilities { get; set; } = "/RightBack/Capabilities";

        public string FillerClips { get; set; } = "/Filler/Clips";

        public string FillerBreak { get; set; } = "/Filler/Break";

        public string Lineup { get; set; } = "/RightBack/Lineup";

        public string FieldStation42Export { get; set; } = "/RightBack/Export/FieldStation42";

        public string FillerAudit { get; set; } = "/RightBack/Filler/Audit";

        public string FillerConvert { get; set; } = "/RightBack/Filler/Convert";

        public string FillerStagingPreview { get; set; } = "/RightBack/Filler/Staging/Preview";

        public string FillerStagingScan { get; set; } = "/RightBack/Filler/Staging/Scan";

        public string FillerStagingApply { get; set; } = "/RightBack/Filler/Staging/Apply";

        public string XtreamPlayerApi { get; set; } = "/RightBack/xtream/player_api.php";

        public string XtreamPlaylist { get; set; } = "/RightBack/xtream/get.php";

        public string XtreamGuide { get; set; } = "/RightBack/xtream/xmltv.php";

        public string OnDemandSessions { get; set; } = "/RightBack/OnDemand/Sessions";

        public string OnDemandSession { get; set; } = "/RightBack/OnDemand/{SessionId}";

        public string OnDemandStream { get; set; } = "/RightBack/OnDemand/{SessionId}/stream";

        public string OnDemandHls { get; set; } = "/RightBack/OnDemand/{SessionId}/live.m3u8";

        public string OnDemandM3u { get; set; } = "/RightBack/OnDemand/{SessionId}/channels.m3u";

        public string BreakSharePreview { get; set; } = "/RightBack/BreakShare/Preview";

        public string BreakShareExport { get; set; } = "/RightBack/BreakShare/Export";

        public string BreakShareImport { get; set; } = "/RightBack/BreakShare/Import";

        public string CombinedPreview { get; set; } = "/RightBack/LiveTv/Combined/Preview";

        public string ProxyHlsRemux { get; set; } = "/RightBack/LiveTv/Proxy/hls/{SourceId}/{ChannelNumber}/live.m3u8";
    }

    /// <summary>
    /// Safe metadata any logged-in Emby user may read. Contains no server file paths,
    /// private addresses or secrets.
    /// </summary>
    public sealed class CapabilitiesInfo
    {
        public string PluginName { get; set; } = CapabilitiesBuilder.PluginName;

        public string PluginId { get; set; } = CapabilitiesBuilder.PluginId;

        public string PluginVersion { get; set; }

        public int ApiVersion { get; set; } = CapabilitiesBuilder.ApiVersion;

        public string ChapterPrefix { get; set; } = CapabilitiesBuilder.DefaultChapterPrefix;

        public CapabilitiesFeatures Features { get; set; } = new CapabilitiesFeatures();

        public CapabilitiesEndpoints Endpoints { get; set; } = new CapabilitiesEndpoints();

        /// <summary>Clips in the cached filler index, or 0 when the index has not been built yet.</summary>
        public int FillerClipCount { get; set; }

        /// <summary>
        /// Live TV ?profile= values. "default" is the normal stream. Others: crt, hd-crt, low-power.
        /// </summary>
        public string[] StreamProfiles { get; set; } = CapabilitiesBuilder.StreamProfiles;

        /// <summary>Query parameter a client may send on a Live TV tune to choose a stand-by screen look.</summary>
        public string OffAirLookQuery { get; set; } = RightBack.Core.LiveTv.OffAirLookCatalog.QueryName;

        /// <summary>Stand-by screen look keys accepted by <see cref="OffAirLookQuery"/>.</summary>
        public string[] OffAirLookKeys { get; set; } = RightBack.Core.LiveTv.OffAirLookCatalog.LookKeys;
    }

    /// <summary>Builds a <see cref="CapabilitiesInfo"/> from host-supplied values.</summary>
    public static class CapabilitiesBuilder
    {
        public const string PluginName = "We'll Be Right Back";

        public const string PluginId = "b7d484d4-4e2a-45b2-af81-be8376a07cee";

        public const int ApiVersion = 1;

        public const string DefaultChapterPrefix = "WBRB Break";

        /// <summary>Query values accepted as ?profile= on Live TV MPEG-TS, HLS and M3U endpoints.</summary>
        public static readonly string[] StreamProfiles = { "default", "crt", "hd-crt", "low-power" };

        public static CapabilitiesInfo Build(string pluginVersion, bool debugEndpointsEnabled, int fillerClipCount, string chapterPrefix = null, bool xtreamApiEnabled = false)
        {
            return Build(pluginVersion, debugEndpointsEnabled, fillerClipCount, chapterPrefix, false, 0, xtreamApiEnabled);
        }

        public static CapabilitiesInfo Build(string pluginVersion, bool debugEndpointsEnabled, int fillerClipCount, string chapterPrefix, bool liveTvTimeshift, int liveTvTimeshiftWindowMinutes, bool xtreamApiEnabled = false)
        {
            return Build(pluginVersion, debugEndpointsEnabled, fillerClipCount, chapterPrefix, liveTvTimeshift, liveTvTimeshiftWindowMinutes, xtreamApiEnabled, false);
        }

        public static CapabilitiesInfo Build(string pluginVersion, bool debugEndpointsEnabled, int fillerClipCount, string chapterPrefix, bool liveTvTimeshift, int liveTvTimeshiftWindowMinutes, bool xtreamApiEnabled, bool onDemandBroadcast)
        {
            return Build(pluginVersion, debugEndpointsEnabled, fillerClipCount, chapterPrefix, liveTvTimeshift, liveTvTimeshiftWindowMinutes, xtreamApiEnabled, onDemandBroadcast, false, false);
        }

        public static CapabilitiesInfo Build(string pluginVersion, bool debugEndpointsEnabled, int fillerClipCount, string chapterPrefix, bool liveTvTimeshift, int liveTvTimeshiftWindowMinutes, bool xtreamApiEnabled, bool onDemandBroadcast, bool mpegTsHlsRemux)
        {
            return Build(pluginVersion, debugEndpointsEnabled, fillerClipCount, chapterPrefix, liveTvTimeshift, liveTvTimeshiftWindowMinutes, xtreamApiEnabled, onDemandBroadcast, mpegTsHlsRemux, false);
        }

        public static CapabilitiesInfo Build(string pluginVersion, bool debugEndpointsEnabled, int fillerClipCount, string chapterPrefix, bool liveTvTimeshift, int liveTvTimeshiftWindowMinutes, bool xtreamApiEnabled, bool onDemandBroadcast, bool mpegTsHlsRemux, bool combinedSourceMerge)
        {
            int window = 0;
            if (liveTvTimeshift)
            {
                window = RightBack.Core.LiveTv.LiveTvTimeshift.ClampWindowMinutes(liveTvTimeshiftWindowMinutes);
            }
            return new CapabilitiesInfo
            {
                PluginVersion = string.IsNullOrWhiteSpace(pluginVersion) ? "0.0.0.0" : pluginVersion.Trim(),
                ChapterPrefix = string.IsNullOrWhiteSpace(chapterPrefix) ? DefaultChapterPrefix : chapterPrefix.Trim(),
                Features = new CapabilitiesFeatures
                {
                    DebugEndpointsEnabled = debugEndpointsEnabled,
                    LiveTvTimeshift = liveTvTimeshift,
                    LiveTvTimeshiftWindowMinutes = window,
                    XtreamApi = xtreamApiEnabled,
                    OnDemandBroadcast = onDemandBroadcast,
                    CombinedSourceMerge = combinedSourceMerge,
                    MpegTsHlsRemux = mpegTsHlsRemux
                },
                Endpoints = new CapabilitiesEndpoints(),
                FillerClipCount = Math.Max(0, fillerClipCount),
                StreamProfiles = StreamProfiles,
                OffAirLookQuery = RightBack.Core.LiveTv.OffAirLookCatalog.QueryName,
                OffAirLookKeys = RightBack.Core.LiveTv.OffAirLookCatalog.LookKeys
            };
        }
    }
}
