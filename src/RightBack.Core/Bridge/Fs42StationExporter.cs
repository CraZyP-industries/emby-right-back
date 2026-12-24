using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using RightBack.Core.LiveTv;

namespace RightBack.Core.Bridge
{
    /// <summary>Settings for the FieldStation42 station config export (v1.6).</summary>
    public sealed class Fs42ExportOptions
    {
        /// <summary>Folder (relative to the FS42 install) that holds one sub-folder per station, e.g. "content" gives content/nickelodeon.</summary>
        public string ContentRoot { get; set; } = "content";

        public string CommercialDir { get; set; } = "commercials";

        public string BumpDir { get; set; } = "bumps";

        /// <summary>Video played at sign-off (the intro of a sign-off sequence). Blank = none is written.</summary>
        public string SignOffVideo { get; set; }

        /// <summary>Video or test pattern shown while off the air (the loop at the end of a sign-off sequence). Blank = none is written.</summary>
        public string OffAirVideo { get; set; }

        /// <summary>FieldStation42 schedule_increment in minutes (30 or 60). Other values become 30.</summary>
        public int ScheduleIncrement { get; set; } = 30;

        /// <summary>Marathon block size used by channels that do not set their own (1 = no marathons).</summary>
        public int DefaultMarathonBlockSize { get; set; } = 1;

        /// <summary>Global holiday rules that apply to every channel that allows them.</summary>
        public IList<HolidayOverrideRule> GlobalHolidays { get; set; }

        /// <summary>Only these channel ids (blank = every enabled channel).</summary>
        public ICollection<string> OnlyChannelIds { get; set; }

        /// <summary>Written into the files so a later sync knows WBRB made them.</summary>
        public string GeneratorVersion { get; set; } = "1.8.0";

        /// <summary>v1.8.0: Base URL of this Emby server (e.g. "http://emby:8096") used when building FS42 streaming station HLS URLs.</summary>
        public string EmbyBaseUrl { get; set; } = "http://localhost:8096";

        /// <summary>v1.8.0: Optional Live TV stream profile query value for FS42 streaming stations (e.g. "crt", "hd-crt", "low-power", or blank).</summary>
        public string StreamProfile { get; set; } = "crt";

        /// <summary>v1.8.0: Stream duration hint (minutes) written into FS42 streaming station config (default 30).</summary>
        public int StreamDurationMinutes { get; set; } = 30;
    }

    /// <summary>One contiguous block of the exported weekly grid.</summary>
    public sealed class Fs42ScheduleBlock
    {
        public string Day { get; set; }

        public int StartHour { get; set; }

        /// <summary>Exclusive end hour, 1-24.</summary>
        public int EndHour { get; set; }

        public string Tags { get; set; }

        public string Name { get; set; }

        /// <summary>Marathon play count written on the first slot of the block, or 0.</summary>
        public int MarathonCount { get; set; }
    }

    /// <summary>One station config file ready to drop into FieldStation42's confs folder.</summary>
    public sealed class Fs42StationFile
    {
        public string ChannelId { get; set; }

        public string ChannelName { get; set; }

        public int ChannelNumber { get; set; }

        /// <summary>File name inside confs/, e.g. "nickelodeon.json".</summary>
        public string FileName { get; set; }

        /// <summary>The whole file content (pretty JSON).</summary>
        public string Json { get; set; }

        /// <summary>Folders the user should create under content_dir for the tags the schedule uses.</summary>
        public List<string> ContentFolders { get; set; } = new List<string>();

        public List<Fs42ScheduleBlock> Schedule { get; set; } = new List<Fs42ScheduleBlock>();

        public List<string> Warnings { get; set; } = new List<string>();

        internal Fs42Json.Obj Config { get; set; }
    }

    public sealed class Fs42ExportBundle
    {
        public DateTime GeneratedUtc { get; set; }

        public string GeneratorVersion { get; set; }

        public List<Fs42StationFile> Stations { get; set; } = new List<Fs42StationFile>();

        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>The whole bundle as pretty JSON: generator info, warnings, and for every station its file name, schedule grid, folders and config.</summary>
        public string ToJson()
        {
            var root = new Fs42Json.Obj();
            root.Add("generator", "We'll Be Right Back");
            root.Add("version", GeneratorVersion);
            root.Add("generatedUtc", GeneratedUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            root.Add("stationCount", Stations.Count);
            root.Add("warnings", Fs42Json.StringList(Warnings));
            var list = new List<object>();
            foreach (var s in Stations)
            {
                var o = new Fs42Json.Obj();
                o.Add("fileName", s.FileName);
                o.Add("channelId", s.ChannelId);
                o.Add("channelName", s.ChannelName);
                o.Add("channelNumber", s.ChannelNumber);
                o.Add("contentFolders", Fs42Json.StringList(s.ContentFolders));
                var grid = new List<object>();
                foreach (var b in s.Schedule)
                {
                    var g = new Fs42Json.Obj();
                    g.Add("day", b.Day);
                    g.Add("startHour", b.StartHour);
                    g.Add("endHour", b.EndHour);
                    g.Add("name", b.Name);
                    g.Add("tags", b.Tags);
                    if (b.MarathonCount > 1)
                    {
                        g.Add("marathonCount", b.MarathonCount);
                    }
                    grid.Add(g);
                }
                o.Add("schedule", grid);
                o.Add("warnings", Fs42Json.StringList(s.Warnings));
                o.Add("config", s.Config);
                list.Add(o);
            }
            root.Add("stations", list);
            return Fs42Json.Write(root);
        }
    }

    /// <summary>
    /// Maps WBRB virtual channels to FieldStation42 station configs (confs/&lt;station&gt;.json, top-level station_conf).
    /// Dayparts become the weekly hour grid (monday ... sunday, hour slots with tags), the sign-off window becomes off-air hours,
    /// sign-off videos and holiday rules map to sign_off_video / off_air_video and date_overrides, marathons to the slot's marathon block.
    /// Pure and deterministic: no files, no clock (the caller passes the time).
    /// </summary>
    public static class Fs42StationExporter
    {
        public static readonly string[] DayNames = { "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday" };

        /// <summary>
        /// v1.8.0: Builds FieldStation42 "streaming" station configs (network_type: "streaming", streams[].url pointing at
        /// WBRB's HLS live.m3u8 endpoint). Matches FS42's current Station Config schema and Station Configuration API (:4242).
        /// </summary>
        public static Fs42ExportBundle BuildStreamingBundle(IEnumerable<VirtualChannelDefinition> channels, Fs42ExportOptions options, DateTime generatedUtc)
        {
            return BuildInternal(channels, options, generatedUtc, streaming: true);
        }

        public static Fs42ExportBundle Build(IEnumerable<VirtualChannelDefinition> channels, Fs42ExportOptions options, DateTime generatedUtc)
        {
            return BuildInternal(channels, options, generatedUtc, streaming: false);
        }

        private static Fs42ExportBundle BuildInternal(IEnumerable<VirtualChannelDefinition> channels, Fs42ExportOptions options, DateTime generatedUtc, bool streaming)
        {
            options = options ?? new Fs42ExportOptions();
            var bundle = new Fs42ExportBundle { GeneratedUtc = generatedUtc, GeneratorVersion = options.GeneratorVersion };
            var usedNumbers = new Dictionary<int, string>();
            var usedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int nextFree = 100;
            if (channels != null)
            {
                foreach (var c in channels)
                {
                    if (c == null || !c.Enabled || string.IsNullOrWhiteSpace(c.Id))
                    {
                        continue;
                    }
                    if (options.OnlyChannelIds != null && options.OnlyChannelIds.Count > 0 && !ContainsIgnoreCase(options.OnlyChannelIds, c.Id))
                    {
                        continue;
                    }
                    var file = streaming ? BuildStreamingStation(c, options) : BuildStation(c, options);
                    // Channel numbers must be unique in FieldStation42.
                    int number = file.ChannelNumber;
                    if (number <= 0)
                    {
                        while (usedNumbers.ContainsKey(nextFree)) nextFree++;
                        number = nextFree;
                        file.Warnings.Add("Channel number '" + (c.Number ?? string.Empty) + "' is not a whole number; FieldStation42 needs one, so " + number + " was used.");
                    }
                    else if (usedNumbers.ContainsKey(number))
                    {
                        string was = usedNumbers[number];
                        while (usedNumbers.ContainsKey(nextFree) || nextFree == number) nextFree++;
                        file.Warnings.Add("Channel number " + number + " is already used by '" + was + "'; " + nextFree + " was used here.");
                        number = nextFree;
                    }
                    usedNumbers[number] = c.Name ?? c.Id;
                    file.ChannelNumber = number;
                    file.Config.Set("channel_number", number);
                    string baseName = file.FileName;
                    int dup = 2;
                    while (!usedFiles.Add(file.FileName))
                    {
                        file.FileName = baseName.Substring(0, baseName.Length - ".json".Length) + "-" + (dup++) + ".json";
                    }
                    file.Json = Fs42Json.Write(Wrap(file, options));
                    bundle.Stations.Add(file);
                    foreach (var w in file.Warnings)
                    {
                        bundle.Warnings.Add((c.Name ?? c.Id) + ": " + w);
                    }
                }
            }
            if (bundle.Stations.Count == 0)
            {
                bundle.Warnings.Add("No enabled channels to export.");
            }
            return bundle;
        }

        private static Fs42Json.Obj Wrap(Fs42StationFile file, Fs42ExportOptions options)
        {
            var root = new Fs42Json.Obj();
            root.Add("station_conf", file.Config);
            // Extra top-level key: FieldStation42 reads station_conf only. It lets a later sync tell WBRB files from hand-made ones.
            var meta = new Fs42Json.Obj();
            meta.Add("generator", "We'll Be Right Back " + options.GeneratorVersion);
            meta.Add("channelId", file.ChannelId);
            meta.Add("contentFolders", Fs42Json.StringList(file.ContentFolders));
            root.Add(Fs42ConfSync.MarkerKey, meta);
            return root;
        }

        public static string BuildStreamingHlsUrl(string embyBaseUrl, string channelId, string streamProfile)
        {
            var baseUrl = (embyBaseUrl ?? string.Empty).Trim();
            while (baseUrl.EndsWith("/", StringComparison.Ordinal))
            {
                baseUrl = baseUrl.Substring(0, baseUrl.Length - 1);
            }
            if (baseUrl.Length == 0)
            {
                baseUrl = "http://localhost:8096";
            }
            var profile = LiveTvFfmpegArgs.ParseProfile(streamProfile);
            var query = LiveTvFfmpegArgs.ProfileQueryValue(profile);
            var path = LiveTvHls.BuildPlaylistPath(channelId ?? string.Empty);
            return string.IsNullOrEmpty(query) ? baseUrl + path : baseUrl + path + "?profile=" + query;
        }

        private static Fs42StationFile BuildStreamingStation(VirtualChannelDefinition c, Fs42ExportOptions options)
        {
            var file = new Fs42StationFile { ChannelId = c.Id, ChannelName = c.Name ?? c.Id };
            string slug = VirtualChannelStore.Slug(c.Id) ?? "channel";
            file.FileName = slug + ".json";
            int major;
            file.ChannelNumber = VirtualChannelNumbering.TryParseMajor(c.Number, out major) && major > 0 ? major : 0;

            var conf = new Fs42Json.Obj();
            conf.Add("network_name", c.Name ?? c.Id);
            conf.Add("channel_number", file.ChannelNumber);
            conf.Add("network_type", "streaming");

            var streamObj = new Fs42Json.Obj();
            streamObj.Add("url", BuildStreamingHlsUrl(options.EmbyBaseUrl, c.Id, options.StreamProfile));
            streamObj.Add("duration", Math.Max(1, options.StreamDurationMinutes <= 0 ? 30 : options.StreamDurationMinutes));
            streamObj.Add("title", c.Name ?? c.Id);
            conf.Add("streams", new List<object> { streamObj });

            file.Config = conf;
            return file;
        }

        private static Fs42StationFile BuildStation(VirtualChannelDefinition c, Fs42ExportOptions options)
        {
            var file = new Fs42StationFile { ChannelId = c.Id, ChannelName = c.Name ?? c.Id };
            string slug = VirtualChannelStore.Slug(c.Id) ?? "channel";
            file.FileName = slug + ".json";
            int major;
            file.ChannelNumber = VirtualChannelNumbering.TryParseMajor(c.Number, out major) && major > 0 ? major : 0;

            var conf = new Fs42Json.Obj();
            conf.Add("network_name", c.Name ?? c.Id);
            conf.Add("channel_number", file.ChannelNumber);
            conf.Add("network_type", "standard");
            conf.Add("schedule_increment", options.ScheduleIncrement == 60 ? 60 : 30);
            conf.Add("break_strategy", "standard");
            conf.Add("break_duration", c.BreakTargetSeconds);
            conf.Add("content_dir", JoinPath(options.ContentRoot, slug));
            conf.Add("commercial_dir", options.CommercialDir);
            conf.Add("bump_dir", options.BumpDir);

            if (c.HasSignOffWindow)
            {
                if (!string.IsNullOrWhiteSpace(options.SignOffVideo))
                {
                    conf.Add("sign_off_video", options.SignOffVideo.Trim());
                }
                else
                {
                    file.Warnings.Add("Has a sign-off window but no FieldStation42 sign-off video is set (Fs42SignOffVideo); sign_off_video was left out.");
                }
                if (!string.IsNullOrWhiteSpace(options.OffAirVideo))
                {
                    conf.Add("off_air_video", options.OffAirVideo.Trim());
                }
                else if (c.HasSignOffSequence)
                {
                    file.Warnings.Add("Has a sign-off sequence but no FieldStation42 off-air video is set (Fs42OffAirVideo); off_air_video was left out.");
                }
            }

            var tags = new List<string>();
            BuildWeek(c, options, conf, file, tags);
            BuildDateOverrides(c, options, conf, tags, file);
            file.ContentFolders = tags;
            file.Config = conf;
            return file;
        }

        private static void BuildWeek(VirtualChannelDefinition c, Fs42ExportOptions options, Fs42Json.Obj conf, Fs42StationFile file, List<string> tags)
        {
            // cell[day, hour]: -2 off air, -1 normal programming, >= 0 daypart index
            var cell = new int[7, 24];
            for (int d = 0; d < 7; d++)
            {
                for (int h = 0; h < 24; h++)
                {
                    // 2024-01-01 is a Monday.
                    var local = new DateTimeOffset(2024, 1, 1 + d, h, 0, 0, TimeSpan.Zero);
                    if (c.HasSignOffWindow && DaypartMatcher.InSignOffWindow(c, local))
                    {
                        cell[d, h] = -2;
                    }
                    else
                    {
                        cell[d, h] = c.HasDayparts ? DaypartMatcher.ResolveIndex(c.Dayparts, local) : -1;
                    }
                }
            }
            string channelTag = VirtualChannelStore.Slug(c.Id) ?? "programming";
            for (int d = 0; d < 7; d++)
            {
                var dayObj = new Fs42Json.Obj();
                int hStart = -1;
                for (int h = 0; h <= 24; h++)
                {
                    int v = h < 24 ? cell[d, h] : int.MinValue;
                    int prev = h > 0 ? cell[d, h - 1] : int.MinValue;
                    if (h > 0 && h <= 24 && hStart >= 0 && v != prev)
                    {
                        // close block [hStart, h)
                        AddBlock(file, DayNames[d], hStart, h, prev, c, channelTag, options);
                        hStart = -1;
                    }
                    if (h < 24 && v != -2 && hStart < 0)
                    {
                        hStart = h;
                    }
                }
                foreach (var b in file.Schedule)
                {
                    if (b.Day != DayNames[d])
                    {
                        continue;
                    }
                    for (int h = b.StartHour; h < b.EndHour; h++)
                    {
                        var slot = new Fs42Json.Obj();
                        slot.Add("tags", b.Tags);
                        if (h == b.StartHour && b.MarathonCount > 1)
                        {
                            var m = new Fs42Json.Obj();
                            m.Add("chance", 1.0);
                            m.Add("count", b.MarathonCount);
                            slot.Add("marathon", m);
                        }
                        dayObj.Add(h.ToString(CultureInfo.InvariantCulture), slot);
                    }
                }
                conf.Add(DayNames[d], dayObj);
            }
            foreach (var b in file.Schedule)
            {
                if (!tags.Contains(b.Tags))
                {
                    tags.Add(b.Tags);
                }
            }
        }

        private static void AddBlock(Fs42StationFile file, string day, int start, int end, int cellValue, VirtualChannelDefinition c, string channelTag, Fs42ExportOptions options)
        {
            DaypartRule rule = cellValue >= 0 ? c.Dayparts[cellValue] : null;
            string tag = rule != null ? TagFor(rule, cellValue) : channelTag;
            int size = rule != null && rule.MarathonBlockSize.HasValue ? rule.MarathonBlockSize.Value : (c.MarathonBlockSize ?? options.DefaultMarathonBlockSize);
            file.Schedule.Add(new Fs42ScheduleBlock
            {
                Day = day,
                StartHour = start,
                EndHour = end,
                Tags = tag,
                Name = rule != null ? (rule.Name ?? tag) : c.Name,
                MarathonCount = size >= 2 ? Math.Min(size, 6) : 0
            });
        }

        private static string TagFor(DaypartRule rule, int index)
        {
            string t = FirstSlug(rule.IncludeTags) ?? FirstSlug(rule.IncludeGenres) ?? VirtualChannelStore.Slug(rule.Name);
            return string.IsNullOrEmpty(t) ? "daypart-" + (index + 1).ToString(CultureInfo.InvariantCulture) : t;
        }

        private static string FirstSlug(List<string> list)
        {
            if (list != null)
            {
                foreach (var s in list)
                {
                    var slug = VirtualChannelStore.Slug(s);
                    if (!string.IsNullOrEmpty(slug))
                    {
                        return slug;
                    }
                }
            }
            return null;
        }

        private static void BuildDateOverrides(VirtualChannelDefinition c, Fs42ExportOptions options, Fs42Json.Obj conf, List<string> tags, Fs42StationFile file)
        {
            var rules = new List<HolidayOverrideRule>();
            if (c.HolidayOverrides != null)
            {
                rules.AddRange(c.HolidayOverrides);
            }
            if (c.HolidayOverridesAllowed && options.GlobalHolidays != null)
            {
                rules.AddRange(options.GlobalHolidays);
            }
            if (rules.Count == 0)
            {
                return;
            }
            // Which hours are on the air (sign-off hours stay off the air on holidays too).
            var onAir = new List<int>();
            for (int h = 0; h < 24; h++)
            {
                var local = new DateTimeOffset(2024, 1, 1, h, 0, 0, TimeSpan.Zero);
                if (!(c.HasSignOffWindow && DaypartMatcher.InSignOffWindow(c, local)))
                {
                    onAir.Add(h);
                }
            }
            var overrides = new Fs42Json.Obj();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in rules)
            {
                if (r == null || !r.IsValid || !r.Enabled || string.IsNullOrWhiteSpace(r.Name))
                {
                    continue;
                }
                string key = DateKey(r);
                if (!seenKeys.Add(key))
                {
                    continue;
                }
                string tag = VirtualChannelStore.Slug(r.Name);
                if (string.IsNullOrEmpty(tag))
                {
                    continue;
                }
                var day = new Fs42Json.Obj();
                foreach (var h in onAir)
                {
                    var slot = new Fs42Json.Obj();
                    slot.Add("tags", tag);
                    day.Add(h.ToString(CultureInfo.InvariantCulture), slot);
                }
                overrides.Add(key, day);
                if (!tags.Contains(tag))
                {
                    tags.Add(tag);
                }
            }
            if (overrides.Count > 0)
            {
                conf.Add("date_overrides", overrides);
            }
        }

        /// <summary>"October 31", or "December 24 - January 2" for a range (the year wrap is fine in FieldStation42).</summary>
        public static string DateKey(HolidayOverrideRule r)
        {
            string a = MonthName(r.StartMonth) + " " + r.StartDay.ToString(CultureInfo.InvariantCulture);
            if (r.StartMonth == r.EndMonth && r.StartDay == r.EndDay)
            {
                return a;
            }
            return a + " - " + MonthName(r.EndMonth) + " " + r.EndDay.ToString(CultureInfo.InvariantCulture);
        }

        private static string MonthName(int month)
        {
            return CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(Math.Max(1, Math.Min(12, month)));
        }

        private static string JoinPath(string root, string leaf)
        {
            root = (root ?? string.Empty).Trim().TrimEnd('/', '\\');
            return root.Length == 0 ? leaf : root + "/" + leaf;
        }

        private static bool ContainsIgnoreCase(ICollection<string> set, string value)
        {
            foreach (var s in set)
            {
                if (string.Equals(s, value, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }

    public sealed class Fs42SyncFileResult
    {
        public string FileName { get; set; }

        public string Path { get; set; }

        /// <summary>create, update, unchanged, skipped-foreign, rejected.</summary>
        public string Action { get; set; }

        public string Reason { get; set; }
    }

    public sealed class Fs42SyncResult
    {
        public bool DryRun { get; set; } = true;

        public string ConfDirectory { get; set; }

        /// <summary>Files actually written (always 0 for a dry run).</summary>
        public int Written { get; set; }

        public List<Fs42SyncFileResult> Files { get; set; } = new List<Fs42SyncFileResult>();

        public List<string> Errors { get; set; } = new List<string>();

        public bool Ok => Errors.Count == 0;
    }

    /// <summary>
    /// Writes an export bundle into a FieldStation42 confs folder, safely: DryRun is the default, only plain station file names are accepted,
    /// every path must stay inside the configured folder, the folder is never created, and a file that was not made by WBRB is left alone
    /// unless the caller asks to overwrite it (a .bak copy is kept then).
    /// </summary>
    public static class Fs42ConfSync
    {
        /// <summary>Top-level key that marks a file as written by WBRB.</summary>
        public const string MarkerKey = "_wbrb";

        private static readonly Regex SafeName = new Regex("^[a-z0-9][a-z0-9_-]{0,80}\\.json$", RegexOptions.CultureInvariant);

        public static Fs42SyncResult Sync(Fs42ExportBundle bundle, string confDirectory, bool dryRun = true, bool overwriteForeign = false)
        {
            var result = new Fs42SyncResult { DryRun = dryRun, ConfDirectory = confDirectory };
            string fullDir;
            string dirError = ValidateDirectory(confDirectory, out fullDir);
            if (dirError != null)
            {
                result.Errors.Add(dirError);
                return result;
            }
            result.ConfDirectory = fullDir;
            if (bundle == null || bundle.Stations.Count == 0)
            {
                result.Errors.Add("There are no stations to write.");
                return result;
            }
            foreach (var station in bundle.Stations)
            {
                var item = new Fs42SyncFileResult { FileName = station.FileName };
                result.Files.Add(item);
                string pathError;
                string full = ResolveInside(fullDir, station.FileName, out pathError);
                if (full == null)
                {
                    item.Action = "rejected";
                    item.Reason = pathError;
                    continue;
                }
                item.Path = full;
                try
                {
                    string action;
                    string reason = null;
                    if (File.Exists(full))
                    {
                        if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                        {
                            item.Action = "rejected";
                            item.Reason = "The existing file is a link; links are never followed.";
                            continue;
                        }
                        string existing = File.ReadAllText(full, System.Text.Encoding.UTF8);
                        if (string.Equals(Normalize(existing), Normalize(station.Json), StringComparison.Ordinal))
                        {
                            item.Action = "unchanged";
                            continue;
                        }
                        bool ours = existing.IndexOf("\"" + MarkerKey + "\"", StringComparison.Ordinal) >= 0;
                        if (!ours && !overwriteForeign)
                        {
                            item.Action = "skipped-foreign";
                            item.Reason = "A file with this name already exists and was not made by We'll Be Right Back. Use Overwrite=true to replace it (a .bak copy is kept).";
                            continue;
                        }
                        action = "update";
                        if (!ours)
                        {
                            reason = "Replaced a file that was not made by WBRB; the old one was saved as .bak.";
                        }
                    }
                    else
                    {
                        action = "create";
                    }
                    item.Action = action;
                    item.Reason = reason;
                    if (!dryRun)
                    {
                        if (action == "update" && reason != null)
                        {
                            File.Copy(full, full + ".bak", true);
                        }
                        File.WriteAllText(full, station.Json, new System.Text.UTF8Encoding(false));
                        result.Written++;
                    }
                }
                catch (Exception ex)
                {
                    item.Action = "rejected";
                    item.Reason = "Could not write: " + ex.Message;
                    result.Errors.Add(station.FileName + ": " + ex.Message);
                }
            }
            return result;
        }

        /// <summary>The folder must be a full path, free of .. pieces, not a drive root, and it must already exist.</summary>
        public static string ValidateDirectory(string confDirectory, out string fullPath)
        {
            fullPath = null;
            if (string.IsNullOrWhiteSpace(confDirectory))
            {
                return "No FieldStation42 confs folder is configured (Fs42ConfDirectory). The export preview still works.";
            }
            var raw = confDirectory.Trim();
            if (raw.IndexOf('\0') >= 0 || !Path.IsPathRooted(raw))
            {
                return "The FieldStation42 confs folder must be a full path.";
            }
            foreach (var part in raw.Split('/', '\\'))
            {
                if (part == "..")
                {
                    return "The FieldStation42 confs folder must not contain '..'.";
                }
            }
            string full;
            try
            {
                full = Path.GetFullPath(raw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception)
            {
                return "The FieldStation42 confs folder is not a valid path.";
            }
            if (full.Length == 0 || Path.GetPathRoot(full + Path.DirectorySeparatorChar) == full + Path.DirectorySeparatorChar)
            {
                return "The FieldStation42 confs folder must not be a drive root.";
            }
            if (!Directory.Exists(full))
            {
                return "The FieldStation42 confs folder does not exist: " + full + " (it is never created for you).";
            }
            fullPath = full;
            return null;
        }

        /// <summary>The full path of a plain file name inside the folder, or null with the reason.</summary>
        public static string ResolveInside(string fullDir, string fileName, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(fileName) || !SafeName.IsMatch(fileName))
            {
                error = "Only plain lower-case station file names like 'nickelodeon.json' are accepted.";
                return null;
            }
            string full = Path.GetFullPath(Path.Combine(fullDir, fileName));
            string prefix = fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.Ordinal) || !string.Equals(Path.GetDirectoryName(full), fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.Ordinal))
            {
                error = "The path leaves the FieldStation42 confs folder.";
                return null;
            }
            return full;
        }

        private static string Normalize(string s)
        {
            return (s ?? string.Empty).Replace("\r\n", "\n").TrimEnd();
        }
    }

    /// <summary>Tiny ordered JSON writer (netstandard2.0 has no System.Text.Json and DataContract cannot keep key order).</summary>
    internal static class Fs42Json
    {
        internal sealed class Obj
        {
            private readonly List<KeyValuePair<string, object>> _items = new List<KeyValuePair<string, object>>();

            public int Count => _items.Count;

            public IEnumerable<KeyValuePair<string, object>> Items => _items;

            public void Add(string key, object value)
            {
                _items.Add(new KeyValuePair<string, object>(key, value));
            }

            public void Set(string key, object value)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].Key == key)
                    {
                        _items[i] = new KeyValuePair<string, object>(key, value);
                        return;
                    }
                }
                Add(key, value);
            }
        }

        public static List<object> StringList(IEnumerable<string> values)
        {
            var list = new List<object>();
            if (values != null)
            {
                foreach (var v in values)
                {
                    list.Add(v);
                }
            }
            return list;
        }

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value, int depth)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            var s = value as string;
            if (s != null)
            {
                WriteString(sb, s);
                return;
            }
            if (value is bool)
            {
                sb.Append((bool)value ? "true" : "false");
                return;
            }
            if (value is int)
            {
                sb.Append(((int)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is long)
            {
                sb.Append(((long)value).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (value is double)
            {
                var d = (double)value;
                sb.Append(d == Math.Floor(d) && Math.Abs(d) < 1e9 ? d.ToString("0.0", CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            var obj = value as Obj;
            if (obj != null)
            {
                if (obj.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.Append("{\n");
                int n = 0;
                foreach (var kv in obj.Items)
                {
                    Indent(sb, depth + 1);
                    WriteString(sb, kv.Key);
                    sb.Append(": ");
                    WriteValue(sb, kv.Value, depth + 1);
                    sb.Append(++n < obj.Count ? ",\n" : "\n");
                }
                Indent(sb, depth);
                sb.Append('}');
                return;
            }
            var list = value as List<object>;
            if (list != null)
            {
                if (list.Count == 0)
                {
                    sb.Append("[]");
                    return;
                }
                sb.Append("[\n");
                for (int i = 0; i < list.Count; i++)
                {
                    Indent(sb, depth + 1);
                    WriteValue(sb, list[i], depth + 1);
                    sb.Append(i + 1 < list.Count ? ",\n" : "\n");
                }
                Indent(sb, depth);
                sb.Append(']');
                return;
            }
            WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        private static void Indent(StringBuilder sb, int depth)
        {
            sb.Append(' ', depth * 2);
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                        {
                            sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
