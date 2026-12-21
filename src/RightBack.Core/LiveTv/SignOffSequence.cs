using System;
using System.Collections.Generic;
using RightBack.Core.Abstractions;
using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.LiveTv
{
    /// <summary>What a sign-off step looks for.</summary>
    public enum SignOffStepKind
    {
        /// <summary>Keywords matched against the clip name and file name.</summary>
        Keywords = 0,

        /// <summary>Station identification clip.</summary>
        StationId = 1,

        /// <summary>National anthem or sign-off speech.</summary>
        Anthem = 2,

        /// <summary>Color bars or off-air test pattern.</summary>
        TestPattern = 3
    }

    /// <summary>One ordered step of a multi-clip sign-off sequence (v1.6).</summary>
    public sealed class SignOffStep
    {
        /// <summary>The text the user typed (trimmed).</summary>
        public string Spec { get; set; }

        public SignOffStepKind Kind { get; set; }

        /// <summary>Lower-case keywords. Built-in steps also carry the words that identify their clips by name.</summary>
        public List<string> Keywords { get; set; } = new List<string>();

        /// <summary>True for the last step of the sequence: it repeats until sign-on.</summary>
        public bool Loops { get; set; }
    }

    /// <summary>
    /// Turns the channel's sign-off sequence text into ordered steps. Built-in names: station-id (ident, id), anthem (national-anthem,
    /// sign-off, signoff, speech, closing), color-bars (bars, test-pattern, off-air, indian-head, smpte). Any other text is read as
    /// keywords separated by | or , and matched against the clip name and file name.
    /// </summary>
    public static class SignOffSequenceParser
    {
        public const int MaxSteps = 8;

        public static List<SignOffStep> Parse(IEnumerable<string> specs)
        {
            var steps = new List<SignOffStep>();
            if (specs == null)
            {
                return steps;
            }
            foreach (var raw in specs)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }
                if (steps.Count >= MaxSteps)
                {
                    break;
                }
                steps.Add(ParseStep(raw.Trim()));
            }
            if (steps.Count > 0)
            {
                steps[steps.Count - 1].Loops = true;
            }
            return steps;
        }

        /// <summary>One step per line (or per ; or -&gt;), for the settings page text box.</summary>
        public static List<string> SplitText(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return list;
            }
            foreach (var part in text.Replace("->", "\n").Replace(';', '\n').Replace('\r', '\n').Split('\n'))
            {
                var t = part.Trim();
                if (t.Length > 0)
                {
                    list.Add(t);
                }
            }
            return list;
        }

        public static SignOffStep ParseStep(string spec)
        {
            var key = Compact(spec);
            var step = new SignOffStep { Spec = spec };
            switch (key)
            {
                case "stationid":
                case "ident":
                case "id":
                case "stationident":
                    step.Kind = SignOffStepKind.StationId;
                    step.Keywords.AddRange(new[] { "station id", "stationid", "ident", "station ident" });
                    return step;
                case "anthem":
                case "nationalanthem":
                case "starspangledbanner":
                case "signoff":
                case "signoffspeech":
                case "speech":
                case "closing":
                    step.Kind = SignOffStepKind.Anthem;
                    step.Keywords.AddRange(new[] { "anthem", "star spangled", "star-spangled", "sign off", "sign-off", "signoff", "closing" });
                    return step;
                case "colorbars":
                case "bars":
                case "testpattern":
                case "offair":
                case "offairtestpattern":
                case "indianhead":
                case "smpte":
                case "testcard":
                    step.Kind = SignOffStepKind.TestPattern;
                    step.Keywords.AddRange(new[] { "color bars", "colour bars", "colorbars", "bars", "test pattern", "testpattern", "off air", "off-air", "offair", "indian head", "smpte", "test card" });
                    return step;
            }
            step.Kind = SignOffStepKind.Keywords;
            foreach (var k in spec.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = k.Trim().ToLowerInvariant();
                if (t.Length > 0 && !step.Keywords.Contains(t))
                {
                    step.Keywords.Add(t);
                }
            }
            return step;
        }

        private static string Compact(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var ch in (s ?? string.Empty).ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>Picks one filler clip for one sign-off step. Returns null when nothing in the Filler library fits (the step is then skipped).</summary>
    public delegate FillerClip SignOffStepProvider(VirtualChannelDefinition channel, int key, SignOffStep step);

    /// <summary>Pure clip picker for sign-off steps: kind first, then name keywords; the channel's station and decade are preferred.</summary>
    public static class SignOffStepSelector
    {
        public static FillerClip Select(IFillerIndex index, VirtualChannelDefinition channel, SignOffStep step, int key)
        {
            if (index == null || step == null)
            {
                return null;
            }
            var all = index.Query(new FillerQuery());
            var matches = new List<FillerClip>();
            foreach (var c in all)
            {
                if (c != null && c.DurationSeconds > 0 && !string.IsNullOrEmpty(c.FilePath) && StepMatches(step, c))
                {
                    matches.Add(c);
                }
            }
            if (matches.Count == 0)
            {
                return null;
            }
            // Prefer the channel's own station, then its decade; shared clips come after.
            string alias = (channel?.StationAlias ?? string.Empty).Trim().ToLowerInvariant();
            int? decade = channel?.DecadeValue;
            int best = int.MinValue;
            var top = new List<FillerClip>();
            foreach (var c in matches)
            {
                int score = 0;
                if (alias.Length > 0 && string.Equals(c.Channel, alias, StringComparison.OrdinalIgnoreCase)) score += 2;
                if (decade.HasValue && c.Decade == decade) score += 1;
                if (score > best)
                {
                    best = score;
                    top.Clear();
                }
                if (score == best)
                {
                    top.Add(c);
                }
            }
            top.Sort((a, b) =>
            {
                int x = string.CompareOrdinal(a.ItemId ?? string.Empty, b.ItemId ?? string.Empty);
                return x != 0 ? x : string.CompareOrdinal(a.FilePath, b.FilePath);
            });
            return top[(key & 0x7fffffff) % top.Count];
        }

        public static bool StepMatches(SignOffStep step, FillerClip clip)
        {
            if (step.Kind == SignOffStepKind.StationId && (clip.Role == FillerKind.Ident || clip.Role == FillerKind.StationId))
            {
                return true;
            }
            if (step.Kind == SignOffStepKind.Anthem && clip.Role == FillerKind.SignOff)
            {
                return true;
            }
            if (step.Kind == SignOffStepKind.TestPattern && clip.Role == FillerKind.OffAir)
            {
                return true;
            }
            var hay = ((clip.Name ?? string.Empty) + " " + System.IO.Path.GetFileNameWithoutExtension(clip.FilePath ?? string.Empty)).ToLowerInvariant();
            foreach (var k in step.Keywords)
            {
                if (k.Length > 0 && hay.IndexOf(k, StringComparison.Ordinal) >= 0)
                {
                    // A built-in anthem / station-id step must not grab bars or commercials just because of a short word.
                    if (step.Kind == SignOffStepKind.Keywords || clip.Role != FillerKind.Commercial)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Creates the provider used by the scheduler.</summary>
        public static SignOffStepProvider FromIndex(IFillerIndex index)
        {
            return (channel, key, step) => Select(index, channel, step, key);
        }
    }
}
