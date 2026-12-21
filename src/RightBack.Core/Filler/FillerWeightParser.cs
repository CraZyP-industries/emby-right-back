using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RightBack.Core.Filler
{
    /// <summary>
    /// v1.5: reads an optional picking weight for a filler clip from its Emby tags or its title: "weight:3", "weight-3", "weight_2.5" or
    /// "weight=3" (case-insensitive). A weight of 3 plays about three times as often as a normal clip. No weight means 1.
    /// </summary>
    public static class FillerWeightParser
    {
        public const double MinWeight = 0.1;
        public const double MaxWeight = 10.0;

        private static readonly Regex WeightToken = new Regex(@"(?:^|[^a-z0-9])weight\s*[:=_\-]?\s*(?<w>\d+(?:\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public static double Parse(IEnumerable<string> tags, string name)
        {
            if (tags != null)
            {
                foreach (var t in tags)
                {
                    double w;
                    if (TryParse(t, out w))
                    {
                        return w;
                    }
                }
            }
            double fromName;
            return TryParse(name, out fromName) ? fromName : 1.0;
        }

        public static bool TryParse(string text, out double weight)
        {
            weight = 1.0;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            var m = WeightToken.Match(text);
            double v;
            if (!m.Success || !double.TryParse(m.Groups["w"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                return false;
            }
            weight = Math.Max(MinWeight, Math.Min(MaxWeight, v));
            return true;
        }
    }
}
