using System.Collections.Generic;

namespace RightBack.Core.Models
{
    /// <summary>Filler clip types, following FieldStation42's catalog folder layout.</summary>
    public enum FillerClipType
    {
        Unknown = 0,
        Commercial = 1,
        Bump = 2,
        PreBump = 3,
        PostBump = 4,
        SignOff = 5,
        OffAir = 6,
        StationId = 7,
        Promo = 8
    }

    /// <summary>Old name kept for existing code; same values as <see cref="FillerClipType"/>.</summary>
    public enum FillerKind
    {
        Unknown = 0,
        Commercial = 1,
        Bump = 2,
        OffAir = 3,
        SignOff = 4,
        Promo = 5,
        PreBump = 6,
        PostBump = 7,
        StationId = 8,

        /// <summary>v1.3: "Now back to our show" bumper that closes a break (a post-bump).</summary>
        BumperIn = 9,

        /// <summary>v1.3: "We'll be right back" bumper that opens a break (a pre-bump).</summary>
        BumperOut = 10,

        /// <summary>v1.3: short station ident / station id played between programs.</summary>
        Ident = 11
    }

    /// <summary>One filler clip from the Emby Filler library. ItemId is the standard host item ID.</summary>
    public sealed class FillerClip
    {
        public string ItemId { get; set; }

        public string Name { get; set; }

        /// <summary>Alias of <see cref="Name"/>.</summary>
        public string Title
        {
            get { return Name; }
            set { Name = value; }
        }

        public string FilePath { get; set; }

        public FillerClipType Type { get; set; }

        /// <summary>Legacy view of <see cref="Type"/>.</summary>
        public FillerKind Kind
        {
            get
            {
                switch (Type)
                {
                    case FillerClipType.Commercial: return FillerKind.Commercial;
                    case FillerClipType.Bump: return FillerKind.Bump;
                    case FillerClipType.OffAir: return FillerKind.OffAir;
                    case FillerClipType.SignOff: return FillerKind.SignOff;
                    case FillerClipType.Promo: return FillerKind.Promo;
                    case FillerClipType.PreBump: return FillerKind.PreBump;
                    case FillerClipType.PostBump: return FillerKind.PostBump;
                    case FillerClipType.StationId: return FillerKind.StationId;
                    default: return FillerKind.Unknown;
                }
            }
            set
            {
                switch (value)
                {
                    case FillerKind.Commercial: Type = FillerClipType.Commercial; break;
                    case FillerKind.Bump: Type = FillerClipType.Bump; break;
                    case FillerKind.OffAir: Type = FillerClipType.OffAir; break;
                    case FillerKind.SignOff: Type = FillerClipType.SignOff; break;
                    case FillerKind.Promo: Type = FillerClipType.Promo; break;
                    case FillerKind.PreBump: Type = FillerClipType.PreBump; break;
                    case FillerKind.PostBump: Type = FillerClipType.PostBump; break;
                    case FillerKind.StationId: Type = FillerClipType.StationId; break;
                    case FillerKind.Ident: Type = FillerClipType.StationId; break;
                    case FillerKind.BumperOut: Type = FillerClipType.PreBump; break;
                    case FillerKind.BumperIn: Type = FillerClipType.PostBump; break;
                    default: Type = FillerClipType.Unknown; break;
                }
            }
        }

        /// <summary>
        /// v1.3 role of this clip: Commercial, BumperIn, BumperOut, Ident, SignOff, Promo, a generic Bump (usable on either side
        /// of a break), OffAir or Unknown. Pre-bumps are "BumperOut" (we'll be right back) and post-bumps are "BumperIn" (back to the show).
        /// Generic bumps are refined by their name when it says which side they belong to.
        /// </summary>
        public FillerKind Role => Filler.BumperSelector.Classify(this);

        public double DurationSeconds { get; set; }

        /// <summary>Start year of the decade, e.g. 1980. Null when unknown.</summary>
        public int? Decade { get; set; }

        /// <summary>Decade label, e.g. "1980s". Null when unknown.</summary>
        public string DecadeLabel
        {
            get { return Decade.HasValue ? Decade.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "s" : null; }
            set { Decade = Filler.FillerPathParser.ParseDecadeText(value); }
        }

        /// <summary>Normalized lowercase channel, e.g. "nbc". Null means shared/generic.</summary>
        public string Channel { get; set; }

        /// <summary>Legacy list view of <see cref="Channel"/>.</summary>
        public List<string> Channels
        {
            get
            {
                var list = new List<string>();
                if (!string.IsNullOrEmpty(Channel))
                {
                    list.Add(Channel);
                }
                return list;
            }
            set
            {
                Channel = value != null && value.Count > 0 ? value[0] : null;
            }
        }

        /// <summary>Normalized lowercase market tag, e.g. "nyc". Null when none.</summary>
        public string Market { get; set; }

        /// <summary>The Emby tags on the clip, for channel filler pools.</summary>
        public List<string> Tags { get; set; } = new List<string>();

        /// <summary>Emby Collections that hold the clip. Only collections a channel filler pool names are listed.</summary>
        public List<string> Collections { get; set; } = new List<string>();

        /// <summary>v1.5: picking weight for the break planner. 1 (default) = normal; 2 plays about twice as often; 0 or less counts as 1.</summary>
        public double Weight { get; set; } = 1.0;

        /// <summary>Show or movie this clip promotes (Emby tag "promo-for:&lt;title&gt;" or the built-in list). Null = ordinary filler.</summary>
        public string PromotedTitle { get; set; }
    }
}
