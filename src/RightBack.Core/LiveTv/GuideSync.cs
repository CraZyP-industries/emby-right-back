using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>What a guide said (channels, titles and times) up to a point in time, kept small so two guides can be compared.</summary>
    public sealed class GuideSnapshot
    {
        private struct Listing
        {
            public DateTime StartUtc;
            public DateTime EndUtc;
            public string Text;
        }

        private readonly Dictionary<string, List<Listing>> _channels = new Dictionary<string, List<Listing>>(StringComparer.Ordinal);

        /// <summary>End of the window the guide covers.</summary>
        public DateTime UntilUtc { get; private set; }

        public TimeSpan Length { get; private set; }

        public static GuideSnapshot From(IEnumerable<VirtualChannelDefinition> channels, IDictionary<string, List<BroadcastProgram>> programs, DateTime fromUtc, DateTime untilUtc)
        {
            var snapshot = new GuideSnapshot { UntilUtc = untilUtc, Length = untilUtc - fromUtc };
            foreach (var c in channels)
            {
                List<BroadcastProgram> list;
                if (c == null || !ChannelMediaGate.IsLive(c) || !programs.TryGetValue(c.Id ?? string.Empty, out list))
                {
                    continue;
                }
                var listings = new List<Listing>(list.Count);
                foreach (var p in list)
                {
                    listings.Add(new Listing { StartUtc = p.StartUtc, EndUtc = p.EndUtc, Text = p.SeriesName + "\n" + p.Title + "\n" + p.EpisodeTitle });
                }
                snapshot._channels[c.Id + "\n" + c.Number + "\n" + c.Name] = listings;
            }
            return snapshot;
        }

        /// <summary>True when both guides list the same channels and programs from now until the earlier of their ends.</summary>
        public bool Matches(GuideSnapshot other, DateTime nowUtc)
        {
            if (other == null || other._channels.Count != _channels.Count)
            {
                return false;
            }
            var until = UntilUtc < other.UntilUtc ? UntilUtc : other.UntilUtc;
            foreach (var kv in _channels)
            {
                List<Listing> theirs;
                if (!other._channels.TryGetValue(kv.Key, out theirs) || !Same(Window(kv.Value, nowUtc, until), Window(theirs, nowUtc, until)))
                {
                    return false;
                }
            }
            return true;
        }

        private static List<string> Window(List<Listing> listings, DateTime fromUtc, DateTime toUtc)
        {
            var result = new List<string>();
            foreach (var l in listings)
            {
                if (l.EndUtc > fromUtc && l.StartUtc < toUtc)
                {
                    // XMLTV times have whole seconds, so finer differences are not visible in a guide.
                    result.Add(l.StartUtc.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + l.EndUtc.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + l.Text);
                }
            }
            return result;
        }

        private static bool Same(List<string> a, List<string> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }
    }

    public sealed class GuideSyncDecision
    {
        /// <summary>True when the host should make its Live TV import the guide again now.</summary>
        public bool Refresh { get; set; }

        /// <summary>When a refresh is needed but it is too soon after the last one: the time to look again.</summary>
        public DateTime? RetryAtUtc { get; set; }

        public string Reason { get; set; }
    }

    /// <summary>
    /// Decides when the media server has to import the plugin's guide again. It compares the live schedule with the last guide the server
    /// really imported and asks for a refresh only when they differ or the imported one is about to run out. Host-free and not thread-safe.
    /// </summary>
    public sealed class GuideSyncPlanner
    {
        /// <summary>Shortest time between two refreshes this planner asks for.</summary>
        public static readonly TimeSpan MinRefreshInterval = TimeSpan.FromMinutes(10);

        /// <summary>Shortest time between two refreshes while an overnight break scan keeps moving breaks.</summary>
        public static readonly TimeSpan ScanRefreshInterval = TimeSpan.FromHours(1);

        /// <summary>First wait after a refresh in which the server never fetched the guide. Doubles each time, up to <see cref="MaxRetryInterval"/>.</summary>
        public static readonly TimeSpan FirstRetryInterval = TimeSpan.FromHours(1);

        public static readonly TimeSpan MaxRetryInterval = TimeSpan.FromHours(24);

        /// <summary>Refresh when the imported guide ends sooner than this, or when half of it is over if the server asks for a short guide.</summary>
        public static readonly TimeSpan MinHoursAhead = TimeSpan.FromHours(12);

        /// <summary>Longest a steady stream of changes can put off a check.</summary>
        public static readonly TimeSpan MaxDebounce = TimeSpan.FromMinutes(15);

        private GuideSnapshot _imported;
        private GuideSnapshot _served;
        private bool _importRunning;
        private bool _ownRefreshPending;
        private DateTime? _lastRefreshUtc;
        private int _refreshesWithoutFetch;
        private DateTime? _firstRequestUtc;

        /// <summary>A change was seen. Returns when to check: after a quiet period, but never later than <see cref="MaxDebounce"/> after the first change.</summary>
        public DateTime RequestCheck(DateTime nowUtc, TimeSpan quiet)
        {
            if (_firstRequestUtc == null)
            {
                _firstRequestUtc = nowUtc;
            }
            var due = nowUtc + quiet;
            var latest = _firstRequestUtc.Value + MaxDebounce;
            return due < latest ? due : latest;
        }

        /// <summary>The check for all changes so far is starting.</summary>
        public void CheckStarted()
        {
            _firstRequestUtc = null;
        }

        /// <summary>The guide document was served to someone. It counts as imported only while the server's own guide import is running.</summary>
        public void GuideServed(GuideSnapshot snapshot)
        {
            if (_importRunning)
            {
                _served = snapshot;
            }
        }

        public void ImportStarted()
        {
            _importRunning = true;
            _served = null;
        }

        public void ImportCompleted(bool succeeded)
        {
            _importRunning = false;
            if (_served != null && succeeded)
            {
                _imported = _served;
                _refreshesWithoutFetch = 0;
            }
            else if (_ownRefreshPending)
            {
                _refreshesWithoutFetch++;
            }
            _served = null;
            _ownRefreshPending = false;
        }

        public GuideSyncDecision Decide(GuideSnapshot current, DateTime nowUtc, bool breakScanRunning = false)
        {
            string reason = _imported == null ? "no guide import seen since the server started"
                : !_imported.Matches(current, nowUtc) ? "the live schedule changed"
                : _imported.UntilUtc - nowUtc < HoursAheadNeeded(_imported) ? "the imported guide is running out"
                : null;
            if (reason == null)
            {
                return new GuideSyncDecision();
            }
            if (_lastRefreshUtc.HasValue)
            {
                var next = _lastRefreshUtc.Value + Wait(breakScanRunning);
                if (nowUtc < next)
                {
                    return new GuideSyncDecision { RetryAtUtc = next, Reason = reason };
                }
            }
            _lastRefreshUtc = nowUtc;
            _ownRefreshPending = true;
            return new GuideSyncDecision { Refresh = true, Reason = reason };
        }

        private static TimeSpan HoursAheadNeeded(GuideSnapshot imported)
        {
            var half = TimeSpan.FromTicks(imported.Length.Ticks / 2);
            return half < MinHoursAhead ? half : MinHoursAhead;
        }

        private TimeSpan Wait(bool breakScanRunning)
        {
            if (_refreshesWithoutFetch == 0)
            {
                return breakScanRunning ? ScanRefreshInterval : MinRefreshInterval;
            }
            var hours = FirstRetryInterval.TotalHours * Math.Pow(2, Math.Min(10, _refreshesWithoutFetch - 1));
            return hours >= MaxRetryInterval.TotalHours ? MaxRetryInterval : TimeSpan.FromHours(hours);
        }

        /// <summary>True when an XMLTV provider path is one of this plugin's guide addresses.</summary>
        public static bool IsPluginGuidePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }
            int query = path.IndexOf('?');
            var address = query >= 0 ? path.Substring(0, query) : path;
            int root = address.IndexOf("/RightBack/LiveTv/", StringComparison.OrdinalIgnoreCase);
            return root >= 0 && address.IndexOf("/guide", root, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
