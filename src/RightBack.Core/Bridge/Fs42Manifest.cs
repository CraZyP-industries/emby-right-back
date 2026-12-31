using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace RightBack.Core.Bridge
{
    /// <summary>One media item's break points for FieldStation42.</summary>
    [DataContract]
    public sealed class Fs42BreakExportEntry
    {
        [DataMember(Order = 0, Name = "itemId")]
        public string ItemId { get; set; }

        [DataMember(Order = 1, Name = "mediaPath")]
        public string MediaPath { get; set; }

        [DataMember(Order = 2, Name = "title")]
        public string Title { get; set; }

        [DataMember(Order = 3, Name = "durationSeconds")]
        public double DurationSeconds { get; set; }

        [DataMember(Order = 4, Name = "breakPointsSeconds")]
        public List<double> BreakPointsSeconds { get; set; } = new List<double>();

        [DataMember(Order = 5, Name = "breakStrategy")]
        public string BreakStrategy { get; set; } = "standard";

        [DataMember(Order = 6, Name = "source")]
        public string Source { get; set; } = "WBRB";
    }

    [DataContract]
    public sealed class Fs42BreakManifest
    {
        [DataMember(Order = 0, Name = "generatedUtc")]
        public DateTime GeneratedUtc { get; set; }

        [DataMember(Order = 1, Name = "schemaVersion")]
        public int SchemaVersion { get; set; } = 1;

        [DataMember(Order = 2, Name = "entries")]
        public List<Fs42BreakExportEntry> Entries { get; set; } = new List<Fs42BreakExportEntry>();

        [DataMember(Order = 3, Name = "skipped")]
        public List<string> Skipped { get; set; } = new List<string>();

        /// <summary>Number of snapshot files found in the snapshot folder.</summary>
        [DataMember(Order = 4, Name = "snapshotFileCount")]
        public int SnapshotFileCount { get; set; }
    }

    /// <summary>Media info the host supplies for a snapshot's item.</summary>
    public sealed class Fs42ItemInfo
    {
        public string MediaPath { get; set; }

        public string Title { get; set; }

        public double DurationSeconds { get; set; }

        /// <summary>True when the item, its series, or its season is tagged wbrb-original-filler.</summary>
        public bool OriginalFiller { get; set; }
    }

    /// <summary>Replaces a path prefix, e.g. "/media/" -> "/mnt/Data/Media/".</summary>
    public sealed class PathPrefixMapping
    {
        public PathPrefixMapping()
        {
        }

        public PathPrefixMapping(string from, string to)
        {
            From = from;
            To = to;
        }

        public string From { get; set; }

        public string To { get; set; }
    }
}
