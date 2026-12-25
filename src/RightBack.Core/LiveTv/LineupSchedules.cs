using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace RightBack.Core.LiveTv
{
    /// <summary>
    /// The finished schedules of every enabled channel for one window of time. It holds nothing about the request that caused the build, so
    /// all callers can share it. Do not change the programs: they are shared too.
    /// </summary>
    public sealed class LineupSchedules
    {
        /// <summary>More server addresses than this are not kept; their guide is then written for each request.</summary>
        public const int MaxGuideDocuments = 8;

        private readonly Dictionary<string, List<BroadcastProgram>> _programs = new Dictionary<string, List<BroadcastProgram>>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _contentCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, byte[]> _guides = new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly object _sync = new object();

        public LineupSchedules(IEnumerable<VirtualChannelDefinition> channels, DateTime fromUtc, DateTime untilUtc)
        {
            Channels = new List<VirtualChannelDefinition>(channels ?? new VirtualChannelDefinition[0]);
            FromUtc = fromUtc;
            UntilUtc = untilUtc;
        }

        public IReadOnlyList<VirtualChannelDefinition> Channels { get; }

        public DateTime FromUtc { get; }

        public DateTime UntilUtc { get; }

        public IDictionary<string, List<BroadcastProgram>> Programs => _programs;

        public void Set(string channelId, List<BroadcastProgram> programs, int contentCount)
        {
            lock (_sync)
            {
                _programs[channelId ?? string.Empty] = programs ?? new List<BroadcastProgram>();
                _contentCounts[channelId ?? string.Empty] = contentCount;
            }
        }

        /// <summary>Library items the channel can play. 0 when unknown.</summary>
        public int ContentCount(string channelId)
        {
            int n;
            return _contentCounts.TryGetValue(channelId ?? string.Empty, out n) ? n : 0;
        }

        /// <summary>What is on at a time, and what follows. Both null when nothing is scheduled then.</summary>
        public void NowAndNext(string channelId, DateTime utc, out BroadcastProgram now, out BroadcastProgram next)
        {
            now = null;
            next = null;
            List<BroadcastProgram> list;
            if (!_programs.TryGetValue(channelId ?? string.Empty, out list))
            {
                return;
            }
            int i = list.FindIndex(p => p.StartUtc <= utc && utc < p.EndUtc);
            if (i >= 0)
            {
                now = list[i];
                next = i + 1 < list.Count ? list[i + 1] : null;
            }
        }

        /// <summary>The programs of every channel that overlap a window inside this one, the same as a build for just that window.</summary>
        public Dictionary<string, List<BroadcastProgram>> Window(DateTime fromUtc, DateTime toUtc)
        {
            var map = new Dictionary<string, List<BroadcastProgram>>(StringComparer.Ordinal);
            foreach (var kv in _programs)
            {
                map[kv.Key] = kv.Value.FindAll(p => p.EndUtc > fromUtc && p.StartUtc < toUtc);
            }
            return map;
        }

        /// <summary>
        /// The XMLTV document as UTF-8. Picture links start with the address the caller used, so each address has its own document.
        /// </summary>
        public byte[] GuideXml(string baseUrl)
        {
            var key = baseUrl ?? string.Empty;
            byte[] bytes;
            if (!_guides.TryGetValue(key, out bytes))
            {
                bytes = System.Text.Encoding.UTF8.GetBytes(XmltvGuideBuilder.Build(Channels, _programs, new XmltvGuideOptions { BaseUrl = baseUrl }));
                if (_guides.Count < MaxGuideDocuments)
                {
                    _guides[key] = bytes;
                }
            }
            return bytes;
        }
    }
}
