using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// One upstream M3U playlist served through the renumbering proxy
    /// (stored as a JSON array in PluginConfiguration.M3uProxySourcesJson).
    /// </summary>
    [DataContract]
    public sealed class M3uProxySource
    {
        public const int DefaultMinChannelNumber = 100;
        public const int CableMinChannelNumber = 1000;
        public const int DefaultOffset = 5000;

        /// <summary>
        /// Default channel-number span for one source. 10000 keeps existing playlists that already
        /// ran past a 1000-number block (unnumbered channels start at offset+900) while still
        /// bounding assignment. Adjacent sources clamp the span to the next offset.
        /// </summary>
        public const int DefaultRangeSize = 10000;

        public const int MaxRangeSize = 1000000;

        [DataMember(Name = "id", Order = 0)]
        public string Id { get; set; }

        [DataMember(Name = "name", Order = 1, EmitDefaultValue = false)]
        public string Name { get; set; }

        /// <summary>Upstream http:// or https:// M3U/M3U8 URL.</summary>
        [DataMember(Name = "sourceUrl", Order = 2)]
        public string SourceUrl { get; set; }

        /// <summary>
        /// "broadcast" (default, reserve 1-99), "cable" (reserve 1-999 for future cable channels),
        /// or "custom" (use minChannelNumber + reservedNumbers).
        /// </summary>
        [DataMember(Name = "reservePreset", Order = 3, EmitDefaultValue = false)]
        public string ReservePreset { get; set; }

        private int _minChannelNumber;

        /// <summary>Channels with a major number below this are shifted. 0 = use the preset default.</summary>
        [DataMember(Name = "minChannelNumber", Order = 4, EmitDefaultValue = false)]
        public int MinChannelNumber
        {
            get { return _minChannelNumber; }
            set { _minChannelNumber = Math.Max(0, Math.Min(1000000, value)); }
        }

        private int _offset = DefaultOffset;
        private bool _offsetSet;

        /// <summary>Added to shifted channel numbers; also the base for unnumbered channels. Default 5000.</summary>
        [DataMember(Name = "offset", Order = 5)]
        public int Offset
        {
            get { return _offsetSet ? _offset : DefaultOffset; }
            set { _offset = Math.Max(0, Math.Min(10000000, value)); _offsetSet = true; }
        }

        [DataMember(Name = "shiftAll", Order = 6, EmitDefaultValue = false)]
        public bool ShiftAll { get; set; }

        [DataMember(Name = "reservedNumbers", Order = 7, EmitDefaultValue = false)]
        public List<string> ReservedNumbers { get; set; }

        private bool _enabled = true;
        private bool _enabledSet;

        [DataMember(Name = "enabled", Order = 8)]
        public bool Enabled
        {
            get { return _enabledSet ? _enabled : true; }
            set { _enabled = value; _enabledSet = true; }
        }

        /// <summary>Effective minimum: explicit minChannelNumber if > 0, otherwise the preset default.</summary>
        public int EffectiveMinChannelNumber
        {
            get
            {
                if (_minChannelNumber > 0)
                {
                    return _minChannelNumber;
                }
                return string.Equals(ReservePreset?.Trim(), "cable", StringComparison.OrdinalIgnoreCase)
                    ? CableMinChannelNumber
                    : DefaultMinChannelNumber;
            }
        }

        /// <summary>Optional upstream http:// or https:// XMLTV guide URL (.xml or .xml.gz).</summary>
        [DataMember(Name = "epgUrl", Order = 9, EmitDefaultValue = false)]
        public string EpgUrl { get; set; }

        private int _rangeSize;

        /// <summary>
        /// Inclusive channel-number span starting at <see cref="Offset"/>. 0 = <see cref="DefaultRangeSize"/>.
        /// Assigned numbers stay in [Offset, Offset + EffectiveRangeSize - 1], then clamp below the next source offset.
        /// </summary>
        [DataMember(Name = "rangeSize", Order = 10, EmitDefaultValue = false)]
        public int RangeSize
        {
            get { return _rangeSize; }
            set { _rangeSize = Math.Max(0, Math.Min(MaxRangeSize, value)); }
        }

        /// <summary>Runtime clamp from the next configured source offset. 0 = no adjacent clamp. Not stored in JSON.</summary>
        [IgnoreDataMember]
        public int RangeEndClamp { get; set; }

        /// <summary>Configured span, or <see cref="DefaultRangeSize"/> when rangeSize is omitted or 0.</summary>
        public int EffectiveRangeSize
        {
            get { return _rangeSize > 0 ? _rangeSize : DefaultRangeSize; }
        }

        /// <summary>First number in this source's range (the offset).</summary>
        public int EffectiveRangeStart
        {
            get { return Offset; }
        }

        /// <summary>
        /// Last number in this source's range after the configured span and any adjacent-source clamp.
        /// </summary>
        public int EffectiveRangeEnd
        {
            get
            {
                long end = (long)Offset + EffectiveRangeSize - 1;
                if (end > int.MaxValue)
                {
                    end = int.MaxValue;
                }
                int last = (int)end;
                if (RangeEndClamp > 0 && RangeEndClamp < last)
                {
                    last = RangeEndClamp;
                }
                if (last < Offset)
                {
                    last = Offset;
                }
                return last;
            }
        }

        /// <summary>
        /// Clamps each enabled source so its range ends below the next higher enabled source offset.
        /// Disabled sources are ignored. Safe to call more than once.
        /// </summary>
        public static void ApplyAdjacentRangeClamps(IEnumerable<M3uProxySource> sources)
        {
            if (sources == null)
            {
                return;
            }
            var list = new List<M3uProxySource>();
            foreach (var s in sources)
            {
                if (s != null)
                {
                    s.RangeEndClamp = 0;
                    list.Add(s);
                }
            }
            for (int i = 0; i < list.Count; i++)
            {
                var src = list[i];
                if (!src.Enabled)
                {
                    continue;
                }
                int nextOffset = 0;
                bool found = false;
                for (int j = 0; j < list.Count; j++)
                {
                    var other = list[j];
                    if (other == null || !other.Enabled || ReferenceEquals(other, src))
                    {
                        continue;
                    }
                    if (!string.IsNullOrEmpty(src.Id) && string.Equals(other.Id, src.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (other.Offset > src.Offset && (!found || other.Offset < nextOffset))
                    {
                        nextOffset = other.Offset;
                        found = true;
                    }
                }
                if (found && nextOffset - 1 < src.EffectiveRangeEnd)
                {
                    src.RangeEndClamp = nextOffset - 1;
                }
            }
        }

        /// <summary>True when the URL is an absolute http or https URL.</summary>
        public bool HasSafeUrl
        {
            get { return IsSafeHttpUrl(SourceUrl); }
        }

        /// <summary>True when EpgUrl is an absolute http or https URL.</summary>
        public bool HasSafeEpgUrl
        {
            get { return IsSafeHttpUrl(EpgUrl); }
        }

        public static bool IsSafeHttpUrl(string url)
        {
            Uri uri;
            return !string.IsNullOrWhiteSpace(url)
                && Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }
    }

    public static class M3uProxySourceStore
    {
        /// <summary>Parses the JSON array. Blank or invalid JSON returns an empty list. Unsafe URLs and duplicate ids are dropped.</summary>
        public static List<M3uProxySource> Parse(string json)
        {
            var result = new List<M3uProxySource>();
            if (string.IsNullOrWhiteSpace(json))
            {
                return result;
            }
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(List<M3uProxySource>));
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    var list = (List<M3uProxySource>)serializer.ReadObject(ms);
                    var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (list != null)
                    {
                        foreach (var s in list)
                        {
                            if (s == null)
                            {
                                continue;
                            }
                            s.Id = VirtualChannelStore.Slug(s.Id ?? s.Name);
                            if (string.IsNullOrEmpty(s.Id) || !ids.Add(s.Id) || !s.HasSafeUrl)
                            {
                                continue;
                            }
                            if (string.IsNullOrWhiteSpace(s.Name))
                            {
                                s.Name = s.Id;
                            }
                            result.Add(s);
                        }
                    }
                }
            }
            catch (Exception)
            {
                return new List<M3uProxySource>();
            }
            return result;
        }

        /// <summary>Masks query values and user info in a URL so tokens and passwords are not shown.</summary>
        public static string MaskUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return url;
            }
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri))
            {
                return "(invalid url)";
            }
            var sb = new StringBuilder();
            sb.Append(uri.Scheme).Append("://");
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                sb.Append("***@");
            }
            sb.Append(uri.Host);
            if (!uri.IsDefaultPort)
            {
                sb.Append(':').Append(uri.Port);
            }
            sb.Append(uri.AbsolutePath);
            if (!string.IsNullOrEmpty(uri.Query) && uri.Query.Length > 1)
            {
                var parts = uri.Query.Substring(1).Split('&');
                sb.Append('?');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0) sb.Append('&');
                    int eq = parts[i].IndexOf('=');
                    sb.Append(eq >= 0 ? parts[i].Substring(0, eq) + "=***" : parts[i]);
                }
            }
            return sb.ToString();
        }
    }
}
