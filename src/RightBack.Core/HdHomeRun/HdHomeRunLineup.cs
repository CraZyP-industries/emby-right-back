using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using RightBack.Core.LiveTv;

namespace RightBack.Core.HdHomeRun
{
    /// <summary>A channel together with the number tuner clients know it by.</summary>
    public sealed class HdHomeRunChannel
    {
        public string GuideNumber { get; set; }

        public VirtualChannelDefinition Channel { get; set; }
    }

    public static class HdHomeRunLineup
    {
        /// <summary>First number given to channels that have no usable number of their own.</summary>
        public const int FirstAssignedNumber = 9001;

        private static readonly Regex TunerNumber = new Regex("^[0-9]{1,6}[A-Za-z]?([.-][0-9]{1,4})?$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Enabled channels in their own order, each with a unique number in the form tuners use ("5" or "5.1"). Clients tell channels apart by
        /// number only, so a channel whose number is missing, is not a number, or is already taken gets a free one from
        /// <see cref="FirstAssignedNumber"/> up.
        /// </summary>
        public static List<HdHomeRunChannel> Number(IEnumerable<VirtualChannelDefinition> channels)
        {
            var result = new List<HdHomeRunChannel>();
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in channels ?? new VirtualChannelDefinition[0])
            {
                if (c == null || !ChannelMediaGate.IsLive(c))
                {
                    continue;
                }
                var number = Normalize(c.Number);
                result.Add(new HdHomeRunChannel { Channel = c, GuideNumber = number != null && taken.Add(number) ? number : null });
            }
            int next = FirstAssignedNumber;
            foreach (var r in result)
            {
                while (r.GuideNumber == null)
                {
                    var candidate = (next++).ToString(CultureInfo.InvariantCulture);
                    if (taken.Add(candidate))
                    {
                        r.GuideNumber = candidate;
                    }
                }
            }
            return result;
        }

        private static string Normalize(string number)
        {
            var n = (number ?? string.Empty).Trim();
            return TunerNumber.IsMatch(n) ? n.Replace('-', '.') : null;
        }

        /// <summary>Finds the channel for the last part of /auto/v5.1. The v is optional. Null when there is none.</summary>
        public static VirtualChannelDefinition Find(IEnumerable<VirtualChannelDefinition> channels, string tune)
        {
            var t = (tune ?? string.Empty).Trim();
            if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                t = t.Substring(1);
            }
            var number = Normalize(t);
            if (number == null)
            {
                number = Normalize(VirtualChannelNumbering.ToDecimal(t));
            }
            if (number == null)
            {
                return null;
            }
            var numbered = Number(channels);
            var found = numbered.Find(c => c.GuideNumber == number)?.Channel;
            if (found != null)
            {
                return found;
            }
            return numbered.Find(c => VirtualChannelNumbering.SameNumber(c.GuideNumber, number) || VirtualChannelNumbering.SameNumber(c.Channel.Number, t))?.Channel;
        }

        /// <param name="channels">All channels; disabled ones are left out.</param>
        /// <param name="baseUrl">Tuner address from <see cref="HdHomeRunUrls.FromRequest"/>.</param>
        /// <param name="isHd">Tells whether a channel is HD. Null, or an answer of null, leaves the flag out.</param>
        public static List<HdHomeRunLineupItem> Build(IEnumerable<VirtualChannelDefinition> channels, string baseUrl, Func<VirtualChannelDefinition, bool?> isHd = null)
        {
            var items = new List<HdHomeRunLineupItem>();
            foreach (var c in Number(channels))
            {
                items.Add(new HdHomeRunLineupItem
                {
                    GuideNumber = c.GuideNumber,
                    GuideName = string.IsNullOrWhiteSpace(c.Channel.Name) ? c.Channel.Id : c.Channel.Name.Trim(),
                    VideoCodec = "H264",
                    AudioCodec = "AAC",
                    HD = isHd != null && isHd(c.Channel) == true ? 1 : 0,
                    URL = baseUrl + "/auto/v" + c.GuideNumber
                });
            }
            return items;
        }

        /// <summary>True when more than half of the programs with a known picture size are HD. Null when no size is known.</summary>
        public static bool? MostlyHd(IEnumerable<bool?> programs)
        {
            int known = 0;
            int hd = 0;
            foreach (var p in programs ?? new bool?[0])
            {
                if (!p.HasValue) continue;
                known++;
                if (p.Value) hd++;
            }
            return known == 0 ? (bool?)null : hd * 2 > known;
        }
    }
}
