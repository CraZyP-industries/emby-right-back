using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using RightBack.Core.Filler;

namespace RightBack.Core.LiveTv
{
    /// <summary>One virtual Live TV channel definition (stored as JSON in plugin configuration).</summary>
    [DataContract]
    public sealed class VirtualChannelDefinition
    {
        public const int MinBreakSeconds = 15;

        public const int MaxBreakSeconds = 300;

        [DataMember(Name = "id", Order = 0)]
        public string Id { get; set; }

        [DataMember(Name = "number", Order = 1)]
        public string Number { get; set; }

        [DataMember(Name = "name", Order = 2)]
        public string Name { get; set; }

        /// <summary>Episode, Movie or Mixed.</summary>
        [DataMember(Name = "contentType", Order = 3)]
        public string ContentType { get; set; } = "Episode";

        [DataMember(Name = "stationAlias", Order = 4, EmitDefaultValue = false)]
        public string StationAlias { get; set; }

        /// <summary>Era-table id for an old-branding or streaming sub-channel, for example "upn-9b".</summary>
        [DataMember(Name = "eraId", Order = 45, EmitDefaultValue = false)]
        public string EraId { get; set; }

        /// <summary>Optional decade, e.g. "1980" or "1980s".</summary>
        [DataMember(Name = "decade", Order = 5, EmitDefaultValue = false)]
        public string Decade { get; set; }

        /// <summary>Station year applied to this channel. Used by Automatic stand-by screens. Null when no year has been applied.</summary>
        [DataMember(Name = "stationYear", Order = 46, EmitDefaultValue = false)]
        public int? StationYear { get; set; }

        private int _breakTargetSeconds = 90;
        private bool _hasExplicitBreakTarget;

        [DataMember(Name = "breakTargetSeconds", Order = 6)]
        public int BreakTargetSeconds
        {
            get { return _breakTargetSeconds > 0 ? _breakTargetSeconds : 90; }
            set
            {
                if (value <= 0)
                {
                    _hasExplicitBreakTarget = false;
                    _breakTargetSeconds = 90;
                }
                else
                {
                    _hasExplicitBreakTarget = true;
                    _breakTargetSeconds = ClampBreakSeconds(value);
                }
            }
        }

        internal bool HasExplicitBreakTarget => _hasExplicitBreakTarget;

        internal void ApplyDefaultBreakSeconds(int defaultBreakSeconds)
        {
            if (!_hasExplicitBreakTarget)
            {
                _breakTargetSeconds = ClampBreakSeconds(defaultBreakSeconds);
            }
        }

        internal static int ClampBreakSeconds(int value)
        {
            return Math.Max(MinBreakSeconds, Math.Min(MaxBreakSeconds, value <= 0 ? 90 : value));
        }

        /// <summary>Optional channel tier for future use, e.g. "local", "cable" or "custom".</summary>
        [DataMember(Name = "tier", Order = 9, EmitDefaultValue = false)]
        public string Tier { get; set; }

        [DataMember(Name = "includeLibraryIds", Order = 7, EmitDefaultValue = false)]
        public List<string> IncludeLibraryIds { get; set; }

        /// <summary>
        /// Optional genre filter (case-insensitive). When not empty, only items (or, for episodes, series) with
        /// at least one of these genres are scheduled. Added in v1.2; older JSON without it still loads.
        /// </summary>
        [DataMember(Name = "includeGenres", Order = 10, EmitDefaultValue = false)]
        public List<string> IncludeGenres { get; set; }

        /// <summary>Optional tag filter (case-insensitive), same rules as <see cref="IncludeGenres"/>.</summary>
        [DataMember(Name = "includeTags", Order = 11, EmitDefaultValue = false)]
        public List<string> IncludeTags { get; set; }

        /// <summary>Optional studio / network filter (case-insensitive), same rules as <see cref="IncludeGenres"/>.</summary>
        [DataMember(Name = "includeStudios", Order = 12, EmitDefaultValue = false)]
        public List<string> IncludeStudios { get; set; }

        /// <summary>
        /// What to do when a genre / tag / studio filter matches nothing in the library.
        /// false (default for hand-made channels): strict, the channel has no programming and shows "Nothing scheduled".
        /// true (set on the cable presets): play the unfiltered library content instead, so a small library still gets a
        /// playable channel. The trade-off: with a small library, "MTV" may then show non-music shows. Turn it off for strict channels.
        /// </summary>
        [DataMember(Name = "fallbackToAllWhenEmpty", Order = 13, EmitDefaultValue = false)]
        public bool FallbackToAllWhenEmpty { get; set; }

        private bool _enableBumpers = true;
        private bool _enableIdents = true;

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            // DataContract deserialization skips field initializers: channels saved before v1.3 must still get the defaults.
            _breakTargetSeconds = 0;
            _hasExplicitBreakTarget = false;
            _enableBumpers = true;
            _enableIdents = true;
        }

        /// <summary>
        /// v1.3: play "We'll be right back" / "Now back to our show" bumpers around commercial breaks (when the Filler library has any).
        /// Default true. Missing in older channel JSON = true.
        /// </summary>
        [DataMember(Name = "enableBumpers", Order = 14)]
        public bool EnableBumpers
        {
            get { return _enableBumpers; }
            set { _enableBumpers = value; }
        }

        /// <summary>v1.3: play a short station ident between programs (when the Filler library has any). Default true.</summary>
        [DataMember(Name = "enableIdents", Order = 15)]
        public bool EnableIdents
        {
            get { return _enableIdents; }
            set { _enableIdents = value; }
        }

        /// <summary>v1.3: optional time blocks (Saturday morning cartoons, prime time, ...). Empty or missing = no dayparts, the channel plays as before.</summary>
        [DataMember(Name = "dayparts", Order = 16, EmitDefaultValue = false)]
        public List<DaypartRule> Dayparts { get; set; }

        /// <summary>v1.3: optional start of the late-night sign-off window (local hour 0-23). Needs <see cref="SignOffEndHour"/> too.</summary>
        [DataMember(Name = "signOffStartHour", Order = 17, EmitDefaultValue = false)]
        public int? SignOffStartHour { get; set; }

        /// <summary>v1.3: optional end of the sign-off window (local hour 1-24). A sign-off clip plays once at the start of the window.</summary>
        [DataMember(Name = "signOffEndHour", Order = 18, EmitDefaultValue = false)]
        public int? SignOffEndHour { get; set; }

        /// <summary>v1.4: optional on-screen channel bug / watermark overlay settings. Missing = no bug.</summary>
        [DataMember(Name = "bug", Order = 19, EmitDefaultValue = false)]
        public ChannelBugConfig Bug { get; set; }

        /// <summary>v1.4: true when the channel has an enabled bug with a non-blank image path.</summary>
        // ---- v1.5 programming ----

        /// <summary>v1.5: episodes of one series played back-to-back before the next series (marathon / mini-marathon). Null = the global default (1 = normal single episodes). 2-6.</summary>
        [DataMember(Name = "marathonBlockSize", Order = 20, EmitDefaultValue = false)]
        public int? MarathonBlockSize { get; set; }

        /// <summary>Alias of <see cref="MarathonBlockSize"/> (not stored separately).</summary>
        public int? EpisodesPerBlock
        {
            get { return MarathonBlockSize; }
            set { MarathonBlockSize = value; }
        }

        /// <summary>v1.5: clock grid for smart break pacing: 0 = off, 15, 30 or 60 minutes. Null = the global default.</summary>
        [DataMember(Name = "clockAlignMinutes", Order = 21, EmitDefaultValue = false)]
        public int? ClockAlignMinutes { get; set; }

        /// <summary>v1.5: commercials are not repeated until this many other clips have played. 0 = off. Null = the global default.</summary>
        [DataMember(Name = "fillerCooldownCount", Order = 22, EmitDefaultValue = false)]
        public int? FillerCooldownCount { get; set; }

        /// <summary>v1.5: fixed mid-roll break interval (minutes) for episodes with no scanned break marks. 0 = off. Null = the global default.</summary>
        [DataMember(Name = "unscannedFallbackBreakIntervalMinutes", Order = 23, EmitDefaultValue = false)]
        public int? UnscannedFallbackBreakIntervalMinutes { get; set; }

        /// <summary>v1.5: holiday / seasonal rules for this channel only (the global rules apply as well unless UseHolidayOverrides is false).</summary>
        [DataMember(Name = "holidayOverrides", Order = 24, EmitDefaultValue = false)]
        public List<HolidayOverrideRule> HolidayOverrides { get; set; }

        /// <summary>v1.5: false turns every holiday rule off for this channel (for example a news channel). Null or true = on.</summary>
        [DataMember(Name = "useHolidayOverrides", Order = 25, EmitDefaultValue = false)]
        public bool? UseHolidayOverrides { get; set; }

        public bool HolidayOverridesAllowed => UseHolidayOverrides != false;

        // ---- v1.6 sources, guide and sign-off sequences ----

        /// <summary>v1.6: Emby Collection (BoxSet) names this channel plays, e.g. "90s Nicktoons" (case-insensitive). Empty = no collection source.</summary>
        [DataMember(Name = "collectionNames", Order = 26, EmitDefaultValue = false)]
        public List<string> CollectionNames { get; set; }

        /// <summary>v1.6: Emby Playlist names this channel plays (case-insensitive). Empty = no playlist source.</summary>
        [DataMember(Name = "playlistNames", Order = 27, EmitDefaultValue = false)]
        public List<string> PlaylistNames { get; set; }

        /// <summary>v1.6: Emby item ids of Collections (BoxSets) or Playlists this channel plays. Works alongside the names.</summary>
        [DataMember(Name = "sourceCollectionIds", Order = 28, EmitDefaultValue = false)]
        public List<string> SourceCollectionIds { get; set; }

        /// <summary>
        /// v1.6: optional ordered sign-off sequence. Each entry is one step: a built-in name (station-id, anthem, sign-off, color-bars,
        /// test-pattern) or keywords separated by | (matched against the filler clip name and file name). The steps before the last one play once at
        /// the start of the sign-off window; the last step loops until sign-on. Empty or missing = the v1.3 single sign-off clip.
        /// </summary>
        [DataMember(Name = "signOffSequence", Order = 29, EmitDefaultValue = false)]
        public List<string> SignOffSequence { get; set; }

        /// <summary>Alias of <see cref="SignOffSequence"/> (not stored separately).</summary>
        public List<string> SignOffClipOrder
        {
            get { return SignOffSequence; }
            set { SignOffSequence = value; }
        }

        /// <summary>v1.6: optional channel logo for the XMLTV guide (absolute http(s) URL, or a path that starts with / on the Emby server).</summary>
        [DataMember(Name = "logoUrl", Order = 30, EmitDefaultValue = false)]
        public string LogoUrl { get; set; }

        // ---- v1.9.0 multi-audio, subtitles & date-range filtering ----

        /// <summary>v1.9.0: preferred ISO-639 audio language code (e.g. "eng", "spa", "jpn"). Blank = default track.</summary>
        [DataMember(Name = "preferredAudioLanguage", Order = 31, EmitDefaultValue = false)]
        public string PreferredAudioLanguage { get; set; }

        /// <summary>v1.9.0: preferred ISO-639 subtitle language code (e.g. "eng", "spa"). Blank = off.</summary>
        [DataMember(Name = "preferredSubtitleLanguage", Order = 32, EmitDefaultValue = false)]
        public string PreferredSubtitleLanguage { get; set; }

        /// <summary>v1.9.0: burn subtitles into the video frame when PreferredSubtitleLanguage is set. Default false.</summary>
        [DataMember(Name = "burnInSubtitles", Order = 33, EmitDefaultValue = false)]
        public bool BurnInSubtitles { get; set; }

        /// <summary>v1.9.0: optional minimum production/first-air year (inclusive, e.g. 1985 for an 80s/90s channel).</summary>
        [DataMember(Name = "minYear", Order = 34, EmitDefaultValue = false)]
        public int? MinYear { get; set; }

        /// <summary>v1.9.0: optional maximum production/first-air year (inclusive, e.g. 1999 for a 90s channel).</summary>
        [DataMember(Name = "maxYear", Order = 35, EmitDefaultValue = false)]
        public int? MaxYear { get; set; }

        /// <summary>Optional: commercials, bumpers and idents picked by Emby tag or collection. Missing = the normal Filler library.</summary>
        [DataMember(Name = "fillerPools", Order = 36, EmitDefaultValue = false)]
        public ChannelFillerPoolSettings FillerPools { get; set; }

        /// <summary>Optional M3U <c>group-title</c> for this channel. Blank = chosen by <see cref="ChannelGroupResolver"/>.</summary>
        [DataMember(Name = "groupTitle", Order = 37, EmitDefaultValue = false)]
        public string GroupTitle { get; set; }

        /// <summary>
        /// Optional substring keywords matched against title, series, episode, tags, and genres (case-insensitive).
        /// Empty or missing = no keyword filter. Used by wizard-created holiday channels.
        /// </summary>
        [DataMember(Name = "includeKeywords", Order = 38, EmitDefaultValue = false)]
        public List<string> IncludeKeywords { get; set; }

        /// <summary>
        /// Optional theme keywords. When set, an item must also match at least one of these
        /// (title, series, episode, tags, or genres) in addition to <see cref="IncludeKeywords"/>.
        /// </summary>
        [DataMember(Name = "themeKeywords", Order = 41, EmitDefaultValue = false)]
        public List<string> ThemeKeywords { get; set; }

        /// <summary>
        /// Distinctive titles that match even when <see cref="IncludeKeywords"/> and <see cref="ThemeKeywords"/> do not.
        /// Used by themed holiday presets such as Rankin/Bass specials and cult holiday movies.
        /// </summary>
        [DataMember(Name = "titleKeywords", Order = 44, EmitDefaultValue = false)]
        public List<string> TitleKeywords { get; set; }

        /// <summary>Optional keywords that exclude an item even when other filters match.</summary>
        [DataMember(Name = "excludeKeywords", Order = 42, EmitDefaultValue = false)]
        public List<string> ExcludeKeywords { get; set; }

        /// <summary>
        /// Optional duplicate-cut policy: PreferLongest, PreferOriginalBroadcast, or KeepAll.
        /// Blank keeps every matching item.
        /// </summary>
        [DataMember(Name = "duplicateCutPolicy", Order = 43, EmitDefaultValue = false)]
        public string DuplicateCutPolicy { get; set; }

        /// <summary>
        /// Optional minimum unique matching items. Null or &lt;= 0 keeps current behavior.
        /// Wizard-created holiday channels use 8.
        /// </summary>
        [DataMember(Name = "minimumItemCount", Order = 39, EmitDefaultValue = false)]
        public int? MinimumItemCount { get; set; }

        /// <summary>
        /// Optional minimum total runtime of matching items, in minutes. Null or &lt;= 0 keeps current behavior.
        /// Wizard-created holiday channels use 240 (4 hours).
        /// </summary>
        [DataMember(Name = "minimumRuntimeMinutes", Order = 40, EmitDefaultValue = false)]
        public int? MinimumRuntimeMinutes { get; set; }

        /// <summary>Runtime-only: true after a library/guide rebuild evaluated media thresholds.</summary>
        [IgnoreDataMember]
        public bool MediaGateEvaluated { get; set; }

        /// <summary>Runtime-only: false when a set media threshold is not met. Ignored when thresholds are unset.</summary>
        [IgnoreDataMember]
        public bool MediaThresholdSatisfied { get; set; } = true;

        /// <summary>Runtime-only observed unique matching item count from the last rebuild.</summary>
        [IgnoreDataMember]
        public int ObservedItemCount { get; set; }

        /// <summary>Runtime-only observed matching runtime in minutes from the last rebuild.</summary>
        [IgnoreDataMember]
        public double ObservedRuntimeMinutes { get; set; }

        /// <summary>Runtime-only reason the channel is hidden, or null when it is live.</summary>
        [IgnoreDataMember]
        public string AvailabilityReason { get; set; }

        /// <summary>Runtime-only: true when a PBS channel has zero fitting library items and is hidden from clients.</summary>
        [IgnoreDataMember]
        public bool HiddenForEmptyPbs { get; set; }

        /// <summary>Runtime-only: true when this channel should play a stand-by screen instead of a program.</summary>
        [IgnoreDataMember]
        public bool StandbyScreen { get; set; }

        /// <summary>Runtime-only: copied from the hide-empty setting for this rebuild.</summary>
        [IgnoreDataMember]
        public bool HideWhenEmpty { get; set; }

        /// <summary>True when the channel is manually enabled and any set media thresholds are met.</summary>
        public bool IsLive => ChannelMediaGate.IsLive(this);

        /// <summary>v1.9.0: true when MinYear or MaxYear is configured.</summary>
        public bool HasDateRangeFilter => MinYear.HasValue || MaxYear.HasValue;

        /// <summary>v1.6: true when the channel is pointed at one or more Emby Collections or Playlists.</summary>
        public bool HasSourceScope => ChannelContentFilter.HasSourceScope(this);

        /// <summary>v1.6: true when a multi-clip sign-off sequence is configured and the channel has a sign-off window.</summary>
        public bool HasSignOffSequence => HasSignOffWindow && SignOffSequenceParser.Parse(SignOffSequence).Count > 0;

        /// <summary>v1.5: runtime-only extras for the filler providers, set by the scheduler on a copy of the channel.</summary>
        [IgnoreDataMember]
        public FillerBreakContext BreakContext { get; set; }

        /// <summary>A copy that can carry a <see cref="BreakContext"/> without touching the shared channel object.</summary>
        public VirtualChannelDefinition ShallowCopy()
        {
            return (VirtualChannelDefinition)MemberwiseClone();
        }

        public bool HasBug => Bug != null && Bug.IsActive;

        private bool _enabled = true;
        private bool _enabledSet;

        [DataMember(Name = "enabled", Order = 8)]
        public bool Enabled
        {
            get { return _enabledSet ? _enabled : true; }
            set { _enabled = value; _enabledSet = true; }
        }

        /// <summary>
        /// "local", "cable" or "custom". Uses <see cref="Tier"/> when it is one of those, otherwise numbers 1-99 are
        /// "local" and everything else is "custom".
        /// </summary>
        public string EffectiveTier
        {
            get
            {
                var t = (Tier ?? string.Empty).Trim().ToLowerInvariant();
                if (t == "local" || t == "cable" || t == "custom")
                {
                    return t;
                }
                int major;
                return VirtualChannelNumbering.TryParseMajor(Number, out major) && major >= 1 && major < 100 ? "local" : "custom";
            }
        }

        /// <summary>True when at least one valid daypart rule exists.</summary>
        public bool HasDayparts
        {
            get
            {
                if (Dayparts == null)
                {
                    return false;
                }
                foreach (var d in Dayparts)
                {
                    if (d != null && d.IsValid)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public bool HasSignOffWindow => SignOffStartHour.HasValue && SignOffEndHour.HasValue
            && SignOffStartHour.Value >= 0 && SignOffStartHour.Value <= 23 && SignOffEndHour.Value >= 1 && SignOffEndHour.Value <= 24
            && SignOffStartHour.Value != SignOffEndHour.Value;

        /// <summary>Episodes are needed by the channel itself or by one of its dayparts.</summary>
        public bool NeedsEpisodes
        {
            get
            {
                if (IncludesEpisodes)
                {
                    return true;
                }
                if (HasTitleKeywords)
                {
                    return true;
                }
                if (HasDayparts)
                {
                    foreach (var d in Dayparts)
                    {
                        if (d != null && d.IsValid && d.IncludesEpisodes) return true;
                    }
                }
                return false;
            }
        }

        /// <summary>Movies are needed by the channel itself or by one of its dayparts (Movie or Mixed).</summary>
        public bool NeedsMovies
        {
            get
            {
                if (IncludesMovies)
                {
                    return true;
                }
                if (HasTitleKeywords)
                {
                    return true;
                }
                if (HasDayparts)
                {
                    foreach (var d in Dayparts)
                    {
                        if (d != null && d.IsValid && d.IncludesMovies) return true;
                    }
                }
                return false;
            }
        }

        /// <summary>A genre / tag / studio filter on the channel or on any of its dayparts (the loader then needs series metadata).</summary>
        public bool AnyContentFilter
        {
            get
            {
                if (ChannelContentFilter.HasFilters(this))
                {
                    return true;
                }
                if (HasDayparts)
                {
                    foreach (var d in Dayparts)
                    {
                        if (d != null && d.IsValid && d.HasContentFilters) return true;
                    }
                }
                return false;
            }
        }

        public int? DecadeValue => FillerPathParser.ParseDecadeQuery(Decade);

        /// <summary>The decade in one fixed form ("1980s") however it was typed in the settings, or null when none is set.</summary>
        public string DecadeLabel => DecadeValue.HasValue ? DecadeValue.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "s" : null;

        public bool IncludesEpisodes => !string.Equals(ContentType?.Trim(), "Movie", StringComparison.OrdinalIgnoreCase);

        public bool IncludesMovies => !string.Equals(ContentType?.Trim(), "Episode", StringComparison.OrdinalIgnoreCase);

        public bool HasTitleKeywords
        {
            get
            {
                if (TitleKeywords == null)
                {
                    return false;
                }
                foreach (var keyword in TitleKeywords)
                {
                    if (!string.IsNullOrWhiteSpace(keyword))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>XMLTV / M3U channel id.</summary>
        public string TvgId => "wbrb." + (Id ?? string.Empty);
    }

    public static class VirtualChannelStore
    {
        public static List<VirtualChannelDefinition> DefaultChannels(int defaultBreakSeconds = 90)
        {
            var classic = new VirtualChannelDefinition { Id = "classic-tv", Number = "101", Name = "WBRB Classic TV", ContentType = "Episode" };
            classic.ApplyDefaultBreakSeconds(defaultBreakSeconds);
            return new List<VirtualChannelDefinition>
            {
                classic,
                new VirtualChannelDefinition { Id = "movie-night", Number = "102", Name = "WBRB Movie Night", ContentType = "Movie", BreakTargetSeconds = 150 }
            };
        }

        /// <summary>Parses the configured JSON array. Blank or invalid JSON returns the defaults. Invalid entries are dropped; duplicate ids keep the first.</summary>
        public static List<VirtualChannelDefinition> Parse(string json, int defaultBreakSeconds = 90)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return DefaultChannels(defaultBreakSeconds);
            }
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(List<VirtualChannelDefinition>));
                using (var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)))
                {
                    var list = (List<VirtualChannelDefinition>)serializer.ReadObject(ms);
                    var result = new List<VirtualChannelDefinition>();
                    var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (list != null)
                    {
                        foreach (var c in list)
                        {
                            if (c == null)
                            {
                                continue;
                            }
                            c.Id = Slug(c.Id ?? c.Name);
                            if (string.IsNullOrEmpty(c.Id) || !ids.Add(c.Id))
                            {
                                continue;
                            }
                            if (string.IsNullOrWhiteSpace(c.Name))
                            {
                                c.Name = c.Id;
                            }
                            c.ApplyDefaultBreakSeconds(defaultBreakSeconds);
                            result.Add(c);
                        }
                    }
                    return result.Count > 0 ? result : DefaultChannels(defaultBreakSeconds);
                }
            }
            catch (Exception)
            {
                return DefaultChannels(defaultBreakSeconds);
            }
        }

        public static string ToJson(IEnumerable<VirtualChannelDefinition> channels)
        {
            var serializer = new DataContractJsonSerializer(typeof(List<VirtualChannelDefinition>));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, new List<VirtualChannelDefinition>(channels ?? new List<VirtualChannelDefinition>()));
                return System.Text.Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        /// <summary>Lower-case slug safe for URLs: letters, digits, dash.</summary>
        public static string Slug(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return null;
            }
            var sb = new StringBuilder();
            foreach (var ch in s.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                }
                else if ((ch == '-' || ch == '_' || ch == ' ') && sb.Length > 0 && sb[sb.Length - 1] != '-')
                {
                    sb.Append('-');
                }
            }
            return sb.ToString().Trim('-');
        }
    }
}
