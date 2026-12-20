using System;
using System.Runtime.Serialization;

namespace RightBack.Core.Models
{
    /// <summary>Marker kinds, mirroring Emby's MediaBrowser.Model.Entities.MarkerType values.</summary>
    public enum ChapterMarkerKind
    {
        Chapter = 0,
        IntroStart = 1,
        IntroEnd = 2,
        CreditsStart = 3
    }

    /// <summary>
    /// A host-neutral chapter. 1 tick = 100 ns (same as Emby/Jellyfin ticks).
    /// Carries every Emby ChapterInfo field so chapters can be snapshotted and restored exactly.
    /// </summary>
    [DataContract]
    public sealed class ChapterEntry
    {
        public const long TicksPerSecond = 10000000L;

        public ChapterEntry()
        {
        }

        public ChapterEntry(long startPositionTicks, string name, ChapterMarkerKind markerKind = ChapterMarkerKind.Chapter)
        {
            StartPositionTicks = startPositionTicks;
            Name = name;
            MarkerKind = markerKind;
        }

        [DataMember(Order = 0)]
        public long StartPositionTicks { get; set; }

        [DataMember(Order = 1)]
        public string Name { get; set; }

        [DataMember(Order = 2)]
        public ChapterMarkerKind MarkerKind { get; set; }

        [DataMember(Order = 3)]
        public string ImageTag { get; set; }

        [DataMember(Order = 4)]
        public string ImagePath { get; set; }

        [DataMember(Order = 5)]
        public DateTimeOffset ImageDateModified { get; set; }

        [DataMember(Order = 6)]
        public int ChapterIndex { get; set; }

        public double StartSeconds => StartPositionTicks / (double)TicksPerSecond;

        public bool IsPlainChapter => MarkerKind == ChapterMarkerKind.Chapter;

        public static ChapterEntry FromSeconds(double seconds, string name, ChapterMarkerKind markerKind = ChapterMarkerKind.Chapter)
        {
            return new ChapterEntry((long)Math.Round(seconds * TicksPerSecond), name, markerKind);
        }

        public ChapterEntry Clone()
        {
            return new ChapterEntry
            {
                StartPositionTicks = StartPositionTicks,
                Name = Name,
                MarkerKind = MarkerKind,
                ImageTag = ImageTag,
                ImagePath = ImagePath,
                ImageDateModified = ImageDateModified,
                ChapterIndex = ChapterIndex
            };
        }

        /// <summary>
        /// True when the semantic fields match: start time, name and marker kind.
        /// Ignores ChapterIndex, ImageTag, ImagePath and ImageDateModified, which Emby fills in
        /// (and can change) on stored chapters, so Repair stays idempotent on live Emby.
        /// </summary>
        public bool SameMeaningAs(ChapterEntry other)
        {
            if (other == null)
            {
                return false;
            }
            return StartPositionTicks == other.StartPositionTicks
                && string.Equals(Name, other.Name, StringComparison.Ordinal)
                && MarkerKind == other.MarkerKind;
        }

        /// <summary>True when every stored field matches, including image and index fields.</summary>
        public bool SameAs(ChapterEntry other)
        {
            if (other == null)
            {
                return false;
            }
            return StartPositionTicks == other.StartPositionTicks
                && string.Equals(Name, other.Name, StringComparison.Ordinal)
                && MarkerKind == other.MarkerKind
                && string.Equals(ImageTag, other.ImageTag, StringComparison.Ordinal)
                && string.Equals(ImagePath, other.ImagePath, StringComparison.Ordinal)
                && ImageDateModified.Equals(other.ImageDateModified)
                && ChapterIndex == other.ChapterIndex;
        }

        public override string ToString()
        {
            return StartSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "s " + MarkerKind + " " + Name;
        }
    }
}
