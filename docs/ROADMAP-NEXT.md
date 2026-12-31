# Next roadmap: shipped phases and completed follow-ups

This document began as an implementation-ready design for four roadmap candidates, grounded in `main` at `1ea2bd2101e9f68a314ba0dd8e68bedf44e8b08d` (Emby plugin **1.13.0**, Jellyfin plugin **2.0.0**). As of `main` `245b3146faf823e3fe4a3df66915e794c4d0c83f` (`v1.13.0` / `jellyfin-v2.0.0`), **Phases 1–4 are all shipped**:

| Phase | What shipped | PR |
| --- | --- | --- |
| 1 | `_review/` filler staging import | [PR #55](https://github.com/CraZyP-industries/emby-right-back/pull/55) |
| 2 | Station history DB and ZIP / market map | [PR #54](https://github.com/CraZyP-industries/emby-right-back/pull/54) |
| 3 | Argosy / AYN Thor Max and Nostalgex docs, with locked **Commercial skip = None** | [PR #56](https://github.com/CraZyP-industries/emby-right-back/pull/56) |
| 4 | Opt-in on-demand live-style broadcast playback | [PR #57](https://github.com/CraZyP-industries/emby-right-back/pull/57) |

Follow-ups after phases 1–4 are also shipped for the `v1.13.1` / `jellyfin-v2.0.1` patch:

| Follow-up | What shipped | PR |
| --- | --- | --- |
| Jellyfin HLS timeshift | Opt-in `EnableLiveTvTimeshift` (default **false**), matching Emby. On-demand sessions still ignore timeshift. | [PR #59](https://github.com/CraZyP-industries/emby-right-back/pull/59) |
| Remaining-market station history | Public-record historical call signs for the other 11 built-in markets. | [PR #60](https://github.com/CraZyP-industries/emby-right-back/pull/60) |
| Near-zero-length Media Segment markers | `BreakSegmentPlanner` emits a 1 ms `Commercial` marker. Commercial skip stays **None**. | this patch |

The original design sections below are kept as the implementation record. Later headings still describe the candidates as they were specified.

Related: [documentation hub](README.md), [Live TV and channels](LIVE-TV-AND-CHANNELS.md), [Third-party clients](THIRD-PARTY-CLIENTS.md), [Jellyfin v2.0](JELLYFIN-V2.md), [Getting started](GETTING-STARTED.md), [Station history](STATION-HISTORY.md), [Filler staging import](FILLER-STAGING.md), [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).

Effort labels (**small** / **medium** / **large**) are estimates of how many subsystems must change, how invasive the edits are, and which client or data risks apply. They are planning labels for Paul, not calendar time.

## Current baseline (verified)

| Area | What exists today | What does not exist |
| --- | --- | --- |
| Library playback | Overnight scan writes `WBRB Break` chapters (`BreakMark.DefaultLabel`). Jellyfin publishes those marks as `Commercial` Media Segments via `RightBackMediaSegmentProvider` and `BreakSegmentPlanner`. | No plugin route that plays one movie or episode with filler inserted and seeking blocked. Native Emby / Jellyfin library players stay seekable. |
| Live TV | `VirtualChannelScheduler` builds a deterministic day schedule. `LiveTvMpegTsStream` concatenates content and filler as MPEG-TS. Native HLS uses 2-second segments (`LiveTvFfmpegArgs.DefaultHlsSegmentSeconds`), list size 8 (`DefaultHlsListSize`), and `-hls_flags ...+omit_endlist+program_date_time`. | The plugin never sets Emby `MediaSourceInfo.IsInfiniteStream`. Live behavior comes from the host treating M3U / HDHomeRun tuner streams as live. |
| Timeshift | Emby and Jellyfin: opt-in `EnableLiveTvTimeshift` (default false) keeps a rewind window. Playlist stays live (`#EXT-X-ENDLIST` omitted). On-demand sessions ignore timeshift. | Timeshift stays off until an admin turns it on. |
| Lineups | `ZipToDmaTable.CreateStarter()` holds sample ZIPs. `ZipDmaTablePath` loads a user-supplied 3-column TSV/CSV. `LineupResolver` maps DMA → current call signs (NY 501: WCBS, WNBC, WNYW, WABC, WWOR, WPIX, WNET). | No bundled full ZIP table. No historical call-sign or affiliation timeline. |
| Filler ingest | Recursive index of every video in the Filler library (`EmbyFillerIndexService.FindClips` / `JellyfinFillerIndexService`). Audit / convert / quarantine on Emby. `FillerQuery.MaxDurationSeconds` is a `/Filler/Clips` filter only. | No `MaxClipSeconds` setting. No `_review/` folder. No `FileSystemWatcher`. `FillerPathParser` treats `_shared` as generic and would treat `_review` as an ordinary folder. |
| Clients | `/Filler/Clips`, `/Filler/Break` (commented as the Nostalgex #364 contract), `/RightBack/Client/Lineup`, `/RightBack/LiveTv/*`. | No Argosy-specific code. Nostalgex issue [#364](https://github.com/chadMueller/Nostalgex/issues/364) is still open; Nostalgex `main` has no `/Filler/Break` caller. |

Host split that every candidate must respect:

- Emby 1.13.0 ships one `RightBack.Emby.dll`. Filler convert, Library Optimizer, baked-in bars, HDHomeRun, Xtream, and GPU overlays live here. Timeshift is available on both hosts.
- Jellyfin 2.0.0 ships `RightBack.Jellyfin.dll` + `RightBack.Core.dll`. Convert / optimizer / baked-in bars are reported off (`CapabilitiesService` sets `FillerFormatAudit` and `FillerFormatConvert` false). Jellyfin 12 wants `?ApiKey=`. Opt-in HLS timeshift uses the same Core helpers as Emby.
- Shared logic belongs in `RightBack.Core` (`netstandard2.0`).

## Recommended sequence

Phases 1–4 shipped in the order below. Later items reused earlier safety work.

| Phase | Candidate | Effort (estimate) | Why this order |
| --- | --- | --- | --- |
| 1 | `_review/` staging import | **medium** | Stops oversized, silent, and non-compliant clips from entering rotation. Independent of playback. Touches the filler index both hosts already share. |
| 2 | MIT-clean historical call-sign DB | **medium** | Data and resolver work. No stream encoder changes. Decade channels and ZIP lineups already exist to hang names on. |
| 3 | Argosy / Nostalgex integration scope | **small** for docs + Media Segment policy; **medium** if Argosy needs a Jellyfin Live TV or on-demand URL; **large** only if an upstream Nostalgex PR is chosen | Clarifies which client path is safe before building a new playback route. Commercial skip stays **off**: clients keep Commercial skip set to None. Commercial breaks are never skippable. |
| 4 | Non-seekable on-demand playback | **large** | New session type, finite live playlists, stream-cap accounting, and a four-client matrix (Emby Web, Apple TV, Android TV, Roku). Depends on filler quality from phase 1. |

Do not start phase 4 until Paul answers the open decisions in that section. A seekable VOD remux would undo the product goal.

## Safety guardrails (all candidates)

These match existing plugin habits and must stay true after each implementation PR.

1. **Read-only mounts.** FieldStation42 trees are commonly mounted at `/fieldstation42`. `ChannelBugConfig` already cites `/fieldstation42/bugs/mtv.png`. `Fs42ConfSync` writes only inside `Fs42ConfDirectory`, never creates that folder, and defaults to dry run. New file jobs must refuse to move, rewrite, or quarantine any path under a configured read-only root (default candidates: `/fieldstation42`, plus any `Fs42ContentRoot` the admin marked read-only).
2. **Dry-run defaults.** Break scan (`DryRunPreviewOnly = true`), filler convert (`FillerConvertDryRun = true`), Channel Pack import (`DryRun` default true), FieldStation42 sync/push (`DryRun` default true), and `tools/fs42-sync.py` (dry run unless `--apply`) already preview first. New movers and scanners do the same.
3. **Moves, never deletes.** Corrupt filler quarantine (`FillerFileSwapPlanner.Quarantine`) moves files and never deletes them. Staging quarantine follows that rule.
4. **No copyrighted clips or proprietary datasets in the repo.** The plugin already ships generated PNG badges and no network logos. Do not bundle commercial spots, Nielsen ZIP-to-DMA tables, or RabbitEars scrapes.
5. **Backward compatibility.** Existing endpoints, default channel JSON, `ZipDmaTablePath`, and `/Filler/Break` query names stay valid. New JSON fields are additive. Blank new settings keep 1.13.0 / 2.0.0 behavior.
6. **Stream cap.** `LiveTvMaxConcurrentStreams` (1–16, default 2) is shared by MPEG-TS and HLS through `LiveTvStreamLimiter`. An on-demand session takes one slot.
7. **Auth.** New playback and admin routes follow current rules: logged-in user or API key; admin for scan/apply; logos stay anonymous. Jellyfin rewrites `api_key` to `ApiKey`.
8. **No commercial skip.** Jellyfin `Commercial` Media Segments mark where Live TV inserts filler. The emitted span is a 1 ms marker. Clients keep Commercial skip set to **None**. Commercial breaks are never skippable. WBRB docs and integrations leave skip-commercial behavior out.
9. **This spec PR** changes documentation only.

---

## 1. Non-seekable on-demand playback route

### Goal

Play one library movie or episode as a live-style presentation: start at the beginning, insert filler at saved `WBRB Break` marks, and make fast-forward / rewind unavailable on Emby Web, Apple TV (including RightBack TV), Android TV, and Roku.

Library play of the original file cannot do this. Emby and Jellyfin library players expose a duration and a scrubber. Filler is inserted only on virtual Live TV today.

### What to reuse

| Piece | Location | Role in the new route |
| --- | --- | --- |
| Break marks | Chapters named with `BreakChapterLabel` (default `WBRB Break`) | Cut points inside the item |
| Movie spacing | `MovieFirstActSeconds` (1080), `MovieBreakIntervalSeconds` (660), `MovieLateActIntervalSeconds` (540), `MovieLateActWindowSeconds` (1800), `MovieSnapWindowSeconds` (120) | Fallback when a movie has no marks, matching the scanner |
| Filler | `BreakPlanner`, `BumperSelector`, `ChannelAliasMatcher`, `FillerEraWeight` | Same pools Live TV already uses |
| Encode | `LiveTvFfmpegArgs`, `LiveTvMpegTsStream`, profiles `default` / `crt` / `hd-crt` / `low-power` | Same never-upscale ladder |
| HLS | `LiveTvHls`, `HlsPlaylistReadiness` (6 segments, 20 s cold-start timeout), `LiveTvHlsSession` | Apple TV AVPlayer cold start |
| Tracks | `LiveTvTrackOptions`, `ClosedCaptionArgs`, `EnableClosedCaptions608` | Subtitles and CEA-608 |
| Cap | `LiveTvStreamLimiter`, `LiveTvMaxConcurrentStreams` | One slot per session |
| Loudness | `FillerLevelPlanner` (`MaxClipWindowSeconds` = 300) | Same join leveling as Live TV |

`VirtualChannelScheduler.GetCurrentPlaybackPlan` is the wrong entry point: it seeks into a 24-hour channel clock. The on-demand planner builds a **finite** queue for one item: content slices between break marks, a `BreakPlanner` fill at each mark, optional bumpers, then stop.

### Why `IsInfiniteStream` and tuner caveats matter

Emby documents `IsInfiniteStream` on `MediaSourceInfo`. Direct-played Live TV MPEG-TS is treated as infinite: many clients hide duration and refuse seek. This plugin does **not** implement Emby `ILiveTvService` and never sets that flag. Live behavior today comes from:

- M3U tuner URLs (`/RightBack/LiveTv/channels.m3u`, default `LiveTvM3uStreamFormat = ts`)
- Optional HDHomeRun (`/auto/v{channel}`, Emby, LAN-only)
- Native HLS playlists that omit `#EXT-X-ENDLIST`

Caveats the implementation must plan for:

- If Emby or Jellyfin remuxes a live MPEG-TS into a seekable HLS transcode, FF/RW can return. Android TV has a “force conversion of mpegts” setting that exists specifically to make live streams seekable. Document that setting as incompatible with this route.
- Emby Web Live TV and library players are different surfaces. A raw plugin URL opened as a library item stays seekable.
- `EnableLiveTvTimeshift` exists so viewers **can** rewind. The on-demand route must ignore timeshift even when that setting is on, and must keep `omit_endlist` plus a short live window until the item ends.
- HLS EVENT playlists are seekable on many players. Do not use `#EXT-X-PLAYLIST-TYPE:EVENT` for the unskippable mode.
- When the finite queue ends, the packager writes `#EXT-X-ENDLIST` so the client stops cleanly.

Recommended exposure: plugin HLS and MPEG-TS URLs **and** an optional one-item M3U so the host Live TV stack applies tuner-style `IsInfiniteStream` behavior. Direct library play of the source file stays available and seekable; the new route is opt-in.

### Proposed API surface

All routes need a logged-in user or API key. Creating a session counts toward `LiveTvMaxConcurrentStreams`. Off until `EnableOnDemandBroadcast` is true (proposed, default **false**).

| Method | Path | Purpose |
| --- | --- | --- |
| POST | `/RightBack/OnDemand/Sessions` | Body or query: `ItemId` (required), optional `Channel`, `Decade`, `Market`, `Profile`, `BreakSeconds`. Returns `SessionId`, stream paths, planned duration including breaks, and break count. |
| GET | `/RightBack/OnDemand/{SessionId}` | Session status: item, position, current slice (`Content` / `Filler`), remaining seconds. |
| GET | `/RightBack/OnDemand/{SessionId}/stream` | Continuous MPEG-TS of the finite queue. |
| GET | `/RightBack/OnDemand/{SessionId}/live.m3u8` | Live HLS playlist. Same readiness, `PROGRAM-DATE-TIME`, `rbviewer` / `rbrole`, and profile rules as channel HLS. |
| GET | `/RightBack/OnDemand/{SessionId}/seg_NNNNN.ts` | HLS segment. Reuse `LiveTvHls.IsValidSegmentFileName`. |
| POST | `/RightBack/OnDemand/{SessionId}/Stop` | Tear down ffmpeg and delete the work folder. |
| GET | `/RightBack/OnDemand/{SessionId}/channels.m3u` | Optional one-channel tuner playlist pointing at the session stream, for clients that only speak Live TV. |

`GET /RightBack/Capabilities` gains additive `Features.OnDemandBroadcast` and endpoint paths. Existing Live TV routes stay unchanged.

Idle timeout: reuse the HLS idle policy (30 s normally; do **not** switch to the 90 s timeshift timeout). Disconnect kills ffmpeg, same as `LiveTvMpegTsStream`.

Work folders live under the plugin temp / HLS root already used by `LiveTvHls.WorkFolderName`. Session ids must pass `LiveTvHls.IsValidChannelId` rules (no `..`, no separators).

### Scheduling rules

1. Load the item, runtime, and saved break chapters. Ignore uniform auto-chapters with the same `UniformChapterFilter` rules as the scanner.
2. If the item is a movie with no marks, place targets with `MovieBreakPlanner` using the configured interval and snap window. Do not run ffmpeg during the play request; use marks already stored, or the deterministic movie grid.
3. If the item is an unscanned episode, honor `UnscannedFallbackBreakIntervalMinutes` the same way Live TV does, or play with no mid-roll when that setting is 0.
4. At each mark, call `BreakPlanner` with `LiveTvDefaultBreakSeconds` (90, clamp 15–300) unless the request overrides `BreakSeconds` inside that clamp. `/Filler/Break` still defaults to `DefaultBreakSeconds` (180); do not silently mix those two defaults.
5. Filler channel / decade / market come from the request, else from the item’s studio / year when those are known.
6. Queue ends after the last content slice. No wrap to another title.

Core type sketch (new, host-free):

- `OnDemandBroadcastPlanner.Build(item, chapters, filler, options) -> LivePlaybackPlan` with `SeekSeconds = 0` and a finite `Queue`.
- Host services start `LiveTvMpegTsStream` on that plan from offset 0.

### Client matrix

Verify each client against both MPEG-TS and native HLS. Record whether FF, RW, and scrubber work.

| Client | How it would attach | Expected unskippable behavior | Known risk |
| --- | --- | --- | --- |
| Emby Web | Live TV tuner using the session M3U, or a dedicated player page that opens the HLS URL | Live TV chrome, no library scrubber | Opening the MPEG-TS URL as a file may remux to seekable HLS |
| Apple TV / RightBack TV | Native HLS `live.m3u8` (AVPlayer). RightBack TV already uses `/RightBack/Client/Lineup` | Live window; needs 6 segments and canonical `PROGRAM-DATE-TIME` (`LiveTvHls.NormalizeProgramDateTime`) | Timeshift or a VOD playlist would restore skip |
| Android TV (Emby / Jellyfin app) | Live TV tuner | Direct live MPEG-TS often cannot seek | “Force conversion of mpegts” re-enables seek; document as unsupported for this route |
| Roku | HLS live playlist | Live HLS typically hides a VOD scrubber | A client that buffers the whole EVENT/VOD list can skip |

Pause may still work. The product rule is **no skip of breaks**, not “the player cannot pause.”

### Subtitle handling

Reuse Live TV track rules. Do not invent a second subtitle stack.

- Content slices: honor request or default `PreferredAudioLanguage`, `PreferredSubtitleLanguage`, `BurnInSubtitles`. Sidecar `.srt` / `.scc` follow `ClosedCaptionArgs`.
- Filler slices: `ClosedCaptionArgs.BuildAudioMapArguments` already maps filler as `-map 0:a:0?` and skips show subtitle preferences. Keep that.
- `EnableClosedCaptions608` stays opt-in (default false). `-a53cc 1` applies to `libx264` and NVENC only.
- Burn-in (`BurnInSubtitles`) forces a video encode and drops separate subtitle copy. That is acceptable for this route because Live TV already re-encodes.
- Image subtitles (PGS, VobSub) cannot copy into the current H.264/AAC HLS ladder. Burn them in or omit them; report the choice on the session status JSON.
- After `#EXT-X-ENDLIST`, do not leave sidecar files in the work folder.

### Implementation notes

- Put the planner in `RightBack.Core`. Host services mirror `LiveTvService` / `LiveTvHlsService` on both Emby and Jellyfin.
- Jellyfin controller: add routes on `RightBackController` next to the existing HLS routes.
- Emby: new `IService` types with `[Authenticated]`.
- Do not add the session to `channels.m3u` of the 24-hour lineup. The optional session M3U is a separate URL.
- Stream profiles: accept the same `?profile=` values `CapabilitiesBuilder.StreamProfiles` already lists. Jellyfin already parses `Profile` on MPEG-TS and HLS.
- Never upscale (`NoUpscaleCalculator`).
- Share `Plugin.ScanLock` only if a future design writes chapters; playback itself must not write media files.

### Test plan

Core unit tests (no host):

- Planner emits content / filler / content for an item with two `WBRB Break` marks.
- Movie with no marks uses the first-act / 660 s / late-act grid.
- Uniform 5-minute chapters are ignored.
- Queue is finite; last segment is content or a closing bumper, never a wrap.
- `BreakSeconds` clamps to 15–300.
- Filler slices do not inherit show subtitle maps.

Host tests:

- Session create returns 404 when `EnableOnDemandBroadcast` is false.
- Session create returns 503 when `LiveTvMaxConcurrentStreams` is exhausted.
- HLS cold start waits for 6 fully written segments (`HlsPlaylistReadiness`).
- Playlist has no `#EXT-X-ENDLIST` while the queue is running, and has it after the last slice.
- Timeshift settings do not lengthen the on-demand playlist.
- Stop deletes `seg_*.ts` files.
- Jellyfin playlist segment lines carry `ApiKey` when the request used a key.
- Capabilities lists the new feature only when the setting is on.

Manual client checks (required before calling the feature done):

- Emby Web, Apple TV, Android TV, Roku: FF/RW/scrubber during a break and during content.
- Subtitles on a content slice; filler slice stays clean.
- Pause and resume without jumping the break.
- Two sessions plus a Live TV channel respect the stream cap.

### Open decisions for Paul (on-demand)

1. Default transport for first ship: MPEG-TS, native HLS, or both?
2. Should the first ship include the one-channel M3U so Emby / Jellyfin Live TV can mark the stream infinite?
3. Unscanned episodes: mid-roll fallback, or play straight through until the overnight scan writes marks?
4. Closing bumper / ident after the credits: on or off by default?
5. Who may start a session: any user, or admin only?
6. Is pause allowed? (Recommended: yes.)
7. After the item ends, should the client return to the library page or sit on a black / ident card?

---

## 2. MIT-clean era-correct historical call-sign station DB

### Goal

Ship a bundled JSON dataset that can answer: for this market and this year, which call sign and network did channel *N* use? Decade channels and ZIP lineups already exist; they currently speak **current** call signs only.

### What the code does today

- `GET /RightBack/Lineup?Zip=&Dma=&Channels=` → `LineupResolver.Resolve`.
- Starter ZIP rows live in `ZipToDmaTable.CreateStarter()` (for example `10001` → DMA 501 `New York, NY`). Full coverage is a user file at `ZipDmaTablePath` with columns `zip_code`, `dma_code`, `dma_description`.
- Built-in OTA lists in `LineupResolver.BuiltInStations()` use present-day calls. NY 501 is WCBS 2, WNBC 4, WNYW 5, WABC 7, WWOR 9, WPIX 11, WNET 13.
- `ChannelAliasMatcher` already aliases `wnyw` ↔ `wnew` and `wwor` ↔ `wor` so filler folders keep matching.
- Decade channels set `VirtualChannelDefinition.Decade` and optional `minYear` / `maxYear`. `ChannelContentFilter` keeps items whose `ProductionYear` falls in range. `FillerEraWeight` (1–10, default 2) prefers filler from that decade.
- `SetupWizardPlanner` turns each `LocalStation` into a virtual channel whose `Name` is `CallSign (Network)` and whose `StationAlias` is `FillerChannelKey`.
- `CableMarketCatalog` keys classic cable dials by the same DMA integers.

The starter table and built-in lists already use DMA-style integers as **project market ids**. A clean dataset may keep those integers as opaque market keys. It must not bundle Nielsen’s proprietary ZIP-to-DMA assignment tables.

### Allowed sources

| Source | License / status | Use |
| --- | --- | --- |
| US Census ZCTA-to-county relationship files | US government work, public domain | ZIP / ZCTA → county FIPS |
| FCC LMS public data (facility, call sign, channel, community of license) | US government work | Current and historical facility identity, RF channel, city |
| Wikidata | CC0 | Cross-check call-sign changes and network names when a statement is CC0 |
| Project-authored NY history | Original compilation in this repo | WABD → WNEW-TV → WNYW; WOR-TV → WWOR-TV; WPIX; DuMont, UPN, and The WB affiliation spans |

Explicitly excluded:

- Nielsen DMA shapefiles, ZIP-to-DMA products, and any table copied from a Nielsen publication
- RabbitEars.info scrapes or exports
- Commercial station databases

County → market membership is **project-authored**. Write the rule in the dataset README: a county belongs to the market whose built-in `LineupResolver` list already covers that city, using Census county names. Border counties get an explicit override row, the same idea as today’s `DefaultDmaOverride`.

ZIP coverage: generate `zip_code, market_code, market_name` from ZCTA → county → project market. Keep `ZipToDmaTable.LoadText` as the loader so a user file at `ZipDmaTablePath` still wins.

### Proposed schema

Bundle as `src/RightBack.Core/Lineup/Data/station-history.v1.json` (embedded resource) plus a short `DATA-LICENSE.md` listing each source and retrieval date. No binary GIS files.

```json
{
  "schemaVersion": 1,
  "generatedUtc": "2026-12-24T00:00:00Z",
  "markets": [
    {
      "marketCode": 501,
      "name": "New York, NY",
      "slug": "new-york-ny"
    }
  ],
  "stations": [
    {
      "stationId": "us-ny-005",
      "marketCode": 501,
      "rfChannel": "5",
      "virtualChannel": "5",
      "fccFacilityId": null,
      "history": [
        {
          "callSign": "WABD",
          "network": "DuMont",
          "startYear": 1944,
          "endYear": 1958,
          "source": "project-authored",
          "notes": "Channel 5 New York, DuMont flagship."
        },
        {
          "callSign": "WNEW-TV",
          "network": "IND",
          "startYear": 1958,
          "endYear": 1986,
          "source": "project-authored"
        },
        {
          "callSign": "WNYW",
          "network": "FOX",
          "startYear": 1986,
          "endYear": null,
          "source": "fcc-lms"
        }
      ]
    }
  ],
  "zipToMarket": [
    { "zip": "10001", "marketCode": 501 }
  ]
}
```

Rules:

- `endYear: null` means current.
- Years are inclusive calendar years.
- `network` uses the same short tokens `LocalStation.Network` already uses (`CBS`, `NBC`, `ABC`, `FOX`, `PBS`, `IND`, `CW`, `MNT`) plus historical tokens `DuMont`, `UPN`, `WB`.
- `fccFacilityId` is filled only from FCC LMS.
- Every history row has a `source` of `census`, `fcc-lms`, `wikidata-cc0`, or `project-authored`.

NY seed rows the first PR must include (project-authored, then cross-checked against FCC LMS where the facility still exists):

| RF / virtual | Timeline | Notes |
| --- | --- | --- |
| 5 | WABD (DuMont) → WNEW-TV (IND) → WNYW (FOX) | Matches existing alias `wnew` ↔ `wnyw` |
| 9 | WOR-TV → WWOR-TV | Matches existing alias `wor` ↔ `wwor`. Market moves (New York → Secaucus) stay in `notes` |
| 11 | WPIX | Long-lived call. Affiliation spans: IND, later WB, later CW — store as separate history rows with the same call sign |
| — | DuMont, UPN, The WB | Network tokens on the affiliation span, not extra RF channels |

Other built-in markets (803, 602, 504, 623, 807, 511, 618, 506, 524, 505, 528) can ship current-call rows first, with history added market by market.

### Integration

1. New `StationHistoryCatalog` in `RightBack.Core/Lineup` loads the embedded JSON once.
2. `LineupResolver.Resolve` gains an optional `asOfYear`. Null keeps today’s current call signs (backward compatible).
3. When a virtual channel has `decade` or `maxYear`, `SetupWizardPlanner` and logo lookup (`ChannelLogoCatalog`) ask the catalog for the call sign and network in that era.
4. `ChannelAliasMatcher` loads alias pairs from the catalog (`WNEW` / `WNYW`, `WOR` / `WWOR`) and keeps the hard-coded pairs as fallback.
5. `FillerChannelKey` stays the **network** token (`fox`, `ind`) so existing filler folders keep working. Call-sign folders (`wnew`, `wnyw`) still match through aliases.
6. `GET /RightBack/Lineup` accepts optional `Year`. Response `LocalStation` gains additive `AsOfYear`, `HistoricalCallSign`, `HistoricalNetwork`. Current fields stay populated with present-day values unless `Year` is set.
7. Do not change `ZipDmaTablePath` format. A generated clean table can be documented as a file the admin may point that setting at. Shipping the ZIP map inside the DLL is optional and needs Paul’s decision (size vs convenience).

Decade channel example: a channel with `"decade": "1980s"` and `"tier": "local"` in market 501 displays **WNEW-TV** on channel 5, not WNYW. Filler still resolves `wnew` and `fox` folders.

### Test plan

- Catalog loads and rejects a row whose `source` is missing.
- Year 1955, market 501, channel 5 → WABD / DuMont.
- Year 1978, market 501, channel 5 → WNEW-TV.
- Year 1995, market 501, channel 5 → WNYW / FOX.
- Year 1980, channel 9 → WOR-TV or WWOR-TV according to the authored span (Paul confirms the 1980 cutover year before merge).
- `asOfYear` null → current `BuiltInStations()` results, byte-for-byte on call sign and number.
- Alias matcher still maps `wnew` to a `wnyw` filler folder.
- ZIP 10001 still resolves to market 501 with the starter table when no generated map is loaded.
- License scan: dataset files contain no Nielsen or RabbitEars attribution strings.

### Open decisions for Paul (station DB)

1. Keep DMA integers (501, 803, …) as market codes, or switch the public API to project slugs and keep DMA only as an alias?
2. Bundle the generated ZIP map in the plugin, or only document how to build `ZipDmaTablePath`?
3. First-ship market set: New York only, or all 12 built-in DMAs at current call signs plus NY history?
4. Confirm the WOR-TV → WWOR-TV year and the WPIX WB / CW affiliation years before those rows are authored.
5. Should decade channels rename themselves automatically, or only when the admin applies a lineup year?

---

## 3. Smart `_review/` staging import folder

### Goal

Watch or scan a drop folder of new commercials, bumpers, and reels. Flag clips longer than 120 seconds, silent clips, and format-non-compliant clips into `_review/` so they never enter break rotation. Dry-run by default. Never write a read-only `/fieldstation42` mount.

### What the code does today

- The filler index walks **every** video under the Filler library (`Recursive = true`). A file dropped in any subfolder becomes a `FillerClip` with `DurationSeconds` from `RunTimeTicks`.
- `FillerPathParser.GenericFolders` includes `_shared`, `shared`, `generic`, type folders, and `catalog`. `_review` is not reserved. A path `Filler/_review/spot.mp4` would currently be indexed.
- `/Filler/Clips?MaxDuration=` filters listing only (`FillerQuery.MaxDurationSeconds`). Live TV `BreakPlanner` does not apply a global max clip length.
- `FillerLevelPlanner.MaxClipWindowSeconds` (300) is a loudness measurement window, not an ingest cap.
- Emby audit (`GET /RightBack/Filler/Audit`) marks missing, 0-byte, unreadable, no-video, or non-positive duration as `Corrupt`. It does not flag “longer than 120 s” or “silent.”
- Convert (`POST /RightBack/Filler/Convert`) is dry-run unless `DryRun=false`. Quarantine of corrupt files needs `FillerQuarantineCorruptFiles` or `quarantine=true`, moves via `FillerFileSwapPlanner.Quarantine`, default folder `<plugin data>/quarantine`.
- Overnight convert: `EnableOvernightFillerConvert` false, `FillerConvertDryRun` true.
- Jellyfin host has convert settings on `PluginConfiguration` but reports audit/convert off and has no `FillerCompatService`.
- There is no `FileSystemWatcher` in the plugin. Library changes are observed through the host library manager.

Nostalgex issue 364 notes that some source material arrived as long reels and was later split into single spots. A 120-second gate matches that workflow: a reel is not a spot.

### Proposed layout

Admin chooses a writable staging root. Recommended default: a folder named `_inbox` **beside** the Filler library, not inside `/fieldstation42`.

```
Filler/                      # indexed, rotation
  commercials/...
  bumpers/...
  _review/                   # indexed as excluded; human staging
    too-long/
    silent/
    noncompliant/
    reels/
_inbox/                      # drop zone; not a library folder
```

If the Filler library **is** a bind of `/fieldstation42/catalog`, `_inbox` and `_review` must live on a writable volume. The scanner copies or moves **out of** the read-only mount only when the admin set `FillerStagingAllowCopyFromReadOnly = true` (proposed, default false). Default is: read the mount, write nothing there, copy accepted files into the writable Filler library.

### Detection rules

A clip is flagged when any rule matches. First match wins for the `_review` subfolder name; the report lists every reason.

| Rule | Default | `_review` bucket | Notes |
| --- | --- | --- | --- |
| Duration `> MaxClipSeconds` | `MaxClipSeconds = 120` (proposed) | `too-long` or `reels` | `reels` when duration `> 300` (proposed split). 120 is the product gate; 300 matches the loudness window only as a “this is a reel” hint |
| Silent | integrated loudness at or below `FillerStagingSilenceLufs` (proposed, default −50, same order as scanner `SilenceNoiseDb`) **or** no audio stream | `silent` | Reuse the existing loudness probe path (`LoudnessProbe` / EBU R128) rather than a new detector |
| Non-compliant | `FillerFormatAuditor` status `NeedsReencode`, `Corrupt`, or `Unprobed` after a probe | `noncompliant` | Same profiles as convert: `UniversalMp4`, `Fs42CrtSd`, `NostalgexHd720`, `NostalgexHd1080`, `DirectEmby` |
| Unreadable / 0-byte | auditor `Corrupt` | `noncompliant` | Same reasons the auditor already emits |

Accepted clips are moved (or copied) into the matching type folder only when the admin supplies a destination map, or into `Filler/_inbox-accepted/` for a human to file. Do not guess `commercials/nbc/1980s/` from a bare filename in v1.

### Watch / scan workflow

Prefer a scheduled scan over `FileSystemWatcher`. The plugin already uses overnight tasks, and watcher events on network mounts are unreliable.

1. Proposed task **We'll Be Right Back: filler staging scan**, off until `EnableFillerStagingScan` is true.
2. Scan `FillerStagingInboxPath`. Skip files still growing (size unchanged for `FillerStagingSettleSeconds`, proposed default 15).
3. Probe with the existing ffprobe runner. Low priority, one file at a time, pause while a Live TV stream or host playback session is active (same courtesy as filler jobs).
4. Write `<plugin data>/filler-staging/preview-*.json`. Dry run stops here (`FillerStagingDryRun` default **true**).
5. Apply (`DryRun=false`): atomic move on the same filesystem (`File.Move` via a temp name in the destination directory). Cross-device: copy to temp, verify size, then delete the inbox copy only after the destination exists. Never delete the source if verify fails.
6. Refresh the filler index. Paths under `_review` are excluded.

Admin HTTP (Emby first; Jellyfin can scan and stage even without convert):

| Method | Path | Default |
| --- | --- | --- |
| GET | `/RightBack/Filler/Staging/Preview` | Last preview report |
| POST | `/RightBack/Filler/Staging/Scan` | `DryRun=true` |
| POST | `/RightBack/Filler/Staging/Apply` | `DryRun=true`; admin |

### Index exclusion

`EmbyFillerIndexService.ToClip` / Jellyfin equivalent: skip any path whose folders contain `_review` or `_inbox` (case-insensitive). Add those names to `FillerPathParser.GenericFolders` so a stray file is never treated as a channel key. `FillerFileSwapPlanner.IsWorkingFile` already hides `.wbrb-tmp.mp4` and `.wbrb-old.mp4`; extend that helper or add `FillerStagingPaths.IsExcludedFromIndex`.

### Interaction with audit, convert, and quarantine

- Staging runs **before** convert. A 4-minute reel should land in `_review/reels`, not get re-encoded as a “commercial.”
- Convert continues to operate on the indexed Filler library only. It must skip `_review` and `_inbox`.
- `MaxClipSeconds` is independent of convert profiles. A 90-second MPEG-2 clip can be compliant on length and still `NeedsReencode`.
- Quarantine (`FillerQuarantineFolder`) stays for corrupt files the converter finds. Staging uses `_review`, not the quarantine folder, so a human can trim a reel and drop it back in `_inbox`.
- Overnight filler checks (`EnableFillerCardCheck`, `EnableFillerPromoTagging`, `EnableFillerLoudnessScan`) already skip unchanged files and never move media. They should ignore `_review`.

### Safety

- Dry-run default. Apply is admin-only.
- Read-only root list includes `/fieldstation42` unless the admin clears it.
- Path traversal, null bytes, and symlink escapes rejected, same standard as `CustomLogoDirectory`.
- No overwrite: destination collision gets a numeric suffix, same idea as `PlanQuarantinePath`.
- Scan shares a lock with convert so two movers never touch one file.
- Jellyfin can stage files; it still does not gain the Emby converter in this candidate.

### Test plan

- Index excludes `_review` and `_inbox`.
- 121-second clip → `too-long`; 120-second clip stays eligible.
- Silent / no-audio clip → `silent`.
- MPEG-2 clip → `noncompliant` under `UniversalMp4`.
- Dry run writes a report and moves nothing.
- Apply on a read-only root returns a refused count and leaves files in place.
- Cross-device copy leaves the source if the destination verify fails.
- Convert and overnight checks skip `_review`.
- `/Filler/Break` never returns a clip whose path contains `_review`.

### Open decisions for Paul (staging)

1. Confirm `MaxClipSeconds = 120` and the 300-second reel split.
2. Inbox location: sibling `_inbox`, a setting with no default, or a folder inside the Filler library?
3. After a clip passes, auto-file by parsed path, or always land in `_inbox-accepted/`?
4. May the scanner **copy** from a read-only `/fieldstation42` mount into a writable library, or only report?
5. Should Jellyfin 2.x get staging in the same release as Emby?
6. Silence threshold: reuse `SilenceNoiseDb` (−50) or a LUFS floor?

---

## 4. Argosy / AYN Thor Max and upstream Nostalgex integration

### Goal

Give a realistic integration path for:

- **Argosy** (`rommapp/argosy-launcher`) on Android handhelds, including **AYN Thor Max**. Argosy’s Jellyfin media mode plays library items in its own player, with subtitles, chapters, resume, and intro skip when the server marked an Intro segment.
- **Nostalgex** (`chadMueller/Nostalgex`, MIT). Issue [#364](https://github.com/chadMueller/Nostalgex/issues/364) asked for FieldStation42-folder commercials, in-episode breaks, and ZIP lineups. The owner put those on an ideas list and has not scheduled them. Nostalgex `main` still plays library items on a daily seeded shuffle and does not call this plugin.

This plugin already exposes the HTTP contract Nostalgex would need. The first integration should stay API-based.

### Jellyfin v2 surfaces Argosy can see

`RightBack.Jellyfin` 2.0.0 on Jellyfin 12:

| Surface | What Argosy gets today | Fit for Thor Max |
| --- | --- | --- |
| Library item + chapters | `WBRB Break` chapters on the item | Chapters show as markers. They do not insert filler. Playback stays seekable. |
| Media Segments | `RightBackMediaSegmentProvider` emits `MediaSegmentType.Commercial` | Argosy documents intro skip. Commercial skip stays **off / None**. The 1 ms marker cannot skip show footage (see below). |
| Live TV | M3U `/RightBack/LiveTv/channels.m3u`, HLS `/RightBack/LiveTv/hls/{channelId}/live.m3u8`, MPEG-TS `/RightBack/LiveTv/stream/{channelId}` | Closest existing “TV with breaks” path. Argosy’s public wiki describes library play, not Live TV. Treat Live TV as unverified on Argosy until someone plays a channel on a Thor. |
| Plugin JSON | `/RightBack/Client/Lineup`, `/Filler/Break`, `/RightBack/LiveTv/*` | Usable if Argosy (or a thin helper) calls them. Argosy does not call them today. |

AYN Thor Max is an Android handheld. Argosy is a gamepad-first launcher with optional Jellyfin. Dual-screen playback is an Argosy device feature; this plugin does not need a Thor-specific encoder. `?profile=low-power` is the existing small-client ladder if a handheld struggles with the default stream.

### Media Segments: commercial skip is off

Paul decided: **no commercial skip**. Commercial skipping is **off / disallowed** by design.

`BreakSegmentPlanner` turns each break **point** into a near-zero-length Commercial marker of 1 ms (`EndTicks = StartTicks + 10,000`), clamped to the item runtime. The comment on that class is accurate: the source file has **no** commercial footage; the marker shows where Live TV inserts filler. The surrounding file is still the show.

Required client and docs rule:

- On libraries scanned by this plugin, keep Jellyfin Commercial segment action set to **None**.
- Treat `WBRB Break` chapters as bookmarks only. Library play stays seekable; filler still plays on Live TV (and later on the on-demand route).
- WBRB docs and integrations leave skip-commercial behavior out. Argosy, Nostalgex, and any helper stay on play-through for Commercial spans.

Safe Argosy paths with skip remaining off:

1. **Document:** Commercial skip = **None**. Chapters are bookmarks.
2. **Live TV on the handheld:** if Argosy or the stock Jellyfin Android app can play the plugin M3U / HLS URLs, breaks and filler appear because `LiveTvMpegTsStream` inserts them. Seeking follows Live TV rules, not library rules.
3. **On-demand route (candidate 1):** best match for “play this movie like TV” on a handheld, after that route exists.

The provider now emits that near-zero-length marker. Commercial skip stays **None**. Commercial breaks are never skippable.

### Nostalgex: API-based integration (recommended)

Keep Nostalgex integration on HTTP. The plugin already implements the contract described in `FillerService` comments and [Third-party clients](THIRD-PARTY-CLIENTS.md):

| Call | Role |
| --- | --- |
| `GET /Filler/Clips` | `Channel`, `Type`, `Decade`, `Market`, `MaxDuration`, `Refresh` |
| `GET /Filler/Break` | `Seconds` (plugin default `DefaultBreakSeconds` = 180), `Channel`, `Decade`, `Bumps`, `Market`, `Refresh` |
| `GET /RightBack/Client/Lineup` | Channel list, now/next, logos, picture fields |
| `GET /RightBack/LiveTv/hls/{channelId}/live.m3u8` | Native HLS when the client can send a login or API key |
| `GET /RightBack/LiveTv/stream/{channelId}` | MPEG-TS |
| `GET /RightBack/Lineup?Zip=` | Local stations |

Auth: Emby `api_key` or user token; Jellyfin `ApiKey`. Nostalgex already connects to Emby and Jellyfin libraries, so it can send those credentials.

Recommended Nostalgex behavior (upstream, optional):

1. Read `WBRB Break` chapters from the Emby / Jellyfin item.
2. At each mark, `GET /Filler/Break` with the channel and decade, then play the returned clip URLs (each clip is a normal library item).
3. Optionally play a WBRB Live TV HLS URL instead of building a client-side break engine.
4. Keep Commercial skip **off / None**. Play through the 1 ms Commercial marker; insert filler from `/Filler/Break` or Live TV. Skip-commercial stays out of Nostalgex docs and settings.

This repo does not need to change for steps 1–4 except documentation and a stable JSON example.

Filler aimed at Nostalgex can already be converted on **Emby** with `NostalgexHd720` and `NostalgexHd1080` (`FillerEncoderPlanner`). Jellyfin cannot convert.

### Optional upstream MIT PR to `chadMueller/Nostalgex`

Only if Paul and Chad want Nostalgex to insert breaks itself. License is MIT on both sides. A minimal upstream PR would touch Nostalgex playback and settings, not this plugin:

| Nostalgex area | Change |
| --- | --- |
| Server client | Optional base URL + token for We'll Be Right Back; `GET /RightBack/Capabilities` to detect the plugin |
| Schedule / playback | At each `WBRB Break` chapter, pause the item, play `/Filler/Break` clips, resume. Play through Commercial spans; Commercial skip stays None |
| Settings | Toggle “Use We'll Be Right Back breaks”; channel / decade mapping. No skip-commercial toggle |
| Docs | Point at `/Filler/Break` and chapter marks; no bundled clips; Commercial skip stays off |

Out of scope for that PR: rewriting Nostalgex’s daily shuffle, shipping filler media, scraping lineups, or adding skip-commercial behavior. ZIP lineups can stay on `GET /RightBack/Lineup`.

Until that PR exists, the supported path is: Nostalgex plays the library; WBRB Live TV (or a future on-demand route) plays the same library with breaks.

### Test plan

- Jellyfin: Media Segment scan publishes Commercial spans. Docs and client setup keep Commercial skip at **None**.
- Argosy on a Thor-class device (manual): library play of a marked episode with Commercial skip set to None; confirm playback continues through the 1 ms Commercial marker; confirm chapters appear as bookmarks.
- Jellyfin Android or Argosy (manual): play `/RightBack/LiveTv/hls/{channelId}/live.m3u8` with `ApiKey` if the client allows a custom URL.
- `GET /Filler/Break?Seconds=90&Channel=nbc&Decade=1980` returns clips with durations and item ids Nostalgex can resolve.
- Capabilities on Jellyfin still reports filler convert off.

### Locked decision (Argosy / Nostalgex / Jellyfin Media Segments)

**No commercial skip.** Commercial skipping is **off / disallowed** by design. Clients keep Commercial skip set to **None**. Commercial Media Segments are 1 ms markers. Commercial breaks are never skippable. WBRB docs and integrations leave skip-commercial behavior out.

### Open decisions for Paul (Argosy / Nostalgex)

1. Is Argosy a supported client, or a best-effort handheld path behind Jellyfin Android TV / the stock Jellyfin app?
2. Should this repo open an upstream Nostalgex PR, or wait until Chad asks for one? (Recommended: API-based docs first.)
3. For Thor Max, is default HLS enough, or should docs recommend `?profile=low-power`?
4. After candidate 1 exists, should Argosy docs point at the on-demand session URL as the “watch this movie like TV” path?
5. Media Segment hardening is shipped: `RightBackMediaSegmentProvider` emits a near-zero-length 1 ms marker. Commercial skip stays **None**.

---

## Cross-cutting implementation sequence (detail)

1. **Staging (phase 1).** Core path helpers, index exclusion, preview report, Emby scan/apply, then Jellyfin scan/apply. Convert stays Emby-only.
2. **Station DB (phase 2).** Schema, NY authored history, catalog loader, optional `Year` on `/RightBack/Lineup`, alias import. ZIP generator can follow in the same PR or the next one.
3. **Client policy (phase 3).** Commercial skip stays off / None. Argosy/Nostalgex docs, no Nostalgex code in this repo.
4. **On-demand route (phase 4).** Core planner, Emby + Jellyfin sessions, client matrix, Capabilities flag.

Each implementation PR stays host-safe: Core tests first, then Emby, then Jellyfin. Dry-run defaults stay on. No `meta/*` or `.github/*` changes unless a later release PR needs them.

## Future work

These candidates are unshipped. They stay optional and off until an admin opts in.

### Optional Themed Holiday Sub-Channel Presets

The setup wizard already offers dedicated holiday channels. Wizard-created holiday channels set `includeKeywords`, `minimumItemCount` `8`, and `minimumRuntimeMinutes` `240`. Below either threshold, the channel stays listed and plays a stand-by screen until the minimum is met. `Hide empty channels` can hide it instead.

A later pass can add themed holiday **sub-channel** presets beside those holiday channels, plus an end-to-end channel setup flow so a user can turn a matching preset on from the wizard with no manual JSON editing. Every themed sub-channel preset in this list is **disabled by default** in the setup wizard (`defaultSelected` false). Each preset is gated by the existing optional `minimumItemCount` / `minimumRuntimeMinutes` auto-hide rules, so a preset appears only when the user's own library has matching media. Generated logos use short badge IDs and wrapped title rendering so channel logos stay fully visible. Commercial breaks stay non-skippable; clients keep Commercial skip set to **None**.

| Preset | What it plays |
| --- | --- |
| Holiday Movies & Specials | Family-friendly holiday movies and specials only. When duplicate cuts exist, prefer the longest / original broadcast cut. |
| Alternative / Cult Holiday Classics | Offbeat and cult holiday movies and specials only. |
| Classic Sitcom Holidays | Holiday TV series episodes only. |
| Creepmas / Sci-Fi Holiday | Darker, sci-fi, and thriller holiday TV episodes and films that bridge Halloween and the winter holidays. |
| Puppet & Stop-Motion Holiday Marathons | Dedicated sub-theme loops for classic creator or studio holiday collections, such as puppet specials or stop-motion marathons. |
| Original Broadcast / Time-Capsule Holiday | Uncut or original broadcast-edit specials, paired with era-matched holiday commercial pools. |
| Halloween Split | Future option to split Halloween into family-friendly specials and after-dark spooky / horror. |

Staged non-Christmas holiday presets (New Year's, Easter, Día de los Muertos, Hanukkah) remain disabled by default until a user's library has enough matching media.

#### End-to-end seamless channel setup

The same future pass should cover the whole channel-setup experience, so a user can add these channels from the wizard and leave with a working lineup, logos, guide, and playback.

1. **One-click wizard presets.** Ready-made templates the user can toggle on in the setup wizard. Current Christian / American holiday defaults stay as they are today. Extra sub-themes and staged non-Christmas holidays stay off by default. Applying a preset writes the channel definition from the wizard.
2. **Smart library matching and auto-hide gating.** Match movies, specials, and episodes from the user's own library. Show item count and total runtime in the wizard next to each preset. Gate every preset with `minimumItemCount` / `minimumRuntimeMinutes` so a preset with too little matching media stays off the air.
3. **Automatic collection / tag curation and duplicate-cut rules.** Create or bind curated collections or tags automatically, with a dry-run preview before apply. Support content-type separation: movies / specials only, TV episodes only, or mixed. Let the user pick a duplicate-cut policy, such as prefer the longest cut or the original broadcast edit.
4. **Conflict-free numbering and clean logo generation.** Auto-assign contiguous open channel numbers that skip existing channels and tuner blocks. Enforce short badge IDs and wrapped rendering so logos stay fully visible. When renderer rules change, invalidate cached logo PNGs so clients load the new badges.
5. **Dry-run preview and automatic guide / playback sync.** Preview the exact lineup and a sample schedule before apply. After channel creation, a schedule-hash change, or a server restart, refresh the XMLTV guide so live playback stays aligned with the guide. Log selected and skipped items in a clean troubleshooting report.
6. **Optional seasonal ad-pool pairing.** Let the user attach a matching seasonal commercial / bumper pool with one pick. Commercial breaks stay non-skippable. On Jellyfin, keep **Commercial skip = None**.

## Document history

- 2026-12-24: First design specification against `main` `1ea2bd2101e9f68a314ba0dd8e68bedf44e8b08d`.
- 2026-12-24: Paul locked **no commercial skip**. Clients keep Commercial skip set to None. Skip-commercial stays out of WBRB docs and integrations.
- 2026-12-24: Status updated against `main` `245b3146faf823e3fe4a3df66915e794c4d0c83f` (`v1.13.0` / `jellyfin-v2.0.0`). Phases 1–4 are shipped (`PR #55`, `PR #54`, `PR #56`, `PR #57`).
- 2026-12-24: Follow-ups shipped for `v1.13.1` / `jellyfin-v2.0.1`: Jellyfin HLS timeshift (`PR #59`), historical call signs for the other 11 built-in markets (`PR #60`), and near-zero-length 1 ms Media Segment markers. Commercial skip stays **None**.
- 2026-12-24: Patch `v1.13.2` / `jellyfin-v2.0.2`: setup wizard holiday channel selection (`PR #63`), optional `minimumItemCount` / `minimumRuntimeMinutes` media-threshold auto-hide (`PR #63`), wizard checkboxes that stay unchecked below threshold (`PR #64`), Periscope Film title-card hashes in place of bundled `.pgm` images (`PR #66`), and FAST/IPTV catalog sources clarified as off by default optional third-party playlists (`PR #66`). Commercial skip stays **None**.
- 2026-12-24: Future work: optional themed holiday sub-channel presets, all disabled by default in the setup wizard and gated by `minimumItemCount` / `minimumRuntimeMinutes`. Commercial skip stays **None**.
- 2026-12-24: Future work expanded with the end-to-end seamless channel setup flow: one-click wizard presets, library matching and auto-hide gating, collection / tag curation with duplicate-cut policy, conflict-free numbering and logo generation, dry-run preview with guide / playback sync, and optional seasonal ad-pool pairing. Commercial skip stays **None**.
- 2026-12-24: Patch `v1.13.3` / `jellyfin-v2.0.3`: optional themed holiday sub-channel presets and the 6-step seamless setup flow documented as future work (`PR #68`), holiday logo clipping fix with `holiday-` prefix stripping and shrink/wrap titles (`PR #69`), midnight-UTC guide carry-over (`PR #69`), stream-start / skip logging and schedule-mismatch guide refresh (`PR #69`), restricted opt-in macOS self-hosted runner routing that reuses existing `ffmpeg` (`PR #70`), and movie break spacing of 18 / 11 / 9 minutes (`PR #71`). Clear the plugin `logos` disk cache after upgrading so holiday badges redraw. TV episode spacing is unchanged. Commercial skip stays **None**.
- 2026-12-24: Release `v1.14.0` / `jellyfin-v2.1.0`: optional themed holiday sub-channel presets and wizard setup (`PR #74`), all unselected by default and gated by `minimumItemCount` / `minimumRuntimeMinutes`, plus a Live TV timeout hotfix (`PR #75`) that reuses one hydrated library snapshot, day-boundary schedule checkpoints, single-channel stream lookup, and shared now-schedules. Commercial skip stays **None**.
- 2026-12-24: Patch `v1.14.1` / `jellyfin-v2.1.1`: shared `LibrarySnapshotCache<T>` with single-flight coalescing, 20-minute TTL, 30-minute stale-while-revalidate, and completion-time `LoadedUtc` (`PR #78`); hydration prefetches movies, episodes, and series in three queries and evaluates media gates without chapter reads; `GetChannels` / `Client/Lineup` gate from the snapshot first and cap now/next wait at 2 seconds; holiday presets accept optional `startingChannelNumber` (default `401`), family presets exclude cult/horror/Henson titles, and `xmas-alt` / `henson-xmas` / `rankin-bass` matching is improved. Commercial skip stays **None**.
- 2026-12-25: Patch `v1.14.2` / `jellyfin-v2.1.2`: series library queries pass an empty `MediaTypes` array so snapshot hydration no longer throws `NullReferenceException` (`PR #81`); movies and episodes stay video-only; constructor-default `DtoOptions` are restored; failed queries log the item type and still emit hydrate timing fields; `HolidayPresets/Preview` logs library load errors and returns HTTP 500 instead of an empty match list. Commercial skip stays **None**.
- 2026-12-25: Patch `v1.14.3` / `jellyfin-v2.1.3`: break-chapter reads are cached by item id, date modified, and runtime with single-flight coalescing and no host I/O under the cache lock (`PR #84`); live stream, HLS, and CRT tunes reuse a cached guide or now-window; guide and live-plan logs include `content_ms`, `chapters_ms`, `schedule_ms`, `filler_ms`, and `total_ms`; `Client/Lineup` and `Client/TopShelf` wait for the now-window so `PlaybackSegmentKind` populates whenever live state exists; `GetChannels` retains the 2-second cap. Commercial skip stays **None**.
- 2026-12-25: Patch `v1.14.4` / `jellyfin-v2.1.4`: cached filler, bumper, promo, and commercial queries inside the epoch walk (`PR #87`); cached multi-part grouping across UTC days; `ContentStamp`-based checkpoint salt; 5-minute grid covering-window reuse; single-plan cold HLS tune reuse; and single-flight coalesced guide rebuilds. Commercial skip = None.
- 2026-12-25: Release `v1.15.0` / `jellyfin-v2.2.0`: proxy channel language filtering with English-only toggle, custom allowlist, Unknown enabled by default, and per-channel overrides; layered detection and persistent `ProxyChannelLanguageTagsJson` tagging; `tvg-language` in M3U and DTD-valid `display-name lang` plus programme `<language>` in XMLTV; `GET /RightBack/LiveTv/Proxy/Channels`, `POST .../DetectLanguage`, and `POST .../Language`; Emby/Jellyfin setup wizard language step (`PR #90`); global holiday minimum stays 8 items / 240 min while `xmas-alt` and `henson-xmas` use 4 items with the 240 min floor intact; `xmas-tv` is Mixed for broadcast-era holiday episodes, specials, and seasonal ads; `henson-xmas` title keywords include `the christmas toy` (`PR #91`). Commercial skip = None.
- 2026-12-26: Patch `v1.15.1` / `jellyfin-v2.2.1`: single-pass streaming `XmlReader` XMLTV language/text parser cached by payload/URL; cache-only EPG lookup on `Client/Lineup` / `Client/TopShelf` / `channels.m3u` when passthrough; single-pass `FilterGuideXmlForLanguage` without `O(sources²)` re-parsing; strict ISO 639-1 language normalization rejecting non-language codes like `cw` / `The CW`; `henson-xmas` preview keywords including `TitleKeywords` and punctuation-insensitive title-keyword matching across movies and episodes (including `"The Christmas Toy"`); and wall-clock retry hardening for the 28-channel guide perf test (`PR #95`). Commercial skip = None.
- 2026-12-26: Patch `v1.15.2` / `jellyfin-v2.2.2`: faster cold guide builds after a restart with thread-local cached commercial and bump pools, reusable scratch buffers, and a count-only cooldown snapshot; `NowSchedules` shares an in-flight `GuideCache` build; concurrent cold Guide and live-plan walks for the same channel coalesce onto one epoch walk; bounded guide parallelism; schedule output stays deterministic (`PR #98`). Commercial skip = None.
- 2026-12-26: Patch `v1.15.3` / `jellyfin-v2.2.3`: seven Cursor Bugbot fixes from the `v1.15.2` review and the PR #5 audit (`PR #103`): cached `NowSchedules` / `TryNowSchedules` return the `NowCache` window immediately instead of waiting behind an in-flight `GuideCache` build; `BumperSelector` filters excluded and cooling clips before station preference; `LiveTvDefaultBreakSeconds` applies to default channels and channels omitting `breakTargetSeconds`; the consecutive stream failure counter resets after a healthy segment; the second `ffprobe` pass keeps the MP4 faststart check (Emby); live MPEG-TS and HLS streams replenish their lookahead queue past 6 hours; and Emby `StreamingHttpResult` unwraps `TargetInvocationException` on client disconnect. Commercial skip = None.
- 2026-12-26: Patch `v1.15.4` / `jellyfin-v2.2.4`: bundled Liberation Sans Regular (SIL Open Font License 1.1) extracted to `rightback-fonts/LiberationSans-Regular.ttf` and passed as `drawtext=fontfile=...`, so Weather and TV Guide slides render on minimal Docker containers without system fonts (`PR #107`); SD and HD CRT hardware setup guides updated (`PR #106`). Commercial skip = None.
- 2026-12-26: Patch `v1.15.5` / `jellyfin-v2.2.5`: 10 local C# code audit fixes (`PR #113`) — Admin auth on `SetupWizard/Apply` and `HolidayPresets/Apply`, FFmpeg `drawtext` double-quote escaping, `BreakChapterCache` reload error safety, M3U `#EXTINF` first-comma splitting, bounded gzipped XMLTV decompression, On-Demand HLS stop/dispose race & shutdown leak fixes, lock-free `LiveTvHlsSessionManager` disposal, and `LiveTvOverlayRenderer.WritePng` `ArgumentException` arg order. Commercial skip = None.
