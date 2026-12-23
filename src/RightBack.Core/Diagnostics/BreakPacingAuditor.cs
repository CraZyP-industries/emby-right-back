using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RightBack.Core.Bridge;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Diagnostics
{
    /// <summary>v1.8.0: Configurable thresholds for the break-pacing and dead-air audit.</summary>
    public sealed class BreakAuditOptions
    {
        public int MinCommercialPoolCount { get; set; } = 5;
        public int MinBumperPoolCount { get; set; } = 1;
        public double MaxUnbrokenMinutes { get; set; } = 35.0;
        public double MaxScheduleGapMinutes { get; set; } = 5.0;

        public static BreakAuditOptions Default => new BreakAuditOptions();
    }

    /// <summary>Per-channel metrics fed into <see cref="BreakPacingAuditor"/>.</summary>
    public sealed class BreakAuditChannelInput
    {
        public string ChannelId { get; set; } = string.Empty;
        public string ChannelNumber { get; set; } = string.Empty;
        public string ChannelName { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public int ProgramCount { get; set; }
        public int ScannedProgramCount { get; set; }
        public int UnscannedProgramCount { get; set; }
        public int LongUnbrokenCount { get; set; }
        public double LongestUnbrokenMinutes { get; set; }
        public bool HasFallbackBreaks { get; set; }
        public int CommercialPoolCount { get; set; }
        public int BumperPoolCount { get; set; }
        public int IdentPoolCount { get; set; }
        public int SignOffPoolCount { get; set; }
        public bool HasSignOffWindow { get; set; }
        public double MaxScheduleGapMinutes { get; set; }
        public string ActiveHolidayName { get; set; }

        /// <summary>Filler pools of the channel that hold no usable clip, so the normal filler plays.</summary>
        public List<string> EmptyFillerPools { get; set; }
    }

    /// <summary>One break-pacing or dead-air finding.</summary>
    public sealed class BreakAuditFinding
    {
        public const string CategoryEmptyPrograms = "empty-programs";
        public const string CategoryThinFiller = "thin-filler";
        public const string CategoryLongUnbroken = "long-unbroken";
        public const string CategoryDeadAirGap = "dead-air-gap";
        public const string CategoryEmptyFillerPool = "empty-filler-pool";
        public const string CategoryMissingSignOffFiller = "missing-signoff-filler";

        public string ChannelId { get; set; } = string.Empty;
        public string ChannelNumber { get; set; } = string.Empty;
        public string ChannelName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Severity { get; set; } = SelfTestStatus.Warn;
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>Per-channel summary in a <see cref="BreakAuditReport"/>.</summary>
    public sealed class BreakAuditChannelSummary
    {
        public string ChannelId { get; set; } = string.Empty;
        public string ChannelNumber { get; set; } = string.Empty;
        public string ChannelName { get; set; } = string.Empty;
        public int ProgramCount { get; set; }
        public int ScannedProgramCount { get; set; }
        public int UnscannedProgramCount { get; set; }
        public int CommercialPoolCount { get; set; }
        public int BumperPoolCount { get; set; }
        public int IdentPoolCount { get; set; }
        public int SignOffPoolCount { get; set; }
        public double LongestUnbrokenMinutes { get; set; }
        public double MaxScheduleGapMinutes { get; set; }
        public string Status { get; set; } = SelfTestStatus.Pass;
        public List<BreakAuditFinding> Findings { get; set; } = new List<BreakAuditFinding>();
    }

    /// <summary>v1.8.0: Complete break-pacing and dead-air audit report across all enabled virtual channels.</summary>
    public sealed class BreakAuditReport
    {
        public DateTime EvaluatedAtUtc { get; set; }
        public int ChannelsAudited { get; set; }
        public int HealthyChannels { get; set; }
        public int ChannelsWithWarnings { get; set; }
        public int TotalFindings { get; set; }
        public int ThinFillerCount { get; set; }
        public int LongUnbrokenCount { get; set; }
        public int DeadAirGapCount { get; set; }
        public int EmptyProgramCount { get; set; }
        public string OverallStatus { get; set; } = SelfTestStatus.Pass;
        public List<BreakAuditChannelSummary> Channels { get; set; } = new List<BreakAuditChannelSummary>();
        public List<BreakAuditFinding> Findings { get; set; } = new List<BreakAuditFinding>();

        /// <summary>
        /// Converts the audit into a non-fatal <see cref="SelfTestOutcome"/>: always "pass" or "warn", never "fail",
        /// so a healthy server with an optional filler or scanning gap never fails SelfTest.
        /// </summary>
        public SelfTestOutcome ToSelfTestOutcome()
        {
            var details = new Dictionary<string, object>
            {
                ["ChannelsAudited"] = ChannelsAudited,
                ["HealthyChannels"] = HealthyChannels,
                ["ChannelsWithWarnings"] = ChannelsWithWarnings,
                ["TotalFindings"] = TotalFindings,
                ["ThinFillerCount"] = ThinFillerCount,
                ["LongUnbrokenCount"] = LongUnbrokenCount,
                ["DeadAirGapCount"] = DeadAirGapCount,
                ["EmptyProgramCount"] = EmptyProgramCount
            };
            if (TotalFindings == 0)
            {
                return SelfTestOutcome.Pass(
                    ChannelsAudited == 0
                        ? "No enabled virtual channels to audit."
                        : "All " + ChannelsAudited + " enabled channels have healthy filler pools, break coverage, and schedule continuity.",
                    details);
            }
            var parts = new List<string>();
            if (EmptyProgramCount > 0) parts.Add(EmptyProgramCount + " empty");
            if (ThinFillerCount > 0) parts.Add(ThinFillerCount + " thin-filler");
            if (LongUnbrokenCount > 0) parts.Add(LongUnbrokenCount + " long-unbroken");
            if (DeadAirGapCount > 0) parts.Add(DeadAirGapCount + " dead-air");
            return SelfTestOutcome.Warn(
                ChannelsWithWarnings + " of " + ChannelsAudited + " channels have break-pacing or filler warnings (" + string.Join(", ", parts) + ").",
                details);
        }

        public string ToJson()
        {
            var root = new Fs42Json.Obj();
            root.Add("evaluatedAtUtc", (EvaluatedAtUtc.Kind == DateTimeKind.Utc ? EvaluatedAtUtc : EvaluatedAtUtc.ToUniversalTime())
                .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            root.Add("overallStatus", OverallStatus);
            root.Add("channelsAudited", ChannelsAudited);
            root.Add("healthyChannels", HealthyChannels);
            root.Add("channelsWithWarnings", ChannelsWithWarnings);
            root.Add("totalFindings", TotalFindings);
            root.Add("thinFillerCount", ThinFillerCount);
            root.Add("longUnbrokenCount", LongUnbrokenCount);
            root.Add("deadAirGapCount", DeadAirGapCount);
            root.Add("emptyProgramCount", EmptyProgramCount);

            var chList = new List<object>();
            foreach (var c in Channels)
            {
                var o = new Fs42Json.Obj();
                o.Add("channelId", c.ChannelId);
                o.Add("channelNumber", c.ChannelNumber);
                o.Add("channelName", c.ChannelName);
                o.Add("status", c.Status);
                o.Add("programCount", c.ProgramCount);
                o.Add("scannedProgramCount", c.ScannedProgramCount);
                o.Add("unscannedProgramCount", c.UnscannedProgramCount);
                o.Add("commercialPoolCount", c.CommercialPoolCount);
                o.Add("bumperPoolCount", c.BumperPoolCount);
                o.Add("identPoolCount", c.IdentPoolCount);
                o.Add("signOffPoolCount", c.SignOffPoolCount);
                o.Add("longestUnbrokenMinutes", Math.Round(c.LongestUnbrokenMinutes, 1));
                o.Add("maxScheduleGapMinutes", Math.Round(c.MaxScheduleGapMinutes, 1));
                o.Add("findingCount", c.Findings.Count);
                chList.Add(o);
            }
            root.Add("channels", chList);

            var fList = new List<object>();
            foreach (var f in Findings)
            {
                var o = new Fs42Json.Obj();
                o.Add("channelId", f.ChannelId);
                o.Add("channelNumber", f.ChannelNumber);
                o.Add("channelName", f.ChannelName);
                o.Add("category", f.Category);
                o.Add("severity", f.Severity);
                o.Add("message", f.Message);
                fList.Add(o);
            }
            root.Add("findings", fList);
            return Fs42Json.Write(root);
        }
    }

    /// <summary>
    /// v1.8.0: Pure-Core break-pacing and dead-air analyzer.
    /// Flags channels with empty program pools, thin/empty filler pools, long unbroken runs, or schedule gaps.
    /// </summary>
    public static class BreakPacingAuditor
    {
        public static BreakAuditReport Audit(
            IEnumerable<BreakAuditChannelInput> channels,
            BreakAuditOptions options = null,
            DateTime? utcNow = null)
        {
            options = options ?? BreakAuditOptions.Default;
            var report = new BreakAuditReport
            {
                EvaluatedAtUtc = utcNow ?? DateTime.UtcNow
            };

            if (channels == null)
            {
                return report;
            }

            foreach (var ch in channels)
            {
                if (ch == null || !ch.Enabled)
                {
                    continue;
                }

                report.ChannelsAudited++;
                var summary = new BreakAuditChannelSummary
                {
                    ChannelId = ch.ChannelId ?? string.Empty,
                    ChannelNumber = ch.ChannelNumber ?? string.Empty,
                    ChannelName = ch.ChannelName ?? string.Empty,
                    ProgramCount = ch.ProgramCount,
                    ScannedProgramCount = ch.ScannedProgramCount,
                    UnscannedProgramCount = ch.UnscannedProgramCount,
                    CommercialPoolCount = ch.CommercialPoolCount,
                    BumperPoolCount = ch.BumperPoolCount,
                    IdentPoolCount = ch.IdentPoolCount,
                    SignOffPoolCount = ch.SignOffPoolCount,
                    LongestUnbrokenMinutes = ch.LongestUnbrokenMinutes,
                    MaxScheduleGapMinutes = ch.MaxScheduleGapMinutes
                };

                void AddFinding(string category, string message)
                {
                    var f = new BreakAuditFinding
                    {
                        ChannelId = summary.ChannelId,
                        ChannelNumber = summary.ChannelNumber,
                        ChannelName = summary.ChannelName,
                        Category = category,
                        Severity = SelfTestStatus.Warn,
                        Message = message
                    };
                    summary.Findings.Add(f);
                    report.Findings.Add(f);
                    report.TotalFindings++;
                }

                // 1. Empty program pool (guaranteed dead air)
                if (ch.ProgramCount <= 0)
                {
                    report.EmptyProgramCount++;
                    AddFinding(
                        BreakAuditFinding.CategoryEmptyPrograms,
                        "Channel #" + summary.ChannelNumber + " (" + summary.ChannelName + ") has 0 eligible programs (potential dead air).");
                }

                // 2. Thin or empty filler pools
                if (ch.CommercialPoolCount < options.MinCommercialPoolCount)
                {
                    report.ThinFillerCount++;
                    string poolNote = ch.CommercialPoolCount == 0
                        ? "has 0 matching commercials"
                        : "has only " + ch.CommercialPoolCount + " matching commercial(s) (recommended >= " + options.MinCommercialPoolCount + ")";
                    if (!string.IsNullOrWhiteSpace(ch.ActiveHolidayName))
                    {
                        poolNote += " for active holiday '" + ch.ActiveHolidayName + "'";
                    }
                    AddFinding(
                        BreakAuditFinding.CategoryThinFiller,
                        "Channel #" + summary.ChannelNumber + " (" + summary.ChannelName + ") " + poolNote + ".");
                }
                if (ch.BumperPoolCount < options.MinBumperPoolCount)
                {
                    report.ThinFillerCount++;
                    AddFinding(
                        BreakAuditFinding.CategoryThinFiller,
                        "Channel #" + summary.ChannelNumber + " (" + summary.ChannelName + ") has " + ch.BumperPoolCount + " matching bumper(s) (recommended >= " + options.MinBumperPoolCount + ").");
                }
                if (ch.HasSignOffWindow && ch.SignOffPoolCount <= 0)
                {
                    report.ThinFillerCount++;
                    AddFinding(
                        BreakAuditFinding.CategoryMissingSignOffFiller,
                        "Channel #" + summary.ChannelNumber + " (" + summary.ChannelName + ") has a sign-off window configured but 0 sign-off/off-air clips.");
                }

                if (ch.EmptyFillerPools != null && ch.EmptyFillerPools.Count > 0)
                {
                    AddFinding(
                        BreakAuditFinding.CategoryEmptyFillerPool,
                        "Channel #" + summary.ChannelNumber + " (" + summary.ChannelName + ") has no usable clips in its filler pool for "
                        + string.Join(", ", ch.EmptyFillerPools) + ", so it plays the normal filler. Check the tag and collection names.");
                }

                // 3. Long unbroken runs (programs missing break marks without fallback breaks)
                if (!ch.HasFallbackBreaks && (ch.LongUnbrokenCount > 0 || ch.LongestUnbrokenMinutes > options.MaxUnbrokenMinutes))
                {
                    report.LongUnbrokenCount++;
                    AddFinding(
                        BreakAuditFinding.CategoryLongUnbroken,
                        "Channel #" + summary.ChannelNumber + " (" + summary.ChannelName + ") has "
                        + Math.Max(1, ch.LongUnbrokenCount) + " program(s) without break marks exceeding "
                        + options.MaxUnbrokenMinutes.ToString("0.#", CultureInfo.InvariantCulture)
                        + " min (longest " + ch.LongestUnbrokenMinutes.ToString("0.#", CultureInfo.InvariantCulture)
                        + " min) and no fallback break interval.");
                }

                // 4. Dead-air schedule gaps
                if (ch.MaxScheduleGapMinutes > options.MaxScheduleGapMinutes)
                {
                    report.DeadAirGapCount++;
                    AddFinding(
                        BreakAuditFinding.CategoryDeadAirGap,
                        "Channel #" + summary.ChannelNumber + " (" + summary.ChannelName + ") has a potential schedule gap of "
                        + ch.MaxScheduleGapMinutes.ToString("0.#", CultureInfo.InvariantCulture) + " min.");
                }

                if (summary.Findings.Count == 0)
                {
                    summary.Status = SelfTestStatus.Pass;
                    report.HealthyChannels++;
                }
                else
                {
                    summary.Status = SelfTestStatus.Warn;
                    report.ChannelsWithWarnings++;
                }

                report.Channels.Add(summary);
            }

            report.OverallStatus = report.TotalFindings == 0 ? SelfTestStatus.Pass : SelfTestStatus.Warn;
            return report;
        }

        /// <summary>
        /// Computes the longest unbroken run (in minutes) across a channel's programs, counting how many programs
        /// exceed <paramref name="maxUnbrokenMinutes"/> without any break marks.
        /// </summary>
        public static void AnalyzeProgramBreaks(
            IEnumerable<LiveTvContentItem> items,
            double maxUnbrokenMinutes,
            out int scannedCount,
            out int unscannedCount,
            out int longUnbrokenCount,
            out double longestUnbrokenMinutes)
        {
            scannedCount = 0;
            unscannedCount = 0;
            longUnbrokenCount = 0;
            longestUnbrokenMinutes = 0;

            if (items == null) return;
            foreach (var item in items)
            {
                if (item == null || item.DurationSeconds <= 0) continue;
                var marks = item.BreakSeconds;
                if (marks != null && marks.Count > 0)
                {
                    scannedCount++;
                    // Compute longest gap between consecutive breaks (0 -> b0 -> b1 -> ... -> duration)
                    double prev = 0;
                    double maxSeg = 0;
                    foreach (var m in marks.OrderBy(x => x))
                    {
                        if (m > prev && m < item.DurationSeconds)
                        {
                            double seg = (m - prev) / 60.0;
                            if (seg > maxSeg) maxSeg = seg;
                            prev = m;
                        }
                    }
                    double tail = (item.DurationSeconds - prev) / 60.0;
                    if (tail > maxSeg) maxSeg = tail;
                    if (maxSeg > longestUnbrokenMinutes) longestUnbrokenMinutes = maxSeg;
                }
                else
                {
                    unscannedCount++;
                    double mins = item.DurationSeconds / 60.0;
                    if (mins > longestUnbrokenMinutes) longestUnbrokenMinutes = mins;
                    if (mins > maxUnbrokenMinutes) longUnbrokenCount++;
                }
            }
        }
    }
}
