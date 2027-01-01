using System;
using System.Collections.Generic;
using System.Xml.Serialization;
using MediaBrowser.Model.Plugins;

namespace RightBack.Emby
{
    public class PluginConfiguration : BasePluginConfiguration
    {
        // ---- Chapters ----

        /// <summary>Interval of auto-generated chapters to ignore, in seconds (Emby default 300).</summary>
        public int AutoChapterIntervalSeconds { get; set; } = 300;

        /// <summary>Allowed jitter when matching the auto-chapter interval, in seconds.</summary>
        public int AutoChapterToleranceSeconds { get; set; } = 2;

        /// <summary>Prefix for plugin-created break chapters ("WBRB Break" gives "WBRB Break 1").</summary>
        public string BreakChapterLabel { get; set; } = "WBRB Break";

        /// <summary>Remove uniform auto-generated chapters when writing break marks.</summary>
        public bool StripUniformAutoChapters { get; set; } = true;

        // ---- Safety ----

        /// <summary>When true (default), the scanner only writes a preview report and never writes to Emby's database.</summary>
        public bool DryRunPreviewOnly { get; set; } = true;

        /// <summary>Folder for per-item snapshots. Blank means &lt;plugin data folder&gt;/snapshots.</summary>
        public string SnapshotDirectory { get; set; } = string.Empty;

        /// <summary>When true, this server can export and import portable break-mark sidecars. Off by default.</summary>
        public bool EnableBreakMarkSharing { get; set; } = false;

        /// <summary>Shared folder for break-mark sidecar JSON. Blank keeps sharing inactive.</summary>
        public string BreakMarkShareDirectory { get; set; } = string.Empty;

        /// <summary>Library root used to compute relative media paths. Blank keeps sharing inactive.</summary>
        public string BreakMarkLibraryRoot { get; set; } = string.Empty;

        // ---- Overnight scan ----

        private int _overnightScanHour = 3;

        /// <summary>
        /// Hour (0-23, server local time) for the daily overnight scan. Values outside 0-23 are clamped.
        /// Emby uses this only when the task is first registered; after that, change the schedule in
        /// Dashboard > Scheduled Tasks.
        /// </summary>
        public int OvernightScanHour
        {
            get { return _overnightScanHour; }
            set { _overnightScanHour = Math.Max(0, Math.Min(23, value)); }
        }

        private int _overnightMaxItems;

        /// <summary>Maximum items to analyze in one run. 0 means no limit. Negative values become 0.</summary>
        public int OvernightMaxItems
        {
            get { return _overnightMaxItems; }
            set { _overnightMaxItems = Math.Max(0, value); }
        }

        /// <summary>Scan TV episodes.</summary>
        public bool ScanEpisodes { get; set; } = true;

        /// <summary>Scan movies.</summary>
        public bool ScanMovies { get; set; } = true;

        /// <summary>Optional full path to ffmpeg. Blank means use Emby's configured ffmpeg.</summary>
        public string FfmpegPath { get; set; } = string.Empty;

        private int _perItemTimeoutMinutes = 60;

        /// <summary>Maximum minutes to spend analyzing one item (ffmpeg timeout) before giving up. Clamped to 1-240.</summary>
        public int PerItemTimeoutMinutes
        {
            get { return _perItemTimeoutMinutes; }
            set { _perItemTimeoutMinutes = Math.Max(1, Math.Min(240, value)); }
        }

        // ---- Debug / remote control ----

        // TODO: default to false before public release.
        /// <summary>Enables the admin-only /RightBack/Debug/* endpoints. Default false (opt-in for remote troubleshooting).</summary>
        public bool EnableDebugEndpoints { get; set; } = false;

        /// <summary>
        /// Opt-in local debug diagnostics and crash reports. Default false. When false, crash capture is off
        /// and /RightBack/Diagnostics/Preview, Download and Clear return HTTP 403. Nothing is ever sent automatically.
        /// </summary>
        public bool EnableDiagnosticsReporting { get; set; } = false;

        private int _diagnosticsMaxCrashEntries = RightBack.Core.Diagnostics.DiagnosticsGate.DefaultMaxCrashEntries;

        /// <summary>How many recent plugin exceptions to keep in the in-memory ring buffer. Default 25, clamped to 5–100.</summary>
        public int DiagnosticsMaxCrashEntries
        {
            get { return _diagnosticsMaxCrashEntries; }
            set { _diagnosticsMaxCrashEntries = RightBack.Core.Diagnostics.DiagnosticsGate.ClampMaxCrashEntries(value); }
        }

        /// <summary>When true, the diagnostics bundle may include the configured ZIP / region. Default false.</summary>
        public bool DiagnosticsIncludeZipRegion { get; set; } = false;

        // ---- Filler ----

        /// <summary>Name of the Emby library that holds filler clips.</summary>
        public string FillerLibraryName { get; set; } = "Filler";

        /// <summary>How long the filler index is cached before it is rebuilt, in minutes.</summary>
        public int FillerIndexCacheMinutes { get; set; } = 15;

        /// <summary>Break length used when /Filler/Break gets no seconds value.</summary>
        public int DefaultBreakSeconds { get; set; } = 180;

        private int _commercialCooldownMinutes = 60;

        /// <summary>Cooldown before the same commercial can be served again, in minutes. 0 disables. Negative values become 0.</summary>
        public int CommercialCooldownMinutes
        {
            get { return _commercialCooldownMinutes; }
            set { _commercialCooldownMinutes = Math.Max(0, value); }
        }

        /// <summary>Seconds of movie before the first break. Default 1080 (18 minutes).</summary>
        public int MovieFirstActSeconds { get; set; } = 1080;

        /// <summary>Target spacing between movie breaks after the first act, in seconds. Default 660 (11 minutes).</summary>
        public int MovieBreakIntervalSeconds { get; set; } = 660;

        /// <summary>Tighter movie break spacing in the late-act window, in seconds. Default 540 (9 minutes). 0 keeps the main interval.</summary>
        public int MovieLateActIntervalSeconds { get; set; } = 540;

        /// <summary>Seconds from the end of a movie that use late-act spacing. Default 1800 (30 minutes). 0 disables late-act tightening.</summary>
        public int MovieLateActWindowSeconds { get; set; } = 1800;

        // ---- Local TV lineup ----

        /// <summary>ZIP code used by GET /RightBack/Lineup when no zip is given.</summary>
        public string DefaultZipCode { get; set; } = string.Empty;

        /// <summary>Manual DMA code for border ZIPs. Blank = resolve from ZIP.</summary>
        public string DefaultDmaOverride { get; set; } = string.Empty;

        /// <summary>Optional path to a 3-column ZIP/DMA TSV or CSV (zip_code, dma_code, dma_description).</summary>
        public string ZipDmaTablePath { get; set; } = string.Empty;

        /// <summary>How far from a movie target a detected fade may be to snap to it, in seconds.</summary>
        public int MovieSnapWindowSeconds { get; set; } = 120;

        // ---- Detection tuning ----

        public double BlackMinDurationSeconds { get; set; } = 0.35;

        public double BlackPixelThreshold { get; set; } = 0.10;

        public double BlackPictureRatioThreshold { get; set; } = 0.98;

        public double SilenceNoiseDb { get; set; } = -50.0;

        public double SilenceMinDurationSeconds { get; set; } = 0.40;

        public double SceneChangeThreshold { get; set; } = 10.0;

        public double MinSpacingSeconds { get; set; } = 180.0;

        public double IntroGuardSeconds { get; set; } = 120.0;

        public double OutroGuardSeconds { get; set; } = 90.0;

        public double OverlapWindowSeconds { get; set; } = 1.5;

        public double MinConfidenceScore { get; set; } = 0.45;

        // ---- Filler format compatibility (v1.1) ----

        /// <summary>Run the overnight filler compatibility converter. Default false (opt-in).</summary>
        public bool EnableOvernightFillerConvert { get; set; } = false;

        /// <summary>When true (default), the filler converter only plans and never changes files.</summary>
        public bool FillerConvertDryRun { get; set; } = true;

        private int _fillerConvertMaxItemsPerRun = 15;

        /// <summary>Maximum filler clips converted in one run. Clamped to 0-500. 0 means no limit (up to 500).</summary>
        public int FillerConvertMaxItemsPerRun
        {
            get { return _fillerConvertMaxItemsPerRun; }
            set { _fillerConvertMaxItemsPerRun = Math.Max(0, Math.Min(500, value)); }
        }

        private string _fillerConvertProfile = "UniversalMp4";

        /// <summary>Target profile: UniversalMp4 (default), Fs42CrtSd, NostalgexHd720, NostalgexHd1080, DirectEmby. Unknown values fall back to UniversalMp4.</summary>
        public string FillerConvertProfile
        {
            get { return _fillerConvertProfile; }
            set { _fillerConvertProfile = RightBack.Core.Encoding.FillerCompatProfiles.IsAllowed(value) ? CanonicalProfile(value) : "UniversalMp4"; }
        }

        private static string CanonicalProfile(string value)
        {
            foreach (var n in RightBack.Core.Encoding.FillerCompatProfiles.AllowedNames)
            {
                if (string.Equals(n, value.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return n;
                }
            }
            return "UniversalMp4";
        }

        /// <summary>Move corrupt filler files into the quarantine folder. Default false (opt-in). Files are moved, never deleted.</summary>
        public bool FillerQuarantineCorruptFiles { get; set; } = false;

        /// <summary>Quarantine folder. Blank means &lt;plugin data folder&gt;/quarantine.</summary>
        public string FillerQuarantineFolder { get; set; } = string.Empty;

        private int _fillerConvertHour = 4;

        /// <summary>Hour (0-23, server local time) for the overnight filler converter. Default 4 so it does not collide with the 3 AM break scan. Used only when Emby first registers the task.</summary>
        public int FillerConvertHour
        {
            get { return _fillerConvertHour; }
            set { _fillerConvertHour = Math.Max(0, Math.Min(23, value)); }
        }

        /// <summary>Optional full path to ffprobe. Blank means auto-detect next to ffmpeg, then /bin/ffprobe, then ffprobe on PATH.</summary>
        public string FfprobePath { get; set; } = string.Empty;

        // ---- Filler staging import (phase 1) ----

        private int _maxClipSeconds = RightBack.Core.Filler.FillerStagingSettings.DefaultMaxClipSeconds;

        /// <summary>Clips longer than this many seconds stay out of break rotation. Default 120. Files on read-only mounts are excluded without being moved.</summary>
        public int MaxClipSeconds
        {
            get { return _maxClipSeconds; }
            set { _maxClipSeconds = RightBack.Core.Filler.FillerStagingSettings.ClampMaxClipSeconds(value); }
        }

        /// <summary>Run the overnight filler staging scan. Default false (opt-in).</summary>
        public bool EnableFillerStagingScan { get; set; } = false;

        /// <summary>When true (default), staging scan and apply only write a preview report.</summary>
        public bool FillerStagingDryRun { get; set; } = true;

        /// <summary>Drop folder for new clips. Blank uses a sibling _inbox outside /fieldstation42.</summary>
        public string FillerStagingInboxPath { get; set; } = string.Empty;

        private int _fillerStagingSettleSeconds = RightBack.Core.Filler.FillerStagingSettings.DefaultSettleSeconds;

        /// <summary>Skip inbox files written more recently than this many seconds. Default 15.</summary>
        public int FillerStagingSettleSeconds
        {
            get { return _fillerStagingSettleSeconds; }
            set { _fillerStagingSettleSeconds = Math.Max(0, Math.Min(3600, value)); }
        }

        /// <summary>
        /// Default false: read-only /fieldstation42 mounts stay report-only.
        /// When true, copy clips from the read-only mount into the writable sibling inbox. Never write, move, or delete on the read-only mount.
        /// </summary>
        public bool FillerStagingAllowCopyFromReadOnly { get; set; } = false;

        /// <summary>Comma-separated read-only roots. Default /fieldstation42. Blank clears the list.</summary>
        public string FillerStagingReadOnlyRoots { get; set; } = RightBack.Core.Filler.FillerStagingSettings.DefaultReadOnlyRoots;

        private int _fillerStagingHour = 5;

        /// <summary>Hour (0-23) for the overnight filler staging scan. Default 5.</summary>
        public int FillerStagingHour
        {
            get { return _fillerStagingHour; }
            set { _fillerStagingHour = Math.Max(0, Math.Min(23, value)); }
        }

        public RightBack.Core.Filler.FillerStagingSettings GetFillerStagingSettings(string fillerLibraryRoot, string reportDirectory)
        {
            return new RightBack.Core.Filler.FillerStagingSettings
            {
                MaxClipSeconds = MaxClipSeconds,
                SilenceNoiseDb = SilenceNoiseDb,
                SettleSeconds = FillerStagingSettleSeconds,
                DryRun = FillerStagingDryRun,
                AllowCopyFromReadOnly = FillerStagingAllowCopyFromReadOnly,
                InboxPath = FillerStagingInboxPath ?? string.Empty,
                FillerLibraryRoot = fillerLibraryRoot ?? string.Empty,
                ReadOnlyRoots = FillerStagingReadOnlyRoots,
                ConvertProfile = FillerConvertProfile,
                ReportDirectory = reportDirectory ?? string.Empty
            };
        }
    
        // ---- Virtual Live TV channels (v1.2) ----

        /// <summary>Enables the virtual Live TV endpoints (channels, M3U, XMLTV guide, streams). Default true.</summary>
        public bool EnableLiveTvChannels { get; set; } = true;

        /// <summary>Hide channels that have nothing fitting, or that are below their media minimum. Off by default, so those channels stay listed and play a stand-by screen.</summary>
        public bool HideEmptyChannels { get; set; } = false;

        /// <summary>Off-air screen style. automatic matches the channel age. Any look key forces that look for every channel.</summary>
        public string OffAirScreenStyle { get; set; } = "automatic";

        /// <summary>
        /// Opt-in on-demand live-style broadcast playback for one movie or episode. Default false.
        /// When false, /RightBack/OnDemand routes return HTTP 404 and library play is unchanged.
        /// </summary>
        public bool EnableOnDemandBroadcast { get; set; } = false;

        /// <summary>Play a closing ident after the credits on an on-demand broadcast. Default false.</summary>
        public bool EnableOnDemandClosingBumper { get; set; } = false;

        // ---- Xtream Codes API for IPTV apps ----

        /// <summary>Enables the Xtream Codes API. Off by default. It also needs a username and password, and the virtual Live TV channels turned on.</summary>
        public bool EnableXtreamApi { get; set; } = false;

        /// <summary>Username for IPTV apps. Not an Emby user.</summary>
        public string XtreamUsername { get; set; } = string.Empty;

        /// <summary>Salted hash of the password for IPTV apps. The password itself is never stored.</summary>
        public string XtreamPasswordHash { get; set; } = string.Empty;

        /// <summary>Write-only: a new password from the settings page. It is turned into <see cref="XtreamPasswordHash"/> and cleared before the settings are saved.</summary>
        [XmlIgnore]
        public string XtreamNewPassword { get; set; }

        private string _liveTvM3uStreamFormat = RightBack.Core.LiveTv.M3uStreamFormats.DefaultConfigValue;

        /// <summary>
        /// Default stream format written into /RightBack/LiveTv/channels.m3u and Combined/channels.m3u:
        /// "ts" (MPEG-TS, default, backward compatible) or "hls". A request ?format= value overrides this.
        /// </summary>
        public string LiveTvM3uStreamFormat
        {
            get { return _liveTvM3uStreamFormat; }
            set { _liveTvM3uStreamFormat = RightBack.Core.LiveTv.M3uStreamFormats.ToConfigValue(value); }
        }

        private int _liveTvMaxConcurrentStreams = 2;

        /// <summary>Maximum simultaneous Live TV streams. Clamped to 1-16.</summary>
        public int LiveTvMaxConcurrentStreams
        {
            get { return _liveTvMaxConcurrentStreams; }
            set { _liveTvMaxConcurrentStreams = Math.Max(1, Math.Min(16, value)); }
        }

        /// <summary>
        /// Answers as an HDHomeRun network tuner, so Plex, Channels DVR and Jellyfin can add these channels. Those clients cannot log in, so
        /// while this is on, anyone on the local network can list and watch the channels. Default false (opt-in).
        /// </summary>
        public bool EnableHdHomeRunEmulation { get; set; } = false;

        /// <summary>
        /// Opt-in rolling timeshift / live rewind on native HLS channels. Off by default.
        /// When on, older .ts segments are kept up to the window and disk cap so a viewer can pause and rewind.
        /// </summary>
        public bool EnableLiveTvTimeshift { get; set; } = false;

        private int _liveTvTimeshiftWindowMinutes = RightBack.Core.LiveTv.LiveTvTimeshift.DefaultWindowMinutes;

        /// <summary>How far back a timeshift HLS playlist can rewind, in minutes. Clamped to 5-120. Default 30.</summary>
        public int LiveTvTimeshiftWindowMinutes
        {
            get { return _liveTvTimeshiftWindowMinutes; }
            set { _liveTvTimeshiftWindowMinutes = RightBack.Core.LiveTv.LiveTvTimeshift.ClampWindowMinutes(value); }
        }

        private int _liveTvTimeshiftMaxDiskMb = RightBack.Core.LiveTv.LiveTvTimeshift.DefaultMaxDiskMb;

        /// <summary>
        /// Disk cap for retained timeshift segments on one HLS session, in megabytes. Clamped to 32-4096. Default 512.
        /// Oldest segments are dropped first so a runaway channel cannot fill the disk.
        /// </summary>
        public int LiveTvTimeshiftMaxDiskMb
        {
            get { return _liveTvTimeshiftMaxDiskMb; }
            set { _liveTvTimeshiftMaxDiskMb = RightBack.Core.LiveTv.LiveTvTimeshift.ClampMaxDiskMb(value); }
        }

        /// <summary>Timeshift settings with clamps applied. Disabled settings keep the short live playlist.</summary>
        public RightBack.Core.LiveTv.LiveTvTimeshiftSettings GetLiveTvTimeshiftSettings()
        {
            return RightBack.Core.LiveTv.LiveTvTimeshift.Resolve(EnableLiveTvTimeshift, LiveTvTimeshiftWindowMinutes, LiveTvTimeshiftMaxDiskMb);
        }

        private int _liveTvContentCacheSeconds = ChannelContentCacheDefault;
        private const int ChannelContentCacheDefault = 60;

        /// <summary>How long each virtual channel's library content is cached so channel zapping stays fast. Clamped to 0-600; 0 turns the cache off.</summary>
        public int LiveTvContentCacheSeconds
        {
            get { return _liveTvContentCacheSeconds; }
            set { _liveTvContentCacheSeconds = Math.Max(0, Math.Min(600, value)); }
        }

        /// <summary>
        /// Runs Emby's Refresh Guide task when its imported listings no longer match the live schedule. Does nothing unless an Emby Live TV
        /// guide provider uses this plugin's XMLTV address. Default true.
        /// </summary>
        public bool LiveTvGuideAutoRefresh { get; set; } = true;

        private int _liveTvDefaultBreakSeconds = 90;

        /// <summary>Default commercial break length on virtual channels, in seconds. Clamped to 15-300.</summary>
        public int LiveTvDefaultBreakSeconds
        {
            get { return _liveTvDefaultBreakSeconds; }
            set { _liveTvDefaultBreakSeconds = Math.Max(15, Math.Min(300, value)); }
        }

        /// <summary>Optional JSON array of virtual channel definitions. Blank uses the defaults (101 Classic TV, 102 Movie Night).</summary>
        public string LiveTvChannelsJson { get; set; } = string.Empty;

        /// <summary>True after shipped lettered channel numbers have been rewritten to decimals once.</summary>
        public bool LetteredChannelNumbersMigrated { get; set; }

        /// <summary>Conflicts found while rewriting shipped lettered channel numbers. Blank when there were none.</summary>
        public string LetteredChannelNumberMigrationNotes { get; set; } = string.Empty;

        /// <summary>
        /// Optional folder of user-supplied station logos (.png preferred, also .webp / .jpg). Blank (default) uses the built-in generated badges.
        /// Drop files named by logo slug, callsign or channel number, for example local-wnbc-4-4.png, wnbc.png, 4.png, 9a.png, or local-wwor-9a.png.
        /// </summary>
        public string CustomLogoDirectory { get; set; } = string.Empty;

        /// <summary>
        /// v1.3: time zone the channel dayparts and sign-off windows are read in, e.g. "America/New_York". Blank (default) = the Emby
        /// server's own time zone. Set this when the server (for example a Docker container) runs in UTC but you live elsewhere.
        /// </summary>
        public string LiveTvTimeZoneId { get; set; } = string.Empty;

        private string _liveTvHardwareAccelMode = "Auto";

        /// <summary>v1.4: Hardware acceleration mode for Live TV streams: Auto (default), Software, Vaapi, Nvenc, Qsv.</summary>
        public string LiveTvHardwareAccelMode
        {
            get { return _liveTvHardwareAccelMode; }
            set { _liveTvHardwareAccelMode = RightBack.Core.LiveTv.HardwareAccelPlanner.FormatMode(RightBack.Core.LiveTv.HardwareAccelPlanner.ParseMode(value)); }
        }

        private string _liveTvVaapiDevicePath = RightBack.Core.LiveTv.HardwareAccelPlanner.DefaultVaapiDevicePath;

        /// <summary>v1.4: Linux DRI render device path for VAAPI and QSV. Default /dev/dri/renderD128.</summary>
        public string LiveTvVaapiDevicePath
        {
            get { return _liveTvVaapiDevicePath; }
            set { _liveTvVaapiDevicePath = RightBack.Core.LiveTv.HardwareAccelPlanner.NormalizeVaapiDevicePath(value); }
        }

        // ---- v1.7.0: HD CRT profile, hardware decode, GPU Filler converter ----

        private string _hdCrtResolutionMode = RightBack.Core.LiveTv.HdCrtProfile.ModeAuto1080i;

        /// <summary>v1.7.0: output size of ?profile=hd-crt (alias crt-hd): "1080i" (default, 1920x1080 interlaced 29.97 fps), "720p" (1280x720, 59.94 fps) or "480p" (720x480 16:9, 29.97 fps).</summary>
        public string HdCrtResolutionMode
        {
            get { return _hdCrtResolutionMode; }
            set { _hdCrtResolutionMode = RightBack.Core.LiveTv.HdCrtProfile.FormatMode(RightBack.Core.LiveTv.HdCrtProfile.ParseMode(value)); }
        }

        /// <summary>v1.7.0: never scale a standard-definition source (576 lines or fewer) above its own size on ?profile=hd-crt. Default false since v1.7.1 (4:3 SD is scaled cleanly to full height with pillarbox bars); turn on to keep SD at its own size.</summary>
        public bool HdCrtAvoidUpscalingSd { get; set; } = false;

        /// <summary>v1.7.0: also decode Live TV video on the GPU (-hwaccel cuda / qsv / vaapi) when the effective hardware mode is NVENC, QSV or VAAPI. Falls back to software decode on failure. Default true.</summary>
        public bool LiveTvEnableHardwareDecode { get; set; } = true;

        /// <summary>v1.7.0: let the overnight Filler converter use the GPU (NVENC, QSV or VAAPI, chosen by LiveTvHardwareAccelMode) and fall back to libx264. Default true.</summary>
        public bool FillerConvertUseHardwareAccel { get; set; } = true;

        /// <summary>The HD CRT settings as the Core type.</summary>
        public RightBack.Core.LiveTv.HdCrtSettings GetHdCrtSettings()
        {
            return new RightBack.Core.LiveTv.HdCrtSettings
            {
                Mode = RightBack.Core.LiveTv.HdCrtProfile.ParseMode(_hdCrtResolutionMode),
                AvoidUpscalingSd = HdCrtAvoidUpscalingSd
            };
        }

        // ---- v1.8.0: Filler loudness control ----

        /// <summary>v1.8.0: level the audio of Live TV filler segments (commercials, bumpers, idents, sign-offs) as FillerLevelingMode says. Default true.</summary>
        public bool EnableFillerLoudnessNormalization { get; set; } = true;

        private string _fillerLevelingMode = "cap";

        /// <summary>
        /// "cap" (default): clips keep their own loudness and only steps larger than FillerMaxJumpDb are reduced.
        /// "match": every clip is brought to FillerTargetLufs.
        /// </summary>
        public string FillerLevelingMode
        {
            get { return _fillerLevelingMode; }
            set { _fillerLevelingMode = RightBack.Core.LiveTv.FillerLoudnessFilter.FormatMode(RightBack.Core.LiveTv.FillerLoudnessFilter.ParseMode(value)); }
        }

        private double _fillerMaxJumpDb = RightBack.Core.LiveTv.FillerLoudnessSettings.DefaultMaxJumpDb;

        /// <summary>Largest loudness step in dB between a show and a filler clip, or between two clips, in "cap" mode. Clamped to 0..20 (default 6).</summary>
        public double FillerMaxJumpDb
        {
            get { return _fillerMaxJumpDb; }
            set { _fillerMaxJumpDb = RightBack.Core.LiveTv.FillerLoudnessFilter.ClampMaxJumpDb(value); }
        }

        private double _fillerTargetLufs = RightBack.Core.LiveTv.FillerLoudnessSettings.DefaultTargetLufs;

        /// <summary>v1.8.0: target integrated loudness in LUFS for filler audio, clamped to -30.0..-10.0 (default -16.0).</summary>
        public double FillerTargetLufs
        {
            get { return _fillerTargetLufs; }
            set { _fillerTargetLufs = RightBack.Core.LiveTv.FillerLoudnessFilter.ClampTargetLufs(value); }
        }

        private double _fillerVolumeDb = RightBack.Core.LiveTv.FillerLoudnessSettings.DefaultVolumeDb;

        /// <summary>v1.8.0: extra relative volume trim in dB for Live TV filler segments, clamped to -12.0..+6.0 (default -2.0 dB so loud commercials never blast over shows).</summary>
        public double FillerVolumeDb
        {
            get { return _fillerVolumeDb; }
            set { _fillerVolumeDb = RightBack.Core.LiveTv.FillerLoudnessFilter.ClampVolumeDb(value); }
        }

        /// <summary>v1.8.0: apply loudnorm when the overnight Filler converter re-encodes audio. Never forces remux-only clips to re-encode. Default true.</summary>
        public bool FillerConvertNormalizeAudio { get; set; } = true;

        /// <summary>The v1.8.0 filler loudness settings as the Core type.</summary>
        public RightBack.Core.LiveTv.FillerLoudnessSettings GetFillerLoudnessSettings()
        {
            return new RightBack.Core.LiveTv.FillerLoudnessSettings
            {
                EnableFillerLoudnessNormalization = EnableFillerLoudnessNormalization,
                LevelingMode = RightBack.Core.LiveTv.FillerLoudnessFilter.ParseMode(FillerLevelingMode),
                FillerMaxJumpDb = FillerMaxJumpDb,
                FillerTargetLufs = FillerTargetLufs,
                FillerVolumeDb = FillerVolumeDb,
                FillerConvertNormalizeAudio = FillerConvertNormalizeAudio
            };
        }

        // ---- Overnight filler checks: title cards, show promos, loudness ----

        /// <summary>Find filler clips with a still Periscope Film title card at the start or end and tag them. Nothing else is changed. Default false (opt-in).</summary>
        public bool EnableFillerCardCheck { get; set; } = false;

        /// <summary>Find promos for one show or movie and tag them promo-for:&lt;title&gt;. Default false (opt-in).</summary>
        public bool EnableFillerPromoTagging { get; set; } = false;

        /// <summary>Measure filler clips ahead of time for the "cap" leveling mode. Default false (opt-in).</summary>
        public bool EnableFillerLoudnessScan { get; set; } = false;

        private int _fillerJobsHour = 1;

        /// <summary>Hour (0-23, server local time) the three filler checks start. Used only when Emby first registers the tasks.</summary>
        public int FillerJobsHour
        {
            get { return _fillerJobsHour; }
            set { _fillerJobsHour = Math.Max(0, Math.Min(23, value)); }
        }

        private int _fillerJobsStopHour = 7;

        /// <summary>No new clip is started after this hour (0-23).</summary>
        public int FillerJobsStopHour
        {
            get { return _fillerJobsStopHour; }
            set { _fillerJobsStopHour = Math.Max(0, Math.Min(23, value)); }
        }

        private int _fillerJobsMaxClipsPerNight = 300;

        /// <summary>Limit for each of the three checks. Clamped to 1-5000.</summary>
        public int FillerJobsMaxClipsPerNight
        {
            get { return _fillerJobsMaxClipsPerNight; }
            set { _fillerJobsMaxClipsPerNight = Math.Max(1, Math.Min(5000, value)); }
        }

        private int _fillerJobsPauseSeconds = 2;

        /// <summary>Rest for the disk after every clip. Clamped to 0-60.</summary>
        public int FillerJobsPauseSeconds
        {
            get { return _fillerJobsPauseSeconds; }
            set { _fillerJobsPauseSeconds = Math.Max(0, Math.Min(60, value)); }
        }

        // ---- v1.5 programming: marathons, clock-aligned break pacing, filler cooldown, break fallback, holidays ----

        private int _marathonBlockSize = 1;

        /// <summary>v1.5: default episodes per marathon block on virtual channels. 1 (default) = normal single episodes; 2-6 = that many in a row of one series. A channel or daypart can override it.</summary>
        public int MarathonBlockSize
        {
            get { return _marathonBlockSize; }
            set { _marathonBlockSize = Math.Max(1, Math.Min(6, value)); }
        }

        private int _clockAlignMinutes;

        /// <summary>v1.5: clock-aligned break pacing grid in minutes: 0 = off (default), 15, 30 or 60. The next program starts on the :00 / :30 line of the schedule time zone.</summary>
        public int ClockAlignMinutes
        {
            get { return _clockAlignMinutes; }
            set { _clockAlignMinutes = RightBack.Core.LiveTv.ClockAlignPacer.NormalizeAlignMinutes(value); }
        }

        private int _clockAlignMaxPadMinutes = 15;

        /// <summary>v1.5: longest pad allowed to reach the next grid line, in minutes (1-60). A longer wait is skipped so a short show is never stretched into a long slot.</summary>
        public int ClockAlignMaxPadMinutes
        {
            get { return _clockAlignMaxPadMinutes; }
            set { _clockAlignMaxPadMinutes = Math.Max(1, Math.Min(60, value)); }
        }

        private int _fillerCooldownCount = 5;

        /// <summary>v1.5: a commercial is not repeated until this many other clips have played (0-50, default 5). 0 = off. Relaxes by itself when the filler library is smaller.</summary>
        public int FillerCooldownCount
        {
            get { return _fillerCooldownCount; }
            set { _fillerCooldownCount = Math.Max(0, Math.Min(50, value)); }
        }

        private int _fillerCooldownMinutes;

        /// <summary>v1.5: a commercial is not repeated for this many minutes of schedule time (0-720). 0 (default) = use the clip count only.</summary>
        public int FillerCooldownMinutes
        {
            get { return _fillerCooldownMinutes; }
            set { _fillerCooldownMinutes = Math.Max(0, Math.Min(720, value)); }
        }

        private double _fillerEraWeight = 2.0;

        /// <summary>v1.5: how much more often clips from the channel's decade are picked (1-10, default 2). 1 = no preference.</summary>
        public double FillerEraWeight
        {
            get { return _fillerEraWeight; }
            set { _fillerEraWeight = Math.Max(1.0, Math.Min(10.0, value)); }
        }

        private int _unscannedFallbackBreakIntervalMinutes;

        /// <summary>v1.5: fixed mid-roll break interval for episodes the overnight scanner has not scanned yet. 0 (default) = off, otherwise 5-30 minutes.</summary>
        public int UnscannedFallbackBreakIntervalMinutes
        {
            get { return _unscannedFallbackBreakIntervalMinutes; }
            set { _unscannedFallbackBreakIntervalMinutes = RightBack.Core.LiveTv.UnscannedBreakFallback.NormalizeInterval(value); }
        }

        private int _unscannedFallbackMinDurationMinutes = RightBack.Core.LiveTv.UnscannedBreakFallback.DefaultMinDurationMinutes;

        /// <summary>v1.5: episodes shorter than this never get fallback breaks (5-120, default 12), so short clips are not cut up.</summary>
        public int UnscannedFallbackMinDurationMinutes
        {
            get { return _unscannedFallbackMinDurationMinutes; }
            set { _unscannedFallbackMinDurationMinutes = Math.Max(5, Math.Min(120, value)); }
        }

        /// <summary>v1.5: keep linked multi-part episodes (Part 1 / Part 2, Pt. 1, (1), Part I, IndexNumberEnd) together and in order. Default on.</summary>
        public bool KeepMultiPartEpisodesTogether { get; set; } = true;

        /// <summary>v1.5: master switch for holiday / seasonal date overrides. Default on; nothing changes until holiday rules exist.</summary>
        public bool EnableHolidayOverrides { get; set; } = true;

        /// <summary>v1.5: global holiday / seasonal rules as a JSON array (name, startMonth, startDay, endMonth, endDay, tagKeywords, programKeywords, fillerKeywords, priority, enabled). Blank = none.</summary>
        public string HolidayOverridesJson { get; set; } = string.Empty;

        /// <summary>Owner channel choices for automatic matching, as a JSON array of key, channelId, and title. Blank = automatic only.</summary>
        public string ChannelMatchOverridesJson { get; set; } = string.Empty;

        // ---- v1.6: FieldStation42 export / sync ----

        /// <summary>v1.6: full path of FieldStation42's confs folder when it is reachable from this server (a mounted share). Blank = preview and download only; Sync is refused.</summary>
        public string Fs42ConfDirectory { get; set; } = string.Empty;

        /// <summary>v1.6: folder (relative to the FieldStation42 install) that holds one sub-folder of content per station. Default "content".</summary>
        public string Fs42ContentRoot { get; set; } = "content";

        /// <summary>v1.6: FieldStation42 commercial folder (commercial_dir). Default "commercials".</summary>
        public string Fs42CommercialDir { get; set; } = "commercials";

        /// <summary>v1.6: FieldStation42 bump folder (bump_dir). Default "bumps".</summary>
        public string Fs42BumpDir { get; set; } = "bumps";

        /// <summary>v1.6: video FieldStation42 plays at sign-off (sign_off_video). Blank = left out of the config.</summary>
        public string Fs42SignOffVideo { get; set; } = string.Empty;

        /// <summary>v1.6: video / test pattern FieldStation42 shows while off the air (off_air_video). Blank = left out of the config.</summary>
        public string Fs42OffAirVideo { get; set; } = string.Empty;

        private int _fs42ScheduleIncrement = 30;

        /// <summary>v1.6: FieldStation42 schedule_increment in minutes: 30 (default) or 60.</summary>
        public int Fs42ScheduleIncrement
        {
            get { return _fs42ScheduleIncrement; }
            set { _fs42ScheduleIncrement = value == 60 ? 60 : 30; }
        }

        /// <summary>v1.8.0: Base URL of FieldStation42's Station Configuration API (e.g. "http://localhost:4242"). Blank = Station API push disabled.</summary>
        public string Fs42ApiBaseUrl { get; set; } = string.Empty;

        /// <summary>v1.8.0: Optional API key sent in the X-API-Key header to FieldStation42's Station API. Never logged or exported in channel packs.</summary>
        public string Fs42ApiKey { get; set; } = string.Empty;

        /// <summary>Cable provider chosen for the Classic Cable preset dial (v1.2.1), for example "optimum-hudson". Blank = the home market's default provider.</summary>
        public string CableProviderId { get; set; } = string.Empty;

        /// <summary>Optional JSON array of M3U renumbering proxy sources. Blank means no proxy sources.</summary>
        public string M3uProxySourcesJson { get; set; } = string.Empty;

        // ---- Curated FAST/IPTV Catalog, Stream Health & Combined Client API (v1.1) ----

        /// <summary>
        /// Comma-separated list (or JSON array) of curated FAST/IPTV catalog source IDs opted into by the user.
        /// Blank by default on fresh installs so users choose only the sources they want.
        /// Custom M3uProxySourcesJson entries always take precedence over catalog defaults for the same ID.
        /// </summary>
        public string EnabledCatalogSourceIds { get; set; } = string.Empty;

        /// <summary>Enables the periodic stream health verification scheduled task. Default true.</summary>
        public bool EnablePeriodicStreamHealthCheck { get; set; } = true;

        private int _streamHealthCheckIntervalHours = 6;

        /// <summary>Interval in hours between periodic stream health checks. Default 6, clamped to 1-168.</summary>
        public int StreamHealthCheckIntervalHours
        {
            get { return _streamHealthCheckIntervalHours; }
            set { _streamHealthCheckIntervalHours = Math.Max(1, Math.Min(168, value)); }
        }

        private int _streamHealthFailureThreshold = 2;

        /// <summary>Consecutive failed probes required before a stream is marked Offline. Default 2, clamped to 1-10.</summary>
        public int StreamHealthFailureThreshold
        {
            get { return _streamHealthFailureThreshold; }
            set { _streamHealthFailureThreshold = Math.Max(1, Math.Min(10, value)); }
        }

        /// <summary>When enabled, streams marked Offline are automatically excluded from /Proxy/m3u and /Combined/channels.m3u.</summary>
        public bool AutoHideOfflineStreams { get; set; }

        /// <summary>When true, proxy channels are limited to English unless a custom allowlist is also set. Default false.</summary>
        public bool ProxyLanguageEnglishOnly { get; set; }

        /// <summary>Comma-separated allowed proxy channel languages (ISO 639-1/2 or display names). Blank allows every language unless English-only is on.</summary>
        public string ProxyLanguageAllowedLanguages { get; set; } = string.Empty;

        private bool _proxyLanguageIncludeUnknown = true;
        private bool _proxyLanguageIncludeUnknownSet;

        /// <summary>When true (default), proxy channels with unknown language stay enabled. Missing values stay true so upgrades do not hide channels.</summary>
        public bool ProxyLanguageIncludeUnknown
        {
            get { return _proxyLanguageIncludeUnknownSet ? _proxyLanguageIncludeUnknown : true; }
            set { _proxyLanguageIncludeUnknown = value; _proxyLanguageIncludeUnknownSet = true; }
        }

        /// <summary>JSON array of per-channel proxy overrides: [{"sourceId":"pluto","key":"pluto|tvg-id","enabled":false}]. Explicit overrides win over the language filter.</summary>
        public string ProxyChannelOverridesJson { get; set; } = string.Empty;

        /// <summary>JSON array of persisted proxy channel language tags. User overrides are never auto-replaced.</summary>
        public string ProxyChannelLanguageTagsJson { get; set; } = string.Empty;

        private bool _proxyLanguageAutoTagUntagged = true;
        private bool _proxyLanguageAutoTagUntaggedSet;

        /// <summary>When true (default), setup and bulk detect persist language tags for channels missing metadata. Missing values stay true.</summary>
        public bool ProxyLanguageAutoTagUntagged
        {
            get { return _proxyLanguageAutoTagUntaggedSet ? _proxyLanguageAutoTagUntagged : true; }
            set { _proxyLanguageAutoTagUntagged = value; _proxyLanguageAutoTagUntaggedSet = true; }
        }

        private int _streamHealthMaxConcurrency = 4;

        /// <summary>Maximum concurrent HTTP probes during stream health checks. Default 4, clamped to 1-16.</summary>
        public int StreamHealthMaxConcurrency
        {
            get { return _streamHealthMaxConcurrency; }
            set { _streamHealthMaxConcurrency = Math.Max(1, Math.Min(16, value)); }
        }

        /// <summary>When enabled, the combined lineup deduplicates FAST channels with matching names across sources.</summary>
        public bool EnableCombinedChannelDeduplication { get; set; }

        /// <summary>
        /// Opt-in multi-source merge: canonical channel groups, sports tags, collision-safe tvg-ids,
        /// and safer de-duplication. Default false so blank settings keep the current combined feed.
        /// </summary>
        public bool EnableCombinedSourceMerge { get; set; }

        /// <summary>
        /// Comma-separated proxy source ids. Earlier ids win when combined-source merge de-duplicates
        /// and health / EPG are equal. Blank keeps the configured source list order.
        /// </summary>
        public string CombinedSourcePreferenceOrder { get; set; } = string.Empty;

        /// <summary>
        /// Opt-in remux of proxied MPEG-TS streams into HLS with stream copy. Default false so
        /// blank settings keep upstream URLs unchanged. WBRB channels already have native HLS.
        /// </summary>
        public bool EnableMpegTsHlsRemux { get; set; }

        /// <summary>
        /// When MPEG-TS HLS remux is on, advertise remuxed proxy channels on /RightBack/Client/Lineup
        /// with HlsPath and HlsUrl so a native client can open the remux playlist directly.
        /// Default true. Turn off to keep remux M3U URLs without enabling client standby prewarming.
        /// </summary>
        public bool AdvertiseRemuxDirectHls { get; set; } = true;

        // ---- v1.9.0: First-Run Setup Wizard, Local Weather, Rolling TV Guide, CEA-608 Captions ----

        /// <summary>v1.9.0: true after the First-Run Setup Wizard has been completed or dismissed.</summary>
        public bool HasCompletedSetupWizard { get; set; } = false;

        /// <summary>v1.9.0: target display profile chosen in the Setup Wizard ("modern-hd", "sd-crt", "hd-crt", "mixed").</summary>
        public string SetupWizardDisplayProfile { get; set; } = "modern-hd";

        /// <summary>v1.9.0: enable free NOAA/NWS (api.weather.gov) local weather data for DefaultZipCode. Default false (opt-in).</summary>
        public bool EnableLocalWeather { get; set; } = false;

        private int _weatherRefreshMinutes = RightBack.Core.Weather.LocalWeatherService.DefaultRefreshMinutes;

        /// <summary>v1.9.0: NWS weather forecast cache TTL in minutes, clamped to 5..240 (default 30).</summary>
        public int WeatherRefreshMinutes
        {
            get { return _weatherRefreshMinutes; }
            set { _weatherRefreshMinutes = RightBack.Core.Weather.LocalWeatherService.ClampRefreshMinutes(value); }
        }

        /// <summary>v1.9.0: expose a dedicated retro "Local on the 8s" Weather virtual channel (weather-local). Default false.</summary>
        public bool EnableWeatherChannel { get; set; } = false;

        /// <summary>v1.9.0: preferred channel number for the Local Weather channel (default "36", auto-shifted if taken).</summary>
        public string WeatherChannelNumber { get; set; } = RightBack.Core.Weather.WeatherSlideRenderer.DefaultWeatherChannelNumber;

        /// <summary>v1.9.0: allow short Local Weather bumpers during commercial breaks when Local Weather is enabled. Default false.</summary>
        public bool EnableWeatherBumpers { get; set; } = false;

        /// <summary>v1.9.0: expose a rolling Prevue / TV-Guide synthetic virtual channel (tv-guide). Default false.</summary>
        public bool EnableTvGuideChannel { get; set; } = false;

        /// <summary>v1.9.0: preferred channel number for the TV Guide channel (default "99", auto-shifted if taken).</summary>
        public string TvGuideChannelNumber { get; set; } = RightBack.Core.LiveTv.TvGuideChannelBuilder.DefaultChannelNumber;

        /// <summary>v1.9.0: display name for the TV Guide channel (default "TV Guide").</summary>
        public string TvGuideChannelName { get; set; } = RightBack.Core.LiveTv.TvGuideChannelBuilder.DefaultChannelName;

        /// <summary>v1.9.0: opt-in ATSC A/53 CEA-608/708 closed-caption pass-through (-a53cc 1 on libx264/NVENC + caption stream copy). Default false.</summary>
        public bool EnableClosedCaptions608 { get; set; } = false;

        // ---- v1.9.1: OSD Theme & Era-Authentic Weather Channel Themes ----

        private string _osdTheme = RightBack.Core.Weather.WeatherChannelThemeResolver.DefaultOsdTheme;

        /// <summary>v1.9.1: selected OSD visual era theme (80s-crt, 90s-cable, 2000s-digital, modern-hd, monochrome). Default 90s-cable.</summary>
        public string OsdTheme
        {
            get { return _osdTheme; }
            set { _osdTheme = RightBack.Core.Weather.WeatherChannelThemeResolver.NormalizeOsdTheme(value); }
        }

        private string _weatherThemeMode = RightBack.Core.Weather.WeatherChannelThemeResolver.ModeAuto;

        /// <summary>v1.9.1: Weather Channel era theme mode ("auto" follows OsdTheme, or explicit weatherstar-3000, weatherstar-4000, intellistar, modern-hd).</summary>
        public string WeatherThemeMode
        {
            get { return _weatherThemeMode; }
            set { _weatherThemeMode = RightBack.Core.Weather.WeatherChannelThemeResolver.NormalizeWeatherThemeMode(value); }
        }

        // ---- v1.13.0: opt-in broadcast overlays and GPU overlay compositing ----

        /// <summary>v1.13.0: master switch for Now/Next banners, the weather ticker, and GPU overlay compositing. Default false.</summary>
        public bool EnableLiveTvBroadcastOverlays { get; set; } = false;

        /// <summary>v1.13.0: Now/Next lower-third at show start and when returning from a break. Default false.</summary>
        public bool EnableNowNextLowerThird { get; set; } = false;

        private int _nowNextOverlaySeconds = RightBack.Core.LiveTv.LiveTvOverlaySettings.DefaultNowNextSeconds;

        /// <summary>v1.13.0: Now/Next banner duration in seconds (3-20, default 8).</summary>
        public int NowNextOverlaySeconds
        {
            get { return _nowNextOverlaySeconds; }
            set { _nowNextOverlaySeconds = Math.Max(RightBack.Core.LiveTv.LiveTvOverlaySettings.MinNowNextSeconds, Math.Min(RightBack.Core.LiveTv.LiveTvOverlaySettings.MaxNowNextSeconds, value <= 0 ? RightBack.Core.LiveTv.LiveTvOverlaySettings.DefaultNowNextSeconds : value)); }
        }

        /// <summary>v1.13.0: weather / alert ticker. Needs EnableLocalWeather. Default false.</summary>
        public bool EnableWeatherTickerOverlay { get; set; } = false;

        private int _weatherTickerOverlaySeconds = RightBack.Core.LiveTv.LiveTvOverlaySettings.DefaultWeatherTickerSeconds;

        /// <summary>v1.13.0: weather ticker duration in seconds (4-30, default 12).</summary>
        public int WeatherTickerOverlaySeconds
        {
            get { return _weatherTickerOverlaySeconds; }
            set { _weatherTickerOverlaySeconds = Math.Max(RightBack.Core.LiveTv.LiveTvOverlaySettings.MinWeatherTickerSeconds, Math.Min(RightBack.Core.LiveTv.LiveTvOverlaySettings.MaxWeatherTickerSeconds, value <= 0 ? RightBack.Core.LiveTv.LiveTvOverlaySettings.DefaultWeatherTickerSeconds : value)); }
        }

        /// <summary>v1.13.0: composite overlays with overlay_vaapi / overlay_cuda / overlay_qsv / overlay_vulkan when available. Default false. CPU overlay is used when this is off or a GPU filter fails.</summary>
        public bool EnableGpuOverlayCompositing { get; set; } = false;

        private string _liveTvOverlayGpuBackend = RightBack.Core.LiveTv.LiveTvOverlaySettings.BackendAuto;

        /// <summary>v1.13.0: Auto, Software, Vaapi, Cuda, Qsv or Vulkan. Default Auto.</summary>
        public string LiveTvOverlayGpuBackend
        {
            get { return _liveTvOverlayGpuBackend; }
            set { _liveTvOverlayGpuBackend = RightBack.Core.LiveTv.LiveTvOverlaySettings.NormalizeBackend(value); }
        }

        /// <summary>The v1.13.0 overlay settings as the Core type. Weather ticker stays off unless local weather is enabled.</summary>
        public RightBack.Core.LiveTv.LiveTvOverlaySettings GetLiveTvOverlaySettings()
        {
            return new RightBack.Core.LiveTv.LiveTvOverlaySettings
            {
                Enabled = EnableLiveTvBroadcastOverlays,
                EnableNowNextLowerThird = EnableNowNextLowerThird,
                NowNextSeconds = NowNextOverlaySeconds,
                EnableWeatherTicker = EnableWeatherTickerOverlay && EnableLocalWeather,
                WeatherTickerSeconds = WeatherTickerOverlaySeconds,
                EnableGpuOverlayCompositing = EnableGpuOverlayCompositing,
                GpuBackend = LiveTvOverlayGpuBackend
            };
        }

        /// <summary>v1.9.1: resolves the active Weather Channel era theme from WeatherThemeMode + OsdTheme (with optional request overrides).</summary>
        public RightBack.Core.Weather.WeatherChannelThemeDefinition GetResolvedWeatherTheme(string overrideMode = null, string overrideOsdTheme = null)
        {
            return RightBack.Core.Weather.WeatherChannelThemeResolver.Resolve(
                string.IsNullOrWhiteSpace(overrideMode) ? WeatherThemeMode : overrideMode,
                string.IsNullOrWhiteSpace(overrideOsdTheme) ? OsdTheme : overrideOsdTheme);
        }

        // ---- Library Optimizer (optional scheduled task) ----

        /// <summary>Enable the optional Library Optimizer scheduled task. Off by default.</summary>
        public bool EnableLibraryOptimizerTask { get; set; } = false;

        /// <summary>Library names selected by the admin for Library Optimizer audits and optional conversions (Filler library is always skipped).</summary>
        public List<string> LibraryOptimizerLibraries { get; set; } = new List<string>();

        /// <summary>Separate switch to allow Library Optimizer conversions of flagged files. Off by default.</summary>
        public bool LibraryOptimizerEnableConvert { get; set; } = false;

        /// <summary>Dry-run mode for Library Optimizer conversions: plans and logs commands without modifying files. On by default.</summary>
        public bool LibraryOptimizerDryRun { get; set; } = true;

        private int _libraryOptimizerMaxItemsPerNight = 5;

        /// <summary>Maximum flagged files converted per scheduled run (1-100, default 5).</summary>
        public int LibraryOptimizerMaxItemsPerNight
        {
            get { return _libraryOptimizerMaxItemsPerNight; }
            set { _libraryOptimizerMaxItemsPerNight = Math.Max(1, Math.Min(100, value)); }
        }

        private string _libraryOptimizerVideoCodec = "hevc";

        /// <summary>Target video codec for Library Optimizer conversions: "hevc" (default) or "h264".</summary>
        public string LibraryOptimizerVideoCodec
        {
            get { return _libraryOptimizerVideoCodec; }
            set { _libraryOptimizerVideoCodec = RightBack.Core.Encoding.LibraryOptimizerAuditor.FormatVideoCodec(RightBack.Core.Encoding.LibraryOptimizerAuditor.ParseVideoCodec(value)); }
        }

        private string _libraryOptimizerAudioCodec = "aac";

        /// <summary>Fallback audio codec when source audio is not already AAC or AC-3: "aac" (default) or "ac3".</summary>
        public string LibraryOptimizerAudioCodec
        {
            get { return _libraryOptimizerAudioCodec; }
            set { _libraryOptimizerAudioCodec = RightBack.Core.Encoding.LibraryOptimizerAuditor.FormatAudioCodec(RightBack.Core.Encoding.LibraryOptimizerAuditor.ParseAudioCodec(value)); }
        }

        private int _libraryOptimizerBackupRetentionDays = 7;

        /// <summary>Days to keep original files as backups after verified replacement before cleanup (0-365, default 7).</summary>
        public int LibraryOptimizerBackupRetentionDays
        {
            get { return _libraryOptimizerBackupRetentionDays; }
            set { _libraryOptimizerBackupRetentionDays = Math.Max(0, Math.Min(365, value)); }
        }

        private int _libraryOptimizerHour = 3;

        /// <summary>Default local hour (0-23, default 3 AM) for the Library Optimizer scheduled task trigger.</summary>
        public int LibraryOptimizerHour
        {
            get { return _libraryOptimizerHour; }
            set { _libraryOptimizerHour = Math.Max(0, Math.Min(23, value)); }
        }

        // ---- Baked-in bars (optional scheduled task) ----

        /// <summary>Find videos with bars in the picture itself and tag confirmed ones BakedBars. Off by default.</summary>
        public bool EnableBakedBarsTask { get; set; } = false;

        /// <summary>Libraries to check. Empty = all. The Filler library is always skipped.</summary>
        public List<string> BakedBarsLibraries { get; set; } = new List<string>();

        /// <summary>Separate switch: crop videos that have the BakedBars tag. Off by default.</summary>
        public bool BakedBarsEnableCrop { get; set; } = false;

        /// <summary>Only log what would be cropped. On by default. Tagging is not affected.</summary>
        public bool BakedBarsDryRun { get; set; } = true;

        private int _bakedBarsMaxScansPerNight = 200;

        /// <summary>Most videos checked for bars per run (1-5000, default 200).</summary>
        public int BakedBarsMaxScansPerNight
        {
            get { return _bakedBarsMaxScansPerNight; }
            set { _bakedBarsMaxScansPerNight = Math.Max(1, Math.Min(5000, value)); }
        }

        private int _bakedBarsMaxCropsPerNight = 3;

        /// <summary>Most videos cropped per run (1-100, default 3).</summary>
        public int BakedBarsMaxCropsPerNight
        {
            get { return _bakedBarsMaxCropsPerNight; }
            set { _bakedBarsMaxCropsPerNight = Math.Max(1, Math.Min(100, value)); }
        }

        private int _bakedBarsHour = 2;

        /// <summary>Local start hour (0-23, default 2 AM), used when Emby first registers the task.</summary>
        public int BakedBarsHour
        {
            get { return _bakedBarsHour; }
            set { _bakedBarsHour = Math.Max(0, Math.Min(23, value)); }
        }

        private int _bakedBarsStopHour = 7;

        /// <summary>No new video is started after this local hour (0-23, default 7 AM).</summary>
        public int BakedBarsStopHour
        {
            get { return _bakedBarsStopHour; }
            set { _bakedBarsStopHour = Math.Max(0, Math.Min(23, value)); }
        }

        private double _bakedBarsMinBarPercent = 2.5;

        /// <summary>Smallest bar on each side, in percent of the frame (2.5-20, default 2.5, the same as RightBack TV).</summary>
        public double BakedBarsMinBarPercent
        {
            get { return _bakedBarsMinBarPercent; }
            set { _bakedBarsMinBarPercent = double.IsNaN(value) ? 2.5 : Math.Max(2.5, Math.Min(20, value)); }
        }

        /// <summary>Skip crops that make no difference on a 16:9 screen, such as black letterbox bars of a widescreen movie. Off by default.</summary>
        public bool BakedBarsOnlyVisible { get; set; } = false;

        private string _bakedBarsVideoCodec = "auto";

        /// <summary>"auto" (keep H.264 or HEVC, H.264 for anything else), "h264" or "hevc". 10-bit video is always HEVC.</summary>
        public string BakedBarsVideoCodec
        {
            get { return _bakedBarsVideoCodec; }
            set { _bakedBarsVideoCodec = RightBack.Core.Encoding.BakedBarCropper.NormalizeCodecSetting(value); }
        }

        private int _bakedBarsCrf = 18;

        /// <summary>Picture quality of the cropped file (CRF 12-28, lower = better and larger, default 18).</summary>
        public int BakedBarsCrf
        {
            get { return _bakedBarsCrf; }
            set { _bakedBarsCrf = Math.Max(12, Math.Min(28, value)); }
        }
    }
}
