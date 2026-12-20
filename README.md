# We'll Be Right Back

**We'll Be Right Back** is a pure managed C# plugin for Emby (MIT license). It finds natural commercial-break points in classic TV episodes and movies and saves them as chapter marks in Emby's database. It never writes into media files. It also serves channel- and decade-aware filler breaks, and connects Emby with [FieldStation42](https://github.com/shane-mason/FieldStation42) (CRT / analog broadcast), Nostalgex (HDTV), and direct Emby playback.

## Architecture

- **Emby v1:** one self-contained `RightBack.Emby.dll`. The `RightBack.Core` sources are compiled straight into it, because Emby 4.10+ did not load a separate companion `RightBack.Core.dll` from the plugins folder.
- **`RightBack.Core`:** host-free `netstandard2.0` logic with no Emby references. It is kept as its own project for unit tests and a future Jellyfin v2. There are no plans for Plex.

## Features

### Overnight break scanner
- A scheduled task runs daily at a configurable hour (default 3:00 AM, server local time).
- ffmpeg runs at below-normal priority with `-threads 1`, one item at a time.
- Emby's uniform 5-minute auto-chapters are detected and ignored. Intro, credits, and named chapters are kept.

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

### Offline ZIP / DMA local TV lineup
- `GET /RightBack/Lineup?zip=...` returns the local stations for a US ZIP code.
- It uses a small built-in table of major markets. A full ZIP-to-DMA TSV/CSV file (`zip_code`, `dma_code`, `dma_description`) can be loaded with the `ZipDmaTablePath` setting.
- A `dma` override handles border ZIP codes. Reserved channel numbers (`channels=`) are moved to open channels automatically.

### FieldStation42 bridge
- `GET /RightBack/Export/FieldStation42` exports saved break marks as JSON. Optional `pathFrom` / `pathTo` remap Emby paths to FieldStation42 paths, and `writeFile=true` saves the file on the server.
- `tools/fs42-sync.py` (Python 3, standard library only) writes those breaks into the `chapter_points` table of `runtime/fs42_fluid.db`, in FieldStation42's own chapter segment format.
- It is a dry run by default. `--apply` makes a timestamped `.bak` copy (using SQLite's online backup, so the copy is consistent even if FieldStation42 is writing) of the database before writing. Media files are never touched.

### Filler encoder planner (no upscaling)
- `RightBack.Core/Encoding` contains the no-upscale filler encoder planner library. It is unit-tested and ready for v1.1 CLI/endpoint wiring. This release has no encoder CLI or endpoint yet, and the plugin does not re-encode files.
- Plans filler clip encodes for profiles `Fs42CrtSd`, `NostalgexHd720`, `NostalgexHd1080`, and `DirectEmby`.
- Output is never larger than the source. A 4:3 SD clip stays at its native size instead of being upscaled to HD.
- Clips that already fit the profile and use H.264 + AAC are stream-copied. `DirectEmby` never re-encodes.

### Remote CLI
`tools/rightback-remote.py` (Python 3, standard library only) calls the plugin over HTTP. It reads `EMBY_URL` and `EMBY_API_KEY` from the environment, or takes `--url` and `--api-key`.

Subcommands: `status`, `logs`, `chapters`, `scan`, `undo`, `repair`, `config`, `filler`, `break`, `search`, `lineup`, `export-fs42`.

The debug endpoints (`/RightBack/Debug/...`) require an Emby admin user. `EnableDebugEndpoints` currently defaults to `true` for early testing. On a public server, turn it off or keep the server LAN-only.

## Installation

1. Stop Emby Server.
2. Copy **only** `RightBack.Emby.dll` into Emby's `plugins/` folder. If an older `RightBack.Core.dll` is there, delete it.
3. Start Emby Server and open Dashboard > Plugins. "We'll Be Right Back" has a settings page.

See `release-pkg/INSTALL.txt` for details. `release-pkg/` is a local build folder and is not stored in git.

## Building and testing from source

Requires the .NET 8 SDK.

```bash
dotnet build -c Release
dotnet test
```

The test suite has 263 xUnit tests in `tests/RightBack.Core.Tests`.

## Roadmap

- **Emby Live TV virtual channels (M3U / HLS):** Stitch episode segments and filler clips on the fly into virtual Live TV channels so you can watch shows with commercials directly inside the stock Emby app guide.
- **Filler format compatibility check & no-upscale encoder CLI / endpoint:** Audit `Filler` clips from Emby's probed media streams (flagging non-MP4 containers, non-H.264/non-`yuv420p`/interlaced video, non-AAC audio, and missing `+faststart`) and feed flagged clips into `RightBack.Core/Encoding` via a runnable CLI command and plugin endpoint without upscaling.
- **Jellyfin v2:** Add a thin Jellyfin plugin host on top of the existing host-free `RightBack.Core`.

## License

MIT. See [LICENSE](LICENSE).
