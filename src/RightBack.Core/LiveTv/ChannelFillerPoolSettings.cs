using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.LiveTv
{
    /// <summary>Where one kind of filler comes from. A clip belongs to the pool when it has any of the tags or is in any of the collections.</summary>
    [DataContract]
    public sealed class FillerPoolSource
    {
        /// <summary>Emby tags (case-insensitive).</summary>
        [DataMember(Name = "tags", Order = 0, EmitDefaultValue = false)]
        public List<string> Tags { get; set; }

        /// <summary>Emby Collection names (case-insensitive).</summary>
        [DataMember(Name = "collections", Order = 1, EmitDefaultValue = false)]
        public List<string> Collections { get; set; }

        public bool IsSet => HasValue(Tags) || HasValue(Collections);

        private static bool HasValue(List<string> list)
        {
            return list != null && list.Exists(s => !string.IsNullOrWhiteSpace(s));
        }
    }

    /// <summary>A channel's own filler pools. A kind that is missing or blank uses the normal Filler library.</summary>
    [DataContract]
    public sealed class ChannelFillerPoolSettings
    {
        [DataMember(Name = "commercials", Order = 0, EmitDefaultValue = false)]
        public FillerPoolSource Commercials { get; set; }

        [DataMember(Name = "bumpers", Order = 1, EmitDefaultValue = false)]
        public FillerPoolSource Bumpers { get; set; }

        [DataMember(Name = "idents", Order = 2, EmitDefaultValue = false)]
        public FillerPoolSource Idents { get; set; }

        public bool IsSet => IsPoolSet(Commercials) || IsPoolSet(Bumpers) || IsPoolSet(Idents);

        internal static bool IsPoolSet(FillerPoolSource source) => source != null && source.IsSet;
    }

    /// <summary>Every tag and collection the enabled channels' filler pools name, so the host only looks up those.</summary>
    public sealed class FillerPoolLookup
    {
        public SortedSet<string> Tags { get; } = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        public SortedSet<string> Collections { get; } = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Changes when the host has to look up something else.</summary>
        public string Key => (string.Join("\n", Tags) + "\n\n" + string.Join("\n", Collections)).ToLowerInvariant();

        public static FillerPoolLookup From(IEnumerable<VirtualChannelDefinition> channels)
        {
            var lookup = new FillerPoolLookup();
            foreach (var c in channels ?? new List<VirtualChannelDefinition>())
            {
                if (c == null || !c.Enabled || c.FillerPools == null)
                {
                    continue;
                }
                foreach (var source in new[] { c.FillerPools.Commercials, c.FillerPools.Bumpers, c.FillerPools.Idents })
                {
                    Add(lookup.Tags, source?.Tags);
                    Add(lookup.Collections, source?.Collections);
                }
            }
            return lookup;
        }

        private static void Add(SortedSet<string> set, List<string> values)
        {
            foreach (var v in values ?? new List<string>())
            {
                if (!string.IsNullOrWhiteSpace(v))
                {
                    set.Add(v.Trim());
                }
            }
        }
    }
}
