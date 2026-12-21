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
        /// and a token was supplied.
        /// </summary>
        public static string Build(IEnumerable<VirtualChannelDefinition> channels, string baseUrl, string token = null, bool includeToken = false)
        {
            var sb = new StringBuilder();
            sb.Append("#EXTM3U\n");
            var root = (baseUrl ?? string.Empty).TrimEnd('/');
            if (channels != null)
            {
                foreach (var c in channels)
                {
                    if (c == null || !c.Enabled)
                    {
                        continue;
                    }
                    sb.Append("#EXTINF:-1 tvg-id=\"").Append(Attr(c.TvgId)).Append("\" tvg-name=\"").Append(Attr(c.Name))
                      .Append("\" tvg-chno=\"").Append(Attr(c.Number)).Append("\" group-title=\"We'll Be Right Back\",").Append(Text(c.Name)).Append('\n');
                    sb.Append(root).Append("/RightBack/LiveTv/stream/").Append(Uri.EscapeDataString(c.Id ?? string.Empty));
                    if (includeToken && !string.IsNullOrEmpty(token))
                    {
                        sb.Append("?api_key=").Append(Uri.EscapeDataString(token));
                    }
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }

        private static string Attr(string s) => Text(s).Replace("\"", "'");

        private static string Text(string s) => (s ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
    }

    public static class XmltvGuideBuilder
    {
        /// <summary>Builds an XMLTV document. programmesByChannel maps channel Id to its scheduled programs.</summary>
        public static string Build(IEnumerable<VirtualChannelDefinition> channels, IDictionary<string, List<BroadcastProgram>> programmesByChannel)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.Append("<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n");
            sb.Append("<tv generator-info-name=\"We'll Be Right Back\">\n");
            var enabled = new List<VirtualChannelDefinition>();
            if (channels != null)
            {
                foreach (var c in channels)
                {
                    if (c != null && c.Enabled)
                    {
                        enabled.Add(c);
                    }
                }
            }
            foreach (var c in enabled)
            {
                sb.Append("  <channel id=\"").Append(Esc(c.TvgId)).Append("\">\n");
                sb.Append("    <display-name>").Append(Esc(c.Name)).Append("</display-name>\n");
                if (!string.IsNullOrWhiteSpace(c.Number))
                {
                    sb.Append("    <display-name>").Append(Esc(c.Number)).Append("</display-name>\n");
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
                      .Append("\" channel=\"").Append(Esc(c.TvgId)).Append("\">\n");
                    bool episode = !string.IsNullOrEmpty(p.SeriesName);
                    sb.Append("    <title lang=\"en\">").Append(Esc(episode ? p.SeriesName : p.Title)).Append("</title>\n");
                    if (episode && !string.IsNullOrEmpty(p.EpisodeTitle ?? p.Title))
                    {
                        sb.Append("    <sub-title lang=\"en\">").Append(Esc(p.EpisodeTitle ?? p.Title)).Append("</sub-title>\n");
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
                    var categories = new List<string>();
                    if (!string.IsNullOrWhiteSpace(p.DaypartName)) categories.Add(p.DaypartName.Trim());
                    if (p.IsHoliday)
                    {
                        categories.Add(p.ActiveHoliday.Trim());
                        categories.Add("Holiday");
                    }
                    if (p.IsMarathon) categories.Add("Marathon");
                    if (p.IsMultiPart) categories.Add("Multi-Part Episode");
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var cat in categories)
                    {
                        if (seen.Add(cat))
                        {
                            sb.Append("    <category lang=\"en\">").Append(Esc(cat)).Append("</category>\n");
                        }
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
