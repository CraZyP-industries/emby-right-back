using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RightBack.Core.LiveTv
{
    public sealed class CombinedChannel
    {
        public string Number { get; set; }
        public string Name { get; set; }
        public string Group { get; set; }
        public string Tier { get; set; }
        public string SourceId { get; set; }
        public string SourceName { get; set; }
        public string TvgId { get; set; }
        public string LogoUrl { get; set; }
        public string StreamUrl { get; set; }
        public string Health { get; set; } = StreamHealthStatus.Unknown.ToString();
        public bool IsLocal { get; set; }
        public bool IsWbrbVirtual { get; set; }
        public bool HasEpg { get; set; }

        /// <summary>WBRB virtual channel id (for example "wcbs"). Blank for proxy channels.</summary>
        public string ChannelId { get; set; }

        /// <summary>
        /// Relative path of a native WBRB HLS playlist, or of a remuxed proxy playlist when the client lineup advertises it.
        /// </summary>
        public string HlsPath { get; set; }

        /// <summary>Relative path of the CRT / analog NTSC stream (?profile=crt). Set only for WBRB virtual channels.</summary>
        public string CrtStreamPath { get; set; }

        /// <summary>Relative path of the low-power stream (?profile=low-power). Set only for WBRB virtual channels.</summary>
        public string LowPowerStreamPath { get; set; }

        /// <summary>v1.3: true when the WBRB virtual channel has daypart time blocks.</summary>
        public bool HasDayparts { get; set; }

        /// <summary>v1.3: name of the daypart on the air now (for example "Nick at Nite"), or null.</summary>
        public string ActiveDaypart { get; set; }

        /// <summary>v1.4: true when the WBRB virtual channel has an active on-screen channel bug.</summary>
        public bool HasBug { get; set; }

        /// <summary>v1.5: true when the WBRB virtual channel has holiday / seasonal rules (its own or global).</summary>
        public bool HasHolidayOverrides { get; set; }

        /// <summary>v1.5: name of the holiday / seasonal override on now, or null.</summary>
        public string ActiveHoliday { get; set; }

        /// <summary>v1.5: episodes per marathon block on the channel (1 = normal).</summary>
        public int MarathonBlockSize { get; set; } = 1;

        /// <summary>v1.5: clock-aligned break pacing grid (0 = off, 15, 30 or 60).</summary>
        public int ClockAlignMinutes { get; set; }

        /// <summary>Decade set on the WBRB virtual channel ("1980s"), or null.</summary>
        public string Decade { get; set; }

        /// <summary>Detected ISO 639-1 language for a proxy channel, or "unknown". Null for WBRB virtual channels.</summary>
        public string Language { get; set; }

        /// <summary>Display label for <see cref="Language"/>.</summary>
        public string LanguageLabel { get; set; }

        /// <summary>user_override, playlist, epg, script_text, name_heuristic, or unknown.</summary>
        public string LanguageSource { get; set; }

        /// <summary>Detection confidence from 0 to 100.</summary>
        public int LanguageConfidence { get; set; }

        /// <summary>group-title before combined-source merge normalized it. Null when merge is off.</summary>
        public string OriginalGroup { get; set; }

        /// <summary>tvg-id before a collision rewrite. Null when the id was not rewritten.</summary>
        public string OriginalTvgId { get; set; }

        /// <summary>True when combined-source merge tagged this channel as sports.</summary>
        public bool IsSports { get; set; }

        /// <summary>Optional XMLTV categories used for sports detection.</summary>
        public List<string> XmltvCategories { get; set; }
    }

    public sealed class CombinedSourceInput
    {
        public M3uProxySource Source { get; set; }
        public string RewrittenM3u { get; set; }
        public ISet<string> KnownEpgChannelIds { get; set; }
        public IDictionary<string, string> EpgLanguages { get; set; }
        public IDictionary<string, string> EpgText { get; set; }
    }

    public sealed class CombinedLineupOptions
    {
        public bool Deduplicate { get; set; }
        public bool HideOffline { get; set; }
        public int MaxChannels { get; set; }
        public ISet<string> SourceFilter { get; set; }
        public bool IncludeWbrbVirtual { get; set; } = true;
        public ChannelLanguageFilterSettings LanguageFilter { get; set; }
        public ChannelLanguageOverrideMap LanguageOverrides { get; set; }
        public ChannelLanguageTagStore LanguageTags { get; set; }
    }

    public sealed class CombinedLineupResult
    {
        public List<CombinedChannel> Channels { get; set; } = new List<CombinedChannel>();
        public int TotalVirtualChannels { get; set; }
        public int TotalProxyChannels { get; set; }
        public int DuplicatesRemoved { get; set; }
        public int OfflineExcluded { get; set; }
        public int LanguageExcluded { get; set; }
        public int RangeDropped { get; set; }
        public bool TruncatedByMaxChannels { get; set; }
        public ChannelLanguageCountSummary LanguageCounts { get; set; } = new ChannelLanguageCountSummary();
        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>
    /// Combines WBRB virtual channels (locals 1-99, 101/102, etc.) and enabled FAST/IPTV proxy
    /// sources into one unified lineup with optional cross-source deduplication, offline hiding,
    /// global channel number collision protection, and Channels DVR maxChannels support.
    /// </summary>
    public static class CombinedLineupBuilder
    {
        private static readonly Regex TrailingQualitySuffix = new Regex(
            "(?:\\s+(?:hd|sd|uhd|4k|fhd))+$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex NonAlnum = new Regex(
            "[^a-z0-9]+",
            RegexOptions.CultureInvariant);

        public static string NormalizeChannelName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }
            string s = name.Trim().ToLowerInvariant();
            s = s.Replace("&", " and ")
                 .Replace("\u2122", "")
                 .Replace("\u00ae", "")
                 .Replace("\u00a9", "")
                 .Replace("(hd)", "")
                 .Replace("(sd)", "")
                 .Replace("[hd]", "")
                 .Replace("[sd]", "");
            s = NonAlnum.Replace(s, " ").Trim();
            s = TrailingQualitySuffix.Replace(s, string.Empty).Trim();
            return s;
        }

        public static CombinedLineupResult Build(
            IEnumerable<CombinedChannel> virtualChannels,
            IEnumerable<CombinedSourceInput> proxySources,
            StreamHealthTracker healthTracker = null,
            CombinedLineupOptions options = null)
        {
            options = options ?? new CombinedLineupOptions();
            var result = new CombinedLineupResult();
            var usedNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedMajors = new HashSet<int>();

            // Reserve 1-99 for broadcast locals so proxy channels never land there.
            var reservedMajors = new HashSet<int>();
            for (int i = 1; i < M3uProxySource.DefaultMinChannelNumber; i++)
            {
                reservedMajors.Add(i);
            }

            // 1. WBRB virtual channels always come first and are NEVER deduplicated or hidden by proxy health checks.
            if (options.IncludeWbrbVirtual && virtualChannels != null)
            {
                foreach (var vc in virtualChannels)
                {
                    if (vc == null) continue;
                    var copy = CloneChannel(vc);
                    copy.IsWbrbVirtual = true;
                    if (string.IsNullOrWhiteSpace(copy.Health))
                    {
                        copy.Health = StreamHealthStatus.Online.ToString();
                    }
                    int major;
                    bool hasTier = !string.IsNullOrWhiteSpace(copy.Tier);
                    if (TryParseMajor(copy.Number, out major))
                    {
                        // An explicit tier wins: a cable channel on dial slot 33 is not a local. Without a tier, 1-99 means local.
                        if (hasTier ? string.Equals(copy.Tier.Trim(), "local", StringComparison.OrdinalIgnoreCase) : (major >= 1 && major < 100))
                        {
                            copy.IsLocal = true;
                        }
                        usedMajors.Add(major);
                        reservedMajors.Add(major);
                    }
                    else if (hasTier && string.Equals(copy.Tier.Trim(), "local", StringComparison.OrdinalIgnoreCase))
                    {
                        copy.IsLocal = true;
                    }
                    if (!string.IsNullOrWhiteSpace(copy.Number))
                    {
                        usedNumbers.Add(copy.Number.Trim());
                    }
                    if (string.IsNullOrWhiteSpace(copy.Tier))
                    {
                        copy.Tier = copy.IsLocal ? "local" : "custom";
                    }
                    copy.HasEpg = true;
                    if (string.IsNullOrWhiteSpace(copy.HlsPath))
                    {
                        var hlsId = !string.IsNullOrWhiteSpace(copy.ChannelId) ? copy.ChannelId : ChannelIdFromTvgId(copy.TvgId);
                        if (!string.IsNullOrWhiteSpace(hlsId))
                        {
                            copy.HlsPath = LiveTvHls.BuildPlaylistPath(hlsId);
                        }
                    }
                    if (string.IsNullOrWhiteSpace(copy.CrtStreamPath))
                    {
                        var crtId = !string.IsNullOrWhiteSpace(copy.ChannelId) ? copy.ChannelId : ChannelIdFromTvgId(copy.TvgId);
                        if (!string.IsNullOrWhiteSpace(crtId))
                        {
                            copy.CrtStreamPath = LiveTvFfmpegArgs.BuildStreamPath(crtId, LiveTvStreamProfile.CrtNtsc);
                        }
                    }
                    if (string.IsNullOrWhiteSpace(copy.LowPowerStreamPath))
                    {
                        var lpId = !string.IsNullOrWhiteSpace(copy.ChannelId) ? copy.ChannelId : ChannelIdFromTvgId(copy.TvgId);
                        if (!string.IsNullOrWhiteSpace(lpId))
                        {
                            copy.LowPowerStreamPath = LiveTvFfmpegArgs.BuildStreamPath(lpId, LiveTvStreamProfile.LowPower);
                        }
                    }
                    result.Channels.Add(copy);
                    result.TotalVirtualChannels++;
                }
            }

            // 2. Collect proxy source candidates.
            var proxyCandidates = new List<ProxyCandidate>();
            int sourcePriority = 0;
            if (proxySources != null)
            {
                var rangeSources = new List<M3uProxySource>();
                foreach (var input in proxySources)
                {
                    if (input != null && input.Source != null)
                    {
                        rangeSources.Add(input.Source);
                    }
                }
                M3uProxySource.ApplyAdjacentRangeClamps(rangeSources);

                foreach (var input in proxySources)
                {
                    sourcePriority++;
                    if (input == null || input.Source == null || !input.Source.Enabled) continue;
                    if (options.SourceFilter != null && options.SourceFilter.Count > 0 && !options.SourceFilter.Contains(input.Source.Id))
                    {
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(input.RewrittenM3u)) continue;

                    var entries = M3uProxyRewriter.ParseEntries(input.RewrittenM3u);
                    int entryOrder = 0;
                    foreach (var e in entries)
                    {
                        entryOrder++;
                        var status = healthTracker != null
                            ? healthTracker.GetStatus(input.Source.Id, e.TvgId, string.IsNullOrWhiteSpace(e.Name) ? e.TvgName : e.Name, e.StreamUrl)
                            : StreamHealthStatus.Unknown;

                        if (options.HideOffline && status == StreamHealthStatus.Offline)
                        {
                            result.OfflineExcluded++;
                            continue;
                        }

                        var inspected = ChannelLanguageFilter.Inspect(
                            input.Source.Id,
                            e,
                            input.EpgLanguages,
                            input.EpgText,
                            options.LanguageTags,
                            options.LanguageFilter,
                            options.LanguageOverrides);
                        BumpLanguageCount(result.LanguageCounts, inspected);
                        if (!inspected.Included)
                        {
                            result.LanguageExcluded++;
                            continue;
                        }

                        bool hasEpg = !string.IsNullOrWhiteSpace(e.TvgId)
                            && (input.KnownEpgChannelIds == null || input.KnownEpgChannelIds.Count == 0 || input.KnownEpgChannelIds.Contains(e.TvgId));

                        var ch = new CombinedChannel
                        {
                            Number = e.Number,
                            Name = string.IsNullOrWhiteSpace(e.Name) ? e.TvgName : e.Name,
                            Group = string.IsNullOrWhiteSpace(e.GroupTitle) ? input.Source.Name : e.GroupTitle,
                            Tier = "fast",
                            SourceId = input.Source.Id,
                            SourceName = input.Source.Name,
                            TvgId = e.TvgId,
                            LogoUrl = e.TvgLogo,
                            StreamUrl = e.StreamUrl,
                            Health = status.ToString(),
                            IsLocal = false,
                            IsWbrbVirtual = false,
                            HasEpg = hasEpg,
                            Language = inspected.Language,
                            LanguageLabel = inspected.LanguageLabel,
                            LanguageSource = inspected.LanguageSource,
                            LanguageConfidence = inspected.LanguageConfidence
                        };

                        proxyCandidates.Add(new ProxyCandidate
                        {
                            Channel = ch,
                            HealthStatus = status,
                            SourcePriority = sourcePriority,
                            EntryOrder = entryOrder,
                            SourceOffset = input.Source.Offset,
                            SourceRangeStart = input.Source.EffectiveRangeStart,
                            SourceRangeEnd = input.Source.EffectiveRangeEnd,
                            NormalizedName = NormalizeChannelName(ch.Name)
                        });
                    }
                }
            }

            // 3. Optional cross-source deduplication among FAST channels (never drops WBRB virtual channels).
            List<ProxyCandidate> selected;
            if (options.Deduplicate)
            {
                selected = new List<ProxyCandidate>();
                var bestByName = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var cand in proxyCandidates)
                {
                    if (string.IsNullOrEmpty(cand.NormalizedName))
                    {
                        selected.Add(cand);
                        continue;
                    }
                    int existingIdx;
                    if (!bestByName.TryGetValue(cand.NormalizedName, out existingIdx))
                    {
                        bestByName[cand.NormalizedName] = selected.Count;
                        selected.Add(cand);
                    }
                    else
                    {
                        result.DuplicatesRemoved++;
                        if (IsBetterCandidate(cand, selected[existingIdx]))
                        {
                            selected[existingIdx] = cand;
                        }
                    }
                }
            }
            else
            {
                selected = proxyCandidates;
            }

            // 4. Assign collision-free numbers across the combined lineup.
            foreach (var cand in selected)
            {
                var ch = cand.Channel;
                string num = (ch.Number ?? string.Empty).Trim();
                int major;
                bool needsNew = string.IsNullOrEmpty(num)
                    || !TryParseMajor(num, out major)
                    || reservedMajors.Contains(major)
                    || usedNumbers.Contains(num)
                    || (num.IndexOf('.') < 0 && num.IndexOf('-') < 0 && usedMajors.Contains(major));

                if (needsNew)
                {
                    int rangeStart = cand.SourceRangeStart > 0 ? cand.SourceRangeStart : Math.Max(M3uProxySource.DefaultMinChannelNumber, cand.SourceOffset > 0 ? cand.SourceOffset : M3uProxySource.DefaultOffset);
                    int rangeEnd = cand.SourceRangeEnd >= rangeStart ? cand.SourceRangeEnd : rangeStart;
                    int start = rangeStart;
                    if (TryParseMajor(num, out major) && major >= rangeStart && major <= rangeEnd)
                    {
                        start = major;
                    }
                    int n;
                    if (!TryNextFreeInRange(start, rangeStart, rangeEnd, reservedMajors, usedMajors, usedNumbers, out n))
                    {
                        result.RangeDropped++;
                        string sourceId = string.IsNullOrWhiteSpace(ch.SourceId) ? "source" : ch.SourceId;
                        result.Warnings.Add(
                            "Combined lineup left out '" + (ch.Name ?? sourceId) + "' from proxy source '" + sourceId
                            + "' because number range " + rangeStart.ToString(CultureInfo.InvariantCulture) + "-"
                            + rangeEnd.ToString(CultureInfo.InvariantCulture) + " had no free channel number.");
                        continue;
                    }
                    num = n.ToString(CultureInfo.InvariantCulture);
                    major = n;
                }

                ch.Number = num;
                usedNumbers.Add(num);
                if (TryParseMajor(num, out major))
                {
                    usedMajors.Add(major);
                }

                result.Channels.Add(ch);
                result.TotalProxyChannels++;
            }

            // 5. Apply optional maxChannels limit (WBRB virtual/local channels are already first).
            if (options.MaxChannels > 0 && result.Channels.Count > options.MaxChannels)
            {
                result.Channels.RemoveRange(options.MaxChannels, result.Channels.Count - options.MaxChannels);
                result.TruncatedByMaxChannels = true;
            }

            return result;
        }

        public static string BuildM3u(IEnumerable<CombinedChannel> channels)
        {
            return BuildM3u(channels, LiveTvStreamProfile.Default);
        }

        /// <summary>
        /// Like <see cref="BuildM3u(IEnumerable{CombinedChannel})"/>, and also adds <c>profile=</c> to WBRB virtual
        /// channel stream URLs when <paramref name="profile"/> is not the default. Proxy URLs are left unchanged.
        /// </summary>
        public static string BuildM3u(IEnumerable<CombinedChannel> channels, LiveTvStreamProfile profile)
        {
            var sb = new StringBuilder();
            sb.Append("#EXTM3U\n");
            if (channels == null)
            {
                return sb.ToString();
            }
            foreach (var c in channels)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.StreamUrl)) continue;
                sb.Append("#EXTINF:-1");
                if (!string.IsNullOrWhiteSpace(c.TvgId))
                {
                    sb.Append(" tvg-id=\"").Append(M3uEsc(c.TvgId)).Append('"');
                }
                if (!string.IsNullOrWhiteSpace(c.Number))
                {
                    sb.Append(" tvg-chno=\"").Append(M3uEsc(VirtualChannelNumbering.M3uChannelNumber(c.Number))).Append('"');
                }
                if (!string.IsNullOrWhiteSpace(c.Name) || !string.IsNullOrWhiteSpace(c.Number))
                {
                    sb.Append(" tvg-name=\"").Append(M3uEsc(VirtualChannelNumbering.M3uChannelName(c.Number, c.Name))).Append('"');
                }
                if (!string.IsNullOrWhiteSpace(c.LogoUrl))
                {
                    sb.Append(" tvg-logo=\"").Append(M3uEsc(c.LogoUrl)).Append('"');
                }
                if (!string.IsNullOrWhiteSpace(c.Group))
                {
                    sb.Append(" group-title=\"").Append(M3uEsc(c.Group)).Append('"');
                }
                if (!c.IsWbrbVirtual)
                {
                    string language = ChannelLanguageDetector.NormalizeLanguage(c.Language);
                    if (!string.IsNullOrEmpty(language))
                    {
                        sb.Append(" tvg-language=\"").Append(M3uEsc(language)).Append('"');
                    }
                }
                if (c.IsSports)
                {
                    sb.Append(" tvg-type=\"").Append(SportsTagDetector.M3uTypeValue).Append('"');
                }
                sb.Append(',').Append((VirtualChannelNumbering.M3uChannelName(c.Number, c.Name) ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ')).Append('\n');
                var streamUrl = c.StreamUrl.Trim();
                if (c.IsWbrbVirtual)
                {
                    streamUrl = LiveTvFfmpegArgs.AppendProfileQuery(streamUrl, profile);
                }
                sb.Append(streamUrl).Append('\n');
            }
            return sb.ToString();
        }

        private sealed class ProxyCandidate
        {
            public CombinedChannel Channel;
            public StreamHealthStatus HealthStatus;
            public int SourcePriority;
            public int EntryOrder;
            public int SourceOffset;
            public int SourceRangeStart;
            public int SourceRangeEnd;
            public string NormalizedName;
        }

        private static int HealthRank(StreamHealthStatus status)
        {
            switch (status)
            {
                case StreamHealthStatus.Online: return 2;
                case StreamHealthStatus.Unknown: return 1;
                default: return 0;
            }
        }

        private static bool IsBetterCandidate(ProxyCandidate a, ProxyCandidate b)
        {
            int ha = HealthRank(a.HealthStatus);
            int hb = HealthRank(b.HealthStatus);
            if (ha != hb) return ha > hb;
            if (a.Channel.HasEpg != b.Channel.HasEpg) return a.Channel.HasEpg;
            if (a.SourcePriority != b.SourcePriority) return a.SourcePriority < b.SourcePriority;
            return a.EntryOrder < b.EntryOrder;
        }

        private static bool TryNextFreeInRange(
            int from,
            int rangeStart,
            int rangeEnd,
            HashSet<int> reservedMajors,
            HashSet<int> usedMajors,
            HashSet<string> usedNumbers,
            out int number)
        {
            number = 0;
            if (rangeEnd < rangeStart)
            {
                return false;
            }
            int span = rangeEnd - rangeStart + 1;
            if (span <= 0)
            {
                return false;
            }
            int start = from;
            if (start < rangeStart || start > rangeEnd)
            {
                start = rangeStart;
            }
            for (int step = 0; step < span; step++)
            {
                int n = rangeStart + ((start - rangeStart + step) % span);
                if (reservedMajors.Contains(n) || usedMajors.Contains(n) || usedNumbers.Contains(n.ToString(CultureInfo.InvariantCulture)))
                {
                    continue;
                }
                number = n;
                return true;
            }
            return false;
        }

        private static bool TryParseMajor(string num, out int major)
        {
            major = 0;
            if (string.IsNullOrWhiteSpace(num)) return false;
            string s = num.Trim();
            int i = 0;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            return i > 0 && int.TryParse(s.Substring(0, i), NumberStyles.None, CultureInfo.InvariantCulture, out major);
        }

        private static CombinedChannel CloneChannel(CombinedChannel c)
        {
            return new CombinedChannel
            {
                Number = c.Number,
                Name = c.Name,
                Group = c.Group,
                Tier = c.Tier,
                SourceId = c.SourceId,
                SourceName = c.SourceName,
                TvgId = c.TvgId,
                LogoUrl = c.LogoUrl,
                StreamUrl = c.StreamUrl,
                Health = c.Health,
                IsLocal = c.IsLocal,
                IsWbrbVirtual = c.IsWbrbVirtual,
                HasEpg = c.HasEpg,
                ChannelId = c.ChannelId,
                HlsPath = c.HlsPath,
                CrtStreamPath = c.CrtStreamPath,
                LowPowerStreamPath = c.LowPowerStreamPath,
                HasDayparts = c.HasDayparts,
                ActiveDaypart = c.ActiveDaypart,
                HasBug = c.HasBug,
                HasHolidayOverrides = c.HasHolidayOverrides,
                ActiveHoliday = c.ActiveHoliday,
                MarathonBlockSize = c.MarathonBlockSize,
                ClockAlignMinutes = c.ClockAlignMinutes,
                Decade = c.Decade,
                Language = c.Language,
                LanguageLabel = c.LanguageLabel,
                LanguageSource = c.LanguageSource,
                LanguageConfidence = c.LanguageConfidence,
                OriginalGroup = c.OriginalGroup,
                OriginalTvgId = c.OriginalTvgId,
                IsSports = c.IsSports,
                XmltvCategories = c.XmltvCategories
            };
        }

        private static void BumpLanguageCount(ChannelLanguageCountSummary summary, ChannelLanguageInspected inspected)
        {
            if (summary == null || inspected == null)
            {
                return;
            }
            summary.Total++;
            if (inspected.Included) summary.Included++;
            else summary.Excluded++;
            int n;
            string lang = string.IsNullOrWhiteSpace(inspected.Language) ? ChannelLanguageDetector.UnknownCode : inspected.Language;
            summary.ByLanguage.TryGetValue(lang, out n);
            summary.ByLanguage[lang] = n + 1;
            string src = string.IsNullOrWhiteSpace(inspected.LanguageSource) ? ChannelLanguageSource.Unknown : inspected.LanguageSource;
            summary.BySource.TryGetValue(src, out n);
            summary.BySource[src] = n + 1;
        }

        private static string ChannelIdFromTvgId(string tvgId)
        {
            const string prefix = "rightback.";
            if (!string.IsNullOrWhiteSpace(tvgId) && tvgId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && tvgId.Length > prefix.Length)
            {
                return tvgId.Substring(prefix.Length);
            }
            return null;
        }

        private static string M3uEsc(string s)
        {
            return (s ?? string.Empty).Replace("\"", "'").Replace("\r", " ").Replace("\n", " ");
        }
    }
}
