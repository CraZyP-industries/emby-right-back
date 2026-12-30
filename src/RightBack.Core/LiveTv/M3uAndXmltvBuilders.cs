using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RightBack.Core.LiveTv
{
    public static class M3uPlaylistBuilder
    {
        /// <summary>
        /// Builds an #EXTM3U playlist. The token is added to stream URLs only when includeToken is true
        /// and a token was supplied. Stream URLs stay MPEG-TS unless <paramref name="format"/> is HLS.
        /// </summary>
        public static string Build(IEnumerable<VirtualChannelDefinition> channels, string baseUrl, string token = null, bool includeToken = false)
        {
            return Build(channels, baseUrl, token, includeToken, M3uStreamFormat.MpegTs, null);
        }

        /// <summary>
        /// Builds an #EXTM3U playlist whose WBRB stream URLs use <paramref name="format"/>. Optional
        /// <paramref name="profile"/> (crt, hd-crt) is copied onto every stream URL.
        /// </summary>
        public static string Build(IEnumerable<VirtualChannelDefinition> channels, string baseUrl, string token, bool includeToken, M3uStreamFormat format, string profile = null)
        {
            var sb = new StringBuilder();
            sb.Append("#EXTM3U\n");
            var root = (baseUrl ?? string.Empty).TrimEnd('/');
            if (channels != null)
            {
                foreach (var c in channels)
                {
                    if (c == null || !ChannelMediaGate.IsLive(c))
                    {
                        continue;
                    }

                    sb.Append("#EXTINF:-1 tvg-id=\"").Append(Attr(c.TvgId)).Append("\" tvg-name=\"").Append(Attr(VirtualChannelNumbering.M3uChannelName(c.Number, c.Name)))
                      .Append("\" tvg-chno=\"").Append(Attr(VirtualChannelNumbering.M3uChannelNumber(c.Number))).Append("\"");
                    var logo = new XmltvGuideOptions { BaseUrl = root }.ResolveUrl(ChannelLogoResolver.EffectiveLogoUrl(c));
                    if (!string.IsNullOrEmpty(logo))
                    {
                        sb.Append(" tvg-logo=\"").Append(Attr(logo)).Append("\"");
                    }
                    sb.Append(" group-title=\"").Append(Attr(ChannelGroupResolver.Resolve(c))).Append("\",").Append(Text(VirtualChannelNumbering.M3uChannelName(c.Number, c.Name))).Append('\n');
                    sb.Append(M3uStreamFormats.BuildStreamUrl(root, c.Id, format, profile, token, includeToken));
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Like <see cref="Build(IEnumerable{VirtualChannelDefinition}, string, string, bool)"/>, and also adds
        /// <c>?profile=</c> to every stream URL when <paramref name="profile"/> is not the default.
        /// </summary>
        public static string Build(IEnumerable<VirtualChannelDefinition> channels, string baseUrl, string token, bool includeToken, LiveTvStreamProfile profile)
        {
            return Build(channels, baseUrl, token, includeToken, M3uStreamFormat.MpegTs, LiveTvFfmpegArgs.ProfileQueryValue(profile));
        }

        internal static string Attr(string s) => Text(s).Replace("\"", "'");

        internal static string Text(string s) => (s ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
    }

    /// <summary>v1.6: settings for the XMLTV guide. BaseUrl turns Emby-relative image paths (starting with /) into absolute icon URLs.</summary>
    public sealed class XmltvGuideOptions
    {
        /// <summary>Absolute Emby base URL without a trailing slash, e.g. http://nas:8096/emby. Blank = relative image paths are left out.</summary>
        public string BaseUrl { get; set; }

        /// <summary>Channel id prefix the combined M3U and Client/Lineup use for WBRB channels.</summary>
        public const string CombinedTvgIdPrefix = "rightback.";

        /// <summary>Writes channel ids as this prefix plus the channel id. Null = the channel's own <see cref="VirtualChannelDefinition.TvgId"/>.</summary>
        public string TvgIdPrefix { get; set; }

        internal string TvgIdOf(VirtualChannelDefinition c) => TvgIdPrefix == null ? c.TvgId : TvgIdPrefix + c.Id;

        /// <summary>The absolute http(s) URL for a logo / thumbnail, or null when it cannot be made absolute.</summary>
        public string ResolveUrl(string pathOrUrl)
        {
            if (string.IsNullOrWhiteSpace(pathOrUrl))
            {
                return null;
            }
            var t = pathOrUrl.Trim();
            if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return t;
            }
            if (t.StartsWith("/") && !t.StartsWith("//") && !string.IsNullOrWhiteSpace(BaseUrl))
            {
                return BaseUrl.TrimEnd('/') + t;
            }
            return null;
        }
    }

    /// <summary>v1.6: XMLTV episode numbers.</summary>
    public static class XmltvEpisodeNumber
    {
        /// <summary>
        /// xmltv_ns "season.episode.part", all zero-based: season 2 episode 5 is "1.4.". A known episode with an unknown season gives ".4.".
        /// A multi-part episode adds the part as "0/2". Returns null when the episode number is unknown.
        /// </summary>
        public static string Format(int? season, int? episode, int partNumber = 0, int partCount = 0)
        {
            if (!episode.HasValue || episode.Value < 1)
            {
                return null;
            }
            string s = season.HasValue && season.Value >= 0 ? Math.Max(0, season.Value - 1).ToString(CultureInfo.InvariantCulture) : string.Empty;
            // Season 0 (specials) is written as 0 as well: xmltv_ns cannot go below zero.
            string e = (episode.Value - 1).ToString(CultureInfo.InvariantCulture);
            string part = partCount > 1 && partNumber >= 1 ? (partNumber - 1).ToString(CultureInfo.InvariantCulture) + "/" + partCount.ToString(CultureInfo.InvariantCulture) : string.Empty;
            return s + "." + e + "." + part;
        }

        /// <summary>"S01E03", or "S01E03-E04" for a file that holds several episodes. Null when season or episode is unknown.</summary>
        public static string FormatOnScreen(int? season, int? episode, int? episodeEnd)
        {
            if (!season.HasValue || !episode.HasValue || season.Value < 0 || episode.Value < 1)
            {
                return null;
            }
            var sb = new StringBuilder();
            sb.Append('S').Append(season.Value.ToString("00", CultureInfo.InvariantCulture)).Append('E').Append(episode.Value.ToString("00", CultureInfo.InvariantCulture));
            if (episodeEnd.HasValue && episodeEnd.Value > episode.Value)
            {
                sb.Append("-E").Append(episodeEnd.Value.ToString("00", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    public static class XmltvGuideBuilder
    {
        /// <summary>Builds an XMLTV document. programmesByChannel maps channel Id to its scheduled programs.</summary>
        public static string Build(IEnumerable<VirtualChannelDefinition> channels, IDictionary<string, List<BroadcastProgram>> programmesByChannel, XmltvGuideOptions options = null)
        {
            options = options ?? new XmltvGuideOptions();
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.Append("<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n");
            sb.Append("<tv generator-info-name=\"We'll Be Right Back\">\n");
            var enabled = new List<VirtualChannelDefinition>();
            if (channels != null)
            {
                foreach (var c in channels)
                {
                    if (c != null && ChannelMediaGate.IsLive(c))
                    {
                        enabled.Add(c);
                    }
                }
            }
            foreach (var c in enabled)
            {
                sb.Append("  <channel id=\"").Append(Esc(options.TvgIdOf(c))).Append("\">\n");
                sb.Append("    <display-name>").Append(Esc(c.Name)).Append("</display-name>\n");
                if (!string.IsNullOrWhiteSpace(c.Number))
                {
                    sb.Append("    <display-name>").Append(Esc(c.Number)).Append("</display-name>\n");
                }
                var logo = options.ResolveUrl(ChannelLogoResolver.EffectiveLogoUrl(c));
                if (logo != null)
                {
                    sb.Append("    <icon src=\"").Append(Esc(logo)).Append("\" />\n");
                }
                sb.Append("  </channel>\n");
            }
            foreach (var c in enabled)
            {
                List<BroadcastProgram> list;
                if (programmesByChannel == null || !programmesByChannel.TryGetValue(c.Id ?? string.Empty, out list) || list == null)
                {
                    continue;
                }
                foreach (var p in list)
                {
                    if (p == null)
                    {
                        continue;
                    }
                    sb.Append("  <programme start=\"").Append(Stamp(p.StartUtc)).Append("\" stop=\"").Append(Stamp(p.EndUtc))
                      .Append("\" channel=\"").Append(Esc(options.TvgIdOf(c))).Append("\">\n");
                    bool episode = !string.IsNullOrEmpty(p.SeriesName);
                    sb.Append("    <title lang=\"en\">").Append(Esc(episode ? p.SeriesName : p.Title)).Append("</title>\n");
                    // v1.6: the sub-title is the episode title, and only when it says something the title does not.
                    var subTitle = episode ? (p.EpisodeTitle ?? p.Title) : null;
                    if (!string.IsNullOrWhiteSpace(subTitle) && !string.Equals(subTitle.Trim(), p.SeriesName.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append("    <sub-title lang=\"en\">").Append(Esc(subTitle.Trim())).Append("</sub-title>\n");
                    }
                    // v1.3: a matching daypart adds its label to the description and its name as a category. Titles never change.
                    var label = !string.IsNullOrWhiteSpace(p.BlockLabel) ? p.BlockLabel.Trim() : (string.IsNullOrWhiteSpace(p.DaypartName) ? null : p.DaypartName.Trim());
                    // v1.5: holiday, marathon and multi-part notes go into the description tags after the daypart label.
                    var tags = new List<string>();
                    if (label != null) tags.Add(label);
                    if (p.IsHoliday) tags.Add(p.ActiveHoliday.Trim());
                    if (p.IsMarathon) tags.Add(p.MarathonLabel);
                    if (p.IsMultiPart) tags.Add(p.MultiPartLabel);
                    if (!string.IsNullOrEmpty(p.Overview) || tags.Count > 0)
                    {
                        var prefix = new StringBuilder();
                        foreach (var t in tags)
                        {
                            if (prefix.Length > 0) prefix.Append(' ');
                            prefix.Append('[').Append(t).Append(']');
                        }
                        string desc = tags.Count == 0 ? p.Overview : (string.IsNullOrEmpty(p.Overview) ? prefix.ToString() : prefix + " " + p.Overview);
                        sb.Append("    <desc lang=\"en\">").Append(Esc(desc)).Append("</desc>\n");
                    }
                    // XMLTV element order (xmltv.dtd): title, sub-title, desc, date, category, icon, episode-num, rating.
                    if (p.ProductionYear.HasValue && p.ProductionYear.Value >= 1850 && p.ProductionYear.Value <= 2200)
                    {
                        sb.Append("    <date>").Append(p.ProductionYear.Value.ToString(CultureInfo.InvariantCulture)).Append("</date>\n");
                    }
                    var categories = new List<string>();
                    if (p.IsSignOff) categories.Add("Sign Off");
                    if (!string.IsNullOrWhiteSpace(p.DaypartName)) categories.Add(p.DaypartName.Trim());
                    if (p.IsHoliday)
                    {
                        categories.Add(p.ActiveHoliday.Trim());
                        categories.Add("Holiday");
                    }
                    if (p.IsMarathon) categories.Add("Marathon");
                    if (p.IsMultiPart) categories.Add("Multi-Part Episode");
                    if (p.Genres != null) categories.AddRange(p.Genres);
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var raw in categories)
                    {
                        var cat = raw?.Trim();
                        if (!string.IsNullOrEmpty(cat) && seen.Add(cat))
                        {
                            sb.Append("    <category lang=\"en\">").Append(Esc(cat)).Append("</category>\n");
                        }
                    }
                    var icon = options.ResolveUrl(p.ImagePath);
                    if (icon != null)
                    {
                        sb.Append("    <icon src=\"").Append(Esc(icon)).Append("\" />\n");
                    }
                    var ns = XmltvEpisodeNumber.Format(p.SeasonNumber, p.EpisodeNumber, p.PartNumber, p.PartCount);
                    if (ns != null)
                    {
                        sb.Append("    <episode-num system=\"xmltv_ns\">").Append(Esc(ns)).Append("</episode-num>\n");
                    }
                    var onScreen = XmltvEpisodeNumber.FormatOnScreen(p.SeasonNumber, p.EpisodeNumber, p.EpisodeNumberEnd);
                    if (onScreen != null)
                    {
                        sb.Append("    <episode-num system=\"onscreen\">").Append(Esc(onScreen)).Append("</episode-num>\n");
                    }
                    if (!string.IsNullOrWhiteSpace(p.OfficialRating))
                    {
                        sb.Append("    <rating><value>").Append(Esc(p.OfficialRating.Trim())).Append("</value></rating>\n");
                    }
                    sb.Append("  </programme>\n");
                }
            }
            sb.Append("</tv>\n");
            return sb.ToString();
        }

        public static string Stamp(DateTime utc)
        {
            var u = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc;
            return u.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";
        }

        public static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }
            var sb = new StringBuilder(s.Length + 8);
            foreach (var ch in s)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\'': sb.Append("&apos;"); break;
                    default:
                        if (ch < 0x20 && ch != '\t' && ch != '\n' && ch != '\r')
                        {
                            break;
                        }
                        sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
