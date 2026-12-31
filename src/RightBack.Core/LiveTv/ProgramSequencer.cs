using System;
using System.Collections.Generic;
using System.Globalization;

namespace RightBack.Core.LiveTv
{
    /// <summary>One program handed out by <see cref="ProgramSequencer"/>, with the flags the scheduler needs.</summary>
    public sealed class SequencedProgram
    {
        public LiveTvContentItem Item { get; set; }

        /// <summary>True for part 2, 3, ... of a multi-part episode: it must follow its previous part with no break, ident or pad between.</summary>
        public bool IsContinuation { get; set; }

        /// <summary>1-based part number inside a multi-part episode (0 = single episode).</summary>
        public int PartNumber { get; set; }

        public int PartCount { get; set; }

        /// <summary>1-based position of this episode inside its marathon block (0 when not a marathon).</summary>
        public int MarathonIndex { get; set; }

        /// <summary>Episodes in the marathon block (0 when not a marathon).</summary>
        public int MarathonSize { get; set; }
    }

    /// <summary>
    /// v1.5: picks the next program for one channel / daypart / day. Deterministic for the same seed and pool.
    /// With block size 1 and no multi-part episodes the order is exactly the v1.2 shuffled order. A block is one marathon: the next N
    /// episodes of one series in episode order (a multi-part episode counts as one episode and is never split), then the next series.
    /// </summary>
    public sealed class ProgramSequencer
    {
        public const int MaxBlockSize = 6;

        private sealed class Series
        {
            public List<ProgramUnit> Units = new List<ProgramUnit>();
            public int Pointer;
        }

        private sealed class Entry
        {
            public ProgramUnit Solo;
            public Series Series;
        }

        private readonly List<Entry> _rotation = new List<Entry>();
        private readonly int _blockSize;
        private int _next;

        /// <param name="pool">Candidate programs (any order; sorted here for stable results).</param>
        /// <param name="seedKey">Seed text, for example the channel id plus "@" plus the date.</param>
        /// <param name="blockSize">Episodes per marathon block, 1 = normal single episodes. Clamped to 1-6.</param>
        /// <param name="keepMultiPartTogether">Group linked multi-part episodes so they are never split.</param>
        public ProgramSequencer(IList<LiveTvContentItem> pool, string seedKey, int blockSize, bool keepMultiPartTogether = true)
        {
            _blockSize = Math.Max(1, Math.Min(MaxBlockSize, blockSize));
            IList<LiveTvContentItem> items = pool as IList<LiveTvContentItem>;
            bool copy = items == null;
            if (!copy && pool != null)
            {
                foreach (var i in pool)
                {
                    if (i == null)
                    {
                        copy = true;
                        break;
                    }
                }
            }
            if (copy)
            {
                var cleaned = new List<LiveTvContentItem>();
                if (pool != null)
                {
                    foreach (var i in pool)
                    {
                        if (i != null)
                        {
                            cleaned.Add(i);
                        }
                    }
                }
                items = cleaned;
            }
            var units = MultiPartGrouper.Group(items, keepMultiPartTogether);
            var rng = new Random(VirtualChannelScheduler.StableHash(seedKey ?? string.Empty) & 0x7fffffff);

            if (_blockSize <= 1)
            {
                Shuffle(units, rng);
                foreach (var u in units)
                {
                    _rotation.Add(new Entry { Solo = u });
                }
                return;
            }

            var seriesMap = new Dictionary<string, Series>(StringComparer.Ordinal);
            var entries = new List<Entry>();
            foreach (var u in units)
            {
                var key = u.SeriesKey;
                if (key == null)
                {
                    entries.Add(new Entry { Solo = u });
                    continue;
                }
                Series s;
                if (!seriesMap.TryGetValue(key, out s))
                {
                    s = new Series();
                    seriesMap[key] = s;
                    entries.Add(new Entry { Series = s });
                }
                s.Units.Add(u);
            }
            foreach (var s in seriesMap.Values)
            {
                s.Units.Sort(CompareEpisodeOrder);
            }
            Shuffle(entries, rng);
            foreach (var e in entries)
            {
                if (e.Series != null)
                {
                    e.Series.Pointer = rng.Next(e.Series.Units.Count);
                }
            }
            _rotation.AddRange(entries);
        }

        public bool IsEmpty => _rotation.Count == 0;

        public int BlockSize => _blockSize;

        /// <summary>The first item of the next block, without advancing the sequencer. Null when the pool is empty.</summary>
        public LiveTvContentItem PeekNextItem()
        {
            if (_rotation.Count == 0)
            {
                return null;
            }
            var entry = _rotation[_next % _rotation.Count];
            if (entry.Solo != null)
            {
                return entry.Solo.First;
            }
            var series = entry.Series;
            if (series == null || series.Units.Count == 0)
            {
                return null;
            }
            return series.Units[series.Pointer % series.Units.Count].First;
        }

        /// <summary>The next block of programs, in play order. Never empty unless the pool is empty.</summary>
        public List<SequencedProgram> NextBlock()
        {
            var block = new List<SequencedProgram>();
            if (_rotation.Count == 0)
            {
                return block;
            }
            var entry = _rotation[_next % _rotation.Count];
            _next++;

            var units = new List<ProgramUnit>();
            if (entry.Solo != null)
            {
                units.Add(entry.Solo);
            }
            else
            {
                var s = entry.Series;
                int n = Math.Min(_blockSize, s.Units.Count);
                for (int k = 0; k < n; k++)
                {
                    units.Add(s.Units[(s.Pointer + k) % s.Units.Count]);
                }
                s.Pointer = (s.Pointer + n) % s.Units.Count;
            }

            bool marathon = units.Count > 1;
            for (int ui = 0; ui < units.Count; ui++)
            {
                var u = units[ui];
                for (int pi = 0; pi < u.Items.Count; pi++)
                {
                    block.Add(new SequencedProgram
                    {
                        Item = u.Items[pi],
                        IsContinuation = pi > 0,
                        PartNumber = u.IsMultiPart ? pi + 1 : 0,
                        PartCount = u.IsMultiPart ? u.Items.Count : 0,
                        MarathonIndex = marathon ? ui + 1 : 0,
                        MarathonSize = marathon ? units.Count : 0
                    });
                }
            }
            return block;
        }

        private static int CompareEpisodeOrder(ProgramUnit a, ProgramUnit b)
        {
            var x = a.First;
            var y = b.First;
            int c = (x.SeasonNumber ?? int.MaxValue).CompareTo(y.SeasonNumber ?? int.MaxValue);
            if (c != 0)
            {
                return c;
            }
            c = (x.EpisodeNumber ?? int.MaxValue).CompareTo(y.EpisodeNumber ?? int.MaxValue);
            if (c != 0)
            {
                return c;
            }
            c = string.CompareOrdinal(x.ItemId ?? string.Empty, y.ItemId ?? string.Empty);
            return c != 0 ? c : string.CompareOrdinal(x.MediaPath ?? string.Empty, y.MediaPath ?? string.Empty);
        }

        private static void Shuffle<T>(List<T> list, Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                var t = list[i];
                list[i] = list[j];
                list[j] = t;
            }
        }
    }
}
