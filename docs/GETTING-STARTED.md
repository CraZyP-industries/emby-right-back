# Getting started

We'll Be Right Back finds natural commercial-break points in classic TV episodes and movies and saves them as chapter marks in the server database. It never writes into media files during a break scan. Live channels then play commercials, bumpers, and station idents from a Filler library at those marks.

This guide covers install, first settings, the Filler library, the overnight scanner, uniform 5-minute chapters, and resolution-aware encoding that never upscales.

Related: [documentation hub](README.md), [Live TV and channels](LIVE-TV-AND-CHANNELS.md), [Jellyfin v2.0](JELLYFIN-V2.md).

## Requirements

| Host | Version | Plugin |
| --- | --- | --- |
| Emby Server | 4.8, 4.9, or 4.10 (catalog minimum `4.8.0.0`) | Emby plugin 1.15.10, one file: `RightBack.Emby.dll` |
| Jellyfin | 12.0 or later in the 12.x line (`targetAbi` `12.0.0.0`) | Jellyfin plugin 2.2.10: `RightBack.Jellyfin.dll` and `RightBack.Core.dll` |

Both hosts need `ffmpeg` (and `ffprobe` for filler audit / convert on Emby). Blank `FfmpegPath` uses the server's configured ffmpeg. Blank `FfprobePath` looks next to ffmpeg, then `/bin/ffprobe`, then `ffprobe` on `PATH`.

The break scanner, filler converter, and Live TV encoder never upscale. A 4:3 SD clip stays at its native size.

## Install on Emby 4.8–4.10

1. Stop Emby Server.
2. Copy **only** `RightBack.Emby.dll` into Emby's `plugins/` folder. If an older `RightBack.Core.dll` is there, delete it. Emby 4.10+ did not load a separate companion `RightBack.Core.dll`.
3. Start Emby Server and open **Dashboard → Plugins**. **We'll Be Right Back** has a settings page.

Plugin id: `b7d484d4-4e2a-45b2-af81-be8376a07cee`. Catalog notes: [EMBY-CATALOG.md](EMBY-CATALOG.md). Data sheet: [`meta/emby-catalog-entry.json`](../meta/emby-catalog-entry.json).

`DryRunPreviewOnly` is **on** by default. A fresh install writes a preview report and does not change chapters until you turn preview off.

After upgrading from 1.13.2, clear the plugin `logos` disk cache so holiday channel badges redraw with the shorter `holiday-` prefix stripped and wrapped titles.

## Install on Jellyfin 12

Follow [JELLYFIN-V2.md](JELLYFIN-V2.md). Short path:

1. Build or download `rightback-jellyfin_2.2.10.zip` (`RightBack.Jellyfin.dll` and `RightBack.Core.dll`).
2. Host [`meta/jellyfin-manifest.json`](../meta/jellyfin-manifest.json) after you fill in the zip MD5 and download URL, or copy both DLLs into a plugin folder such as `plugins/We'll Be Right Back_2.2.10.0/`.
3. Restart Jellyfin and open **Dashboard → Plugins → We'll Be Right Back**.

After upgrading from 2.0.2, clear the plugin `logos` disk cache so holiday channel badges redraw.

Jellyfin 12 uses `?ApiKey=`, not `?api_key=`. Plugin routes are at the server root (`/RightBack/...`). There is no `/emby` prefix.

The Jellyfin host publishes saved `WBRB Break` chapters as **Commercial** Media Segments. Enable the We'll Be Right Back segment provider on the libraries you scan if Jellyfin does not enable new providers automatically.

Keep Jellyfin **Commercial skip = None** on those libraries. Each Commercial Media Segment is a 1 ms marker at the `WBRB Break` point. The surrounding file still holds show footage. Live TV inserts filler at the matching marks. Library play treats the chapters as bookmarks. Handheld and Nostalgex notes: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).

The filler converter, Library Optimizer, and baked-in bars jobs are not part of the Jellyfin host.

## First configuration

Open the plugin settings page. The First-Run Setup Wizard can set a ZIP / market lineup, check the Filler library, pick a display profile (`modern-hd`, `sd-crt`, `hd-crt`, or `mixed`), choose holiday channels, and merge starter channels. Christian and American holidays start checked; other traditions start unchecked. A holiday below 8 matching items or 240 minutes is greyed out as `Needs more media` and stays unchecked. Optional themed holiday sub-channel presets stay unchecked until you turn them on. Wizard endpoints: `GET /RightBack/SetupWizard/Status` and `POST /RightBack/SetupWizard/Apply` (`SelectedHolidayIds`, `SelectedHolidayPresetIds`). Preview themed numbering and duplicate cuts with `GET /RightBack/HolidayPresets/Preview`.

Useful defaults on a fresh install:

| Setting | Default | Meaning |
| --- | --- | --- |
| `DryRunPreviewOnly` | `true` | Scans write a preview report and do not change chapters |
| `EnableBreakMarkSharing` | `false` | Opt-in reuse of break marks between Emby and Jellyfin. See [Break sharing](BREAK-MARK-SHARING.md) |
| `OvernightScanHour` | `3` | Daily scan hour, server local time, 0–23. Used when the task is first registered; later changes go in Scheduled Tasks |
| `OvernightMaxItems` | `0` | `0` means no limit |
| `ScanEpisodes` / `ScanMovies` | `true` / `true` | What the overnight scan looks at |
| `PerItemTimeoutMinutes` | `60` | ffmpeg timeout per item, clamped 1–240 |
| `FillerLibraryName` | `Filler` | Library that holds commercials and bumpers |
| `FillerIndexCacheMinutes` | `15` | How long the filler index is cached |
| `DefaultBreakSeconds` | `180` | `/Filler/Break` length when `Seconds` is omitted |
| `CommercialCooldownMinutes` | `60` | Same commercial is not served again within this many minutes (`0` disables) |
| `MovieFirstActSeconds` | `1080` | Movie opening act before the first break (18 minutes) |
| `MovieBreakIntervalSeconds` | `660` | Movie break spacing after the first act (11 minutes) |
| `MovieLateActIntervalSeconds` | `540` | Tighter movie spacing in the late-act window (9 minutes). `0` keeps the main interval |
| `MovieLateActWindowSeconds` | `1800` | Seconds from the end of a movie that use late-act spacing (30 minutes). `0` disables late-act tightening |
| `MovieSnapWindowSeconds` | `120` | ±2-minute snap window around each movie target |
| `BreakChapterLabel` | `WBRB Break` | Chapter prefix (`WBRB Break 1`, …) |
| `AutoChapterIntervalSeconds` | `300` | Uniform auto-chapter interval to ignore |
| `AutoChapterToleranceSeconds` | `2` | Allowed jitter when matching that interval |
| `StripUniformAutoChapters` | `true` | Remove uniform auto-chapters when writing break marks |
| `EnableLiveTvChannels` | `true` | Virtual Live TV endpoints |
| `LiveTvMaxConcurrentStreams` | `2` | Simultaneous Live TV streams, clamped 1–16 |
| `LiveTvDefaultBreakSeconds` | `90` | Default virtual-channel break length, clamped 15–300 |
| `EnableOnDemandBroadcast` | `false` | Opt-in finite live-style playback of one movie or episode |
| `EnableOnDemandClosingBumper` | `false` | Optional closing ident after an on-demand broadcast |
| `EnableDebugEndpoints` | `false` | Admin `/RightBack/Debug/*` routes |

Set `DefaultZipCode` (and `DefaultDmaOverride` for a border ZIP) if you want local stations. The plugin already bundles a public-domain ZIP-to-market map for the 12 built-in markets. `ZipDmaTablePath` can still point at an override `zip_code`, `dma_code`, `dma_description` TSV/CSV. `GET /RightBack/Lineup?Zip=...` (optional `Dma`, `Channels`, `Year`) returns the local lineup. See [Station history](STATION-HISTORY.md).

If the server runs in UTC (common in Docker), set `LiveTvTimeZoneId` (for example `America/New_York`). Blank uses the server's own zone.

## Commercial and filler libraries

Create a library named `Filler` (or change `FillerLibraryName`) and put short clips in it. Folder names give type, channel, and decade. The parser is case-insensitive and accepts `/` or `\`.

Typical layout:

```
Filler/
  commercials/nbc/1980s/spot.mp4
  bumpers/wcbs/1990s/brb.mp4
  bumpers/nbc/1990s/pre/wbrb.mp4
  bumpers/nbc/1990s/post/back.mp4
  idents/nickelodeon/1990s/ident.mp4
  signoffs/cbs/anthem.mp4
  _shared/commercials/generic.mp4
```

Recognized type folders include `commercial` / `commercials`, `bump` / `bumps` / `bumpers`, `idents` / `ident`, `station-ids` / `station_id`, `signoff` / `signoffs`, `offair` / `off_air`, and `promos`. Shared folders such as `_shared`, `shared`, and `generic` are not treated as station names.

Under `bumpers/`, a `pre` / `out` / `brb` folder is a "we'll be right back" clip and a `post` / `in` / `back` folder is a "now back to our show" clip. A clip can also be named or tagged `bumper`, `ident`, `wbrb`, `brb`, or `signoff`.

Channel alias matching maps network or call-sign names onto the folders that exist. `nbc` or `wnbc` can match `ny_wnbc`. If nothing matches, shared clips are used.

`GET /Filler/Clips` lists clips (`Channel`, `Type`, `Decade`, `Market`, `MaxDuration`, `Refresh`). `GET /Filler/Break` builds a filled break (`Seconds`, `Channel`, `Decade`, `Bumps` default true, `Market`, `Refresh`). Both need a login.

New clips go through the staging inbox. `MaxClipSeconds` defaults to 120. `_review` and `_inbox` are excluded from indexing. Dry-run stays on until you apply. Read-only `/fieldstation42` mounts stay report-only unless `FillerStagingAllowCopyFromReadOnly` is turned on, and even then the mount is copy-only. Details: [Filler staging import](FILLER-STAGING.md).

A channel can limit commercials, bumpers, and idents to Emby / Jellyfin tags or collections with `fillerPools` in the Channels JSON. An empty pool falls back to the normal filler so a break is never silent. Details are on the settings page.

## Overnight break scanner

The scheduled task **We'll Be Right Back: overnight break scan** runs daily at `OvernightScanHour` (default 3:00 AM, server local time). ffmpeg runs at below-normal priority with `-threads 1` (`BreakDetectionOptions.Threads` default 1), one item at a time.

**TV episodes:** black frames, silence, and `scdet` scene cuts are scored together. Defaults: `BlackMinDurationSeconds` 0.35, `SilenceNoiseDb` -50, `SilenceMinDurationSeconds` 0.40, `SceneChangeThreshold` 10, `MinSpacingSeconds` 180, `IntroGuardSeconds` 120, `OutroGuardSeconds` 90, `OverlapWindowSeconds` 1.5, `MinConfidenceScore` 0.45.

**Movies:** the first break sits at `MovieFirstActSeconds` (default 1080). Later targets use `MovieBreakIntervalSeconds` (default 660). Once a placed target is inside the last `MovieLateActWindowSeconds` (default 1800), later steps use `MovieLateActIntervalSeconds` (default 540). Each target uses a ±`MovieSnapWindowSeconds` window (default 120):

1. the best scored black/silence cue in the window;
2. otherwise the nearest `scdet` scene cut;
3. otherwise the exact target time.

The first snap cannot move a break back into the opening act. The outro guard still keeps breaks out of the credits tail. TV episode detection is unchanged. Dry-run preview uses the same movie planner and does not write chapters while `DryRunPreviewOnly` is true.

Preview mode (`DryRunPreviewOnly = true`) writes a report and does not change chapters. Before the first write, original chapters are saved to a JSON snapshot (`SnapshotDirectory`, blank = `<plugin data>/snapshots`). Undo restores the snapshot. Repair re-applies saved break marks after a metadata refresh.

On Emby, admin debug routes (need `EnableDebugEndpoints = true`):

- `GET /RightBack/Debug/Status`
- `GET /RightBack/Debug/Logs` (`Lines`, `Category`, `Level`)
- `GET /RightBack/Debug/Chapters?ItemId=`
- `POST /RightBack/Debug/ScanItem` (`ItemId`, `DryRun` default true, `ForceWrite`)
- `POST /RightBack/Debug/Undo` / `POST /RightBack/Debug/Repair` (`ItemId`, `Force`)

While `DryRunPreviewOnly` is true, `DryRun=false` alone stays a dry run unless `ForceWrite=true`.

## Files that already have the original commercials

Some recordings still contain the commercials that aired with the show. Tag those files so We'll Be Right Back plays them as they are.

Add the tag `wbrb-original-filler` to the episode, the movie, the season, or the series. The match is the whole tag. Case and extra spaces do not matter. A longer tag such as `wbrb-original-filler-extra` does not match.

A tagged file plays as one piece. Live TV and on-demand playback do not insert plugin commercials, bumpers, idents, or show promos into it. The guide length is the file length. The overnight scan, a manual scan, and Repair skip the item and leave its chapters alone. The skip is not stored in the no-breaks list, so removing the tag lets a later scan run. Undo still restores the original chapters if you ask for it.

If the file already has `WBRB Break` chapters when you add the tag, those chapters stay. Playback ignores them while the tag is present. Overlays and tickers are not filler, so they keep working. Audio, aspect, and re-encode behavior stay the same.

Adding or removing the tag does not need a server restart. The next tune keeps the previous channel list and refreshes it in the background. The library snapshot can stay on the old tags for up to 2 minutes, and the guide rebuilds after that. A stream that is already playing finishes the queue it already started. The new tag takes effect on the next tune after that refresh, and on a long stream when that stream asks for the next block of programs.

## Uniform 5-minute chapters

Emby can invent chapters every 5 minutes (`AutoChapterIntervalSeconds` default 300, tolerance `AutoChapterToleranceSeconds` default 2). The scanner treats a list as uniform auto-chapters when there are at least 3 plain chapters and the gaps match that interval. Those generated marks are ignored as break hints. Intro, credits, and real disc chapters are kept.

Items with real chapters are scanned like any other: break marks are added next to the existing chapters. When `StripUniformAutoChapters` is true, uniform auto-chapters are removed as the break marks are written.

Jellyfin dummy chapters use the same filter, with the interval taken from plugin settings.

## Resolution-aware encoding without upscaling

Live TV, the filler converter, the Library Optimizer, and baked-in bar crops all refuse to make a picture larger than the source. `NoUpscaleCalculator` caps width and height to the source (after sample-aspect correction).

Filler converter profiles (`FillerConvertProfile`, default `UniversalMp4`):

| Profile | Cap | Notes |
| --- | --- | --- |
| `UniversalMp4` | native resolution | Default. Keeps the clip's own size |
| `Fs42CrtSd` | SD CRT | FieldStation42 / CRT path |
| `NostalgexHd720` | 1280x720 | Never upscales a smaller clip |
| `NostalgexHd1080` | 1920x1080 | Never upscales a smaller clip |
| `DirectEmby` | none | Never re-encodes |

On Emby, `GET /RightBack/Filler/Audit` (admin) reports `UniversalOk`, `NeedsRemux`, `NeedsReencode`, `Unprobed`, or `Corrupt`. Query: `Profile`, `ProbeUnprobed` (default false), `MaxProbe` (default 50), `Limit`, `CheckFastStart` (default true). An MP4 that is otherwise fine but has `moov` after `mdat` is marked `NeedsRemux` with reason `missing_faststart`; the converter stream-copies it with `-movflags +faststart`. `POST /RightBack/Filler/Convert` is a dry run unless `DryRun=false`. Overnight convert is off by default (`EnableOvernightFillerConvert = false`, `FillerConvertDryRun = true`, `FillerConvertHour` default 4, `FillerConvertMaxItemsPerRun` default 15, clamped 0–500). `FillerConvertUseHardwareAccel` defaults to true and falls back to `libx264`. Output is never larger than the original; a converted file that fails verification is discarded and the original stays.

Corrupt clips move to the quarantine folder only when `FillerQuarantineCorruptFiles` (or `quarantine=true`) is on and the run is not a dry run. They are never deleted. The default folder is `<plugin data>/quarantine`. The converter shares the break-scan lock, so it never runs while a scan is running.

`?profile=low-power` on Emby Live TV also never upscales: sources smaller than the 640x480 box sit centered with black borders. See [Live TV and channels](LIVE-TV-AND-CHANNELS.md).

## Overnight filler checks (optional)

Three Emby scheduled tasks for the Filler library. All are off by default. None of them changes, moves, or deletes a media file.

| Task | Switch | What it does |
| --- | --- | --- |
| Periscope Film card check | `EnableFillerCardCheck` | Tags clips that begin or end with a still Periscope Film card `PeriscopeFilmCard`. Matching uses 256-bit dHash/aHash fingerprints; no title-card image is bundled. The clip stays in rotation |
| Show promo tagging | `EnableFillerPromoTagging` | Adds `promo-for:<title>` so a promo plays only before that program |
| Filler loudness measurement | `EnableFillerLoudnessScan` | Stores loudness and peak in `filler-loudness.json` for `FillerLevelingMode = cap` |

The checks start at `FillerJobsHour` (1:00 AM), run one clip at a time at below-normal priority, pause while anyone is watching, and stop starting new clips after `FillerJobsStopHour` (7). Shared limits: `FillerJobsMaxClipsPerNight` (300), `FillerJobsPauseSeconds` (2). A clip is read again only when its size or date changes. Library Optimizer, baked-in bars, and other Emby file jobs: [Emby library jobs](EMBY-LIBRARY-JOBS.md).

## After the first scan

1. Leave `DryRunPreviewOnly` on, run the overnight task (or wait for 3:00 AM), and read the preview report.
2. When the marks look right, turn preview off and scan again.
3. Add Live TV: [Live TV and channels](LIVE-TV-AND-CHANNELS.md). On-demand live-style playback of one title stays off until `EnableOnDemandBroadcast` is true.
4. CRT playback: [CRT hardware guides](CRT-HARDWARE-GUIDES.md).
5. Third-party apps: [Third-party clients](THIRD-PARTY-CLIENTS.md). Handhelds and Nostalgex: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).
6. Optional Emby file jobs: [Emby library jobs](EMBY-LIBRARY-JOBS.md).
