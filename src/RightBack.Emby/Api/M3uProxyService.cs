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

    [Route("/RightBack/LiveTv/Proxy/m3u", "GET", Summary = "Renumbered copy of an upstream M3U playlist")]
    [Authenticated]
    public class GetRightBackM3uProxyM3u
    {
        public string Source { get; set; }
    }

    [Route("/RightBack/LiveTv/Proxy/Preview", "GET", Summary = "Preview M3U proxy renumbering (admin)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackM3uProxyPreview
    {
        public string Source { get; set; }
    }

    public sealed class M3uProxySourceDto
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string SourceUrl { get; set; }
        public string ReservePreset { get; set; }
        public int MinChannelNumber { get; set; }
        public int Offset { get; set; }
        public bool ShiftAll { get; set; }
        public List<string> ReservedNumbers { get; set; }
        public bool Enabled { get; set; }
        public string ProxyPath { get; set; }
    }

    public sealed class M3uProxySourcesResponse
    {
        public List<M3uProxySourceDto> Sources { get; set; } = new List<M3uProxySourceDto>();
        public List<string> ActiveVirtualChannelNumbers { get; set; } = new List<string>();
    }

    public sealed class M3uProxyPreviewResponse
    {
        public string Source { get; set; }
        public int TotalChannels { get; set; }
        public int ShiftedChannels { get; set; }
        public int UnnumberedAssigned { get; set; }
        public int ReservedCount { get; set; }
        public bool ServedFromCache { get; set; }
        public List<M3uRenumberedEntry> Mappings { get; set; } = new List<M3uRenumberedEntry>();
        public string Error { get; set; }
    }

    /// <summary>Fetches upstream M3U playlists and serves renumbered copies that keep reserved channel numbers free.</summary>
    public class M3uProxyService : IService
    {
        private sealed class CacheEntry
        {
            public string Url;
            public string Content;
            public DateTime FetchedUtc;
        }

        private static readonly object CacheSync = new object();
        private static readonly Dictionary<string, CacheEntry> Cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(5);
        private const int MaxBytes = 50 * 1024 * 1024;

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        private static List<string> ActiveNumbers(PluginConfiguration config)
        {
            var numbers = new List<string>();
            foreach (var c in VirtualChannelStore.Parse(config.LiveTvChannelsJson))
            {
                if (c.Enabled && !string.IsNullOrWhiteSpace(c.Number))
                {
                    numbers.Add(c.Number.Trim());
                }
            }
            return numbers;
        }

        public object Get(GetRightBackM3uProxySources request)
        {
            var config = Config;
            var response = new M3uProxySourcesResponse { ActiveVirtualChannelNumbers = ActiveNumbers(config) };
            foreach (var s in M3uProxySourceStore.Parse(config.M3uProxySourcesJson))
            {
                response.Sources.Add(new M3uProxySourceDto
                {
                    Id = s.Id,
                    Name = s.Name,
                    SourceUrl = M3uProxySourceStore.MaskUrl(s.SourceUrl),
                    ReservePreset = string.IsNullOrWhiteSpace(s.ReservePreset) ? "broadcast" : s.ReservePreset,
                    MinChannelNumber = s.EffectiveMinChannelNumber,
                    Offset = s.Offset,
                    ShiftAll = s.ShiftAll,
                    ReservedNumbers = s.ReservedNumbers,
                    Enabled = s.Enabled,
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
            if (!TryGetRewritten(request.Source, out source, out content, out cached, out error, out status))
            {
                return new StreamingHttpResult("{\"error\":\"" + error + "\"}", "application/json", status);
            }
            return new StreamingHttpResult(content, "audio/x-mpegurl; charset=utf-8");
        }

        public object Get(GetRightBackM3uProxyPreview request)
        {
            M3uProxySource source;
            string content;
            bool cached;
            string error;
            int status;
            var response = new M3uProxyPreviewResponse { Source = request.Source };
            if (!TryGetRewritten(request.Source, out source, out content, out cached, out error, out status, response))
            {
                response.Error = error;
            }
            return response;
        }

        private static bool TryGetRewritten(string id, out M3uProxySource source, out string rewritten, out bool cached, out string error, out int status, M3uProxyPreviewResponse preview = null)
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
            foreach (var s in M3uProxySourceStore.Parse(config.M3uProxySourcesJson))
            {
                if (string.Equals(s.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    source = s;
                    break;
                }
            }
            if (source == null || !source.Enabled)
            {
                error = "Unknown or disabled proxy source.";
                status = 404;
                return false;
            }
            string upstream = GetUpstream(source, out cached, out error);
            if (upstream == null)
            {
                status = 502;
                return false;
            }
            var active = ActiveNumbers(config);
            var result = M3uProxyRewriter.Rewrite(upstream, source, active);
            rewritten = result.RewrittenM3u;
            if (preview != null)
            {
                preview.TotalChannels = result.TotalChannels;
                preview.ShiftedChannels = result.ShiftedChannels;
                preview.UnnumberedAssigned = result.UnnumberedAssigned;
                preview.ReservedCount = result.ReservedCount;
                preview.ServedFromCache = cached;
                for (int i = 0; i < result.RenumberedEntries.Count && i < 25; i++)
                {
                    preview.Mappings.Add(result.RenumberedEntries[i]);
                }
            }
            return true;
        }

        /// <summary>Returns upstream text, using a 5-minute cache and falling back to the last good copy on failure.</summary>
        private static string GetUpstream(M3uProxySource source, out bool cached, out string error)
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
                string text = Download(source.SourceUrl);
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

        private static string Download(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.UserAgent = "RightBack-M3U-Proxy";
            request.AllowAutoRedirect = true;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stream = response.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                Stream input = stream;
                // Some servers send gzip without the handler decompressing it.
                var buffer = new byte[81920];
                int n;
                while (input != null && (n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ms.Write(buffer, 0, n);
                    if (ms.Length > MaxBytes)
                    {
                        throw new InvalidDataException("Upstream playlist is too large.");
                    }
                }
                var bytes = ms.ToArray();
                if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
                {
                    using (var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
                    using (var outMs = new MemoryStream())
                    {
                        gz.CopyTo(outMs);
                        bytes = outMs.ToArray();
                    }
                }
                return System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            }
        }
    }
}
