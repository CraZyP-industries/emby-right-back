using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RightBack.Core.Abstractions;
using RightBack.Core.Detection;
using RightBack.Core.Models;
using RightBack.Core.Snapshots;

namespace RightBack.Core.Chapters
{
    public sealed class ChapterWriteOptions
    {
        /// <summary>Prefix of plugin-created break chapter names, e.g. "WBRB Break" gives "WBRB Break 1".</summary>
        public string BreakLabelPrefix { get; set; } = BreakMark.DefaultLabel;

        /// <summary>When true, uniform auto-generated interval chapters are removed on write.</summary>
        public bool StripUniformAutoChapters { get; set; } = true;

        public UniformChapterFilterOptions UniformFilter { get; set; } = new UniformChapterFilterOptions();
    }

    public enum ChapterWriteOutcome
    {
        Applied = 0,
        Undone = 1,
        Repaired = 2,
        NoSnapshot = 3,
        NothingToRepair = 4,
        AlreadyUpToDate = 5,

        /// <summary>Undo/Repair skipped: the item's path or duration no longer matches the snapshot.</summary>
        IdentityMismatch = 6
    }

    public sealed class ChapterWriteResult
    {
        public ChapterWriteOutcome Outcome { get; set; }

        public List<ChapterEntry> Chapters { get; set; } = new List<ChapterEntry>();

        public bool SnapshotCreated { get; set; }
    }

    /// <summary>
    /// Plans a merged chapter list: keeps non-chapter markers (intro/credits) and real chapters,
    /// drops uniform auto chapters and earlier plugin break chapters, then adds the new labeled breaks.
    /// </summary>
    public sealed class ChapterMergePlanner
    {
        private readonly ChapterWriteOptions _options;
        private readonly UniformChapterFilter _uniformFilter;

        public ChapterMergePlanner()
            : this(new ChapterWriteOptions())
        {
        }

        public ChapterMergePlanner(ChapterWriteOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (string.IsNullOrWhiteSpace(_options.BreakLabelPrefix))
            {
                throw new ArgumentException("BreakLabelPrefix is required.", nameof(options));
            }
            _uniformFilter = new UniformChapterFilter(_options.UniformFilter ?? new UniformChapterFilterOptions());
        }

        public string BreakLabelPrefix => _options.BreakLabelPrefix;

        public bool IsPluginBreak(ChapterEntry chapter)
        {
            return chapter != null
                && chapter.MarkerKind == ChapterMarkerKind.Chapter
                && chapter.Name != null
                && chapter.Name.StartsWith(_options.BreakLabelPrefix, StringComparison.OrdinalIgnoreCase);
        }

        public bool HasPluginBreaks(IReadOnlyList<ChapterEntry> chapters)
        {
            if (chapters == null)
            {
                return false;
            }
            foreach (var c in chapters)
            {
                if (IsPluginBreak(c))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>True when the list has plain chapters that are not uniform auto chapters and not plugin breaks.</summary>
        public bool HasRealChapters(IReadOnlyList<ChapterEntry> chapters)
        {
            if (chapters == null)
            {
                return false;
            }
            var plain = new List<ChapterEntry>();
            foreach (var c in chapters)
            {
                if (c != null && c.MarkerKind == ChapterMarkerKind.Chapter && !IsPluginBreak(c))
                {
                    plain.Add(c);
                }
            }
            if (plain.Count == 0 || _uniformFilter.IsUniform(plain))
            {
                return false;
            }
            if (plain.Count == 1 && Math.Abs(plain[0].StartSeconds) <= 1.0)
            {
                // A lone "Chapter 1" at 00:00 is a placeholder, not custom chapters.
                return false;
            }
            return true;
        }

        public List<ChapterEntry> Merge(IReadOnlyList<ChapterEntry> current, IReadOnlyList<AppliedBreakMark> breaks)
        {
            var result = new List<ChapterEntry>();
            var source = current ?? new List<ChapterEntry>();

            var plainNonPlugin = new List<ChapterEntry>();
            foreach (var c in source)
            {
                if (c != null && c.MarkerKind == ChapterMarkerKind.Chapter && !IsPluginBreak(c))
                {
                    plainNonPlugin.Add(c);
                }
            }
            bool uniform = _options.StripUniformAutoChapters && _uniformFilter.IsUniform(plainNonPlugin);

            foreach (var c in source)
            {
                if (c == null || IsPluginBreak(c))
                {
                    continue;
                }
                if (uniform && c.MarkerKind == ChapterMarkerKind.Chapter)
                {
                    continue;
                }
                result.Add(c.Clone());
            }

            var ordered = new List<AppliedBreakMark>();
            if (breaks != null)
            {
                foreach (var b in breaks)
                {
                    if (b != null)
                    {
                        ordered.Add(b);
                    }
                }
            }
            ordered.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            for (int i = 0; i < ordered.Count; i++)
            {
                result.Add(new ChapterEntry(ordered[i].StartPositionTicks, _options.BreakLabelPrefix + " " + (i + 1)));
            }

            result.Sort(CompareChapters);
            return result;
        }

        private static int CompareChapters(ChapterEntry a, ChapterEntry b)
        {
            int cmp = a.StartPositionTicks.CompareTo(b.StartPositionTicks);
            if (cmp != 0)
            {
                return cmp;
            }
            return ((int)a.MarkerKind).CompareTo((int)b.MarkerKind);
        }
    }

    /// <summary>
    /// Snapshot-first chapter writes, undo, and repair. Only writes to the host chapter store
    /// (Emby's database); media files are never modified.
    /// </summary>
    public sealed class ChapterWriteCoordinator
    {
        private readonly IChapterStore _chapters;
        private readonly IChapterSnapshotStore _snapshots;
        private readonly ChapterMergePlanner _planner;

        public ChapterWriteCoordinator(IChapterStore chapters, IChapterSnapshotStore snapshots, ChapterMergePlanner planner = null)
        {
            _chapters = chapters ?? throw new ArgumentNullException(nameof(chapters));
            _snapshots = snapshots ?? throw new ArgumentNullException(nameof(snapshots));
            _planner = planner ?? new ChapterMergePlanner();
        }

        public ChapterMergePlanner Planner => _planner;

        /// <summary>Optional lookup of the live item's media path and duration (snapshot identity check).</summary>
        public Func<string, ChapterItemIdentity> IdentityProvider { get; set; }

        /// <summary>Optional warning sink, e.g. the plugin debug log.</summary>
        public Action<string, string, string> Warn { get; set; }

        /// <summary>
        /// When true, Undo and Repair proceed even if the live item's path or duration no longer
        /// matches what the snapshot recorded.
        /// </summary>
        public bool ForceIdentityMismatch { get; set; }

        private ChapterItemIdentity LiveIdentity(string itemId)
        {
            if (IdentityProvider == null)
            {
                return null;
            }
            try
            {
                return IdentityProvider(itemId);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Returns true when the action must stop because the snapshot belongs to different media.</summary>
        private bool IdentityBlocks(string itemId, ChapterSnapshot snapshot, string action)
        {
            var mismatch = ChapterItemIdentity.DescribeMismatch(snapshot, LiveIdentity(itemId));
            if (mismatch == null)
            {
                return false;
            }
            if (ForceIdentityMismatch)
            {
                Warn?.Invoke(action, "Item identity differs from snapshot (" + mismatch + "), continuing because force was requested", itemId);
                return false;
            }
            Warn?.Invoke(action, "Skipped " + action + ": item identity differs from snapshot (" + mismatch + "). The item ID may now belong to a different file. Pass force=true to override.", itemId);
            return true;
        }

        public Task<ChapterWriteResult> ApplyAsync(string itemId, IReadOnlyList<BreakMark> marks, CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.FromResult(Apply(itemId, marks, cancellationToken));
        }

        public Task<ChapterWriteResult> UndoAsync(string itemId, CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.FromResult(Undo(itemId, cancellationToken));
        }

        public Task<ChapterWriteResult> RepairAsync(string itemId, CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.FromResult(Repair(itemId, cancellationToken));
        }

        public ChapterWriteResult Apply(string itemId, IReadOnlyList<BreakMark> marks, CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = _chapters.GetChapters(itemId) ?? new List<ChapterEntry>();

            // Snapshot BEFORE the first write. Later calls never replace the original,
            // except an explicit re-apply after Undo: then the current (restored) chapters become the new original.
            bool created;
            var previous = _snapshots.Load(itemId);
            var fileStore = _snapshots as FileChapterSnapshotStore;
            if (previous != null && previous.Undone && fileStore != null)
            {
                fileStore.ReplaceOriginal(itemId, current);
                created = true;
            }
            else
            {
                created = _snapshots.SaveOriginalIfMissing(itemId, current);
            }

            var applied = ToApplied(marks);
            var merged = _planner.Merge(current, applied);

            cancellationToken.ThrowIfCancellationRequested();
            _chapters.SaveChapters(itemId, merged);
            _snapshots.SaveAppliedMarks(itemId, applied, undone: false);
            var identity = LiveIdentity(itemId);
            if (identity != null)
            {
                _snapshots.SaveItemIdentity(itemId, identity.MediaPath, identity.DurationSeconds);
            }

            return new ChapterWriteResult { Outcome = ChapterWriteOutcome.Applied, Chapters = merged, SnapshotCreated = created };
        }

        public ChapterWriteResult Undo(string itemId, CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = _snapshots.Load(itemId);
            if (snapshot == null)
            {
                return new ChapterWriteResult { Outcome = ChapterWriteOutcome.NoSnapshot };
            }

            if (IdentityBlocks(itemId, snapshot, "undo"))
            {
                return new ChapterWriteResult { Outcome = ChapterWriteOutcome.IdentityMismatch };
            }

            var original = new List<ChapterEntry>();
            foreach (var c in snapshot.OriginalChapters)
            {
                original.Add(c.Clone());
            }
            _chapters.SaveChapters(itemId, original);
            _snapshots.SaveAppliedMarks(itemId, snapshot.AppliedBreakMarks, undone: true);
            return new ChapterWriteResult { Outcome = ChapterWriteOutcome.Undone, Chapters = original };
        }

        public ChapterWriteResult Repair(string itemId, CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = _snapshots.Load(itemId);
            if (snapshot == null)
            {
                return new ChapterWriteResult { Outcome = ChapterWriteOutcome.NoSnapshot };
            }
            if (snapshot.Undone || snapshot.AppliedBreakMarks.Count == 0)
            {
                return new ChapterWriteResult { Outcome = ChapterWriteOutcome.NothingToRepair };
            }

            if (IdentityBlocks(itemId, snapshot, "repair"))
            {
                return new ChapterWriteResult { Outcome = ChapterWriteOutcome.IdentityMismatch };
            }

            var current = _chapters.GetChapters(itemId) ?? new List<ChapterEntry>();
            var merged = _planner.Merge(current, snapshot.AppliedBreakMarks);

            if (SameList(current, merged))
            {
                return new ChapterWriteResult { Outcome = ChapterWriteOutcome.AlreadyUpToDate, Chapters = merged };
            }

            _chapters.SaveChapters(itemId, merged);
            return new ChapterWriteResult { Outcome = ChapterWriteOutcome.Repaired, Chapters = merged };
        }

        /// <summary>A break can share its time with a disc chapter, so time alone does not give a stable order.</summary>
        private static int ByTimeKindName(ChapterEntry x, ChapterEntry y)
        {
            int cmp = x.StartPositionTicks.CompareTo(y.StartPositionTicks);
            if (cmp == 0)
            {
                cmp = ((int)x.MarkerKind).CompareTo((int)y.MarkerKind);
            }
            return cmp != 0 ? cmp : string.CompareOrdinal(x.Name, y.Name);
        }

        private static bool SameList(IReadOnlyList<ChapterEntry> a, IReadOnlyList<ChapterEntry> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }
            // Compare as sets ordered by time; the store returns chapters sorted by time.
            var la = new List<ChapterEntry>(a);
            var lb = new List<ChapterEntry>(b);
            la.Sort(ByTimeKindName);
            lb.Sort(ByTimeKindName);
            for (int i = 0; i < la.Count; i++)
            {
                if (!la[i].SameMeaningAs(lb[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private List<AppliedBreakMark> ToApplied(IReadOnlyList<BreakMark> marks)
        {
            var list = new List<AppliedBreakMark>();
            if (marks == null)
            {
                return list;
            }
            foreach (var m in marks)
            {
                if (m != null)
                {
                    list.Add(new AppliedBreakMark
                    {
                        StartPositionTicks = m.StartPositionTicks,
                        Label = m.Label,
                        Confidence = m.Confidence,
                        Source = m.Source
                    });
                }
            }
            list.Sort((a, b) => a.StartPositionTicks.CompareTo(b.StartPositionTicks));
            return list;
        }
    }
}
