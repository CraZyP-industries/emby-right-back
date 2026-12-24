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

        public string XtreamPlayerApi { get; set; } = "/RightBack/xtream/player_api.php";

        public string XtreamPlaylist { get; set; } = "/RightBack/xtream/get.php";

        public string XtreamGuide { get; set; } = "/RightBack/xtream/xmltv.php";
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
    }

    /// <summary>Builds a <see cref="CapabilitiesInfo"/> from host-supplied values.</summary>
    public static class CapabilitiesBuilder
    {
        public const string PluginName = "We'll Be Right Back";

        public const string PluginId = "b7d484d4-4e2a-45b2-af81-be8376a07cee";

        public const int ApiVersion = 1;

        public const string DefaultChapterPrefix = "WBRB Break";

        public static CapabilitiesInfo Build(string pluginVersion, bool debugEndpointsEnabled, int fillerClipCount, string chapterPrefix = null, bool xtreamApiEnabled = false)
        {
            return new CapabilitiesInfo
            {
                PluginVersion = string.IsNullOrWhiteSpace(pluginVersion) ? "0.0.0.0" : pluginVersion.Trim(),
                ChapterPrefix = string.IsNullOrWhiteSpace(chapterPrefix) ? DefaultChapterPrefix : chapterPrefix.Trim(),
                Features = new CapabilitiesFeatures { DebugEndpointsEnabled = debugEndpointsEnabled, XtreamApi = xtreamApiEnabled },
                Endpoints = new CapabilitiesEndpoints(),
                FillerClipCount = Math.Max(0, fillerClipCount)
            };
        }
    }
}
