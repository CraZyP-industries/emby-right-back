namespace RightBack.Core.Models
{
    /// <summary>Parameters of GET /Filler/Break (Nostalgex #364 contract).</summary>
    public sealed class BreakRequest
    {
        /// <summary>Wanted break length in seconds. 0 or less means the configured default (180).</summary>
        public int Seconds { get; set; }

        public string Channel { get; set; }

        /// <summary>Start year of the decade, e.g. 1980.</summary>
        public int? Decade { get; set; }

        /// <summary>Whether to include network bumps at the start/end of the break.</summary>
        public bool Bumps { get; set; } = true;

        /// <summary>Alias of <see cref="Bumps"/>.</summary>
        public bool IncludeBumps
        {
            get { return Bumps; }
            set { Bumps = value; }
        }

        public string Market { get; set; }

        /// <summary>How far past the target the last spot may go.</summary>
        public double AllowOvershootSeconds { get; set; } = 15;

        public int MaxClips { get; set; } = 12;

        /// <summary>v1.5: holiday / seasonal keywords. Commercials and bumpers whose name or path matches are picked first (null = no preference).</summary>
        public System.Collections.Generic.IList<string> PreferKeywords { get; set; }

        /// <summary>v1.5: weight multiplier for clips from the requested decade. 1 (default) = no preference.</summary>
        public double EraWeight { get; set; } = 1.0;
    }
}
