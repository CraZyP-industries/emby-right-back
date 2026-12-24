# We'll Be Right Back

**We'll Be Right Back** is a pure managed C# plugin for Emby and Jellyfin (MIT license). It finds natural commercial-break points in classic TV episodes and movies and saves them as chapter marks in the server database. It never writes into media files. It also serves channel- and decade-aware filler breaks, and connects the library with [FieldStation42](https://github.com/shane-mason/FieldStation42) (CRT / analog broadcast), Nostalgex (HDTV), and direct playback.

## Architecture

- **Emby v1:** one self-contained `RightBack.Emby.dll`. The `RightBack.Core` sources are compiled straight into it, because Emby 4.10+ did not load a separate companion `RightBack.Core.dll` from the plugins folder.
- **Jellyfin v2:** `RightBack.Jellyfin.dll` on .NET 10 for Jellyfin 12.x, plus `RightBack.Core.dll` in the same plugin folder. See [docs/JELLYFIN-V2.md](docs/JELLYFIN-V2.md).
- **`RightBack.Core`:** host-free `netstandard2.0` logic with no Emby or Jellyfin references. Both hosts share channel scheduling, break scanning, filler selection, local lineups, logo generation, and the M3U and XMLTV builders. There are no plans for Plex.

## Features

### Overnight break scanner
- A scheduled task runs daily at a configurable hour (default 3:00 AM, server local time).
- ffmpeg runs at below-normal priority with `-threads 1`, one item at a time.
- Emby's uniform 5-minute auto-chapters are detected and ignored. Intro, credits, and real (disc) chapters are kept.
- Items with real chapters are scanned like any other: break marks are added next to the existing chapters. The old `SkipItemsWithRealChapters` setting is gone, and a saved value is ignored.

### Break detection
- **TV episodes:** black frames, silence, and `scdet` scene cuts are scored together to pick act breaks.
- **Movies:** breaks are spaced at 15-minute targets (configurable), with a ±2-minute snap window. Each target uses three tiers:
  1. the best scored black/silence cue in the window;
  2. otherwise, the nearest `scdet` scene cut in the window;
  3. otherwise, the exact 15-minute mark.

### Snapshots, Undo, and Repair
- **Preview mode is on by default** (`DryRunPreviewOnly = true`). Scans write a preview report and do not change chapters.
- Before the first write, the item's original chapters are saved to a JSON snapshot.
- **Undo** restores the original chapters. **Repair** re-applies the saved break marks, for example after a metadata refresh.

### Filler library and `/Filler/Break`
- Indexes an Emby library named `Filler` (configurable). Folder names give the clip type (`commercial`, `bump`, `signoff`, `offair`, and others), channel, and decade.
- `GET /Filler/Clips` lists clips. `GET /Filler/Break` builds a filled break of a requested length.
- The same commercial is not served again within a 1-hour cooldown (configurable).
- Channel alias matching maps network or call-sign names to the folders that exist. For example, `nbc` or `wnbc` matches `ny_wnbc`, and the same works for `cbs`, `abc`, `fox`, `wwor`, and others. If nothing matches, shared clips are used.

#### Filler pools by tag or collection
By default every channel picks from the whole Filler library. A channel can instead pick its commercials, bumpers and idents by **Emby tag** or **Emby Collection**. Set them per channel on the settings page, or as `fillerPools` in the Channels JSON:

```json
"fillerPools": {
  "commercials": { "tags": ["90s-ads"], "collections": ["Nick Commercials"] },
  "bumpers": { "tags": ["nick-bumper"] },
  "idents": { "collections": ["Nick Idents"] }
}
```

- A clip is in the pool if it has any of the tags or is in any of the collections. Names ignore upper and lower case. Put the tag on the clip itself, not on its folder.
- **Never dead air.** A kind with no pool, or a pool with no usable clips, plays the normal filler. So does a break that no commercial in the pool fits into. The log and the break audit (`empty-filler-pool`) name empty pools.
- A clip already known as a bumper, ident, commercial or sign-off (from its folder or name) only counts as that kind, so one collection can feed all three. Any other clip counts as whatever you picked it for. Promos count as commercials.
- The station folder of a pool clip is ignored, because you chose it for the channel. Decade, `weight:N`, cooldown and holiday rules still apply, and idents are still 45 seconds at most.
- Clips can be in any library. Outside the Filler library only clips up to 5 minutes long are used, so a tag shared with movies does not put a movie in a break.
- **Smart collections:** Emby's plugin API has no smart collection type. Tools that build them as normal Emby Collections work, because the plugin reads the current members.
- Settings changes apply at once. Tag and collection edits in Emby show up when the filler index refreshes (`FillerIndexCacheMinutes`, default 15).
- Channel Packs keep the pools. `/Filler/Break`, sign-off sequences and FieldStation42 exports still use the normal filler.

### Offline ZIP / DMA local TV lineup
- `GET /RightBack/Lineup?zip=...` returns the local stations for a US ZIP code.
- It uses a small built-in table of major markets. A full ZIP-to-DMA TSV/CSV file (`zip_code`, `dma_code`, `dma_description`) can be loaded with the `ZipDmaTablePath` setting.
- A `dma` override handles border ZIP codes. Reserved channel numbers (`channels=`) are moved to open channels automatically.

### FieldStation42 bridge
- `GET /RightBack/Export/FieldStation42` exports saved break marks as JSON. Optional `pathFrom` / `pathTo` remap Emby paths to FieldStation42 paths, and `writeFile=true` saves the file on the server.
- `tools/fs42-sync.py` (Python 3, standard library only) writes those breaks into the `chapter_points` table of `runtime/fs42_fluid.db`, in FieldStation42's own chapter segment format.
- It is a dry run by default. `--apply` makes a timestamped `.bak` copy (using SQLite's online backup, so the copy is consistent even if FieldStation42 is writing) of the database before writing. Media files are never touched.
- **Rebuild the schedule after a sync.** FieldStation42 places breaks when it builds a schedule. Breaks synced after a schedule was built only show up once you rebuild that schedule in FieldStation42.

### Filler encoder planner (no upscaling)
- `RightBack.Core/Encoding` contains the no-upscale filler encoder planner library. It is unit-tested. The v1.1 filler compatibility converter (below) uses the same no-upscale rules.
- Plans filler clip encodes for profiles `Fs42CrtSd`, `NostalgexHd720`, `NostalgexHd1080`, and `DirectEmby`.
- Output is never larger than the source. A 4:3 SD clip stays at its native size instead of being upscaled to HD.
- Clips that already fit the profile and use H.264 + AAC are stream-copied. `DirectEmby` never re-encodes.

### Filler format audit and overnight converter (v1.1)
- **Audit:** `GET /RightBack/Filler/Audit` (admin) checks every clip in the Filler library against the universal playback baseline: MP4 container, H.264 `yuv420p` progressive video, AAC or no audio, and within the chosen profile's resolution cap. Each clip is `UniversalOk`, `NeedsRemux` (right streams, wrong container), `NeedsReencode`, `Unprobed` (Emby has no stream info yet), or `Corrupt` (missing, 0 bytes, unreadable, or no positive duration).
- By default the audit uses only Emby's stored stream info, so it finishes quickly. `probeUnprobed=true` runs `ffprobe` on unprobed clips, up to `maxProbe` (default 50).
- Profiles: `UniversalMp4` (default, keeps native resolution), `Fs42CrtSd`, `NostalgexHd720`, `NostalgexHd1080`, and `DirectEmby` (never re-encodes). Output is never upscaled.
- **Converter:** `POST /RightBack/Filler/Convert` (admin) and the scheduled task "We'll Be Right Back: overnight filler compatibility" (daily at `FillerConvertHour`, default 4:00 AM).
- Safe by default: `EnableOvernightFillerConvert` is `false`, `FillerConvertDryRun` is `true`, and the endpoint is a dry run unless `dryRun=false`. In dry run it only reports the planned ffmpeg command and target path.
- Apply mode writes `<stem>.wbrb-tmp.mp4` in the same folder (low priority, `-threads 1`), probes it with `ffprobe`, and checks it: MP4 with H.264 `yuv420p` progressive video, AAC or no audio, duration within `max(2 s, 5%)` of the original, and no larger than the original. Only then is it swapped to `<stem>.mp4`, which keeps the folder and file name so decade, channel, and type tags stay intact.
- If the original is `.mp4`, it is moved aside to `<stem>.wbrb-old.mp4` and restored if the swap fails. If the original has another extension (for example `.ogg`, `.avi`, `.mkv`), it is deleted only after the new `.mp4` exists and is non-empty, and an existing different `.mp4` with the same name is never overwritten.
- If encoding or verification fails, the temp file is deleted and the original is left untouched.
- **Quarantine:** corrupt files are only moved to the quarantine folder when `FillerQuarantineCorruptFiles` (or `quarantine=true`) is on and the run is not a dry run. They are never deleted. The default folder is `<plugin data>/quarantine`.
- The converter shares the break scan lock, so it never runs while a break scan is running. After files change, the filler index is refreshed; Emby's next library scan picks up renamed `.mp4` files.
- Per-item outcomes: `Skipped`, `DryRunPlanned`, `ConvertedAndReplaced`, `Quarantined`, `FailedKeptOriginal`. Results are written to the debug log.

### Overnight filler checks: title cards, show promos, loudness (optional)
Three scheduled tasks for the Filler library. All are off by default. The settings are under "Overnight filler checks (optional)". None of them changes, moves or deletes a media file.

| Task (`We'll Be Right Back: ...`) | Switch | What it does |
| --- | --- | --- |
| `Periscope Film card check` | `EnableFillerCardCheck` | Looks at the first and last 20 seconds of each clip for the still Periscope Film opening or ending card and adds the Emby tag `PeriscopeFilmCard`. The clip stays in rotation. Filter the library by the tag to see the flagged clips. |
| `show promo tagging` | `EnableFillerPromoTagging` | Adds `promo-for:<title>` to clips that promote one show or movie, so they only play right before that program. |
| `filler loudness measurement` | `EnableFillerLoudnessScan` | Stores the loudness and peak of each clip (first 5 minutes) in `filler-loudness.json` in the plugin's data folder. |

- **Load on the server.** The checks start at `FillerJobsHour` (1:00 AM) and run one after another. Clips are read one at a time by a below-normal-priority ffmpeg, with `FillerJobsPauseSeconds` (2) of rest after each and at most `FillerJobsMaxClipsPerNight` (300) per check. They take turns with the break scan and the filler converter. While anyone is watching, nothing is read. No clip is started after `FillerJobsStopHour` (7); the rest follows the next night.
- **Once per file.** A clip is read again only when its size or date changes. After 3 failed tries it is skipped until then. Reasons are in the plugin's debug log.
- **Tags.** Other tags are kept. If you remove a tag that a check added, it is not added again unless the file changes. If a changed file no longer has the card, the check removes its own `PeriscopeFilmCard` tag.
- **What counts as a show promo.** The file name, title or overview has to say promo, trailer, preview or similar (or the clip is in a `promos` folder) and name one show or movie of your Emby library or of the built-in list. Unknown titles count only when the name says what it is, such as "Blade Runner movie trailer". Clips with any `promo-for` tag, compilations, blocks, station promos, product ads, clips over 4 minutes and names that fit two shows are left alone. This check opens no media files and looks at every untagged clip each night, so shows added later are found too.
- **Loudness.** Used by `FillerLevelingMode = cap`, which would otherwise measure the clip during playback or not in time. The limit stays `FillerMaxJumpDb`, so clips keep their own loudness and only larger jumps are reduced. `match` mode does not use it.

### MP4 `+faststart` check (v1.2)
- `Mp4FastStartChecker` in `RightBack.Core/Encoding` reads only the top-level MP4 box headers to see whether the `moov` box comes before `mdat`. It handles 64-bit box sizes and boxes that run to the end of the file, and it stops safely on truncated or malformed files.
- During filler audit and convert, MP4 clips are checked this way. An MP4 that is otherwise fine but has `moov` after `mdat` is marked `NeedsRemux` with reason `missing_faststart`, and the converter stream-copies it with `-movflags +faststart` (no quality loss).
- Before a converted file replaces the original, the verifier also rejects a temp MP4 that is missing `+faststart`.

### Emby Live TV virtual channels (v1.2)
- Virtual channels play library episodes and movies with the saved `WBRB Break` marks turned into commercial breaks filled from the Filler library.
- Default channels: `101 WBRB Classic TV` (episodes) and `102 WBRB Movie Night` (movies). Override them with the `LiveTvChannelsJson` setting (a JSON array with `id`, `number`, `name`, `contentType`, `stationAlias`, `decade`, `breakTargetSeconds`, `enabled`).
- The schedule is deterministic: each UTC day has its own program order, seeded by channel and date, so the M3U, guide and stream requests agree and the schedule does not jump.
- Endpoints (any logged-in user, or `?api_key=`):
  - `GET /RightBack/LiveTv/Channels`: channels and what is on now. Cached, see below.
  - `GET /RightBack/LiveTv/channels.m3u`: M3U playlist for Emby's M3U tuner. Stream URLs do not include a key unless `IncludeToken=true` is passed. By default each WBRB channel points at the MPEG-TS stream (`/RightBack/LiveTv/stream/{channelId}`). Set the plugin default `LiveTvM3uStreamFormat` to `hls`, or pass `?format=hls`, to point those URLs at the native HLS playlist (`/RightBack/LiveTv/hls/{channelId}/live.m3u8`). `?format=ts` or `?format=mpegts` forces MPEG-TS. `profile` and, when `IncludeToken=true`, `api_key` are copied onto the stream URLs. Add `?profile=crt`, `?profile=hd-crt` or `?profile=low-power` to put that stream profile on every channel URL.
  - `GET /RightBack/LiveTv/guide.xmltv` (or `/RightBack/LiveTv/guide`): XMLTV guide for the next 48 hours. Cached, see below. Emby strips a `.xml` ending before matching routes, so use `.xmltv` or `/guide` rather than `/guide.xml`.
  - `GET /RightBack/LiveTv/stream/{channelId}`: live MPEG-TS stream. Tuning in mid-show starts at the right point on the live clock.
- Streaming runs one ffmpeg per segment, normalizes to H.264 + AAC stereo 48 kHz MPEG-TS, and moves on to the next slice, break or show. Since v1.1.1 pacing is done by the plugin (see below) instead of ffmpeg's `-re`. ffmpeg is stopped when the client disconnects. Simultaneous streams are capped by `LiveTvMaxConcurrentStreams` (default 2).
- Settings: `EnableLiveTvChannels` (default true), `LiveTvM3uStreamFormat` (`ts` default, or `hls`), `LiveTvMaxConcurrentStreams` (1-16), `LiveTvDefaultBreakSeconds` (15-300), `LiveTvChannelsJson`.
- Optional HLS timeshift: `EnableLiveTvTimeshift` (default false), `LiveTvTimeshiftWindowMinutes` (5-120, default 30), `LiveTvTimeshiftMaxDiskMb` (32-4096, default 512 per channel session).
- Quick setup in Emby:
  1. Dashboard > Live TV > add a **Tuner** of type **M3U**, URL `http://<emby-host>:8096/RightBack/LiveTv/channels.m3u?api_key=<your Emby API key>`.
  2. Add a **TV Guide** provider of type **XMLTV**, URL `http://<emby-host>:8096/RightBack/LiveTv/guide.xmltv?api_key=<your Emby API key>`.
  3. Refresh the guide, then open Live TV in the Emby app. After that the plugin keeps the listings current (see below).
- CLI: `livetv-channels`, `livetv-m3u`, `livetv-guide`.

#### IPTV apps: Xtream Codes API (optional)

Off by default. Turn it on in plugin settings, set a dedicated Xtream username and password, and paste the server URL and username into TiviMate, UHF, Televizo or another Xtream app. The password is never an Emby password or API key. Only a salted PBKDF2-SHA256 hash is stored, and the settings page never shows the password again. Leave the password box blank to keep the current one.

- **Login:** `username` and `password` as query, form or path values. No `X-Emby-Token`. While the API is off, or no username and password are saved, every Xtream call returns **HTTP 403**. A wrong username or password returns **HTTP 401**. `player_api.php` also sends `user_info.auth = 0`. Username and password may use letters, digits and `. _ ~ -` only, because those values sit in stream URLs.
- **Addresses on Emby 4.8, 4.9 and 4.10:** the same routes work at the server root and under `/RightBack/xtream`. Both also work under `/emby`. Use the plain server address (`http://host:8096`) in the app. If a reverse proxy only forwards Emby's usual paths, use `http://host:8096/RightBack/xtream` or `http://host:8096/emby`. Root aliases such as `/player_api.php` keep `/emby` or a proxy sub-path when the app called that form. There is no `/{user}/{pass}/{id}` route: a three-part catch-all could hide Emby's own routes.
- **`player_api.php`:** no `action` returns `user_info` and `server_info`. `get_live_categories` returns Local, Cable and We'll Be Right Back groups that have channels. `get_live_streams` returns `stream_id`, `num`, `name`, `stream_icon`, `epg_channel_id` and `category_id`. `get_short_epg` (default 4 programs) and `get_simple_data_table` read the cached schedules. Titles and descriptions are Base64. Movie, series and unknown actions return `[]`.
- **`get.php`:** M3U playlist. `type=m3u_plus` (the default) adds guide and logo attributes. `output=ts` or `output=m3u8`.
- **`xmltv.php`:** the same cached XMLTV guide as `/RightBack/LiveTv/guide.xmltv`. Fetching it does not count as an Emby guide import.
- **Streams:** `/live/{username}/{password}/{stream_id}.ts` and `.m3u8`. HLS playlists list segments as `{stream_id}/seg_NNNNN.ts`, and each segment request checks the login again. `HEAD` checks the login and does not start ffmpeg.
- **Channels:** enabled virtual channels, including TV Guide and Local Weather. FAST/IPTV proxy channels are not listed. `stream_id` stays the same when a channel is renamed or renumbered. Xtream numbers are whole: `4.1`, or a second channel with the same number, gets the next free number after the highest one in use.
- Emby's own request log records the full URL, including the password in query strings and stream paths. Use a password that is only for these apps.

#### HDHomeRun tuner (optional)

`EnableHdHomeRunEmulation` is off by default. Turn on **Share these channels as an HDHomeRun tuner** on the plugin settings page. Plex, Channels DVR and Jellyfin can then add this Emby server as a network tuner. They cannot send an Emby login, so while the setting is on, clients on the local network can list and watch the virtual channels without an API key. The existing Live TV addresses stay behind a login. Turning the setting off, or turning virtual Live TV off, makes every tuner address return 404.

- Answers, with no API key: `GET /discover.json`, `GET /lineup_status.json`, `GET /lineup.json`, `GET /device.xml`, and `POST /lineup.post`. The same files are also served under `/RightBack/hdhr/` and under `/emby`. Emby removes a `.json` or `.xml` ending before it matches a route, so the plugin registers the names without that ending. `/discover.json` still works.
- `lineup.json` stream addresses are `{base}/auto/v{channel}` and never include an API key. `{base}` is the folder the client asked for, including `/emby` or `/RightBack/hdhr`, and it follows `X-Forwarded-Proto` and `X-Forwarded-Host`.
- Only the virtual channels are listed, including the TV Guide and Weather channels when those are on. FAST and IPTV proxy channels are left out, because they are not MPEG-TS from this server. A channel is marked HD when most of its next programs with a known picture size are at least 1280 wide or 720 high.
- `TunerCount` is `LiveTvMaxConcurrentStreams`. The model is `HDHR5-4US`. A scan request is answered immediately; the lineup is already complete.
- The tuner answers only the local network. A request is refused with 403 when the connection, or any address in `X-Forwarded-For` or `X-Real-IP`, is outside Emby's local networks. Emby trusts the first `X-Forwarded-For` address, so the plugin checks the real connection as well. Add another network, such as a Docker bridge or Tailscale `100.64.0.0/10`, under Emby Dashboard > Network > LAN Networks.
- A reverse proxy must forward the client address in `X-Forwarded-For` or `X-Real-IP`. A proxy that connects from the local network and sends neither header hides the original client, and the tuner then treats that request as local. Do not publish the tuner through a proxy that does not forward the client address.
- There is no SSDP or UDP discovery. Enter the address yourself. The settings page shows the exact values:
  1. Plex and Channels DVR: `host:port`, for example `192.168.1.10:8096`. If that root address is already taken, use `http://host:port/RightBack/hdhr`.
  2. Jellyfin: `http://host:port`, or `http://host:port/RightBack/hdhr`.
  3. Plex also needs a guide. Add an XMLTV provider with `http://host:port/RightBack/LiveTv/guide.xmltv?api_key=<your Emby API key>`. The guide address still needs the key.
- When every stream slot is busy, the channel request returns 503 and `X-HDHomeRun-Error: 805 All Tuners In Use`. An unknown channel returns 404 and `801 Unknown Channel`.

#### Categories and genres in IPTV apps

Apps such as TiviMate, UHF, Channels DVR, Jellyfin and Plex can sort channels by the playlist's `group-title` and programs by the guide's `<category>`.

**Channel groups.** Both `channels.m3u` and `Combined/channels.m3u` give each virtual channel a `group-title`. The first rule that applies wins:

| Channel | Group |
| --- | --- |
| Has `groupTitle` set | that text |
| `tier` is `local` | `Locals` |
| Built-in: TV Guide, Local Weather | `Guide`, `Weather` |
| Built-in: 101 Classic TV, TV Land | `Classic TV` |
| Built-in: 102 Movie Night, Classic Movies | `Movies` |
| Built-in: MTV, VH1 | `Music` |
| Built-in: Nickelodeon, Cartoon Network, Disney Channel | `Kids` |
| Built-in: Comedy Central, TBS | `Comedy` |
| Built-in: USA, TNT | `Drama` |
| Built-in: Syfy, Discovery, Classic Sports | `Sci-Fi`, `Documentary`, `Sports` |
| `contentType` is `Movie` | `Movies` |
| Has `includeGenres` | from the first genre the plugin knows, for example `Animation` = `Kids`, `Sitcom` = `Comedy`, `Crime` = `Drama` |
| No `tier`, number below 100 | `Locals` |
| `decade` or `maxYear` before 2000 | `Classic TV` |
| Anything else | `We'll Be Right Back` |

"Built-in" means the channel has that default or preset id. To choose your own group, fill in **M3U group for IPTV apps** on the settings page, or add `"groupTitle": "Favorites"` to the channel in `LiveTvChannelsJson`. Set it to `We'll Be Right Back` on every channel to keep them in one group. Proxy channels keep the group from their source playlist. The `Group` field of `GET /RightBack/Client/Lineup` shows the same value.

**Program genres.** The XMLTV guides write the Emby genres of each program as `<category>` tags, after any daypart, holiday and marathon categories, with no duplicates. An episode also gets the genres of its series.

Apps keep what they imported until they reload the playlist and guide.

#### Schedule cache

`Channels` and the guide addresses (also `Combined/guide.xmltv`, up to 48 hours) share finished schedules kept in memory, so a repeated request does not read the library or build schedules again.

- **How long:** 5 minutes. For 10 minutes after that, the old schedules are still used at once while one background build replaces them. Later requests wait for a new build. Requests that arrive during a build share it.
- **What is on now** is worked out for every `Channels` request, so it is right even when the schedules are cached.
- **Saving the plugin settings** drops the cache. **Library and break-mark changes** (not each item during an overnight scan) replace it on the first request once it is at least a minute old. That one request can still get the earlier listings.
- **Privacy:** the schedules contain no server address, user or API key. The guide text is kept once per server address, because picture links start with it. Every request still needs a login. If that request included `?api_key=`, the response copy of the guide adds the same key to plugin-hosted `/RightBack/Logos/` icon URLs only; the cached document stays token-free.
- **Header:** `Channels` and the guide addresses, except the combined guide, send `X-Wbrb-Cache: HIT`, `STALE` or `MISS`.
- The first request after a restart or a settings change still waits for a full build. The guide check below also fills the cache.

#### Keeping Emby's guide in step

Official Emby apps read the listings Emby imported, not the live schedule. The plugin compares the two and runs Emby's own **Refresh Guide** task when they differ.

- **When it checks:** 3 minutes after startup, 15 seconds after the plugin settings are saved, 2 minutes after library or break-mark changes settle (15 minutes at most during a steady stream of changes), and once an hour. A check builds the guide once in memory and keeps it in the schedule cache, so the import that follows does not wait for a build.
- **When it refreshes:** the listings differ, less than 12 hours of guide is left (or half, if the guide address asks for a short one with `Hours=`), or no import has been seen since the server started. Refreshes are at least 10 minutes apart, or 1 hour while an overnight break scan is running. If Emby runs the task without fetching the guide, the plugin waits 1 hour, then doubles the wait up to 24 hours.
- **Requirements:** Emby must use one of this plugin's XMLTV addresses as a TV guide provider, and Emby's Live TV needs an active Emby Premiere subscription. Without a plugin provider nothing runs.
- **What a refresh touches:** Refresh Guide is Emby's normal task, so it also refreshes your other guide providers.
- **Setting:** `LiveTvGuideAutoRefresh` (default true), "Keep Emby's TV guide in step with the live schedule" on the settings page.
- **Midnight UTC:** the schedule starts over at 00:00 UTC each day. The guide now ends the running program there, as the live schedule does. A stream that is already playing across 00:00 UTC keeps its earlier plan (up to 6 hours) until it restarts.
- **Combined guide ids:** `Combined/guide.xmltv` lists each virtual channel under `rightback.<id>`, the id in the combined M3U, and also under the older `wbrb.<id>`, so existing channel mappings keep working.

### Faster zapping and native HLS (v1.1.1)

- **Instant MPEG-TS startup.** ffmpeg now encodes with `-preset ultrafast -tune zerolatency -bf 0 -g 30 -sc_threshold 0`, forces a keyframe every second, and repeats PAT/PMT/SDT every 0.5 seconds (`-mpegts_flags +resend_headers -pat_period 0.5 -sdt_period 0.5`). Emby's probe and players lock on right away.
- **Pacing without `-re`.** Emby 4.10.3.0 ships ffmpeg 5.1, which has `-readrate` but not `-readrate_initial_burst` (added in 6.1). So the plugin paces the stream itself from the PCR clock in the MPEG-TS (`MpegTsPacer`): the first 4 seconds (8 for HLS sessions) go out at once, then the stream is held to real time. While it waits, the pipe fills and ffmpeg blocks. This works the same on every ffmpeg version.
- **60-second content cache.** Each channel's library content is cached for 60 seconds, so zapping does not re-query Emby's database. Setting: `LiveTvContentCacheSeconds` (0-600, default 60, 0 turns it off). For 10 minutes after it expires, a list is still used at once while a background load replaces it, so a tune does not wait for the library.
- **Native HLS for RightBack TV / AVPlayer.** `GET /RightBack/LiveTv/hls/{channelId}/live.m3u8` and `GET /RightBack/LiveTv/hls/{channelId}/seg_NNNNN.ts` (both need a normal Emby login or `api_key`). The playlist honours `?profile=crt`, `?profile=hd-crt` and `?profile=low-power`; each profile has its own HLS session, and every segment line carries the same `profile=` value. One rolling session per channel pipes the live MPEG-TS into `ffmpeg -c copy -f hls` (2-second segments, 8 in the list), so nothing is encoded twice. If the request has `?api_key=`, the playlist adds it to every segment line. Segment names are strictly validated (`^[a-zA-Z0-9._-]+\.ts$`). A session stops (ffmpeg stopped, temp folder deleted) after 30 seconds with no requests, and all sessions are cleaned up on shutdown. Sessions count toward `LiveTvMaxConcurrentStreams` (default 2). When the cap is full and a new HLS or raw MPEG-TS stream needs a slot, the least recently used idle HLS session (no playlist or segment request for at least 8 seconds) is evicted automatically so channel surfing does not hit HTTP 503; active HLS sessions and open raw MPEG-TS connections are never evicted. Sessions used only by standby players can also be evicted, see below.

#### Live TV timeshift / live rewind (opt-in)

Off by default. Turn on **Enable Live TV timeshift / live rewind** on the plugin settings page, or set `EnableLiveTvTimeshift` to true.

- **What it does.** Native HLS sessions keep older 2-second `.ts` segments instead of deleting them as soon as they leave the 8-segment live list. Viewers can pause and rewind inside the rolling window. New playback still starts near the live edge.
- **Window.** `LiveTvTimeshiftWindowMinutes` (default 30, clamped 5–120). The playlist is a live sliding window: no `#EXT-X-ENDLIST`, rising `#EXT-X-MEDIA-SEQUENCE`, and `#EXT-X-START:TIME-OFFSET=-6.000` once the window is longer than the normal live list. Apple TV AVPlayer and Emby clients treat that as live and can seek backward inside the listed segments.
- **Disk cap.** `LiveTvTimeshiftMaxDiskMb` (default 512, clamped 32–4096) is the most one HLS session (one channel and profile) may keep. Oldest segments go first. The live list is kept even if those few files are over the cap, so playback does not stall. Worst-case disk use is about this cap times `LiveTvMaxConcurrentStreams`.
- **Cleanup.** Idle timeout (90 seconds while timeshift is on, otherwise 30), slot eviction, packager restart and plugin shutdown delete the session folder and every retained segment. A leftover folder from a crash is removed the next time the HLS manager starts.
- **Capabilities.** `GET /RightBack/Capabilities` includes `Features.LiveTvTimeshift` and `Features.LiveTvTimeshiftWindowMinutes` (0 when timeshift is off).
- Changing these settings applies to HLS sessions started after the save.

#### Standby players (HLS)
A client that keeps muted players warm next to the one on screen should say so. A standby stream then gives up its slot when a foreground stream needs it. Clients that send none of this work as before: a request with no role is foreground.

| Parameter | Value |
| --- | --- |
| `rbviewer` | Opaque id, unique to one player instance. 1-128 characters, no spaces, URL-encoded. A UUID works. |
| `rbrole` | `standby` or `active`. Missing or unknown means foreground. |

- **Playlist:** `GET /RightBack/LiveTv/hls/{channelId}/live.m3u8?rbviewer=<id>&rbrole=standby`. Both parameters are copied to every segment URL, so AVPlayer needs no custom headers.
- **Promote or demote a running player:** `POST /RightBack/LiveTv/hls/{channelId}/role?rbviewer=<id>&rbrole=active` (or `standby`), also reachable under `/emby`. Same login or `api_key` as the HLS endpoint. Send the parameters in the query string, and add `profile=` when the playlist URL has it.
- The latest posted role is stored for that viewer on that channel and profile, and overrides the role in its existing URLs, because AVPlayer keeps requesting its original URL. It is forgotten after 2 minutes without a request from that viewer.
- The POST returns `{"ChannelId","RbViewer","RbRole","SessionActive"}`. `SessionActive: false` means the stream is not running (for example it was evicted), so load the channel again. Status 400: `rbviewer` or `rbrole` missing or invalid.
- **Eviction order** when the cap is full: ended sessions, idle sessions (no request for 8 seconds), then a standby-only session, the one watched longest ago first. A session with any foreground viewer in the last 8 seconds is never evicted, nor is an open raw MPEG-TS connection. A posted demotion takes effect at once.
- **A standby request never evicts another standby**, only ended or idle sessions. Otherwise it gets HTTP 503. An evicted standby player gets 404 or 503 on its next requests: drop it and retry later.

### Library Optimizer (optional)
- **Scheduled task (`We'll Be Right Back: library optimizer`, off by default).** Audits admin-selected Emby libraries (`LibraryOptimizerLibraries`, always skipping the Filler library) and records video/audio codecs, container, resolution, bitrate, and size. Flags legacy video codecs (MPEG-2, VC-1, DivX/Xvid) and bloated H.264 above resolution-based bitrate budgets with estimated savings.
- **API report:** `GET /RightBack/LibraryOptimizer/Report` (`[Authenticated]`, optional `?Limit=500`, `?FlaggedOnly=true`, `?Refresh=true`) exposes the latest read-only audit report for the RightBack TV Apple TV client. Administrators and API keys get the full report. Other users get the totals only, with empty `Items` and `LibrariesAudited`, and `?Refresh=true` returns 403 for them.
- **Optional conversion:** Off by default (`LibraryOptimizerEnableConvert = false`) and dry-run on by default (`LibraryOptimizerDryRun = true`). Converts up to `LibraryOptimizerMaxItemsPerNight` (default 5) flagged files at low priority, pausing while any Emby playback session or plugin Live TV stream is active. Outputs HEVC by default (or H.264), AAC or AC-3 audio (stream-copying already compatible audio), preserves subtitles and chapters, forces 2-second keyframes, never upscales, verifies the temp file with `ffprobe` before replacing (a file whose keyframe spacing cannot be checked is not replaced), and retains original backups for `LibraryOptimizerBackupRetentionDays` (default 7 days).
- **Pausing:** A running encode is frozen within a few seconds of playback starting and continues afterwards. If Emby's sessions cannot be read, that counts as someone watching. After 6 hours of waiting, the run ends for the night.
- **Backups:** The original stays next to the new file as `Movie.wbrb-opt-bak.<timestamp>.avi.bak`. Emby does not list `.bak` files. To restore it, delete or move the converted `Movie.mkv`, rename the backup to `Movie.avi`, and scan the library. Take the file off the optimizer (turn conversion off or deselect the library) if you do not want it converted again.
- **Backup cleanup:** Runs every time the task runs, also with conversion off or in dry run, and covers all libraries. Nothing is cleaned while the task itself is off. An expired backup is kept, with a log warning, when the converted `.mkv` is not next to it, because it may be the only copy.
- **Files that fail:** They go behind files that have not failed. After 3 failures a file is skipped until the file or the target codecs change, or for 30 days.
- **`HlsPath`** is now in `GET /RightBack/LiveTv/Channels` and in the WBRB virtual channels of `GET /RightBack/Client/Lineup` (which also adds an absolute `HlsUrl`).

### Baked-in bars: tag and crop (optional)
Finds videos whose file has letterbox or pillarbox bars in the picture itself, tags them, and can crop them overnight. Everything is off by default. The settings are under "Baked-in bars (optional)", and the job is the scheduled task `We'll Be Right Back: baked-in bars` (daily at 2:00 AM).

| Emby tag | Meaning |
| --- | --- |
| `BakedBars` | The plugin confirmed bars in the file, or you added the tag yourself. **Only videos with this tag are ever cropped.** |
| `BakedBarsCropped` | The plugin cropped the file. It replaces `BakedBars`. |

- **Finding (`EnableBakedBarsTask`).** Checks up to `BakedBarsMaxScansPerNight` (200) new or changed videos per night in `BakedBarsLibraries` (blank = all). The Filler library is always skipped. It uses the same rules as RightBack TV: flat black or dark gray bars with straight edges on both opposite sides, each at least `BakedBarsMinBarPercent` (2.5) of the picture. It compares 24 frames from across the video, then checks 48 more. Subtitles or picture inside the bars in any of them, or scenes with different shapes, mean no tag. If you remove the tag, it is not added again unless the file changes.
- **Cropping (`BakedBarsEnableCrop`, with `BakedBarsDryRun` on by default).** Before each crop the tagged video is checked again with 120 frames. The new file replaces the old one only when its length, size, codecs and tracks are right and it has no bars left. Dry run only logs and never changes or deletes a file. Up to `BakedBarsMaxCropsPerNight` (3) per night. `BakedBarsOnlyVisible` leaves out videos that would look the same on a 16:9 screen, such as widescreen movies with black bars.
- **Low priority.** Software encoding with 2 threads at below-normal priority, paused while anyone is watching. No new video is started after `BakedBarsStopHour` (7), but a running crop finishes.
- **What changes in the file.** The picture is encoded again (`BakedBarsVideoCodec`, `BakedBarsCrf`), and a few rows or columns next to each bar go too. Sound, subtitles and chapters are copied. Image subtitles may sit differently on the smaller picture. Interlaced video is deinterlaced. MKV, MP4, M4V and MOV keep their name. Other formats, such as AVI, become `.mkv`; Emby sees that as a new item, so watched state and manual edits are lost, but tags are put back on the next run of the task.
- **Never cropped.** HDR, Dolby Vision and rotated videos, and disc folders.
- **Originals.** Deleted after the cropped file passes verification and is in its final path. MKV, MP4, M4V and MOV are replaced in place. AVI, TS and similar become `.mkv`, and the old file is then removed. No `.bak` and no leftover original remain. If ffmpeg fails, the crop is paused or cancelled, verification fails, or the new file cannot be moved into place, the original stays untouched and the temporary cropped file is deleted. A crop cannot be undone.
- **Earlier crops.** `POST /RightBack/BakedBars/Restore?ItemId=<item id>` (administrators and API keys) still puts back an original that an earlier crop left as `Movie.wbrb-bars-orig.<timestamp>.mkv.bak`. A restored video is not cropped again unless you add `BakedBars` to it.
- **RightBack TV.** The app finds bars in the picture while it plays. A cropped file has none left, so the app does not crop it a second time. Clients can also read the `BakedBarsCropped` tag.
- **Failures.** After 3 failed tries a video is skipped until the file or these settings change. Reasons are in the plugin's debug log.

### CRT / analog profile and classic cable presets (v1.2.0)

- **CRT stream profile.** `GET /RightBack/LiveTv/stream/{channelId}?profile=crt` gives a 720x480 NTSC feed for a CRT / analog RF board such as a Raspberry Pi Zero 2 W with a PCM5102A DAC: 29.97 fps (`30000/1001`), SAR 8:9 so the display aspect ratio is 4:3, H.264 Main (level 3.1, 2.5 Mbps, max 3 Mbps) and AAC stereo 48 kHz 128 kbps, in the same paced MPEG-TS (4-second start burst, PCR real-time pacing). Pictures are never cropped: 16:9 is letterboxed, narrower pictures are pillarboxed. The filter first fits the picture inside a 640x480 square-pixel 4:3 box and then stretches it 9/8 to NTSC's 720 wide pixels, so 16:9 stays 16:9 on screen. (A plain `scale=720:480` would squeeze it 11% too narrow.) x264 with `ultrafast` and `zerolatency` uses no B-frames or CABAC, so ffprobe may label the stream "Constrained Baseline", which fits inside Main. Blank or `default` gives the normal stream.
- **Where the CRT path shows up.** `CrtStreamPath` and `CrtStreamUrl` are in `GET /RightBack/LiveTv/Channels` (path and URL) and in the WBRB virtual channels of `GET /RightBack/Client/Lineup`. Both also carry `Tier` (`local`, `cable` or `custom`). A cable channel on dial slot 33 is not a local, even though 33 is below 100.

### Low-power stream profile (v1.13.0)

- **Who it is for.** Raspberry Pi Zero 2 W, older streaming sticks, and lightweight analog broadcast players that struggle with the default HD stream or the 2.5-3 Mbps CRT feed.
- **How to request it.** `GET /RightBack/LiveTv/stream/{channelId}?profile=low-power` (aliases `lowpower`, `low_power`, `lp`). The same query works on `/RightBack/LiveTv/hls/{channelId}/live.m3u8`. For a tuner, use `/RightBack/LiveTv/channels.m3u?profile=low-power` or `/RightBack/LiveTv/Combined/channels.m3u?profile=low-power` (combined playlists add the profile only to WBRB virtual channels).
- **Picture.** Fixed 720x480 4:3 canvas, 29.97 fps, SAR 8:9, same letterbox / pillarbox rules as `?profile=crt`. Nothing is cropped. A source smaller than the 640x480 square-pixel box is never scaled up; it sits centered with black borders.
- **Encode.** H.264 Constrained Baseline Level 3.1, no B-frames, one reference frame, CAVLC, x264 `ultrafast` + `fastdecode`, 1.5 Mbps target and peak. Audio is AAC stereo 48 kHz 128 kbps. Hardware encoders (NVENC / QSV / VAAPI) use the same Baseline / Constrained Baseline profile and bitrate cap, with the usual software fallback.
- **Where it shows up.** `LowPowerStreamPath`, `LowPowerStreamUrl` and `LowPowerHlsPath` on `GET /RightBack/LiveTv/Channels`. `LowPowerStreamPath` / `LowPowerStreamUrl` on WBRB channels in `GET /RightBack/Client/Lineup`. `GET /RightBack/Capabilities` lists `StreamProfiles` (`default`, `crt`, `hd-crt`, `low-power`). The settings page has a "Low-power stream profile" section. TV Guide, Local Weather, and FieldStation42 streaming export (`Profile=low-power`) honour it. Each profile keeps its own HLS session.
- **Hardware setup.** Composite, RF coax, FieldStation42, and CEA-608 notes for a real SD CRT are in [docs/SD-CRT-SETUP.md](docs/SD-CRT-SETUP.md). Overview: [docs/CRT-HARDWARE-GUIDES.md](docs/CRT-HARDWARE-GUIDES.md).
- **Classic cable presets (`tier: "cable"`).** 14 selectable channels: MTV, VH1, Nickelodeon, Cartoon Network, Disney Channel, Comedy Central, USA Network, TNT, TBS, Sci-Fi (Syfy), Discovery, Classic Movies, Classic Sports, TV Land / Nick at Nite. Each has a content type, station alias for era-style filler, default decade, break length and genre filter.
- **Market-aware numbering.** Pick a mode: `digital` (201-214, clear of all locals, the default), `classic-cable` (iconic slots such as 25 Nick, 33 MTV, 50 VH1) or `crt-uhf` (non-adjacent UHF 14, 16, 18, ... for an RF modulator). Numbers avoid your home market's locals from the ZIP/DMA lineup (`DefaultZipCode` / `DefaultDmaOverride`) and every other configured channel. A collision moves the preset to the next free number, in catalog order, so results are the same every time. In `crt-uhf` mode UHF locals and their neighbours (+/-1) are skipped, because adjacent channels interfere on RF. Every number can be typed over by the user.
- **Genre / tag / studio filters.** Channels have optional `includeGenres`, `includeTags` and `includeStudios` lists (case-insensitive; episodes also match their series). An item must match any value in each list that is set. If nothing in the library matches: by default the channel is empty (strict). Set `fallbackToAllWhenEmpty` to play all library content instead. The cable presets set it to true, so a small library still gets playable channels (the trade-off is that MTV may then show non-music shows). Old channel JSON loads unchanged.
- **API.** `GET /RightBack/LiveTv/CablePresets?zip=...&mode=digital|classic-cable|crt-uhf` (admin) returns the catalog with market-adjusted suggested numbers and which presets are on. `POST /RightBack/LiveTv/CablePresets/Apply` (admin) with `{"Mode":"classic-cable","Zip":"12590","PresetIds":["mtv","tnt"],"CustomNumbers":{"mtv":"34"},"RemoveUnselected":true,"FallbackToAllWhenEmpty":true}` merges the presets into `LiveTvChannelsJson`. It never removes local or custom channels. A custom channel that already uses a preset id is left alone.
- **Settings page.** A new "Classic Cable Channel Presets" section has the numbering mode, a checkbox and an editable number for each preset, and an "Apply Cable Presets" button.
- **Proxy collision protection.** The M3U renumbering proxy now reserves the number of every enabled virtual channel (locals, 101/102, cable presets, custom and user-adjusted numbers) plus disabled cable channels, so no FAST/IPTV channel can land on one.

### Market-dependent cable dials (v1.2.1)

- **Real hometown dials.** In `classic-cable` mode the numbers now come from your home market's actual cable provider, picked from your ZIP / DMA, instead of one national dial. Collision shifting is unchanged: a number used by a home-market local or a custom channel moves to the next free number, and anything you type over always wins. `digital` and `crt-uhf` modes are not affected by the provider.
- **Provider picker.** The settings page has a **Cable Provider (Home Market)** dropdown beside the numbering mode. It follows your ZIP / DMA, and switching provider refreshes the editable numbers right away so you see the dial before you click Apply. The choice is saved as `CableProviderId` when you apply.
- **Classic Cablevision Hudson Valley dial (default for NY / Hudson Valley).** Built from the Dutchess County lineup Cablevision published on 3/26/2009: MTV 53, VH1 52, Nickelodeon 33, Cartoon Network 32, Disney Channel 56, Comedy Central 50, USA 38, TNT 37, TBS 39, Sci-Fi 48, Discovery 27, HBO 82, ESPN 36, TV Land 34. Compared with Optimum 2026 only Nickelodeon (121), Disney Channel (31), Syfy (68) and HBO (301) differ. Optimum Hudson Valley (2026) is still one click away in the provider dropdown.
- **Markets with provider data today:**

| Market (DMA) | Providers (first = default) | Source |
| --- | --- | --- |
| New York / Hudson Valley (501, ZIP 12590) | Cablevision Hudson Valley (Classic 90s/2000s), Optimum Hudson Valley (2026), Spectrum NYC, Verizon Fios NY | Cablevision / Optimum Dutchess County lineup printed from optimum.com on 3/26/2009 (Exhibit 1 to the Cablevision of Wappingers Falls Town of Lloyd franchise renewal, NY DPS); Optimum "Hudson" channel guide (eff. Jan 1 2026, cross-checked with Optimum Bronx, Dec 2026); Spectrum / TWC Southern Manhattan lineup (Dec 15 2026); Verizon Fios official channel guide (Aug 2017, Downstate NY) |
| Chicago (602) | Comcast Chicago (Classic 2004), Comcast Xfinity Chicago (2026) | Comcast Chicago-area lineup effective 01/13/2004 (chronomaddox.com model table; community-hosted copy; HBO not in the table, so Classic Movies uses the national number); Xfinity Chicago Area 1 lineup, SD column (Dec 18 2026) |
| Philadelphia (504) | Comcast Philadelphia (Classic mid-2005) | Comcast Philadelphia lineup mid-2005 as transcribed in the RadioDiscussions Retro Cable thread (community transcription, not an official document); all 14 networks listed |
| Los Angeles (803) | Time Warner Cable Conejo Valley (ex-Adelphia, Classic mid-2000s) | Cal Lutheran ITS "Time Warner Cable & Channel Line-Up" (Thousand Oaks / Conejo Valley system inside the LA DMA, undated mid-2000s); HBO not in the table, so Classic Movies uses the national number |
| Boston (506) | AT&T Broadband Greater Boston (Classic 2000), Comcast Xfinity Boston | TV Guide "AT&T Greater Boston" edition of Oct 7 2000 (north-of-Boston suburbs), community transcription, not an official document; Comcast lineup published by the City of Somerville, MA |
| Washington, DC (511) | Comcast Washington DC (Classic 2002), Comcast Montgomery County MD (Classic 2003), Cox Fairfax VA (Classic 2000), Verizon Fios DC | Comcast DC lineup of May 26 2002, Comcast Montgomery County lineup of Jul 13 2003 (from a Washington Post listing) and Cox Fairfax "Full Service" lineup of Jun 1 2000, all community transcriptions on RadioDiscussions Retro Cable, not official documents; Verizon Fios official channel guide (Aug 2017, Washington Metro) |
| San Francisco Bay Area (807) | AT&T Cable San Francisco (Classic 2000) | AT&T Cable San Francisco / Presidio lineup, archived page of Apr 7 2000 (web.archive.org), cross-checked with a RadioDiscussions transcription. Cartoon Network is not in that lineup (national number); TV Land is only on 163 (Digital Basic) |
| Detroit (505) | Comcast Detroit (Classic May 2000), Time Warner Cable Farmington Hills (Classic 2003) | Comcast Detroit lineup of May 2000 and Time Warner Cable Farmington Hills lineup of Mar 29 2003, community transcriptions on RadioDiscussions Retro Cable, not official documents. HBO is not in the TWC list (national number) |
| Miami-Fort Lauderdale (528) | Adelphia South Dade (Classic 1998) | TV Guide "Adelphia Dade County" edition of Mar 7 1998, South Dade sub-system, community transcription, not an official document. Sci-Fi and TV Land are not listed (national numbers) |

  Every other ZIP / DMA (including Dallas-Fort Worth, Atlanta, Seattle and Houston until a real classic lineup is verified) uses **National Classic Cable**, which is always the last entry in the provider list. Classic Movies is the HBO slot and Classic Sports is the ESPN slot.
- **API.** `GET /RightBack/LiveTv/CablePresets?zip=12590&mode=classic-cable&provider=spectrum-nyc` also returns `AvailableProviders` (`ProviderId`, `ProviderName`, `MarketName`, `IsDefault`), `SelectedProviderId`, `SelectedProviderName` and a per-preset `ProviderClassicNumber`. `POST /RightBack/LiveTv/CablePresets/Apply` accepts an optional `ProviderId`.
- **Fix.** `ReservedNumbers` and `MarketLocalNumbers` no longer repeat a number.

### Apple TV cold-start fix and more classic cable markets (v1.2.2)

- **Three-segment HLS cold start.** tvOS `AVPlayer` logs "Type of playlist can not be determined" and stalls silently when the first `live.m3u8` it gets lists fewer than three segments. A cold channel now holds its first `/RightBack/LiveTv/hls/<channel>/live.m3u8` response (polling every 40 ms) until the playlist has at least **3** `#EXTINF:` entries. HLS sessions send their first 8 seconds of video at once, so this wait depends on encoding speed and not on real time. The debug log has a `Cold start on ...` line with the time spent in each step. If ffmpeg is slow, a 12-second safety timeout serves whatever valid playlist exists (at least one segment), so a channel change never hangs. A warm session already has three or more segments and answers at once with no extra wait. The logic is the pure, unit-tested `HlsPlaylistReadiness` helper (`CountSegments`, `HasMinimumSegments`, `Decide`).
- **More classic cable dials.** Classic Comcast Philadelphia (mid-2005), classic Time Warner Cable Conejo Valley for the Los Angeles DMA (mid-2000s) and classic Comcast Chicago (2004) are now the default providers in those markets (the 2026 Xfinity Chicago dial is still in the dropdown). See the market table above for exact sources. A network a source did not list (HBO on two of them) keeps the National Classic Cable number and is listed in the provider's `FallbackPresetIds`.
- **Still on National Classic Cable:** Dallas-Fort Worth, Atlanta, San Francisco Bay Area, Houston, Miami and Comcast Washington DC. No real classic lineup was verified for them yet, and no numbers were guessed.

### Era-matched bumpers, idents and daypart schedules (v1.3.0)

**Bumpers, idents and sign-offs**

- **Where clips go.** Put clips in the Filler library under `bumpers/`, `idents/`, `station-ids/` or `signoffs/` (existing `bumps/`, `station_id/` and `signoff/` folders keep working). Use the station and decade as subfolders, for example `bumpers/wcbs/1990s/brb.mp4` or `idents/nickelodeon/1990s/ident.mp4`. Under `bumpers/`, a `pre` / `out` / `brb` folder holds "We'll be right back" clips and a `post` / `in` / `back` folder holds "Now back to our show" clips. A clip anywhere in the library can also be named or tagged `bumper`, `bumper_in`, `bumper_out`, `ident`, `station_id`, `wbrb`, `brb`, `right_back` or `signoff`; a station name in the file name (`WCBS_1990s_bumper.mp4`) is read too.
- **Roles.** Every clip has a role (`Role` in `GET /Filler/Clips`): `commercial`, `bumperout` (we'll be right back), `bumperin` (back to the show), `ident`, `signoff`, `promo`, or a generic `bump` that works on either side of a break. The new `FillerKind` values are `BumperIn`, `BumperOut` and `Ident`; the old ones are unchanged.
- **Station and decade matching.** `BumperSelector` picks the best clip with a fixed chain: exact station + decade, then the station in any decade, then a generic clip of that decade, then any generic clip, then nothing. A library with no bumpers or idents is normal: the clip is skipped and playback carries on. Station names are folded (`nick` = `nickelodeon`, `cn` = `cartoon_network`, `scifi` = `syfy`), and a call sign also finds its network's clips (`wcbs` finds `ny_wcbs` and `cbs`, but an exact `wcbs` clip wins).
- **In a break.** `bumperout` -> commercials -> `bumperin`, inside the channel's break target (bumpers that would not fit are dropped). Switch it off per channel with `"enableBumpers": false` (default true).
- **Between programs.** A short station ident (45 seconds at most) plays before each program, counted in the program's length, so the guide stays right. Switch it off per channel with `"enableIdents": false` (default true). For late-night sign-off set `"signOffStartHour"` and `"signOffEndHour"` (for example 2 and 5): the first program that starts in that window gets a `signoff` clip, later ones get idents.

**Daypart schedules**

- **`dayparts`** is an optional list on a channel. Each rule has `name`, `daysOfWeek` (optional; `["Saturday","Sunday"]`, abbreviations, `weekdays` and `weekend` work; empty = every day), `startHour` (0-23), `endHour` (1-24), and optional `includeGenres`, `includeTags`, `includeStudios`, `decade`, `contentType` (`Episode`, `Movie` or `Mixed`) and `blockLabel`. The first rule that matches the program's local start time wins. A channel with no dayparts plays exactly as in v1.2.
- **Overnight blocks.** An end hour before the start hour wraps past midnight: `22` to `4` matches 23:30 and 01:30. With `daysOfWeek`, the day is the day the block starts, so a Saturday 22-4 block still covers 01:30 on Sunday. Start is inclusive, end is exclusive.
- **What a block plays.** A block with its own genre / tag / studio filter takes matching items from everything the channel could play (so "Nick at Nite" can show sitcoms on a channel whose normal filter is animation). A block without a filter keeps the channel's normal pool. `contentType` narrows by episodes or movies first (a channel with a `Movie` or `Mixed` block loads movies even if the channel itself is `Episode`). If a block matches nothing in your library it plays the channel's normal programming, so a small library never leaves a gap. `decade` replaces the channel's decade for commercials and bumpers inside that block.
- **One schedule for playback and guide.** Live streams, HLS and the XMLTV guide all call the same `VirtualChannelScheduler`, so they show the same program in every time block. Each block shuffles its own list for the day.
- **Time zone.** Dayparts and the sign-off window use the new `LiveTvTimeZoneId` setting (for example `America/New_York`). Blank means the Emby server's own zone. A server in a Docker container is usually on UTC, so set your zone here. An unknown name falls back to the server's zone.
- **XMLTV.** A program chosen by a daypart gets `<category>` = the daypart name and its description starts with `[Block Label]`. Titles and sub-titles are not changed, and programs outside a block look as before.
- **Default dayparts.** The settings page can add classic ones, and re-applying cable presets keeps your edits: local channels get Saturday Morning Cartoons (Sat 07-11), Prime Time (20-23) and Late Night (23-02); Nickelodeon gets Daytime Kids and Nick at Nite (21-05); Cartoon Network gets Daytime Animation and Late Night / Adult Animation (22-05); TNT, TBS and USA get a Weekend Movie Matinee (Sat/Sun 13-18, movies). Genre lists are best effort and a block with no match falls back as above. `POST /RightBack/LiveTv/Dayparts/ApplyDefaults` (admin) adds them to channels that have none (`{"Overwrite":true}` replaces existing ones, custom channels are never touched).
- **Settings page.** A new "Bumpers, Idents & Daypart Schedule" section has a time zone box, per-channel Bumpers and Idents switches, a daypart summary and an editable daypart list for each channel, and buttons to add or reset the classic defaults. Changes go into the Channels JSON and are kept when you press Save.
- **API.** `GET /RightBack/LiveTv/Channels` adds `HasDayparts`, `ActiveDaypart`, `ActiveDaypartLabel`, `Dayparts` (one line per block), `EnableBumpers` and `EnableIdents`. The WBRB channels of `GET /RightBack/Client/Lineup` add `HasDayparts` and `ActiveDaypart`. `GET /RightBack/LiveTv/CablePresets` lists each preset's default `Dayparts`.
- **Compatible.** Channel JSON from v1.2.x (no `dayparts`, `enableBumpers`, `enableIdents` or sign-off hours) loads unchanged with bumpers and idents on and no dayparts, and the Filler folder layouts of v1.2 are still read the same way.

### tvOS HLS polish and settings page audit (v1.3.1)

- **Program date time on every live playlist.** Apple's HLS authoring rules say every live (linear) media playlist must carry `#EXT-X-PROGRAM-DATE-TIME`. The WBRB playlist did not, so tvOS `AVPlayer` kept logging CoreMedia `err -15514` (playlist type cannot be determined) about every 2 seconds, once per playlist reload, even though playback worked. The packager now runs with `-hls_flags ...+program_date_time`, and the endpoint rewrites ffmpeg's local-zone stamps (for example `-0500` or `+0000`) to canonical UTC (`2026-12-21T02:09:37.951Z`). The URL is unchanged (`/RightBack/LiveTv/hls/<channel>/live.m3u8`), existing clients ignore the extra tag, and a playlist without date tags is served exactly as in v1.3.0. Please re-test on an Apple TV to confirm the log line is gone.
- **Settings page.** The audit found every element id, `PluginConfiguration` property and API route consistent. It fixed one data-loss bug: **Apply Cable Presets** and **Add / Reset Classic Dayparts** work on the *saved* channel list, then replace the Channels JSON box, so unsaved edits in that box (including daypart edits) were silently discarded. The page now saves a valid, edited Channels JSON first (invalid JSON stops the action with a message). It also keeps `weekdays` / `weekend` readable in the daypart summary and stores hours typed as `"9"` as real numbers.
- **Five more classic US cable markets (8 provider dials).** Boston (AT&T Broadband Greater Boston, Oct 2000), Washington DC (Comcast DC 2002, Comcast Montgomery County MD 2003, Cox Fairfax VA 2000), San Francisco (AT&T Cable San Francisco, Apr 2000), Detroit (Comcast Detroit, May 2000, and Time Warner Cable Farmington Hills, Mar 2003) and Miami (Adelphia South Dade, Mar 1998) now have real classic dials. The first provider listed for each market is its default (Boston and DC now default to their classic dials; the Xfinity Boston and Verizon Fios DC entries are still one click away in the provider dropdown). Every number comes from a dated, named lineup (see the market table above); a network a source did not list keeps the National Classic Cable number and appears in the provider's `FallbackPresetIds`. Seattle, Dallas-Fort Worth and Atlanta stay on National Classic Cable because no clean 1990s/2000s lineup was verified.
- **Detroit and Miami ZIPs and local stations.** The built-in ZIP table now maps Detroit (505: 48226, 48201, 48224, 48331) and Miami-Fort Lauderdale (528: 33101, 33131, 33139, 33301) and the local lineups include WJBK 2, WDIV 4, WXYZ 7, WMYD 20, WTVS 56 and WWJ 62 for Detroit, and WPBT 2, WFOR 4, WTVJ 6, WSVN 7, WPLG 10 and WBFS 33 for Miami. Load the full ZIP-to-DMA file for complete coverage.
- **Up to 16 simultaneous Live TV streams.** `LiveTvMaxConcurrentStreams` now accepts 1 to 16 (the default stays 2), in the plugin, the settings page and the saved-settings clamp.
- **Tests.** New tests guard the HLS playlist changes, the eight new dials (every number pinned), the Detroit/Miami ZIPs and stations, the stream cap, and check the settings page against the HTML, `PluginConfiguration.cs` and the API routes.

### Curated FAST/IPTV Catalog, Stream Health Verification & Native Client API (v1.1)
- **User-selectable FAST/IPTV catalog:** Ships a curated catalog of 12 verified free legal US FAST/IPTV sources (`pluto`, `plex`, `xumo`, `tubi`, `tcl`, `localnow`, `pbs`, `lg`, `vizio`, `stirr`, `firetv`, `airy`) with non-overlapping channel bands (`5000+` through `29000+`), `broadcast` reservation (`1-99` protected for local channels), and matching XMLTV guide URLs. Disabled by default on fresh installs so users opt in via Settings (`EnabledCatalogSourceIds`); custom `M3uProxySourcesJson` entries always take precedence for the same ID.
  - `GET /RightBack/LiveTv/Proxy/Catalog`: full catalog with enabled/override status and caveats.
  - `GET /RightBack/LiveTv/Proxy/Sources`: effective proxy sources (custom + enabled catalog).
- **Periodic stream health verifier:** Low-priority Emby scheduled task ("We'll Be Right Back: Stream Health Check", default every 6 hours) probes enabled proxy streams with lightweight HEAD/prefix-GET checks, tracks consecutive failures (default threshold `2` so brief blips don't drop channels), persists state to `<plugin data>/stream-health.json`, auto-hides offline streams when `AutoHideOfflineStreams` is enabled (or `?hideOffline=true`), and automatically restores channels when they come back online.
- **Combined M3U, merged XMLTV & Apple TV / mobile client JSON API:**
  - `GET /RightBack/LiveTv/Combined/channels.m3u`: unified M3U combining WBRB virtual channels and enabled proxy sources (supports `?sources=`, `?dedupe=true|false`, `?hideOffline=true|false`, `?maxChannels=750`, `?format=hls|ts|mpegts`, `?profile=crt|hd-crt|low-power`, and `?IncludeToken=true`). `format` only rewrites WBRB channel URLs; upstream FAST/IPTV stream URLs stay as they are.
  - `GET /RightBack/LiveTv/Combined/guide.xmltv`: resilient merged XMLTV guide (gzip-aware `.xml.gz` support with per-source error isolation).
  - `GET /RightBack/Client/Lineup`: fast JSON lineup with health status, `isLocal`/`isWbrbVirtual` flags, and cached current/next program data. `LogoUrl` is the custom logo or the built-in PNG. Picture format and decade fields are described below.
  - `GET /RightBack/Client/TopShelf`: lightweight JSON payload of local and featured live channels with current program title, progress, artwork, and deep links for Apple TV Top Shelf. `ArtworkUrl` falls back to the channel logo when the program has no thumbnail.
  - **Picture format and decade in `Client/Lineup`.** These fields are optional additions, and clients that ignore them are not affected. `null` means unknown, and they are always `null` for proxy channels.

    | Field | Where | Meaning |
    | --- | --- | --- |
    | `AspectRatio` | channel, `CurrentProgram`, `NextProgram` | Display shape as text: `"4:3"`, `"16:9"`, or a form like `"2.40:1"`. |
    | `AspectRatioValue` | channel, `CurrentProgram`, `NextProgram` | The same as a number, for example `1.333`. |
    | `IsInterlaced` | channel, `CurrentProgram`, `NextProgram` | `true` when the source file is interlaced. |
    | `Decade` | channel | The channel's configured decade, for example `"1980s"`. |

    On the channel, the first three describe the file on the air when the response was built, which is the commercial during a break. On `CurrentProgram` and `NextProgram` they describe the show itself. Use the program's values for a treatment that should hold through the breaks. The values come from Emby's stored media info, so black bars that are part of the picture are not detected. They describe the source file: the default stream is encoded at the source's shape, but `?profile=crt`, `?profile=hd-crt` and `?profile=low-power` streams have their own output format. The response cache and gzip work as before.
  - `GET /RightBack/Client/Health`: per-source stream health summary and optional `?source=<id>&onlyOffline=true` stream details.

### Capabilities
- `GET /RightBack/Capabilities` is available to any logged-in Emby user (not admin-only).
- It returns the plugin name, ID, version, API version, chapter prefix, feature flags (including whether debug endpoints are enabled, whether the Xtream Codes API is ready, whether Live TV timeshift is on, and the timeshift window in minutes), endpoint paths, the cached filler clip count (0 if the index has not been built yet), and `StreamProfiles` (`default`, `crt`, `hd-crt`, `low-power`).
- It contains no server file paths, private addresses, or secrets, and never starts a filler index scan.
- CLI: `rightback-remote.py capabilities`.

### Remote CLI
`tools/rightback-remote.py` (Python 3, standard library only) calls the plugin over HTTP. It reads `EMBY_URL` and `EMBY_API_KEY` from the environment, or takes `--url` and `--api-key`.

Subcommands: `status`, `logs`, `chapters`, `scan`, `undo`, `repair`, `config`, `filler`, `break`, `search`, `lineup`, `export-fs42`, `filler-audit`, `filler-convert`, `livetv-channels`, `livetv-m3u`, `livetv-guide`, `capabilities`.

- `filler-audit [--profile P] [--probe-unprobed] [--max-probe N] [--limit N]` shows the audit.
- `filler-convert [--item-id ID] [--profile P] [--max N] [--apply] [--quarantine]` is a dry run unless `--apply` is passed.

The debug endpoints (`/RightBack/Debug/...`) require an Emby admin user. `EnableDebugEndpoints` defaults to `false`. Turn it on in Settings only for remote troubleshooting.

## Installation

### Emby

1. Stop Emby Server.
2. Copy **only** `RightBack.Emby.dll` into Emby's `plugins/` folder. If an older `RightBack.Core.dll` is there, delete it.
3. Start Emby Server and open Dashboard > Plugins. "We'll Be Right Back" has a settings page.

### Jellyfin 12

Install from **Dashboard → Plugins → Repositories**, or copy `RightBack.Jellyfin.dll` and `RightBack.Core.dll` into the plugin folder. The repository manifest, Jellyfin 12 upgrade notes, and `ApiKey` authentication are in [docs/JELLYFIN-V2.md](docs/JELLYFIN-V2.md).

See `release-pkg/INSTALL.txt` for details. `release-pkg/` is a local build folder and is not stored in git.

## CRT hardware setup

Hardware guides for feeding We'll Be Right Back Live TV to real CRTs. The plugin encodes the digital stream; the playback hardware makes the analog picture.

- [docs/CRT-HARDWARE-GUIDES.md](docs/CRT-HARDWARE-GUIDES.md) — which profile to use, shared settings, and a troubleshooting checklist (overscan, aspect ratio, audio, captions).
- [docs/SD-CRT-SETUP.md](docs/SD-CRT-SETUP.md) — SD CRT over composite or RF coax with `?profile=crt` (720x480 NTSC 4:3), Raspberry Pi Zero 2 W composite, FieldStation42, and CEA-608 line-21.
- [docs/HD-CRT-SETUP.md](docs/HD-CRT-SETUP.md) — HD CRT over analog component (YPbPr) with `?profile=hd-crt` (480p / 720p / 1080i).

### HD CRT profile, GPU decode and GPU Filler converter (v1.7.0)

- **HD CRT stream profile.** `?profile=hd-crt` (alias `crt-hd`) works on both the MPEG-TS stream (`/RightBack/LiveTv/stream/{channelId}`) and the native HLS playlist (`/RightBack/LiveTv/hls/{channelId}/live.m3u8`). Pick the size with `HdCrtResolutionMode`:

  | Mode | Frame | Rate | H.264 | Video bitrate |
  | --- | --- | --- | --- | --- |
  | `1080i` (default) | 1920x1080 16:9 interlaced | 29.97 fps | Main L4.0 | about 7 Mbps |
  | `720p` | 1280x720 16:9 progressive | 59.94 fps | Main L3.2 | about 5 Mbps |
  | `480p` | 720x480 progressive, 16:9 anamorphic (SAR 32:27) | 29.97 fps | Main L3.1 | about 3.5 Mbps |

  Audio is AAC stereo 48 kHz at 192 kbps. 4:3 pictures are pillarboxed and never stretched. With `HdCrtAvoidUpscalingSd = false` (default since v1.7.1), 4:3 SD sources are scaled cleanly to full height with pillarbox bars on 1080i and 720p HD CRTs. Set it to `true` to keep SD sources (576 lines or fewer) at their own size, centered with black borders. If you want the HD CRT itself to do the upscaling, use the `480p` mode, which outputs true 480p. Only the software encoder writes true interlaced 1080i; GPU encoders send 1080 at 29.97 fps progressive. `GET /RightBack/LiveTv/Channels` shows `HdCrtStreamPath` / `HdCrtStreamUrl`. The SD `?profile=crt` is unchanged.
- **Hardware setup.** Analog component (YPbPr) wiring, CEA-770.2 / CEA-770.3 mode choice, and scanline-effect notes are in [docs/HD-CRT-SETUP.md](docs/HD-CRT-SETUP.md). Overview: [docs/CRT-HARDWARE-GUIDES.md](docs/CRT-HARDWARE-GUIDES.md).

### Broadcast overlays and GPU overlay compositing (v1.13.0)

These overlays are burned into the Live TV MPEG-TS / HLS picture. They are separate from the RightBack TV on-screen display, which stays in the client.

- **Opt-in, off by default.** `EnableLiveTvBroadcastOverlays` is the master switch. Existing streams stay unchanged until you turn it on. The per-channel corner bug from v1.4.0 is unchanged, including its original CPU `scale2ref` / `overlay` graph when the new overlays are off.
- **Now/Next lower-third.** `EnableNowNextLowerThird` draws the current and next program at the start of a show and when returning from a commercial break, for `NowNextOverlaySeconds` (3-20, default 8). Tuning in mid-show does not replay the banner unless the join is a return from a break.
- **Weather / alert ticker.** `EnableWeatherTickerOverlay` draws a ticker from the local NOAA/NWS forecast when `EnableLocalWeather` is also on. Warnings, watches, thunderstorms and similar conditions are marked `ALERT`. Duration is `WeatherTickerOverlaySeconds` (4-30, default 12). The ticker can also appear on bumpers.
- **GPU overlay compositing.** `EnableGpuOverlayCompositing` (default false) uses `overlay_vaapi`, `overlay_cuda`, `overlay_qsv` or `overlay_vulkan` with the matching `hwupload` / `hwupload_cuda` step. `LiveTvOverlayGpuBackend` is `Auto` (match the encoder, else Vulkan, else CPU), `Software`, `Vaapi`, `Cuda`, `Qsv` or `Vulkan`. If the filter or device is missing, the source size cannot be read, or a GPU overlay produces no output, the stream falls back to the CPU `overlay` filter. Encoder fallback to `libx264` still happens after that, if needed.
- **ffmpeg 5.1 limits (Emby 4.10).** `overlay_vaapi` and `overlay_vulkan` take integer `x` / `y`, so the default profile probes the source size with ffprobe. `overlay_vaapi` has no `eof_action` and blends with global alpha only, so a timed banner is split into a short overlay slice plus the rest of the segment, and a transparent corner bug stays on the CPU overlay. `overlay_vulkan` also cannot hide a timed banner, so it uses the same split. CUDA and QSV hide a timed overlay with `eof_action=pass`.
- **No CRT scanlines in the stream.** Scanlines and other display effects stay client-side in RightBack TV. The overlay renderer never draws them.
- Settings live on the plugin page under **Broadcast overlays (opt-in)**. Filter-graph planning, PNG rendering and the GPU probe live in `RightBack.Core`. Emby stores the settings, fetches the weather snapshot, and starts ffmpeg.

### Hardware-accelerated transcoding and on-screen channel bugs (v1.4.0)

- **Hardware transcoding with automatic Software fallback.** Live TV streams (default HD, `?profile=crt` NTSC 4:3, `?profile=hd-crt`, `?profile=low-power`, and native HLS) support `Auto` (default), `Software`, `Vaapi`, `Nvenc`, and `Qsv` via `LiveTvHardwareAccelMode` and `LiveTvVaapiDevicePath` (default `/dev/dri/renderD128`). `Auto` probes ffmpeg's compiled encoders (`h264_nvenc`, `h264_qsv`, `h264_vaapi`) and host GPU devices (`/dev/nvidia0` / `nvidia-smi`, `/dev/dri/renderD128`), caches the result, and picks `NVENC -> QSV -> VAAPI -> Software (libx264)`. Servers without a GPU render node (for example server BMC VGA) fall back cleanly to software `libx264` with zero errors, and a runtime safety net also falls back to `libx264` if a hardware encoder produces no output.
- **Diagnostics endpoint.** `GET /RightBack/LiveTv/HardwareAccel` (optional `?refresh=true`) reports the configured mode, effective active mode, detected ffmpeg hardware encoders, device presence, and fallback reason, shown live on the plugin settings page.
- **On-screen channel bugs / watermarks.** Each virtual channel accepts an optional `bug` object (`enabled`, `imagePath`, `corner`, `opacity`, `widthPercent`, `marginPx`, `hideAfterSeconds`, `hideDuringBreaks`) and a quick editor in the Emby settings page. Bugs scale proportionally without cropping on both default HD and CRT 720x480 NTSC 4:3 (preserving SAR 8:9 / DAR 4:3), auto-hide during commercial breaks/bumpers/idents by default, safely skip if the PNG/WebP file is missing on disk, and expose `HasBug` on `/RightBack/LiveTv/Channels` and `/RightBack/Client/Lineup`. 100% backwards-compatible with v1.3.x channel JSON.

### Marathons, smart break pacing and holiday schedules (v1.5.0)

- **Multi-part episodes stay together.** "Part 1 / Part 2", "Pt. 1 / Pt. 2", "(1) / (2)", "Part I / II / III" and files that cover several episodes (Emby `IndexNumberEnd`) are found in the same series and season. The parts always play back to back, in order, with no break or ident between them. Turn it off with `KeepMultiPartEpisodesTogether`.
- **Marathon blocks.** `MarathonBlockSize` (1 to 6, default 1) plays that many episodes of one series in a row, then moves to another series. It can be set globally, per channel (`marathonBlockSize`) or per daypart. Size 1 is exactly the old behavior. The order is still fixed by the channel and the date, so the guide, the lineup and live playback always agree.
- **Clock-aligned programming.** `ClockAlignMinutes` (0 = off, 15 or 30) fills the gap after a show with filler so the next program starts on :00, :15 or :30. It is worked out in `LiveTvTimeZoneId`, with a minimum pad (15 s) and a maximum pad (default 15 minutes) so a break is never stretched too far.
- **Filler cooldown, weights and era priority.** A commercial is not repeated within the last `FillerCooldownCount` clips (default 5) or `FillerCooldownMinutes` of schedule time. On a small library the cooldown relaxes so a break is never left empty. Clips can carry a `weight:N` tag (0.1 to 10), and clips from the break's decade are weighted by `FillerEraWeight`. Bumpers and idents use the same cooldown.
- **Fixed breaks for unscanned episodes.** `UnscannedFallbackBreakIntervalMinutes` (default 0 = off, try 8 to 12) cuts an episode that has no saved break marks at a fixed interval. It never cuts movies or clips shorter than `UnscannedFallbackMinDurationMinutes` (default 12), and it keeps clear of the first and last two minutes.
- **Holiday and seasonal overrides.** Rules have a name, a start and end month/day (year-wrapping ranges such as Dec 24 to Jan 2 work), tag / program / filler keywords, a priority and an enabled flag. They can be global (`HolidayOverridesJson`) or per channel (`holidayOverrides`, with `useHolidayOverrides` to opt out). While a rule is on, matching media is scheduled and matching commercials, bumpers and idents are preferred. If nothing matches, the normal library plays, so there is never an empty guide. `Apply Classic Holiday Presets` adds Halloween, Thanksgiving, Christmas, New Year's and Fourth of July. Your own edits are kept.
- **New metadata.** XMLTV shows `[Holiday]`, `[Marathon n of m]` and `[Part x of y]` tags in the description, and the categories `Holiday`, the holiday name, `Marathon` and `Multi-Part Episode`. `/RightBack/LiveTv/Channels` and `/RightBack/Client/Lineup` gain `HasHolidayOverrides`, `ActiveHoliday`, `MarathonBlockSize` and `ClockAlignMinutes`, and now-playing adds `MarathonLabel`, `MultiPartLabel`, `ActiveHoliday` and `PadSeconds`. Existing fields are unchanged.
- **Holiday API.** `GET /RightBack/LiveTv/Holidays` lists the rules, the presets and each channel's active holiday. `POST /RightBack/LiveTv/Holidays/ApplyDefaults` (admin, optional `Overwrite`) merges the presets into the saved rules.
- **Settings page.** A new "Marathons, Smart Break Pacing & Holiday Schedules" section, a per-channel Programming row, and the preset button. Unsaved Channels JSON is kept when you use it.
- A scanned episode with no break marks looks the same as an unscanned one, so the fixed-break fallback also applies to it.

### Guide polish, collections, live state, sign-off sequences and FieldStation42 (v1.6.0)

- **Collection and playlist channels.** A channel can pull from Emby collections (`collectionNames`), playlists (`playlistNames`) or by id (`sourceCollectionIds`). These add to each other, then the genre, tag and studio filters narrow the result.
- **Richer guide.** XMLTV now has `<sub-title>` (only when it is different from the title), `<date>`, `<rating>`, `<icon>` (channel logo from `logoUrl`, or the plugin's built-in PNG when `logoUrl` is empty; program thumbnail from Emby) and `<episode-num>` in `xmltv_ns` and `onscreen` form.
- **Automatic channel logos.** `GET /RightBack/Logos/{key}.png` (`[Unauthenticated]`) serves a self-contained 320x180 PNG for every built-in market affiliate (callsign, channel number, network colors) and every cable / default / TV Guide / Weather channel. Leave `logoUrl` empty to use the built-in logo; a custom `logoUrl` always wins. Optional `CustomLogoDirectory` serves your own `.png` / `.webp` / `.jpg` files named by slug, callsign or channel number before the generated badge. Behind a reverse proxy, logo links honor `X-Forwarded-Proto` and `X-Forwarded-Host`. The same resolved URL is used on `/RightBack/Client/Lineup`, Top Shelf `ArtworkUrl` fallback, XMLTV, M3U `tvg-logo`, and `/RightBack/LiveTv/Channels`. `/RightBack/Client/Lineup` and `/RightBack/Client/TopShelf` still require a normal Emby login or `api_key`; RightBack TV already sends `X-Emby-Token` on those API calls. The `LogoUrl` values they return stay token-free (`http://host:8096/emby/RightBack/Logos/{key}.png`). Loading that PNG does not need a token. If a client prefers, sending `X-Emby-Token` or `?api_key=` on the logo GET also works.
- **Live state for clients.** `/RightBack/Client/TopShelf` and `/RightBack/Client/Lineup` add `PlaybackSegmentKind` (Program, CommercialBreak, BumperOut, BumperIn, Ident, SignOff, UpNext), `IsInCommercialBreak`, `SecondsUntilNextBreak`, `BreakSecondsRemaining`, `ProgramSecondsRemaining`, `ProgressPercent`, `ActiveDaypart`, `ActiveHoliday`, `MarathonEpisodeIndex`, `MarathonBlockSize`, `UpNextTitle` and `UpNextStartUtc`. Existing fields are unchanged.
- **Sign-off sequences.** `signOffSequence` (or `signOffClipOrder`) lists clips such as `anthem; test-pattern; bars`. The first steps play once and the last one loops until sign-on. Leave it empty for the v1.3.0 behavior.
- **FieldStation42 export and sync.** `GET /RightBack/LiveTv/FieldStation42/Export` shows the `station_conf` JSON for each enabled channel (add `?ChannelId=` to filter, or `&File=name.json` for one raw file). It works with no FieldStation42 box. `POST /RightBack/LiveTv/FieldStation42/Sync` (admin) is a dry run unless you send `DryRun=false`. It only writes safe `name.json` files inside `Fs42ConfDirectory`, never creates that folder, and skips files it did not write unless you send `Overwrite=true` (a `.bak` copy is kept).
- **Emby catalog.** See [docs/EMBY-CATALOG.md](docs/EMBY-CATALOG.md) and `meta/emby-catalog-entry.json`.

### Onboarding, Local Weather, Rolling TV Guide & CRT Authenticity (v1.9.0)

- **First-Run Setup Wizard:** Guided 4-step setup banner on the Emby settings page (ZIP & market lineup picker, Filler library & overnight defaults check, Modern HD / SD CRT / HD CRT / Mixed display profile, and one-click safe merge apply) backed by `GET /RightBack/SetupWizard/Status` and `POST /RightBack/SetupWizard/Apply`. Dismissible and re-runnable anytime.
- **Free Local Weather & "Local on the 8s" Channel:** Uses free NOAA/NWS (`api.weather.gov`, zero API key) for US ZIP codes with a 30-minute cache and graceful offline fallback. Exposes `GET /RightBack/Weather/Current` and an optional retro weather channel (`weather-local`, default channel `36`) + weather bumper renderer.
- **Rolling TV Guide / Prevue Channel:** Optional synthetic `tv-guide` channel (default slot `99`, auto-shifted on conflict) rendering live "Now & Next" listings across all enabled WBRB channels as a playable MPEG-TS and HLS stream (Default, `?profile=crt`, `?profile=hd-crt`, and `?profile=low-power`).
- **Multi-Audio, Subtitles & Date-Range Filtering:** Per-channel `preferredAudioLanguage` (e.g. `eng`, `spa`, `jpn` mapped safely with fallback to `0:a:0?`), `preferredSubtitleLanguage`, `burnInSubtitles`, and `minYear` / `maxYear` content date-range filtering (e.g. `1985`–`1999` for a 90s channel), preserved in Channel Pack export/import.
- **CEA-608 Closed Captions (opt-in):** `EnableClosedCaptions608` enables ATSC A/53 closed-caption SEI pass-through (`-a53cc 1` on `libx264` and NVENC) and copies caption/subtitle tracks on MPEG-TS streams. Note: digital ATSC/HD-CRT/MPEG-TS closed captions work directly in `ffmpeg`; analog composite Line 21 VBI output on SD CRTs still requires an external hardware VBI inserter or composite VBI driver. See [docs/SD-CRT-SETUP.md](docs/SD-CRT-SETUP.md).

### Interop, filler loudness, Channel Packs, and break audit (v1.8.0)

- **Filler loudness control.** `EnableFillerLoudnessNormalization` (default `true`) levels commercials, bumpers, idents, and sign-offs in Live TV streams. Show audio is never changed. `FillerLevelingMode` picks how:
  - `cap` (default): clips keep their own loudness, plus the `FillerVolumeDb` trim. A clip is only moved when it would air more than `FillerMaxJumpDb` (default `6` dB, clamped `0..20`) louder or quieter than the show or than the clip before it, and then only to that limit. The show is measured over the last minute before the break. A clip that is not measured in time, such as the first one after tuning in, is brought to the show's level (or `FillerTargetLufs`) with `loudnorm`.
  - `match`: every clip is brought to `FillerTargetLufs` (default `-16.0`, clamped `-30.0..-10.0`) with `loudnorm`.

  `FillerVolumeDb` (default `-2.0` dB, clamped `-12.0..+6.0`) is an extra trim in both modes. `FillerConvertNormalizeAudio` (default `true`) applies `loudnorm` when the overnight Filler converter re-encodes audio (never forcing remux-only clips to re-encode).
- **Joins between filler clips.** Each filler clip fades its audio and picture in and out over 0.2 seconds, a quick dip to black. Next to a show only the filler side fades.
- **Channel Pack export & import.** `GET /RightBack/ChannelPack/Export` exports channels, dayparts, holiday presets, and break/loudness settings as a portable `schemaVersion: 1` JSON file (never exporting secrets or API keys). `POST /RightBack/ChannelPack/Import` supports `mode=merge` (default, skipping channel-number collisions) or `mode=replace` with `dryRun=true` preview.
- **FieldStation42 Station API (`:4242`) & `streaming` station export.** `GET /RightBack/LiveTv/FieldStation42/Export?Mode=streaming&Profile=crt` outputs FS42 `network_type: "streaming"` configs pointing at WBRB HLS playlists. Set `Fs42ApiBaseUrl` and optional `Fs42ApiKey` (sent via `X-API-Key`, never logged or exported) to push directly with `POST /RightBack/FieldStation42/Push`.
- **Break-pacing & dead-air audit.** `GET /RightBack/Diagnostics/BreakAudit` (and the non-fatal `BreakPacingAudit` check inside `POST /RightBack/Diagnostics/SelfTest`) flags channels with empty program pools, thin filler pools, long unbroken runs without break marks, or schedule gaps. A channel's own fallback break interval counts before the global one, and 0 on the channel means off.

### Remote self test and live smoke test (v1.6.1)

- **In-plugin self test.** `POST /RightBack/Diagnostics/SelfTest` (Emby admin, and `EnableDebugEndpoints` must be on, otherwise 403) runs six read-only checks inside Emby: `HardwareAccelProbe`, `FfmpegFiltergraphDryRun`, `CollectionsAndPlaylistsLoader`, `FillerIndexHealth`, `FieldStation42MountAccess` and `ChannelsAndStreams`. It returns `overallPass`, `passedCount`, `warningCount`, `failedCount`, `durationMs`, `pluginVersion`, `serverTimeUtc` and `checks[]` (`name`, `status` pass / warn / fail, `durationMs`, `message`, `details`). Warnings do not fail the run. The only thing it writes is a temporary `.wbrb-selftest-<guid>.tmp` file in the FieldStation42 folder (if you set one), and it deletes that right away.
- **Remote smoke test.** `scripts/live-emby-smoke.py` needs only Python 3. Put an Emby admin API key in `EMBY_API_KEY` and run it from any machine that can reach Emby:

```bash
EMBY_API_KEY=... scripts/live-emby-smoke.py --base-url http://192.168.1.244:9096 --channel nickelodeon --expect-version 1.13.0.0
```

  Options: `--base-url`, `--channel`, `--expect-version`, `--skip-crt`, `--json`, `--require-selftest`. It checks the plugin, HardwareAccel, Channels, Holidays, Client Lineup and TopShelf, the FieldStation42 export, the M3U and XMLTV feeds, a live HLS tune (segments, UTC timestamps, MPEG-TS sync bytes) and the CRT stream, then runs the server self test. It prints a pass / warn / fail table and exits 1 if any check failed. The two stream checks each take one stream slot for a few seconds. The key is only sent in the `X-Emby-Token` header and is never printed.

### Debug diagnostics and crash reports (opt-in)

- Off by default (`EnableDiagnosticsReporting = false`). The plugin never phones home and never sends a diagnostics report on its own.
- When an administrator turns reporting on, recent plugin exceptions are kept in a bounded in-memory ring (`DiagnosticsMaxCrashEntries`, default 25, clamped 5–100). Turning the setting off clears the buffer.
- Administrators can preview or download a redacted JSON bundle and open a pre-filled GitHub issue. Sharing is always a manual step after preview:
  - `GET /RightBack/Diagnostics/Preview`
  - `GET /RightBack/Diagnostics/Download` (`wbrb-diagnostics-YYYYMMDD-HHMMSS.json`)
  - `POST /RightBack/Diagnostics/Clear`
- Those endpoints are admin-only and return HTTP 403 while reporting is off.
- Redaction scrubs API keys, tokens, passwords, hashes, local file paths, IP addresses, emails, media titles, and external IPTV/M3U URLs. The ZIP / region is omitted unless `DiagnosticsIncludeZipRegion` is on. The bundle includes plugin/host versions, a settings summary of booleans/enums/counts, health counters, and the redacted crash list. FFmpeg is reported as available plus a version string, never a local path.

## Hardware & GPU Baseline

We'll Be Right Back encodes every live channel stream itself, so the hardware you pick mainly affects how many channels can play at the same time.

### Hardware tiers

| Tier | Streams at once | Suggested hardware |
| --- | --- | --- |
| **Minimum** | 1–2 | Any modern CPU, no GPU needed. Uses the software `libx264` fallback. The default `LiveTvMaxConcurrentStreams = 2` fits this tier. |
| **Everyday baseline** | 2–4 | Built-in Intel QuickSync graphics: an Intel N100 / N150 mini PC, or an 8th–14th Gen Intel Core (UHD 630 / 730 / 770). No separate graphics card needed. |
| **CRT broadcast sweet spot** | 8 CRT channels + HD | Intel Arc A310 / A380, or a Turing or newer NVIDIA card with a 12-stream cap or no cap (`GTX 1650/1660`, `RTX 3050/3060`, `RTX A2000`). |
| **Heavy multi-room** | 12–16 | Intel Arc or NVIDIA `RTX A2000` (no encode session cap). Raise `LiveTvMaxConcurrentStreams` up to 16 (the maximum allowed). |

### How We'll Be Right Back uses hardware acceleration

- We'll Be Right Back starts its own `ffmpeg` process for each live segment. Its GPU encoding does not need Emby Premiere.
- `LiveTvHardwareAccelMode = Auto` (the default) probes `NVENC` (`h264_nvenc`), then `QSV` (`h264_qsv`), then `VAAPI` (`h264_vaapi`), and falls back to CPU `libx264`. The VAAPI / QSV render device is set with `LiveTvVaapiDevicePath` (default `/dev/dri/renderD128`).
- **Since v1.7.0, the GPU can also decode** (`LiveTvEnableHardwareDecode`, default on): `-hwaccel cuda`, `qsv` or `vaapi` is added when the effective mode is NVENC, QSV or VAAPI. Scaling, the channel-bug overlay and the upload to the GPU still run on the CPU unless the opt-in GPU overlay compositor (v1.13.0) is on. Software mode, or a failed GPU decode, falls back to software decode.
- **Since v1.7.0, the overnight Filler converter can use the GPU** (`FillerConvertUseHardwareAccel`, default on). It uses the same mode and probe order as Live TV (NVENC, QSV, VAAPI) and falls back to `libx264` (low priority, `-threads 1`) when there is no GPU or the GPU encode fails. It never upscales.

### Platform and card caveats

- **NVIDIA encode session limits:** 12 on Turing and newer GeForce cards (`GTX 1650/1660`, `RTX 3050/3060`), 8 on `T400/T600/T1000/RTX A400/A1000`, and unlimited on `RTX A2000`. Avoid the 8-session cards if you plan to run 8 CRT channels and HD streams at the same time, because they leave no room for the HD streams.
- **TrueNAS SCALE 25.10+** uses NVIDIA's open kernel driver, which supports Turing and newer cards only. Skip older Pascal cards such as `Quadro P400/P620/P2000`.
- **AMD** GPUs work through VAAPI, though Intel QuickSync / Arc and NVIDIA are the most widely tested options on Emby and TrueNAS.

## Building and testing from source

Requires the .NET 10 SDK to build the Jellyfin host. The same SDK builds the Emby plugin, `RightBack.Core`, and the tests.

```bash
dotnet build RightBack.sln -c Release
dotnet test RightBack.sln -c Release
```

The test suite covers `RightBack.Core`, the Emby host, and the Jellyfin host.

## Roadmap

- **Emby Live TV virtual channels (done in v1.2):** M3U tuner playlist, XMLTV guide and live MPEG-TS streams that play shows with commercial breaks at the saved `WBRB Break` marks.
- **Filler format compatibility (done in v1.1, opt-in):** Audit, overnight low-priority converter, verification before replace, and quarantine are available through `/RightBack/Filler/Audit`, `/RightBack/Filler/Convert`, and the `filler-audit` / `filler-convert` CLI commands. The `+faststart` (moov atom position) check was added in v1.2.
- **Bumpers, idents and daypart schedules (done in v1.3.0):** era-matched "we'll be right back" bumpers, station idents and sign-offs, plus optional time blocks per channel.
- **tvOS HLS polish, five more classic cable markets and a 16-stream cap (done in v1.3.1).**
- **Hardware-accelerated transcoding (VAAPI / NVENC / QSV with Software fallback) and on-screen channel bugs (done in v1.4.0).**
- **Multi-part episodes, marathons, clock-aligned pacing, filler cooldown, unscanned-episode breaks and holiday overrides (done in v1.5.0).**
- **Collections, richer guide, live client state, sign-off sequences, FieldStation42 export and sync, and Emby catalog prep (done in v1.6.0).**
- **Remote self test and live smoke test script (done in v1.6.1).**
- **HD CRT profile, GPU decode for Live TV and a GPU Filler converter (done in v1.7.0).**
- **Opt-in Now/Next and weather overlays, with VAAPI / CUDA / QSV / Vulkan compositing and CPU fallback (done in v1.13.0).**
- **Low-power Live TV stream profile for small clients (done in v1.13.0).**
- **Jellyfin v2.0:** Jellyfin 12 host on .NET 10 over `RightBack.Core`, with Media Segments, JPRM packaging, and repository install notes in [docs/JELLYFIN-V2.md](docs/JELLYFIN-V2.md).

## License

MIT. See [LICENSE](LICENSE).

---

Built by [CraZyP Productions](https://crazypproductions.com), a division of [CraZyP Industries LLC](https://crazypindustries.com). We'll Be Right Back works with [RightBack TV](https://crazypproductions.com/rightbacktv) for Apple TV.
