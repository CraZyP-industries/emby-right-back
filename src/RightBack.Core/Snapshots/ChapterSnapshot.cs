using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using RightBack.Core.Models;

namespace RightBack.Core.Snapshots
{
    /// <summary>A plugin-owned break mark that was written to an item.</summary>
    [DataContract]
    public sealed class AppliedBreakMark
    {
        [DataMember(Order = 0)]
        public long StartPositionTicks { get; set; }

        [DataMember(Order = 1)]
        public string Label { get; set; }

        [DataMember(Order = 2)]
        public double Confidence { get; set; }

        [DataMember(Order = 3)]
        public BreakMarkSource Source { get; set; }

        public double StartSeconds => StartPositionTicks / (double)ChapterEntry.TicksPerSecond;
    }

    /// <summary>
    /// Per-item record: the chapters the item had before the plugin's first write, plus the
    /// plugin-owned break marks last applied (used to repair after a metadata refresh).
    /// </summary>
    [DataContract]
    public sealed class ChapterSnapshot
    {
        [DataMember(Order = 0)]
        public int FormatVersion { get; set; } = 1;

        [DataMember(Order = 1)]
        public string ItemId { get; set; }

        [DataMember(Order = 2)]
        public DateTime CreatedUtc { get; set; }

        /// <summary>Exact chapter list before the first plugin write. Never overwritten later.</summary>
        [DataMember(Order = 3)]
        public List<ChapterEntry> OriginalChapters { get; set; } = new List<ChapterEntry>();

        /// <summary>Break marks the plugin last applied.</summary>
        [DataMember(Order = 4)]
        public List<AppliedBreakMark> AppliedBreakMarks { get; set; } = new List<AppliedBreakMark>();

        [DataMember(Order = 5)]
        public DateTime? AppliedUtc { get; set; }

        /// <summary>True after Undo restored the originals; cleared by the next apply.</summary>
        [DataMember(Order = 6)]
        public bool Undone { get; set; }

        /// <summary>
        /// Media file path of the item when the plugin last applied breaks. Null in older snapshots.
        /// Used to spot an item ID that now belongs to a different file after a library rebuild.
        /// </summary>
        [DataMember(Order = 7, EmitDefaultValue = false)]
        public string MediaPath { get; set; }

        /// <summary>Item duration in seconds when the plugin last applied breaks. Null in older snapshots.</summary>
        [DataMember(Order = 8, EmitDefaultValue = false)]
        public double? DurationSeconds { get; set; }
    }

    /// <summary>The live item's identity, used to check a snapshot still belongs to the same media.</summary>
    public sealed class ChapterItemIdentity
    {
        public string MediaPath { get; set; }

        public double? DurationSeconds { get; set; }

        /// <summary>Allowed duration difference before a mismatch is reported, in seconds.</summary>
        public const double DurationToleranceSeconds = 2.0;

        /// <summary>
        /// Describes how the live item differs from the snapshot, or null when they match or the
        /// snapshot has no stored identity (older snapshots).
        /// </summary>
        public static string DescribeMismatch(ChapterSnapshot snapshot, ChapterItemIdentity live)
        {
            if (snapshot == null || live == null)
            {
                return null;
            }
            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(snapshot.MediaPath) && !string.IsNullOrEmpty(live.MediaPath)
                && !string.Equals(Normalize(snapshot.MediaPath), Normalize(live.MediaPath), StringComparison.Ordinal))
            {
                parts.Add("path '" + snapshot.MediaPath + "' vs '" + live.MediaPath + "'");
            }
            if (snapshot.DurationSeconds.HasValue && snapshot.DurationSeconds.Value > 0
                && live.DurationSeconds.HasValue && live.DurationSeconds.Value > 0
                && Math.Abs(snapshot.DurationSeconds.Value - live.DurationSeconds.Value) > DurationToleranceSeconds)
            {
                parts.Add("duration " + snapshot.DurationSeconds.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                    + "s vs " + live.DurationSeconds.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "s");
            }
            return parts.Count == 0 ? null : string.Join("; ", parts);
        }

        private static string Normalize(string path)
        {
            return path.Replace('\\', '/').TrimEnd('/');
        }
    }
}
