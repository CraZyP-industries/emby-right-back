using System;
using System.Collections.Generic;
using RightBack.Core.Models;

namespace RightBack.Core.Detection
{
    public sealed class UniformChapterFilterOptions
    {
        /// <summary>Auto-chapter interval in seconds. Emby uses 300. Jellyfin's dummy interval is configurable.</summary>
        public double IntervalSeconds { get; set; } = 300.0;

        /// <summary>Allowed jitter per gap, in seconds.</summary>
        public double ToleranceSeconds { get; set; } = 2.0;

        /// <summary>Minimum number of chapters before a list can be called uniform.</summary>
        public int MinimumChapters { get; set; } = 3;

        /// <summary>Only chapters with MarkerKind.Chapter take part in the check.</summary>
        public bool OnlyPlainChapters { get; set; } = true;
    }

    public sealed class UniformChapterFilterResult
    {
        public UniformChapterFilterResult(bool uniformAutoChapters, IReadOnlyList<ChapterEntry> usableChapters)
        {
            IsUniformAutoChapters = uniformAutoChapters;
            UsableChapters = usableChapters;
        }

        /// <summary>True when the item's chapters look like generated interval chapters.</summary>
        public bool IsUniformAutoChapters { get; }

        /// <summary>Chapters safe to use as break hints. Empty when the list is uniform auto chapters.</summary>
        public IReadOnlyList<ChapterEntry> UsableChapters { get; }
    }

    /// <summary>
    /// Detects uniform auto-generated interval chapters (Emby: every 5 minutes when a file has none;
    /// Jellyfin: dummy chapters at a configurable interval) and ignores them, while keeping real,
    /// non-uniform chapters.
    ///
    /// Rule: with at least MinimumChapters plain chapters, sorted by time, the list is treated as
    /// auto-generated when the first chapter is at (or within tolerance of) 0, every gap between
    /// neighbours equals the interval within tolerance, and the last gap is either equal to the
    /// interval or shorter (the tail of the file).
    /// </summary>
    public sealed class UniformChapterFilter
    {
        private readonly UniformChapterFilterOptions _options;

        public UniformChapterFilter()
            : this(new UniformChapterFilterOptions())
        {
        }

        public UniformChapterFilter(UniformChapterFilterOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (_options.IntervalSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "IntervalSeconds must be positive.");
            }
            if (_options.ToleranceSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "ToleranceSeconds cannot be negative.");
            }
        }

        public UniformChapterFilterResult Analyze(IReadOnlyList<ChapterEntry> chapters)
        {
            if (chapters == null || chapters.Count == 0)
            {
                return new UniformChapterFilterResult(false, new List<ChapterEntry>());
            }

            var copy = new List<ChapterEntry>(chapters);
            if (IsUniform(copy))
            {
                return new UniformChapterFilterResult(true, new List<ChapterEntry>());
            }
            return new UniformChapterFilterResult(false, copy);
        }

        /// <summary>Returns the chapters to use as break hints (empty when they are uniform auto chapters).</summary>
        public IReadOnlyList<ChapterEntry> Filter(IReadOnlyList<ChapterEntry> chapters)
        {
            return Analyze(chapters).UsableChapters;
        }

        public bool IsUniform(IReadOnlyList<ChapterEntry> chapters)
        {
            if (chapters == null)
            {
                return false;
            }

            var times = new List<double>();
            foreach (var c in chapters)
            {
                if (c == null)
                {
                    continue;
                }
                if (_options.OnlyPlainChapters && c.MarkerKind != ChapterMarkerKind.Chapter)
                {
                    continue;
                }
                times.Add(c.StartSeconds);
            }

            if (times.Count < Math.Max(2, _options.MinimumChapters))
            {
                return false;
            }

            times.Sort();

            double interval = _options.IntervalSeconds;
            double tol = _options.ToleranceSeconds;

            if (Math.Abs(times[0]) > tol)
            {
                return false;
            }

            int gaps = times.Count - 1;
            for (int i = 0; i < gaps; i++)
            {
                double gap = times[i + 1] - times[i];
                bool isLast = i == gaps - 1;
                if (Math.Abs(gap - interval) <= tol)
                {
                    continue;
                }
                // A shorter final gap is just the end of the file.
                if (isLast && gap > tol && gap < interval - tol)
                {
                    continue;
                }
                return false;
            }
            return true;
        }
    }
}
