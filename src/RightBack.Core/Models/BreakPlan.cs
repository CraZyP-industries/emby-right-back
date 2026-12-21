using System.Collections.Generic;

namespace RightBack.Core.Models
{
    /// <summary>An ordered list of filler clips that fills one break.</summary>
    public sealed class BreakPlan
    {
        public List<FillerClip> Clips { get; set; } = new List<FillerClip>();

        public double TotalSeconds { get; set; }

        public double RequestedSeconds { get; set; }

        /// <summary>Which pool tier supplied the commercials, e.g. "channel+decade".</summary>
        public string FallbackUsed { get; set; }

        /// <summary>v1.3: which fallback step supplied the opening ("we'll be right back") bumper. None when there is none.</summary>
        public Filler.BumperTier BumperOutTier { get; set; }

        /// <summary>v1.3: which fallback step supplied the closing ("now back to our show") bumper. None when there is none.</summary>
        public Filler.BumperTier BumperInTier { get; set; }

        public List<string> Notes { get; set; } = new List<string>();

        /// <summary>Standard host item IDs, in play order.</summary>
        public List<string> ItemIds
        {
            get
            {
                var ids = new List<string>();
                foreach (var c in Clips)
                {
                    ids.Add(c.ItemId);
                }
                return ids;
            }
        }
    }
}
