using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RightBack.Core.Bridge;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Xtream
{
    /// <summary>
    /// Bodies of player_api.php and get.php. Xtream has no written standard: the field names, and which numbers are sent as text, follow
    /// what the common panels send, because apps depend on it.
    /// </summary>
    public static class XtreamResponses
    {
        public const string EmptyList = "[]";
        public const int DefaultShortEpgLimit = 4;

        public static string Account(string username, string password, XtreamUrls urls, int activeStreams, int maxStreams, DateTime utcNow)
        {
            var user = new Fs42Json.Obj();
            user.Add("username", username);
            user.Add("password", password);
            user.Add("message", string.Empty);
            user.Add("auth", 1);
            user.Add("status", "Active");
            user.Add("exp_date", null);
            user.Add("is_trial", "0");
            user.Add("active_cons", Text(activeStreams));
            user.Add("created_at", "0");
            user.Add("max_connections", Text(maxStreams));
            user.Add("allowed_output_formats", Fs42Json.StringList(new[] { XtreamStreamName.Hls, XtreamStreamName.Ts }));

            Uri uri;
            Uri.TryCreate(urls.Root, UriKind.Absolute, out uri);
            // Some apps build stream URLs from these fields instead of the server URL that was typed in. Only the port that was reached is
            // known to work, so it is sent for both.
            var port = uri == null ? string.Empty : Text(uri.Port);
            var server = new Fs42Json.Obj();
            server.Add("url", uri == null ? string.Empty : uri.Host);
            server.Add("port", port);
            server.Add("https_port", port);
            server.Add("server_protocol", uri == null ? "http" : uri.Scheme);
            server.Add("rtmp_port", string.Empty);
            server.Add("timezone", "UTC");
            server.Add("timestamp_now", Unix(utcNow));
            server.Add("time_now", Stamp(utcNow));

            var root = new Fs42Json.Obj();
            root.Add("user_info", user);
            root.Add("server_info", server);
            return Fs42Json.Write(root);
        }

        /// <summary>Body of a refused player_api.php call. Apps that ignore the HTTP status read auth = 0.</summary>
        public static string Refused(XtreamAccess access)
        {
            var user = new Fs42Json.Obj();
            user.Add("auth", 0);
            user.Add("status", access == XtreamAccess.Disabled ? "Disabled" : "Denied");
            user.Add("message", RefusedMessage(access));
            var root = new Fs42Json.Obj();
            root.Add("user_info", user);
            return Fs42Json.Write(root);
        }

        public static string RefusedMessage(XtreamAccess access)
        {
            return access == XtreamAccess.Disabled ? "The Xtream API is turned off." : "Wrong username or password.";
        }

        public static string LiveCategories(XtreamCatalog catalog)
        {
            var list = new List<object>();
            foreach (var c in catalog.Categories())
            {
                var o = new Fs42Json.Obj();
                o.Add("category_id", c.Id);
                o.Add("category_name", c.Name);
                o.Add("parent_id", 0);
                list.Add(o);
            }
            return Fs42Json.Write(list);
        }

        public static string LiveStreams(XtreamCatalog catalog, XtreamUrls urls, string categoryId = null)
        {
            var list = new List<object>();
            foreach (var c in catalog.InCategory(categoryId))
            {
                var o = new Fs42Json.Obj();
                o.Add("num", c.Number);
                o.Add("name", c.Definition.Name);
                o.Add("stream_type", "live");
                o.Add("stream_id", c.StreamId);
                o.Add("stream_icon", Logo(c, urls) ?? string.Empty);
                o.Add("epg_channel_id", c.Definition.TvgId);
                o.Add("added", "0");
                o.Add("is_adult", "0");
                o.Add("category_id", c.Category.Id);
                o.Add("category_ids", new List<object> { int.Parse(c.Category.Id, CultureInfo.InvariantCulture) });
                o.Add("custom_sid", string.Empty);
                o.Add("tv_archive", 0);
                o.Add("direct_source", string.Empty);
                o.Add("tv_archive_duration", 0);
                list.Add(o);
            }
            return Fs42Json.Write(list);
        }

        /// <summary>Listings of one channel from the program that is on now. Titles and descriptions are Base64, as Xtream apps expect. Times are UTC.</summary>
        /// <param name="channel">The channel, or null for an empty list.</param>
        /// <param name="programs">Its schedule in time order.</param>
        /// <param name="utcNow">Programs that have ended by then are left out.</param>
        /// <param name="limit">Most programs to return. 0 = all.</param>
        public static string Epg(XtreamChannel channel, IEnumerable<BroadcastProgram> programs, DateTime utcNow, int limit = 0)
        {
            var list = new List<object>();
            if (channel != null && programs != null)
            {
                foreach (var p in programs)
                {
                    if (p == null || p.EndUtc <= utcNow) continue;
                    if (limit > 0 && list.Count >= limit) break;
                    var o = new Fs42Json.Obj();
                    o.Add("id", Unix(p.StartUtc).ToString(CultureInfo.InvariantCulture));
                    o.Add("epg_id", Text(channel.StreamId));
                    o.Add("title", Base64(TitleOf(p)));
                    o.Add("lang", "en");
                    o.Add("start", Stamp(p.StartUtc));
                    o.Add("end", Stamp(p.EndUtc));
                    o.Add("description", Base64(p.Overview));
                    o.Add("channel_id", channel.Definition.TvgId);
                    o.Add("start_timestamp", Unix(p.StartUtc).ToString(CultureInfo.InvariantCulture));
                    o.Add("stop_timestamp", Unix(p.EndUtc).ToString(CultureInfo.InvariantCulture));
                    o.Add("now_playing", p.StartUtc <= utcNow ? 1 : 0);
                    o.Add("has_archive", 0);
                    list.Add(o);
                }
            }
            var root = new Fs42Json.Obj();
            root.Add("epg_listings", list);
            return Fs42Json.Write(root);
        }

        /// <summary>The limit= value of get_short_epg.</summary>
        public static int ShortEpgLimit(string limit)
        {
            int n;
            return int.TryParse(limit, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n > 0 ? n : DefaultShortEpgLimit;
        }

        /// <summary>The get.php playlist. type=m3u is the plain form; everything else gets the m3u_plus attributes.</summary>
        public static string Playlist(XtreamCatalog catalog, XtreamUrls urls, string username, string password, string type, string output)
        {
            bool plus = !string.Equals(type?.Trim(), "m3u", StringComparison.OrdinalIgnoreCase);
            var format = XtreamStreamName.FormatOf(output);
            var sb = new StringBuilder("#EXTM3U");
            if (plus)
            {
                sb.Append(" x-tvg-url=\"").Append(urls.Guide(username, password)).Append('"');
            }
            sb.Append('\n');
            foreach (var c in catalog.Channels)
            {
                sb.Append("#EXTINF:-1");
                if (plus)
                {
                    Attribute(sb, "tvg-id", c.Definition.TvgId);
                    Attribute(sb, "tvg-name", c.Definition.Name);
                    Attribute(sb, "tvg-chno", c.Definition.Number);
                    Attribute(sb, "tvg-logo", Logo(c, urls));
                    Attribute(sb, "group-title", c.Category.Name);
                }
                sb.Append(',').Append(M3uPlaylistBuilder.Text(c.Definition.Name)).Append('\n');
                sb.Append(urls.Stream(username, password, c.StreamId, format)).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Xtream listings have no field for the episode title, so it follows the series name.</summary>
        private static string TitleOf(BroadcastProgram p)
        {
            if (string.IsNullOrEmpty(p.SeriesName)) return p.Title;
            var episode = p.EpisodeTitle ?? p.Title;
            return string.IsNullOrWhiteSpace(episode) || string.Equals(episode.Trim(), p.SeriesName.Trim(), StringComparison.OrdinalIgnoreCase) ? p.SeriesName : p.SeriesName + " - " + episode.Trim();
        }

        private static void Attribute(StringBuilder sb, string name, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                sb.Append(' ').Append(name).Append("=\"").Append(M3uPlaylistBuilder.Attr(value)).Append('"');
            }
        }

        private static string Logo(XtreamChannel c, XtreamUrls urls)
        {
            return new XmltvGuideOptions { BaseUrl = urls.EmbyBase }.ResolveUrl(ChannelLogoResolver.EffectiveLogoUrl(c.Definition));
        }

        private static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);

        private static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

        private static string Base64(string text) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text ?? string.Empty));
    }
}
