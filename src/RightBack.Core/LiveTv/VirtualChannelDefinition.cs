using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using RightBack.Core.Filler;

namespace RightBack.Core.LiveTv
{
    /// <summary>One virtual Live TV channel definition (stored as JSON in plugin configuration).</summary>
    [DataContract]
    public sealed class VirtualChannelDefinition
    {
        public const int MinBreakSeconds = 15;

        public const int MaxBreakSeconds = 300;

        [DataMember(Name = "id", Order = 0)]
        public string Id { get; set; }

        [DataMember(Name = "number", Order = 1)]
        public string Number { get; set; }

        [DataMember(Name = "name", Order = 2)]
        public string Name { get; set; }

        /// <summary>Episode, Movie or Mixed.</summary>
        [DataMember(Name = "contentType", Order = 3)]
        public string ContentType { get; set; } = "Episode";

        [DataMember(Name = "stationAlias", Order = 4, EmitDefaultValue = false)]
        public string StationAlias { get; set; }

        /// <summary>Optional decade, e.g. "1980" or "1980s".</summary>
        [DataMember(Name = "decade", Order = 5, EmitDefaultValue = false)]
        public string Decade { get; set; }

        private int _breakTargetSeconds = 90;

        [DataMember(Name = "breakTargetSeconds", Order = 6)]
        public int BreakTargetSeconds
        {
            get { return _breakTargetSeconds; }
            set { _breakTargetSeconds = Math.Max(MinBreakSeconds, Math.Min(MaxBreakSeconds, value <= 0 ? 90 : value)); }
        }

        /// <summary>Optional channel tier for future use, e.g. "local", "cable" or "custom".</summary>
        [DataMember(Name = "tier", Order = 9, EmitDefaultValue = false)]
        public string Tier { get; set; }

        [DataMember(Name = "includeLibraryIds", Order = 7, EmitDefaultValue = false)]
        public List<string> IncludeLibraryIds { get; set; }

        private bool _enabled = true;
        private bool _enabledSet;

        [DataMember(Name = "enabled", Order = 8)]
        public bool Enabled
        {
            get { return _enabledSet ? _enabled : true; }
            set { _enabled = value; _enabledSet = true; }
        }

        public int? DecadeValue => FillerPathParser.ParseDecadeQuery(Decade);

        public bool IncludesEpisodes => !string.Equals(ContentType?.Trim(), "Movie", StringComparison.OrdinalIgnoreCase);

        public bool IncludesMovies => !string.Equals(ContentType?.Trim(), "Episode", StringComparison.OrdinalIgnoreCase);

        /// <summary>XMLTV / M3U channel id.</summary>
        public string TvgId => "wbrb." + (Id ?? string.Empty);
    }

    public static class VirtualChannelStore
    {
        public static List<VirtualChannelDefinition> DefaultChannels()
        {
            return new List<VirtualChannelDefinition>
            {
                new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV", ContentType = "Episode" },
                new VirtualChannelDefinition { Id = "movie-night", Number = "102", Name = "WBRB Movie Night", ContentType = "Movie", BreakTargetSeconds = 150 }
            };
        }

        /// <summary>Parses the configured JSON array. Blank or invalid JSON returns the defaults. Invalid entries are dropped; duplicate ids keep the first.</summary>
        public static List<VirtualChannelDefinition> Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return DefaultChannels();
            }
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(List<VirtualChannelDefinition>));
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    var list = (List<VirtualChannelDefinition>)serializer.ReadObject(ms);
                    var result = new List<VirtualChannelDefinition>();
                    var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (list != null)
                    {
                        foreach (var c in list)
                        {
                            if (c == null)
                            {
                                continue;
                            }
                            c.Id = Slug(c.Id ?? c.Name);
                            if (string.IsNullOrEmpty(c.Id) || !ids.Add(c.Id))
                            {
                                continue;
                            }
                            if (string.IsNullOrWhiteSpace(c.Name))
                            {
                                c.Name = c.Id;
                            }
                            result.Add(c);
                        }
                    }
                    return result.Count > 0 ? result : DefaultChannels();
                }
            }
            catch (Exception)
            {
                return DefaultChannels();
            }
        }

        public static string ToJson(IEnumerable<VirtualChannelDefinition> channels)
        {
            var serializer = new DataContractJsonSerializer(typeof(List<VirtualChannelDefinition>));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, new List<VirtualChannelDefinition>(channels ?? new List<VirtualChannelDefinition>()));
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        /// <summary>Lower-case slug safe for URLs: letters, digits, dash.</summary>
        public static string Slug(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return null;
            }
            var sb = new StringBuilder();
            foreach (var ch in s.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                }
                else if ((ch == '-' || ch == '_' || ch == ' ') && sb.Length > 0 && sb[sb.Length - 1] != '-')
                {
                    sb.Append('-');
                }
            }
            return sb.ToString().Trim('-');
        }
    }
}
