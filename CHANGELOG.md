# Changelog

## 1.6.1

### Added
- `POST /RightBack/Diagnostics/SelfTest` (admin, and only when `EnableDebugEndpoints` is on, like `/RightBack/Debug/*`; otherwise 403). It runs six fast, read-only checks inside Emby's own process and returns JSON (`overallPass`, `passedCount`, `warningCount`, `failedCount`, `durationMs`, `pluginVersion`, `serverTimeUtc`, `checks[]`):
  - `HardwareAccelProbe`: configured and effective mode, ffmpeg path, VAAPI / NVIDIA devices, detected encoders.
  - `FfmpegFiltergraphDryRun`: a 3 second null-output libx264 encode with Emby's ffmpeg. No file is written.
  - `CollectionsAndPlaylistsLoader`: the same Collection (BoxSet) and Playlist query the channel sources use, with counts and any channel source names that were not found.
  - `FillerIndexHealth`: filler clip counts (commercials, bumpers, idents, sign-offs, total).
  - `FieldStation42MountAccess`: a "Not configured" warning, or a write test with a temporary `.wbrb-selftest-<guid>.tmp` file that is deleted right away.
  - `ChannelsAndStreams`: channel, daypart and holiday preset counts, and active streams against `LiveTvMaxConcurrentStreams`.
- `scripts/live-emby-smoke.py`: a Python 3 (standard library only) smoke test you can run from any machine that can reach Emby. It runs 10 end-to-end checks (plugin loaded, HardwareAccel, Channels, Holidays, Client Lineup and TopShelf, FieldStation42 export, M3U and XMLTV, live HLS tune with MPEG-TS sync bytes, live CRT stream, server SelfTest) and exits 1 if any check fails. The API key is read from `EMBY_API_KEY` and never printed.
- 20 new unit tests (1114 in total) for the self test report, the runner and the check rules.

### Compatibility
- Nothing existing changed. The new endpoint does nothing unless `EnableDebugEndpoints` is on.
- The self test logic lives in the host-free `RightBack.Core`.

## 1.6.0

### Added
- Collection and playlist channel sources: `collectionNames`, `playlistNames` and `sourceCollectionIds` per channel. They combine with the genre, tag and studio filters, and they work in dayparts too.
- XMLTV polish: `<sub-title>` (only when it differs from the series title), `<date>`, `<rating>`, `<icon>` for channel logos (`logoUrl`) and program thumbnails, and `xmltv_ns` plus `onscreen` `<episode-num>`. A "Sign Off" category marks sign-off programs.
- Live state for clients on `/RightBack/Client/TopShelf` and `/RightBack/Client/Lineup`: `PlaybackSegmentKind`, `IsInCommercialBreak`, `SecondsUntilNextBreak`, `BreakSecondsRemaining`, `ProgramSecondsRemaining`, `ProgressPercent`, `ActiveDaypart`, `ActiveHoliday`, `MarathonEpisodeIndex`, `MarathonBlockSize`, `UpNextTitle` and `UpNextStartUtc`. It is worked out in `RightBack.Core` and is deterministic.
- Multi-clip sign-off sequences (`signOffSequence`, alias `signOffClipOrder`, up to 8 steps). The intro steps play once and the last clip loops until sign-on. With no sequence set, sign-off works exactly like v1.3.0.
- FieldStation42 exporter and sync: `GET /RightBack/LiveTv/FieldStation42/Export` (preview or one-file download) and `POST /RightBack/LiveTv/FieldStation42/Sync` (admin, `DryRun` defaults to true). It writes `station_conf` JSON, rejects unsafe file names, and never writes outside the configured folder or creates it.
- Emby catalog prep: `meta/emby-catalog-entry.json`, `docs/EMBY-CATALOG.md` and package metadata (CraZyP Productions, MIT). The plugin Id and name are unchanged.
- Settings page: per-channel sources, logo and sign-off sequence fields, and a FieldStation42 section with Preview, Dry Run and Write. Unsaved Channels JSON is kept.
- 117 new unit tests (1094 in total).

### Compatibility
- All new fields are additive. Existing channel JSON loads and saves unchanged, and no existing field in any endpoint was renamed or removed.
- The only visible XMLTV change is that `<sub-title>` is now left out when it equals the series title.
- The new logic lives in the host-free `RightBack.Core` so a Jellyfin host can reuse it.

## 1.5.0

### Added
- Multi-part episode detection ("Part 1/2", "Pt. 1/2", "(1)/(2)", "Part I/II/III", `IndexNumberEnd`) with parts kept together in order and no break between them.
- Marathon blocks: `MarathonBlockSize` / `EpisodesPerBlock` (1 to 6, default 1) globally, per channel and per daypart.
- Clock-aligned programming: `ClockAlignMinutes` (0, 15 or 30) in the `LiveTvTimeZoneId` zone, with minimum and maximum pad limits.
- Filler cooldown (`FillerCooldownCount`, `FillerCooldownMinutes`) that relaxes on small libraries, `weight:N` clip weights, era priority (`FillerEraWeight`) and bumper/ident cooldown.
- Fixed-interval breaks for unscanned episodes (`UnscannedFallbackBreakIntervalMinutes`, default off) with a minimum-duration limit.
- Holiday and seasonal overrides (global and per channel), year-wrapping ranges, priorities, classic US presets and `POST /RightBack/LiveTv/Holidays/ApplyDefaults`. Falls back to the normal library when no holiday media exists.
- New fields in XMLTV (descriptions and categories), `/RightBack/LiveTv/Channels` and `/RightBack/Client/Lineup`: `ActiveHoliday`, `HasHolidayOverrides`, `MarathonBlockSize`, `ClockAlignMinutes`, `MarathonLabel`, `MultiPartLabel`, `PadSeconds`.
- Settings page controls, a per-channel Programming row and an "Apply Classic Holiday Presets" button.
- 133 new unit tests (977 in total).

### Compatibility
- All new options default to the v1.4.0 behavior. Existing channel JSON loads and saves unchanged, and existing fields in every endpoint are untouched.
- The scheduling logic lives in the host-free `RightBack.Core` so a Jellyfin host can reuse it.

## 1.4.0
- Hardware-accelerated transcoding (VAAPI / NVENC / QSV with Software fallback) and on-screen channel bugs.
