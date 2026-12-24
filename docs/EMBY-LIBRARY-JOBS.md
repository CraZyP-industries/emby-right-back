# Emby library jobs

Back to the [documentation hub](README.md).

These optional Emby 1.13.0 jobs rewrite or tag library files. They are off by default. The Jellyfin 2.0 host does not include them. Related filler convert and overnight filler checks: [Getting started](GETTING-STARTED.md).

## Library Optimizer

Scheduled task **We'll Be Right Back: library optimizer** (`EnableLibraryOptimizerTask`, default false). It audits admin-selected libraries (`LibraryOptimizerLibraries`) and always skips the Filler library. The read-only audit records codecs, container, resolution, bitrate, and size, and flags legacy video (MPEG-2, VC-1, DivX/Xvid) plus bloated H.264 above resolution-based bitrate budgets.

`GET /RightBack/LibraryOptimizer/Report` (`Limit`, `FlaggedOnly`, `Refresh`) exposes the latest report. Administrators and API keys get the full report. Other users get totals only; `Refresh=true` returns 403 for them.

Conversion is a separate switch (`LibraryOptimizerEnableConvert = false`) and dry-run is on by default (`LibraryOptimizerDryRun = true`). It converts up to `LibraryOptimizerMaxItemsPerNight` (default 5) at low priority and pauses while any Emby playback session or plugin Live TV stream is active. Output is HEVC by default (or H.264), AAC or AC-3 audio, with subtitles and chapters kept, 2-second keyframes, and no upscaling. The temp file is verified with `ffprobe` before replace. Originals stay next to the new file as `Movie.wbrb-opt-bak.<timestamp>.avi.bak` for `LibraryOptimizerBackupRetentionDays` (default 7). Emby does not list `.bak` files. After 3 failures a file is skipped until it changes, or for 30 days.

## Baked-in bars

Finds videos whose file already has letterbox or pillarbox bars, tags them, and can crop them overnight. Everything is off by default. Scheduled task: **We'll Be Right Back: baked-in bars** (daily at 2:00 AM).

| Emby tag | Meaning |
| --- | --- |
| `BakedBars` | Bars were confirmed, or you added the tag. Only videos with this tag are ever cropped |
| `BakedBarsCropped` | The plugin cropped the file. It replaces `BakedBars` |

- **Finding (`EnableBakedBarsTask`).** Checks up to `BakedBarsMaxScansPerNight` (200) new or changed videos in `BakedBarsLibraries` (blank = all). The Filler library is skipped. Bars must be flat black or dark gray with straight edges, each at least `BakedBarsMinBarPercent` (2.5) of the picture.
- **Cropping (`BakedBarsEnableCrop`, `BakedBarsDryRun` on by default).** Dry run only logs. Up to `BakedBarsMaxCropsPerNight` (3). `BakedBarsOnlyVisible` skips videos that would look the same on a 16:9 screen.
- **Safety.** HDR, Dolby Vision, rotated videos, and disc folders are never cropped. A failed crop leaves the original untouched. A successful crop cannot be undone from the current file; `POST /RightBack/BakedBars/Restore?ItemId=` can put back an original that an earlier crop left as `Movie.wbrb-bars-orig.<timestamp>.mkv.bak`.
- **Low priority.** Software encode at below-normal priority, paused while anyone is watching. No new crop starts after `BakedBarsStopHour` (7).

RightBack TV finds bars while it plays. A cropped file has none left, so the app does not crop it a second time.
