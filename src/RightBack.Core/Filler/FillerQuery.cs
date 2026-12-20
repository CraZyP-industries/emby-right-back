using RightBack.Core.Models;

namespace RightBack.Core.Filler
{
    /// <summary>Optional filters for listing filler clips. Null means "any".</summary>
    public sealed class FillerQuery
    {
        public string Channel { get; set; }

        /// <summary>When true, Channel matches only clips with that channel (shared clips excluded).</summary>
        public bool ChannelExact { get; set; }

        public FillerClipType? Type { get; set; }

        public int? Decade { get; set; }

        public string Market { get; set; }

        public double? MaxDurationSeconds { get; set; }
    }

    public sealed class FillerSummary
    {
        public int Total { get; set; }

        public System.Collections.Generic.Dictionary<string, int> ByChannel { get; set; } = new System.Collections.Generic.Dictionary<string, int>();

        public System.Collections.Generic.Dictionary<string, int> ByType { get; set; } = new System.Collections.Generic.Dictionary<string, int>();

        public System.Collections.Generic.Dictionary<string, int> ByDecade { get; set; } = new System.Collections.Generic.Dictionary<string, int>();
    }
}
