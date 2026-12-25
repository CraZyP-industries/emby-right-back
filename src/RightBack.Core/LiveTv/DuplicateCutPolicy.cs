using System;

namespace RightBack.Core.LiveTv
{
    /// <summary>How a channel treats duplicate cuts of the same title.</summary>
    public static class DuplicateCutPolicy
    {
        public const string PreferLongest = "PreferLongest";

        public const string PreferOriginalBroadcast = "PreferOriginalBroadcast";

        public const string KeepAll = "KeepAll";

        public static string Normalize(string value)
        {
            var v = (value ?? string.Empty).Trim();
            if (v.Length == 0)
            {
                return KeepAll;
            }
            if (string.Equals(v, PreferLongest, StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "longest", StringComparison.OrdinalIgnoreCase))
            {
                return PreferLongest;
            }
            if (string.Equals(v, PreferOriginalBroadcast, StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "original-broadcast", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "broadcast", StringComparison.OrdinalIgnoreCase))
            {
                return PreferOriginalBroadcast;
            }
            return KeepAll;
        }

        public static bool Deduplicates(string value)
        {
            var n = Normalize(value);
            return n == PreferLongest || n == PreferOriginalBroadcast;
        }
    }
}
