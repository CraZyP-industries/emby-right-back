using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Xtream
{
    public sealed class XtreamCategory
    {
        public XtreamCategory(string id, string name)
        {
            Id = id;
            Name = name;
        }

        public string Id { get; }

        public string Name { get; }
    }

    public sealed class XtreamChannel
    {
        /// <summary>Numeric id Xtream apps use for the stream, guide and favorites.</summary>
        public int StreamId { get; set; }

        /// <summary>Whole channel number. See <see cref="XtreamCatalog"/>.</summary>
        public int Number { get; set; }

        public XtreamCategory Category { get; set; }

        public VirtualChannelDefinition Definition { get; set; }
    }

    /// <summary>
    /// The enabled virtual channels in Xtream terms. Stream ids come from the channel id, so renaming, renumbering, reordering or adding
    /// channels does not break an app's favorites. Xtream numbers are whole: a channel such as "4.1", or a second channel with the same
    /// number, gets the next number after the highest one in use.
    /// </summary>
    public sealed class XtreamCatalog
    {
        private static readonly XtreamCategory Local = new XtreamCategory("1", "Local Channels");
        private static readonly XtreamCategory Cable = new XtreamCategory("2", "Cable Channels");
        private static readonly XtreamCategory Other = new XtreamCategory("3", "We'll Be Right Back");

        private readonly List<XtreamChannel> _channels = new List<XtreamChannel>();

        public XtreamCatalog(IEnumerable<VirtualChannelDefinition> channels)
        {
            var all = new List<VirtualChannelDefinition>();
            foreach (var c in channels ?? new VirtualChannelDefinition[0])
            {
                if (c != null && !string.IsNullOrEmpty(c.Id)) all.Add(c);
            }
            // Disabled channels take part, so turning one on or off never moves another channel's id.
            var ids = AssignStreamIds(all);
            var usedNumbers = new HashSet<int>();
            int highest = 0;
            foreach (var c in all)
            {
                if (!ChannelMediaGate.IsLive(c)) continue;
                int number;
                if (!int.TryParse((c.Number ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number) || number < 1 || number > 999999 || !usedNumbers.Add(number))
                {
                    number = 0;
                }
                highest = Math.Max(highest, number);
                _channels.Add(new XtreamChannel { StreamId = ids[c.Id], Number = number, Category = CategoryOf(c), Definition = c });
            }
            foreach (var c in _channels)
            {
                if (c.Number == 0) c.Number = ++highest;
            }
        }

        public IReadOnlyList<XtreamChannel> Channels => _channels;

        /// <summary>The groups that have at least one channel.</summary>
        public List<XtreamCategory> Categories()
        {
            var list = new List<XtreamCategory>();
            foreach (var category in new[] { Local, Cable, Other })
            {
                if (_channels.Exists(c => c.Category == category)) list.Add(category);
            }
            return list;
        }

        /// <summary>Channels of one category, or all of them when the id is blank.</summary>
        public List<XtreamChannel> InCategory(string categoryId)
        {
            var id = categoryId?.Trim();
            return string.IsNullOrEmpty(id) ? new List<XtreamChannel>(_channels) : _channels.FindAll(c => c.Category.Id == id);
        }

        public XtreamChannel Find(string streamId)
        {
            int id;
            return int.TryParse((streamId ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id) ? _channels.Find(c => c.StreamId == id) : null;
        }

        private static XtreamCategory CategoryOf(VirtualChannelDefinition c)
        {
            switch (c.EffectiveTier)
            {
                case "local": return Local;
                case "cable": return Cable;
                default: return Other;
            }
        }

        private static Dictionary<string, int> AssignStreamIds(List<VirtualChannelDefinition> channels)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var c in channels) names.Add(c.Id);
            var used = new HashSet<int>();
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var name in names)
            {
                int id = BaseStreamId(name);
                while (!used.Add(id)) id++;
                ids[name] = id;
            }
            return ids;
        }

        /// <summary>FNV-1a, folded to nine digits so it fits a signed 32-bit integer in every app.</summary>
        private static int BaseStreamId(string channelId)
        {
            uint hash = 2166136261;
            foreach (var ch in channelId)
            {
                hash = unchecked((hash ^ ch) * 16777619);
            }
            return 100000000 + (int)(hash % 899000000);
        }
    }

    /// <summary>The last part of a stream URL: "123.ts", "123.m3u8", or "123" for MPEG-TS.</summary>
    public static class XtreamStreamName
    {
        public const string Ts = "ts";
        public const string Hls = "m3u8";

        public static bool TryParse(string name, out string streamId, out string format)
        {
            var text = (name ?? string.Empty).Trim();
            int dot = text.IndexOf('.');
            streamId = dot < 0 ? text : text.Substring(0, dot);
            format = dot < 0 ? Ts : text.Substring(dot + 1).ToLowerInvariant();
            return streamId.Length > 0 && (format == Ts || format == Hls);
        }

        /// <summary>The output= value of get.php. Anything but HLS is MPEG-TS, the Xtream default.</summary>
        public static string FormatOf(string output)
        {
            var o = output?.Trim().ToLowerInvariant();
            return o == Hls || o == "hls" ? Hls : Ts;
        }
    }

    /// <summary>
    /// The addresses to hand out, worked out from the address the app called. The same endpoints exist at the server root and under
    /// /RightBack/xtream, and an app keeps using the one it started with.
    /// </summary>
    public sealed class XtreamUrls
    {
        public const string PluginPrefix = "/RightBack/xtream";

        private XtreamUrls(string root, string embyBase)
        {
            Root = root;
            EmbyBase = embyBase;
        }

        /// <summary>The server URL the app was given.</summary>
        public string Root { get; }

        /// <summary>Emby's own address, for logo and picture links. The guide cache uses the same form as a key.</summary>
        public string EmbyBase { get; }

        /// <param name="absoluteUri">The request address.</param>
        /// <param name="endpoint">The endpoint that was called, for example "/get.php".</param>
        /// <param name="forwardedProto">X-Forwarded-Proto, if any.</param>
        /// <param name="forwardedHost">X-Forwarded-Host, if any.</param>
        public static XtreamUrls FromRequest(string absoluteUri, string endpoint, string forwardedProto = null, string forwardedHost = null)
        {
            Uri uri;
            if (!Uri.TryCreate(absoluteUri, UriKind.Absolute, out uri))
            {
                return new XtreamUrls(string.Empty, string.Empty);
            }
            int at = uri.AbsolutePath.LastIndexOf(endpoint, StringComparison.OrdinalIgnoreCase);
            var prefix = at < 0 ? string.Empty : uri.AbsolutePath.Substring(0, at).TrimEnd('/');
            var emby = prefix.EndsWith(PluginPrefix, StringComparison.OrdinalIgnoreCase) ? prefix.Substring(0, prefix.Length - PluginPrefix.Length) : prefix;
            return new XtreamUrls(
                PublicRequestUrl.Apply(uri.Scheme, uri.Authority, prefix, forwardedProto, forwardedHost),
                PublicRequestUrl.Apply(uri.Scheme, uri.Authority, emby, forwardedProto, forwardedHost));
        }

        public string Stream(string username, string password, int streamId, string format)
        {
            return Root + "/live/" + Uri.EscapeDataString(username) + "/" + Uri.EscapeDataString(password) + "/" + streamId.ToString(CultureInfo.InvariantCulture) + "." + format;
        }

        public string Guide(string username, string password)
        {
            return Root + "/xmltv.php?username=" + Uri.EscapeDataString(username) + "&password=" + Uri.EscapeDataString(password);
        }
    }
}
