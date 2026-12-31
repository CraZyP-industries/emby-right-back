using System;
using System.Collections.Generic;
using System.Globalization;
using RightBack.Core.Abstractions;
using RightBack.Core.Filler;
using RightBack.Core.Models;

namespace RightBack.Core.LiveTv
{
    /// <summary>Builds filler clips for one commercial break. Must be deterministic for the same inputs.</summary>
    public delegate IList<FillerClip> FillerBreakProvider(VirtualChannelDefinition channel, int breakIndex, double targetSeconds);

    /// <summary>
    /// v1.3: picks one short clip played between programs: an Ident (station id) or, in the sign-off window, a SignOff.
    /// Returns null when the Filler library has nothing suitable (the scheduler then plays on). Must be deterministic for the same key.
    /// </summary>
    public delegate FillerClip FillerSlotProvider(VirtualChannelDefinition channel, int slotKey, FillerKind kind);

    /// <summary>
    /// Deterministic virtual channel schedule. Each UTC day has its own program order, a shuffle of the
    /// candidate items seeded by (channel id, date), starting at 00:00 UTC. A program that runs past
    /// midnight finishes, then the next day's order begins. The same inputs always give the same schedule.
    ///
    /// v1.3 dayparts: when a channel has dayparts, the rule that matches the LOCAL start time of each program picks
    /// that program's content pool (each block has its own shuffled order for the day). Live playback and the XMLTV
    /// guide both go through <see cref="BuildSchedule"/>, so they always agree. Channels without dayparts schedule
    /// exactly as in v1.2. <see cref="BuildGuide"/> uses that same continuous timeline across UTC midnight.
    /// </summary>
    public sealed class VirtualChannelScheduler
    {
        private readonly FillerBreakProvider _filler;
        private readonly FillerSlotProvider _slotFiller;
        private readonly TimeZoneInfo _zone;
        private readonly SchedulerOptions _options;
        private readonly SignOffStepProvider _signOffSteps;

        /// <summary>Shared UTC start of the continuous schedule timeline. Every window is simulated from this instant so midnight carry-over stays stable.</summary>
        internal static readonly DateTime ScheduleEpochUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>Optional filler index. When set, a show-specific promo that matches the program is played right before it.</summary>
        public IFillerIndex ShowPromoIndex { get; set; }

        /// <summary>Stable filler-library identity for the timeline checkpoint cache. Host schedulers set this from the current index.</summary>
        public string TimelineSalt { get; set; }

        /// <summary>Drops cached day-boundary checkpoints. Call when settings, break marks, or the library change.</summary>
        public static void InvalidateTimelineCache()
        {
            ScheduleTimelineStore.Clear();
            MultiPartGrouper.ClearGroupCache();
        }

        /// <param name="filler">Commercial break provider (null = no breaks).</param>
        /// <param name="slotFiller">Optional ident / sign-off provider (null = none are inserted).</param>
        /// <param name="zone">Time zone that dayparts and the sign-off window are read in. Null = the server's local zone.</param>
        /// <param name="options">v1.5 programming options (marathons, clock pacing, filler cooldown, break fallback, holidays). Null = the defaults.</param>
        /// <param name="signOffSteps">v1.6: optional picker for the clips of a multi-clip sign-off sequence (null = channels always use the v1.3 single sign-off clip).</param>
        public VirtualChannelScheduler(FillerBreakProvider filler = null, FillerSlotProvider slotFiller = null, TimeZoneInfo zone = null, SchedulerOptions options = null, SignOffStepProvider signOffSteps = null)
        {
            _signOffSteps = signOffSteps;
            _options = options ?? new SchedulerOptions();
            _filler = filler;
            _slotFiller = slotFiller;
            _zone = zone ?? TimeZoneInfo.Local;
        }

        public TimeZoneInfo Zone => _zone;

        public SchedulerOptions Options => _options;

        /// <summary>Converts a UTC time to the scheduler's local time (daypart / sign-off clock).</summary>
        public DateTimeOffset ToLocal(DateTime utc)
        {
            return TimeZoneInfo.ConvertTime(new DateTimeOffset(AsUtc(utc)), _zone);
        }

        /// <summary>The daypart that is on for this channel at a UTC instant, or null.</summary>
        public DaypartRule ResolveDaypart(VirtualChannelDefinition channel, DateTime utc)
        {
            return DaypartMatcher.Resolve(channel, ToLocal(utc));
        }

        /// <summary>Time zone by id ("America/New_York"); blank or unknown ids give the server's local zone.</summary>
        public static TimeZoneInfo ResolveZone(string id)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
                }
                catch (Exception)
                {
                }
            }
            return TimeZoneInfo.Local;
        }

        /// <summary>Creates a provider that uses BreakPlanner with channel/decade matching. Uses its own cooldown tracker so schedules stay repeatable.</summary>
        /// <param name="index">The Filler library.</param>
        /// <param name="cooldownMinutes">Commercial cooldown when the schedule has no tracker of its own.</param>
        /// <param name="pools">The channels' own filler pools. Null = built from the index alone.</param>
        public static FillerBreakProvider FromPlanner(IFillerIndex index, int cooldownMinutes = 60, ChannelFillerPools pools = null)
        {
            pools = pools ?? new ChannelFillerPools(index);
            return (channel, breakIndex, target) =>
            {
                if (index == null)
                {
                    return new List<FillerClip>();
                }
                if (ChannelProgrammingFit.IsPbs(channel))
                {
                    return PbsFillerPlanner.BuildBreak(index, channel, breakIndex, target);
                }
                var seed = StableHash((channel.Id ?? string.Empty) + "#" + breakIndex.ToString(CultureInfo.InvariantCulture));
                // v1.5: the scheduler hands over a per-schedule tracker (deterministic, spans every break of the build). Without one
                // each break gets its own, as in v1.4.
                var ctx = channel.BreakContext;
                IRecentClipTracker tracker = ctx != null && ctx.Cooldown != null ? ctx.Cooldown : new InMemoryRecentClipTracker(cooldownMinutes);
                Func<IFillerIndex, BreakPlan> build = from => new BreakPlanner(from, new Random(seed), 90, tracker) { BumperCooldown = ctx?.BumperCooldown }.Build(new BreakRequest
                {
                    Seconds = (int)Math.Round(target),
                    Channel = channel.StationAlias,
                    Decade = channel.DecadeValue,
                    IncludeBumps = channel.EnableBumpers,
                    PreferKeywords = ctx?.SeasonalKeywords,
                    EraWeight = ctx != null ? ctx.EraWeight : 1.0
                });
                var plan = build(pools.For(channel));
                if (ChannelFillerPoolSettings.IsPoolSet(channel.FillerPools?.Commercials) && !plan.Clips.Exists(c => c.Type == FillerClipType.Commercial))
                {
                    plan = build(pools.WithNormalCommercials(channel));
                }
                return plan.Clips;
            };
        }

        /// <summary>Creates the ident / sign-off provider: station + decade first, then station, then generic decade, then generic, else nothing.</summary>
        public static FillerSlotProvider FromSlotPlanner(IFillerIndex index, ChannelFillerPools pools = null)
        {
            pools = pools ?? new ChannelFillerPools(index);
            return (channel, key, kind) =>
            {
                if (index == null || channel == null)
                {
                    return null;
                }
                var random = new Random(key & 0x7fffffff);
                var ctx = channel.BreakContext;
                if (ChannelProgrammingFit.IsPbs(channel) && kind != FillerKind.SignOff)
                {
                    return PbsFillerPlanner.PickSlot(index, channel, key, kind);
                }
                var pick = SeasonalFillerPicker.Pick(pools.For(channel), ctx?.SeasonalKeywords, ctx?.BumperCooldown, idx => kind == FillerKind.SignOff
                    ? BumperSelector.SelectSignOff(idx, channel.StationAlias, channel.DecadeValue, null, random)
                    : BumperSelector.SelectIdent(idx, channel.StationAlias, channel.DecadeValue, null, random));
                if (pick.Clip != null && ctx?.BumperCooldown != null)
                {
                    ctx.BumperCooldown.MarkServed(new[] { pick.Clip.ItemId });
                }
                return pick.Clip;
            };
        }

        public List<BroadcastProgram> BuildSchedule(VirtualChannelDefinition channel, IList<LiveTvContentItem> items, DateTime fromUtc, DateTime toUtc)
        {
            var candidates = ChannelProgrammingFit.FilterItems(channel, CleanCandidates(items));
            if (channel != null && channel.HasDayparts && channel.HasSourceScope)
            {
                // v1.6: the host loads everything for a channel with dayparts; the collection / playlist source narrows it here.
                candidates = ChannelContentFilter.ApplySourceScope(candidates, channel);
            }
            if (channel == null || candidates.Count == 0 || toUtc <= fromUtc)
            {
                return new List<BroadcastProgram>();
            }
            fromUtc = AsUtc(fromUtc);
            toUtc = AsUtc(toUtc);

            bool dayparts = channel.HasDayparts;
            // The channel's normal pool. Without dayparts the items are used exactly as given (v1.2 behavior).
            var basePool = candidates;
            if (dayparts)
            {
                basePool = ChannelContentFilter.Apply(candidates.FindAll(i => DaypartMatcher.TypeMatches(i, channel.ContentType)), channel).Items;
            }
            var rulePools = new Dictionary<int, List<LiveTvContentItem>>();
            var holidayPools = new Dictionary<string, List<LiveTvContentItem>>(StringComparer.Ordinal);

            // v1.5 per-build state. Everything below stays repeatable because checkpoints resume the same epoch chain.
            var globalHolidays = _options.ActiveGlobalHolidays;
            bool holidaysPossible = SeasonalOverrideMatcher.HasAnyRules(channel, globalHolidays);
            bool needsLocal = dayparts || holidaysPossible || channel.HasSignOffWindow;
            var cooldown = new ScheduleCooldownTracker(_options.ResolveCooldownCount(channel), _options.FillerCooldownMinutes);
            var bumperCooldown = cooldown.IsEnabled ? new ScheduleCooldownTracker(2, 0) : null;
            var pending = new Queue<SequencedProgram>();
            string pendingKey = null;
            var cutCache = new Dictionary<string, List<double>>(StringComparer.Ordinal);

            var breakContext = new FillerBreakContext
            {
                Cooldown = cooldown.IsEnabled ? cooldown : null,
                BumperCooldown = bumperCooldown,
                EraWeight = _options.FillerEraWeight
            };

            // Anchor every build to the same UTC epoch so a window that begins after midnight still sees the
            // previous day's overrun. Checkpoints skip the days already simulated for this channel and pool.
            var day = ScheduleEpochUtc;
            if (fromUtc < day)
            {
                day = fromUtc.Date;
            }
            var cursor = day;
            int breakCounter = 0;
            bool prevInSignOff = false;
            bool lastOriginalFiller = false;
            var signOffDoneUntil = DateTime.MinValue;
            bool signOffSequence = _signOffSteps != null && channel.HasSignOffSequence;
            string timelineKey = null;
            if (fromUtc >= ScheduleEpochUtc && !string.IsNullOrEmpty(TimelineSalt))
            {
                timelineKey = ScheduleTimelineStore.Key(channel, candidates, _options, _zone, _filler != null, _slotFiller != null, signOffSequence, ShowPromoIndex != null ? ShowPromoIndex.Count : 0, TimelineSalt);
                List<BroadcastProgram> cachedWindow;
                if (ScheduleTimelineStore.TryGetWindow(timelineKey, fromUtc, toUtc, out cachedWindow))
                {
                    return cachedWindow;
                }
                var resumeDay = fromUtc.Date.AddDays(-1);
                if (resumeDay < ScheduleEpochUtc)
                {
                    resumeDay = ScheduleEpochUtc;
                }
                ScheduleCheckpoint restored;
                if (ScheduleTimelineStore.TryRestore(timelineKey, resumeDay, out restored))
                {
                    ApplyCheckpoint(restored, ref day, ref cursor, ref breakCounter, ref prevInSignOff, ref lastOriginalFiller, ref signOffDoneUntil, ref pendingKey, pending, ref cooldown, ref bumperCooldown, breakContext);
                }
                else
                {
                    // Cold walk from ScheduleEpochUtc: coalesce concurrent cold builds for the same channel
                    // so a live-plan tune arriving mid-guide-build reuses the finished checkpoints instead of
                    // running a duplicate multi-month simulation.
                    var buildGate = ScheduleTimelineStore.GetBuildLock(timelineKey);
                    lock (buildGate)
                    {
                        if (ScheduleTimelineStore.TryGetWindow(timelineKey, fromUtc, toUtc, out cachedWindow))
                        {
                            return cachedWindow;
                        }
                        if (ScheduleTimelineStore.TryRestore(timelineKey, resumeDay, out restored))
                        {
                            ApplyCheckpoint(restored, ref day, ref cursor, ref breakCounter, ref prevInSignOff, ref lastOriginalFiller, ref signOffDoneUntil, ref pendingKey, pending, ref cooldown, ref bumperCooldown, breakContext);
                        }
                        else
                        {
                            return BuildScheduleRange(channel, candidates, basePool, rulePools, holidayPools, dayparts, globalHolidays, holidaysPossible, needsLocal, signOffSequence, fromUtc, toUtc, timelineKey, day, cursor, breakCounter, prevInSignOff, lastOriginalFiller, signOffDoneUntil, pendingKey, pending, cooldown, bumperCooldown, breakContext, cutCache);
                        }
                    }
                }
            }
            return BuildScheduleRange(channel, candidates, basePool, rulePools, holidayPools, dayparts, globalHolidays, holidaysPossible, needsLocal, signOffSequence, fromUtc, toUtc, timelineKey, day, cursor, breakCounter, prevInSignOff, lastOriginalFiller, signOffDoneUntil, pendingKey, pending, cooldown, bumperCooldown, breakContext, cutCache);
        }

        private static void ApplyCheckpoint(
            ScheduleCheckpoint restored,
            ref DateTime day,
            ref DateTime cursor,
            ref int breakCounter,
            ref bool prevInSignOff,
            ref bool lastOriginalFiller,
            ref DateTime signOffDoneUntil,
            ref string pendingKey,
            Queue<SequencedProgram> pending,
            ref ScheduleCooldownTracker cooldown,
            ref ScheduleCooldownTracker bumperCooldown,
            FillerBreakContext breakContext)
        {
            day = restored.Day;
            cursor = restored.Cursor;
            breakCounter = restored.BreakCounter;
            prevInSignOff = restored.PrevInSignOff;
            lastOriginalFiller = restored.LastOriginalFiller;
            signOffDoneUntil = restored.SignOffDoneUntil;
            pendingKey = restored.PendingKey;
            pending.Clear();
            foreach (var item in restored.Pending)
            {
                pending.Enqueue(item);
            }
            if (restored.Cooldown != null)
            {
                cooldown = restored.Cooldown;
            }
            if (restored.BumperCooldown != null)
            {
                bumperCooldown = restored.BumperCooldown;
            }
            breakContext.Cooldown = cooldown.IsEnabled ? cooldown : null;
            breakContext.BumperCooldown = bumperCooldown;
        }

        private List<BroadcastProgram> BuildScheduleRange(
            VirtualChannelDefinition channel,
            List<LiveTvContentItem> candidates,
            List<LiveTvContentItem> basePool,
            Dictionary<int, List<LiveTvContentItem>> rulePools,
            Dictionary<string, List<LiveTvContentItem>> holidayPools,
            bool dayparts,
            IList<HolidayOverrideRule> globalHolidays,
            bool holidaysPossible,
            bool needsLocal,
            bool signOffSequence,
            DateTime fromUtc,
            DateTime toUtc,
            string timelineKey,
            DateTime day,
            DateTime cursor,
            int breakCounter,
            bool prevInSignOff,
            bool lastOriginalFiller,
            DateTime signOffDoneUntil,
            string pendingKey,
            Queue<SequencedProgram> pending,
            ScheduleCooldownTracker cooldown,
            ScheduleCooldownTracker bumperCooldown,
            FillerBreakContext breakContext,
            Dictionary<string, List<double>> cutCache)
        {
            var result = new List<BroadcastProgram>();
            int guard = 0;
            VirtualChannelDefinition breakChannel = null;
            string breakChannelKey = null;
            int guardLimit = 20000 + Math.Max(0, (int)(toUtc.Date - day).TotalDays + 2) * 400;
            while (cursor < toUtc && guard++ < guardLimit)
            {
                if (timelineKey != null && day >= fromUtc.Date.AddDays(-2))
                {
                    ScheduleTimelineStore.Store(timelineKey, CaptureCheckpoint(day, cursor, breakCounter, prevInSignOff, lastOriginalFiller, signOffDoneUntil, pendingKey, pending, cooldown, bumperCooldown));
                }
                var sequencers = new Dictionary<string, ProgramSequencer>(StringComparer.Ordinal);
                var nextDay = day.AddDays(1);
                while (cursor < nextDay && cursor < toUtc && guard++ < guardLimit)
                {
                    var local = needsLocal ? ToLocal(cursor) : default(DateTimeOffset);

                    // v1.6: multi-clip sign-off. The intro steps play once at the start of the window, then the last step loops until sign-on.
                    if (signOffSequence && cursor >= signOffDoneUntil && DaypartMatcher.InSignOffWindow(channel, local)
                        && !(pending.Count > 0 && pending.Peek().IsContinuation))
                    {
                        var windowStart = FindSignOffWindowStart(channel, cursor);
                        var windowEnd = FindSignOffWindowEnd(channel, cursor);
                        bool playIntro = !(cursor == day && windowStart < cursor);
                        var signOffPrograms = BuildSignOffPrograms(channel, cursor, windowEnd, playIntro);
                        signOffDoneUntil = windowEnd;
                        if (signOffPrograms.Count > 0)
                        {
                            pending.Clear();
                            foreach (var signOffProgram in signOffPrograms)
                            {
                                if (signOffProgram.EndUtc > fromUtc)
                                {
                                    result.Add(signOffProgram);
                                }
                            }
                            cursor = signOffPrograms[signOffPrograms.Count - 1].EndUtc;
                            prevInSignOff = true;
                            lastOriginalFiller = false;
                            continue;
                        }
                    }

                    int ruleIndex = dayparts ? DaypartMatcher.ResolveIndex(channel.Dayparts, local) : -1;
                    var rule = ruleIndex >= 0 ? channel.Dayparts[ruleIndex] : null;
                    var holiday = holidaysPossible ? SeasonalOverrideMatcher.Resolve(channel, globalHolidays, local) : null;
                    string ctxKey = ruleIndex.ToString(CultureInfo.InvariantCulture) + "|" + (holiday != null ? holiday.Name + "@" + holiday.StartKey.ToString(CultureInfo.InvariantCulture) : string.Empty);

                    // A marathon block that has not started its next episode yet is dropped when the daypart or holiday changes.
                    // The remaining parts of a multi-part episode always play on, whatever the clock says.
                    if (pending.Count > 0 && !pending.Peek().IsContinuation && pendingKey != ctxKey)
                    {
                        pending.Clear();
                    }

                    if (pending.Count == 0)
                    {
                        List<LiveTvContentItem> pool = basePool;
                        if (rule != null)
                        {
                            if (!rulePools.TryGetValue(ruleIndex, out pool))
                            {
                                pool = DaypartMatcher.FilterPool(channel, rule, candidates, basePool).Items;
                                rulePools[ruleIndex] = pool;
                            }
                        }
                        if (holiday != null)
                        {
                            List<LiveTvContentItem> hp;
                            if (!holidayPools.TryGetValue(ctxKey, out hp))
                            {
                                hp = SeasonalOverrideMatcher.SelectPool(holiday, pool).Items;
                                holidayPools[ctxKey] = hp;
                            }
                            pool = hp;
                        }
                        if (pool.Count == 0)
                        {
                            // Nothing to play in this block (strict filter, empty library): leave a gap and look again in 30 minutes.
                            cursor = NextHalfHour(cursor);
                            continue;
                        }

                        ProgramSequencer seq;
                        if (!sequencers.TryGetValue(ctxKey, out seq))
                        {
                            var seedKey = (ruleIndex < 0 ? channel.Id : (channel.Id ?? string.Empty) + "~dp" + ruleIndex.ToString(CultureInfo.InvariantCulture))
                                + (holiday != null ? "~hol" + holiday.Name : string.Empty)
                                + "@" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                            seq = new ProgramSequencer(pool, seedKey, _options.ResolveMarathonBlockSize(channel, rule), _options.KeepMultiPartEpisodesTogether);
                            sequencers[ctxKey] = seq;
                        }
                        foreach (var sp0 in seq.NextBlock())
                        {
                            pending.Enqueue(sp0);
                        }
                        pendingKey = ctxKey;
                    }
                    var sp = pending.Dequeue();

                    bool inSignOff = DaypartMatcher.InSignOffWindow(channel, local);
                    var slotKind = inSignOff && !prevInSignOff ? FillerKind.SignOff : FillerKind.Ident;
                    prevInSignOff = inSignOff;

                    // No pad after part 1 of a two-parter: part 2 follows straight away.
                    bool allowPad = !(pending.Count > 0 && pending.Peek().IsContinuation);
                    if (breakChannel == null || breakChannelKey != ctxKey)
                    {
                        breakChannel = DaypartMatcher.WithOverrides(channel, rule).ShallowCopy();
                        breakChannelKey = ctxKey;
                    }
                    breakContext.SeasonalKeywords = holiday != null && holiday.HasFillerKeywords ? holiday.FillerKeywords : null;
                    breakChannel.BreakContext = breakContext;

                    bool keepSegments = cursor >= fromUtc.AddDays(-7);
                    bool nextOriginal = false;
                    if (pending.Count > 0)
                    {
                        nextOriginal = OriginalFillerPolicy.Applies(pending.Peek().Item);
                    }
                    else
                    {
                        ProgramSequencer peekSeq;
                        if (sequencers.TryGetValue(ctxKey, out peekSeq))
                        {
                            nextOriginal = OriginalFillerPolicy.Applies(peekSeq.PeekNextItem());
                        }
                    }
                    var program = BuildProgram(channel, breakChannel, sp, cursor, ref breakCounter, rule, slotKind, holiday, allowPad, cooldown, keepSegments, cutCache, lastOriginalFiller, nextOriginal);
                    if (program.TotalDurationSeconds <= 0.5)
                    {
                        break;
                    }
                    if (keepSegments && program.EndUtc > fromUtc)
                    {
                        result.Add(program);
                    }
                    lastOriginalFiller = OriginalFillerPolicy.Applies(sp.Item);
                    cursor = program.EndUtc;
                }
                if (cursor < nextDay)
                {
                    cursor = nextDay;
                }
                day = cursor.Date;
            }

            // Keep programs that overlap the window.
            result.RemoveAll(p => p.EndUtc <= fromUtc || p.StartUtc >= toUtc);
            if (timelineKey != null)
            {
                ScheduleTimelineStore.StoreWindow(timelineKey, fromUtc, toUtc, result);
            }
            return result;
        }

        /// <summary>
        /// The listings for a window: what a viewer tuning in at each moment gets. Uses the same timeline as
        /// <see cref="BuildSchedule"/>, so a program that started before 00:00 UTC finishes naturally and the next
        /// day's order begins when it ends. Programs that overlap the requested window are kept in full.
        /// </summary>
        public List<BroadcastProgram> BuildGuide(VirtualChannelDefinition channel, IList<LiveTvContentItem> items, DateTime fromUtc, DateTime toUtc)
        {
            return BuildSchedule(channel, items, fromUtc, toUtc);
        }

        /// <summary>The holiday / seasonal rule that is on for this channel at a UTC instant (channel rules and global rules), or null.</summary>
        public HolidayOverrideRule ResolveHoliday(VirtualChannelDefinition channel, DateTime utc)
        {
            return SeasonalOverrideMatcher.Resolve(channel, _options.ActiveGlobalHolidays, ToLocal(utc));
        }

        /// <summary>True when the channel has at least one enabled, valid holiday rule (its own or a global one).</summary>
        public bool HasHolidayOverrides(VirtualChannelDefinition channel)
        {
            return SeasonalOverrideMatcher.HasAnyRules(channel, _options.ActiveGlobalHolidays);
        }

        private static DateTime NextHalfHour(DateTime utc)
        {
            long half = TimeSpan.TicksPerMinute * 30;
            return new DateTime((utc.Ticks / half + 1) * half, DateTimeKind.Utc);
        }

        private BroadcastProgram BuildProgram(VirtualChannelDefinition channel, VirtualChannelDefinition breakChannel, SequencedProgram sp, DateTime start, ref int breakCounter, DaypartRule rule, FillerKind slotKind, HolidayOverrideRule holiday, bool allowPad, ScheduleCooldownTracker cooldown, bool keepSegments = true, Dictionary<string, List<double>> cutCache = null, bool previousOriginalFiller = false, bool nextOriginalFiller = false)
        {
            var item = sp.Item;
            BroadcastProgram p;
            if (keepSegments)
            {
                p = new BroadcastProgram
                {
                    ProgramItemId = item.ItemId,
                    Title = GuideTitle.Choose(item.Title, null, item.SeriesName, item.EpisodeTitle, item.MediaPath),
                    SeriesName = item.SeriesName,
                    EpisodeTitle = item.EpisodeTitle,
                    Overview = item.Overview,
                    Genres = MergeGenres(item.Genres, item.SeriesGenres, item.GuideSeriesGenres),
                    SeasonNumber = item.SeasonNumber,
                    EpisodeNumber = item.EpisodeNumber,
                    EpisodeNumberEnd = item.EpisodeNumberEnd,
                    ProductionYear = item.ProductionYear,
                    OfficialRating = item.OfficialRating,
                    ImagePath = item.ImagePath,
                    StartUtc = start,
                    DaypartName = rule != null ? rule.Name : null,
                    BlockLabel = rule != null ? rule.EffectiveLabel : null,
                    MarathonIndex = sp.MarathonIndex,
                    MarathonSize = sp.MarathonSize,
                    PartNumber = sp.PartNumber,
                    PartCount = sp.PartCount,
                    IsMultiEpisodeFile = MultiPartEpisodeDetector.IsMultiEpisodeFile(item),
                    ActiveHoliday = holiday != null ? holiday.Name : null
                };
            }
            else
            {
                p = new BroadcastProgram
                {
                    ProgramItemId = item.ItemId,
                    StartUtc = start
                };
            }
            double duration = item.DurationSeconds;
            bool originalFiller = OriginalFillerPolicy.Applies(item);
            List<double> cuts;
            string cutKey = item.ItemId ?? string.Empty;
            if (originalFiller)
            {
                // Saved WBRB Break chapters stay on the item, but tagged files play as aired.
                cuts = new List<double>();
            }
            else if (cutCache == null || !cutCache.TryGetValue(cutKey, out cuts))
            {
                cuts = new List<double>();
                if (item.BreakSeconds != null)
                {
                    foreach (var b in item.BreakSeconds)
                    {
                        if (b > 1.0 && b < duration - 1.0 && !cuts.Exists(x => Math.Abs(x - b) < 1.0))
                        {
                            cuts.Add(b);
                        }
                    }
                }
                cuts.Sort();
                if (cutCache != null)
                {
                    cutCache[cutKey] = cuts;
                }
            }

            // v1.5: an episode with no scanned break marks gets fixed-interval breaks when the fallback is on.
            if (!originalFiller && cuts.Count == 0 && !item.IsMovie && _filler != null)
            {
                var fallback = UnscannedBreakFallback.Plan(duration, _options.ResolveFallbackIntervalMinutes(channel), _options.UnscannedFallbackMinDurationMinutes);
                if (fallback.Count > 0)
                {
                    cuts = fallback;
                    p.UsedFallbackBreaks = true;
                }
            }

            double offset = 0;

            // Between programs: a station ident, or the sign-off clip at the start of the sign-off window.
            // Part 2 of a multi-part episode follows part 1 directly, with no ident in between.
            if (!originalFiller && !previousOriginalFiller && !sp.IsContinuation && _slotFiller != null && (slotKind == FillerKind.SignOff || channel.EnableIdents))
            {
                int key = StableHash((channel.Id ?? string.Empty) + "|" + (item.ItemId ?? string.Empty) + "|slot|" + slotKind) & 0x7fffffff;
                FillerClip slot = null;
                try
                {
                    slot = _slotFiller(breakChannel, key, slotKind);
                }
                catch (Exception)
                {
                    // A broken ident lookup must never break playback.
                }
                if (slot != null && slot.DurationSeconds > 0)
                {
                    AddFiller(p, slot, ref offset, slot.DurationSeconds, keepSegments);
                }
            }

            // Show-specific promo: a clip tagged for this program plays right before it (after the ident, if any).
            if (!originalFiller && !previousOriginalFiller && !sp.IsContinuation && slotKind != FillerKind.SignOff && ShowPromoIndex != null)
            {
                var promo = ShowPromoPicker.Pick(ShowPromoIndex, item, StableHash((channel.Id ?? string.Empty) + "|" + (item.ItemId ?? string.Empty) + "|showpromo"));
                if (promo != null && promo.DurationSeconds > 0)
                {
                    AddFiller(p, promo, ref offset, promo.DurationSeconds, keepSegments);
                }
            }

            double sliceStart = 0;
            var points = new List<double>(cuts) { duration };
            for (int k = 0; k < points.Count; k++)
            {
                double sliceEnd = points[k];
                double len = sliceEnd - sliceStart;
                if (len > 0.05)
                {
                    if (keepSegments)
                    {
                        p.Segments.Add(new BroadcastSegment
                        {
                            Kind = SegmentKind.Content,
                            ItemId = item.ItemId,
                            MediaPath = item.MediaPath,
                            StartOffsetSeconds = sliceStart,
                            DurationSeconds = len,
                            ChannelStartOffsetSeconds = offset,
                            Title = GuideTitle.Choose(item.Title, null, item.SeriesName, item.EpisodeTitle, item.MediaPath)
                        });
                    }
                    offset += len;
                }
                sliceStart = sliceEnd;

                bool isLast = k == points.Count - 1;
                if (!isLast && _filler != null)
                {
                    breakCounter++;
                    cooldown.NowUtc = start.AddSeconds(offset);
                    var clips = _filler(breakChannel, StableHash((channel.Id ?? string.Empty) + "|" + (item.ItemId ?? string.Empty) + "|" + k.ToString(CultureInfo.InvariantCulture)) & 0x7fffffff, channel.BreakTargetSeconds);
                    if (clips != null)
                    {
                        foreach (var c in clips)
                        {
                            if (c == null || c.DurationSeconds <= 0)
                            {
                                continue;
                            }
                            AddFiller(p, c, ref offset, c.DurationSeconds, keepSegments);
                        }
                    }
                }
            }

            // v1.5 clock-aligned pacing: fill the gap to the next :00 / :30 (or :15 / :60) line of the channel's local clock.
            if (allowPad && _filler != null && !originalFiller && !nextOriginalFiller)
            {
                int grid = _options.ResolveClockAlignMinutes(channel);
                if (grid > 0)
                {
                    var plan = ClockAlignPacer.Plan(start.AddSeconds(offset), _zone, grid, _options.ClockAlignMinPadSeconds, _options.ClockAlignMaxPadSeconds);
                    if (plan.Decision == PadDecision.Pad)
                    {
                        double before = offset;
                        FillPad(channel, breakChannel, item, p, start, ref offset, plan.PadSeconds, cooldown, keepSegments);
                        p.PadSeconds = Math.Round(offset - before, 3);
                    }
                }
            }

            p.TotalDurationSeconds = offset;
            p.EndUtc = start.AddSeconds(offset);
            return p;
        }

        private static List<string> MergeGenres(params List<string>[] lists)
        {
            var merged = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var list in lists)
            {
                if (list == null) continue;
                foreach (var genre in list)
                {
                    var name = genre?.Trim();
                    if (!string.IsNullOrEmpty(name) && seen.Add(name)) merged.Add(name);
                }
            }
            return merged;
        }

        /// <summary>The first minute after the sign-off window that contains fromUtc (minute precision, the window edges are whole local hours).</summary>
        private DateTime FindSignOffWindowEnd(VirtualChannelDefinition channel, DateTime fromUtc)
        {
            var t = TruncateToMinute(fromUtc).AddMinutes(1);
            for (int i = 0; i < 1500 && DaypartMatcher.InSignOffWindow(channel, ToLocal(t)); i++)
            {
                t = t.AddMinutes(1);
            }
            return t;
        }

        /// <summary>The first minute of the sign-off window that contains fromUtc.</summary>
        private DateTime FindSignOffWindowStart(VirtualChannelDefinition channel, DateTime fromUtc)
        {
            var t = TruncateToMinute(fromUtc);
            for (int i = 0; i < 1500 && DaypartMatcher.InSignOffWindow(channel, ToLocal(t.AddMinutes(-1))); i++)
            {
                t = t.AddMinutes(-1);
            }
            return t;
        }

        private static DateTime TruncateToMinute(DateTime utc)
        {
            return new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, DateTimeKind.Utc);
        }

        /// <summary>Largest number of clip repeats in one off-air loop block, so one block never holds thousands of segments.</summary>
        private const int MaxLoopSegmentsPerBlock = 240;

        /// <summary>
        /// v1.6: the sign-off sequence from start to end: each intro clip once (in order), then the final clip repeated until end.
        /// Steps with no clip in the Filler library are skipped. When the final step has no clip, only the intro plays and normal programs follow.
        /// Returns no programs when nothing could be found, so the caller falls back to the v1.3 behavior.
        /// </summary>
        private List<BroadcastProgram> BuildSignOffPrograms(VirtualChannelDefinition channel, DateTime start, DateTime end, bool playIntro)
        {
            var programs = new List<BroadcastProgram>();
            var steps = SignOffSequenceParser.Parse(channel.SignOffSequence);
            if (steps.Count == 0 || end <= start)
            {
                return programs;
            }
            string dayKey = ToLocal(start).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var clips = new FillerClip[steps.Count];
            for (int i = 0; i < steps.Count; i++)
            {
                try
                {
                    int key = StableHash((channel.Id ?? string.Empty) + "|signoff|" + dayKey + "|" + i.ToString(CultureInfo.InvariantCulture)) & 0x7fffffff;
                    clips[i] = _signOffSteps(channel, key, steps[i]);
                }
                catch (Exception)
                {
                    // A broken sign-off lookup must never break playback.
                }
                if (clips[i] != null && clips[i].DurationSeconds <= 0)
                {
                    clips[i] = null;
                }
            }
            int last = steps.Count - 1;
            var loopClip = clips[last] != null && clips[last].DurationSeconds >= 1.0 ? clips[last] : null;
            bool anyIntro = false;
            if (playIntro)
            {
                for (int i = 0; i < last; i++)
                {
                    anyIntro |= clips[i] != null;
                }
            }
            if (!anyIntro && loopClip == null)
            {
                return programs;
            }

            double limit = (end - start).TotalSeconds;
            double used = 0;
            BroadcastProgram cur = null;
            double offset = 0;
            DateTime curStart = start;

            Action open = () =>
            {
                curStart = start.AddSeconds(used);
                offset = 0;
                cur = new BroadcastProgram
                {
                    ProgramItemId = "signoff:" + (channel.Id ?? string.Empty),
                    Title = "Sign Off",
                    Overview = "Off the air until sign-on.",
                    StartUtc = curStart,
                    IsSignOff = true
                };
            };
            Action close = () =>
            {
                if (cur != null && cur.Segments.Count > 0)
                {
                    cur.TotalDurationSeconds = offset;
                    cur.EndUtc = curStart.AddSeconds(offset);
                    programs.Add(cur);
                }
                cur = null;
            };
            Action<FillerClip, int, bool, double> add = (clip, step, isLoop, take) =>
            {
                if (cur == null)
                {
                    open();
                }
                cur.Segments.Add(new BroadcastSegment
                {
                    Kind = SegmentKind.Filler,
                    Role = FillerKind.SignOff,
                    ItemId = clip.ItemId,
                    MediaPath = clip.FilePath,
                    StartOffsetSeconds = 0,
                    DurationSeconds = take,
                    ChannelStartOffsetSeconds = offset,
                    Title = clip.Name,
                    SignOffStep = step,
                    IsSignOffLoop = isLoop
                });
                offset += take;
                used += take;
            };

            if (playIntro)
            {
                for (int i = 0; i < last; i++)
                {
                    var c = clips[i];
                    if (c == null)
                    {
                        continue;
                    }
                    double take = Math.Min(c.DurationSeconds, limit - used);
                    if (take <= 0.05)
                    {
                        break;
                    }
                    add(c, i, false, take);
                }
            }
            if (loopClip != null)
            {
                int inBlock = 0;
                while (limit - used > 0.05)
                {
                    if (inBlock >= MaxLoopSegmentsPerBlock && cur != null)
                    {
                        close();
                        inBlock = 0;
                    }
                    add(loopClip, last, true, Math.Min(loopClip.DurationSeconds, limit - used));
                    inBlock++;
                }
            }
            close();
            return programs;
        }

        private void AddFiller(BroadcastProgram p, FillerClip clip, ref double offset, double seconds, bool keepSegments = true)
        {
            if (keepSegments)
            {
                p.Segments.Add(new BroadcastSegment
                {
                    Kind = SegmentKind.Filler,
                    Role = clip.Role,
                    ItemId = clip.ItemId,
                    MediaPath = clip.FilePath,
                    StartOffsetSeconds = 0,
                    DurationSeconds = seconds,
                    ChannelStartOffsetSeconds = offset,
                    Title = clip.Name
                });
            }
            offset += seconds;
        }

        /// <summary>
        /// Fills padSeconds with commercials from the filler provider, in breaks of at most 5 minutes (no we'll-be-right-back bumpers:
        /// this is the end of the show). The last clip is trimmed so the pad ends on the grid line. If the library cannot fill it, the pad is short.
        /// </summary>
        private void FillPad(VirtualChannelDefinition channel, VirtualChannelDefinition breakChannel, LiveTvContentItem item, BroadcastProgram p, DateTime start, ref double offset, double padSeconds, ScheduleCooldownTracker cooldown, bool keepSegments = true)
        {
            var padChannel = breakChannel.ShallowCopy();
            padChannel.EnableBumpers = false;
            double remaining = padSeconds;
            for (int n = 0; n < 16 && remaining > 0.25; n++)
            {
                double chunk = Math.Min(remaining, VirtualChannelDefinition.MaxBreakSeconds);
                cooldown.NowUtc = start.AddSeconds(offset);
                IList<FillerClip> clips = null;
                try
                {
                    clips = _filler(padChannel, StableHash((channel.Id ?? string.Empty) + "|" + (item.ItemId ?? string.Empty) + "|pad|" + n.ToString(CultureInfo.InvariantCulture)) & 0x7fffffff, chunk);
                }
                catch (Exception)
                {
                    // A broken filler lookup must never break playback.
                }
                bool any = false;
                if (clips != null)
                {
                    foreach (var c in clips)
                    {
                        if (c == null || c.DurationSeconds <= 0)
                        {
                            continue;
                        }
                        double take = Math.Min(c.DurationSeconds, remaining);
                        AddFiller(p, c, ref offset, take, keepSegments);
                        remaining -= take;
                        any = true;
                        if (remaining <= 0.001)
                        {
                            break;
                        }
                    }
                }
                if (!any)
                {
                    break;
                }
            }
        }

        /// <summary>Finds what is on at nowUtc and returns the live queue starting at the exact seek point.</summary>
        public LivePlaybackPlan GetCurrentPlaybackPlan(VirtualChannelDefinition channel, IList<LiveTvContentItem> items, DateTime nowUtc, double lookaheadSeconds = 4 * 3600)
        {
            nowUtc = AsUtc(nowUtc);
            // Snap the window end up to the next five-minute boundary so a follow-up tune a few seconds later
            // still sits inside the covering cached window instead of rebuilding the channel.
            var rawTo = nowUtc.AddSeconds(Math.Max(600, lookaheadSeconds) + 120);
            long fiveMin = TimeSpan.TicksPerMinute * 5;
            var toUtc = new DateTime(((rawTo.Ticks / fiveMin) + 1) * fiveMin, DateTimeKind.Utc);
            var schedule = BuildSchedule(channel, items, nowUtc.AddSeconds(-1), toUtc);
            return PlanFromSchedule(channel, schedule, nowUtc);
        }

        /// <summary>Builds a live queue from an already computed schedule, so a tune can reuse the guide cache.</summary>
        public static LivePlaybackPlan PlanFromSchedule(VirtualChannelDefinition channel, IList<BroadcastProgram> schedule, DateTime nowUtc)
        {
            nowUtc = AsUtc(nowUtc);
            var plan = new LivePlaybackPlan { ChannelId = channel?.Id, TunedAtUtc = nowUtc };
            if (schedule == null)
            {
                return plan;
            }
            int programIndex = -1;
            for (int i = 0; i < schedule.Count; i++)
            {
                var candidate = schedule[i];
                if (candidate != null && candidate.StartUtc <= nowUtc && nowUtc < candidate.EndUtc)
                {
                    programIndex = i;
                    break;
                }
            }
            if (programIndex < 0)
            {
                return plan;
            }
            var program = schedule[programIndex];
            plan.CurrentProgram = program;
            double into = (nowUtc - program.StartUtc).TotalSeconds;
            int segIndex = -1;
            for (int s = 0; s < program.Segments.Count; s++)
            {
                var seg = program.Segments[s];
                if (seg.ChannelStartOffsetSeconds <= into + 1e-6 && into < seg.ChannelStartOffsetSeconds + seg.DurationSeconds - 1e-9)
                {
                    segIndex = s;
                    break;
                }
            }
            if (segIndex < 0)
            {
                segIndex = Math.Max(0, program.Segments.Count - 1);
            }
            var current = program.Segments[segIndex];
            double inSegment = Math.Max(0, into - current.ChannelStartOffsetSeconds);
            plan.CurrentSegment = current;
            plan.SeekSeconds = current.StartOffsetSeconds + inSegment;
            plan.CurrentSegmentRemainingSeconds = Math.Max(0, current.DurationSeconds - inSegment);

            plan.Queue.Add(current);
            for (int s = segIndex + 1; s < program.Segments.Count; s++)
            {
                plan.Queue.Add(program.Segments[s]);
            }
            DateTime horizonEndUtc = program.EndUtc;
            for (int pi = programIndex + 1; pi < schedule.Count; pi++)
            {
                var next = schedule[pi];
                if (next == null)
                {
                    continue;
                }
                plan.Queue.AddRange(next.Segments);
                if (next.EndUtc > horizonEndUtc)
                {
                    horizonEndUtc = next.EndUtc;
                }
            }
            plan.HorizonEndUtc = horizonEndUtc;
            return plan;
        }

        private static List<LiveTvContentItem> CleanCandidates(IList<LiveTvContentItem> items)
        {
            var list = new List<LiveTvContentItem>();
            if (items != null)
            {
                foreach (var i in items)
                {
                    if (i != null && i.DurationSeconds > 1 && !string.IsNullOrEmpty(i.MediaPath))
                    {
                        list.Add(i);
                    }
                }
            }
            list.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.ItemId ?? string.Empty, b.ItemId ?? string.Empty);
                return c != 0 ? c : string.CompareOrdinal(a.MediaPath, b.MediaPath);
            });
            return list;
        }

        /// <summary>FNV-1a 32-bit hash, stable across processes (unlike string.GetHashCode).</summary>
        public static int StableHash(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (var ch in s ?? string.Empty)
                {
                    h ^= ch;
                    h *= 16777619;
                }
                return (int)h;
            }
        }

        private static DateTime AsUtc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);

        private static ScheduleCheckpoint CaptureCheckpoint(
            DateTime day,
            DateTime cursor,
            int breakCounter,
            bool prevInSignOff,
            bool lastOriginalFiller,
            DateTime signOffDoneUntil,
            string pendingKey,
            Queue<SequencedProgram> pending,
            ScheduleCooldownTracker cooldown,
            ScheduleCooldownTracker bumperCooldown)
        {
            var checkpoint = new ScheduleCheckpoint
            {
                Day = day,
                Cursor = cursor,
                BreakCounter = breakCounter,
                PrevInSignOff = prevInSignOff,
                LastOriginalFiller = lastOriginalFiller,
                SignOffDoneUntil = signOffDoneUntil,
                PendingKey = pendingKey,
                Cooldown = cooldown != null ? cooldown.Clone() : null,
                BumperCooldown = bumperCooldown != null ? bumperCooldown.Clone() : null
            };
            if (pending != null)
            {
                foreach (var item in pending)
                {
                    checkpoint.Pending.Add(item);
                }
            }
            return checkpoint;
        }
    }
}
