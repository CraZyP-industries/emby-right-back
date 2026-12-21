# Changelog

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
