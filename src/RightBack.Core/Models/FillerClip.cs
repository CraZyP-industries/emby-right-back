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
        StationId = 8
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
                    default: Type = FillerClipType.Unknown; break;
                }
            }
        }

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
    }
}
