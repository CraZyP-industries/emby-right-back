# Diagnostics and troubleshooting

We'll Be Right Back never phones home. Debug diagnostics and crash reports are opt-in, local, and redacted. This guide also covers common playback and proxy problems.

Related: [Getting started](GETTING-STARTED.md), [Live TV and channels](LIVE-TV-AND-CHANNELS.md), [Third-party clients](THIRD-PARTY-CLIENTS.md).

## Opt-in debug diagnostics and crash reports (Emby)

These endpoints exist on the Emby 1.13.0 host.

| Setting | Default | Notes |
| --- | --- | --- |
| `EnableDiagnosticsReporting` | `false` | Master switch. Turning it off clears the crash buffer |
| `DiagnosticsMaxCrashEntries` | `25` | Clamped 5–100. Non-positive values become 25, then clamp |
| `DiagnosticsIncludeZipRegion` | `false` | ZIP / region stays out of the bundle unless this is on |

When reporting is on, recent plugin exceptions are kept in a bounded in-memory ring. Nothing is sent automatically. There is no telemetry, usage ping, or background upload.

### Preview, Download, Clear, GitHub bug report

Administrators only. All three endpoints return **HTTP 403** while `EnableDiagnosticsReporting` is false. Save settings after turning reporting on, then:

1. **Preview** — `GET /RightBack/Diagnostics/Preview`. The settings page button **Preview Redacted Report** fills the JSON box. Review it. The response includes `githubIssueUrl`. Nothing is sent.
2. **Download** — `GET /RightBack/Diagnostics/Download`. File name `wbrb-diagnostics-YYYYMMDD-HHMMSS.json` (`Content-Disposition: attachment`). Same redacted JSON as Preview.
3. **GitHub bug report** — **Open Pre-Filled GitHub Bug Report** opens `https://github.com/CraZyP-industries/emby-right-back/issues/new?...`. Attach the downloaded JSON. The issue is not submitted automatically. Preview first if the page has no issue URL yet.
4. **Clear** — `POST /RightBack/Diagnostics/Clear` empties the buffer and returns `{"cleared":true,"remaining":0}`.

The settings page states that the plugin never sends diagnostics, crash reports, or usage data on its own.

### What the bundle contains

- `schemaVersion`, `generatedUtc`, plugin version and GUID, host platform, Emby server version, OS, architecture, .NET runtime
- ffmpeg: `available` plus a version string, never a local path
- `configSummary`: booleans, enums, and counts (preview mode, Live TV caps, hardware mode, weather / guide switches, filler convert flags, channel counts)
- `health`: channel counts, active streams, overnight scan flag, last scan time, stream-health counters, crash buffer size
- redacted crash list
- `githubIssueUrl`

ZIP / region is included only when `DiagnosticsIncludeZipRegion` is true.

### What gets scrubbed

Redaction replaces secrets, local paths, addresses, emails, media-looking titles, and IPTV / M3U URLs. Placeholders include `<redacted-secret>`, `<redacted-path>`, `<redacted-ip>`, `<redacted-url>`, `<redacted-email>`, `<redacted-zip>`, `<redacted-user>`, and `<redacted-title>`.

Scrubbed material includes:

- API keys, tokens, passwords, password hashes, `Authorization` / `X-Emby-Token` / `X-Api-Key` headers
- local file paths
- IPv4 and IPv6 addresses, localhost, and private host suffixes such as `.local` and `.lan`
- email addresses and `user=` / `username=` assignments
- `http`, `https`, `rtsp`, `rtmp`, and similar URLs, including credential URLs
- media titles that look like file names

A failed redaction pass returns a generic placeholder so a crash report cannot leak the original string.

## Other diagnostic endpoints

| Endpoint | Who | Gate |
| --- | --- | --- |
| `GET /RightBack/Capabilities` | any logged-in user | none |
| `GET /RightBack/LiveTv/HardwareAccel?Refresh=` | logged-in user | none |
| `GET /RightBack/Diagnostics/BreakAudit` | admin | none beyond admin |
| `POST /RightBack/Diagnostics/SelfTest` | admin | `EnableDebugEndpoints` must be true, otherwise 403 |
| `/RightBack/Debug/*` | admin | Emby only; `EnableDebugEndpoints` default `false` |

Self test checks: `HardwareAccelProbe`, `FfmpegFiltergraphDryRun`, `CollectionsAndPlaylistsLoader`, `FillerIndexHealth`, `FieldStation42MountAccess`, `ChannelsAndStreams`, `BreakPacingAudit`. Warnings do not fail the run. The only write is a temporary `.wbrb-selftest-<guid>.tmp` file in the FieldStation42 folder, deleted immediately.

Break audit flags empty program pools, thin filler pools, empty filler pools (`empty-filler-pool`), long unbroken runs, and schedule gaps.

Remote smoke test: `scripts/live-emby-smoke.py` with `EMBY_API_KEY`. Options include `--base-url`, `--channel`, `--expect-version`, `--skip-crt`, `--json`, and `--require-selftest`.

CLI: `tools/rightback-remote.py` (Python 3). It reads `EMBY_URL` and `EMBY_API_KEY`, or takes `--url` and `--api-key`. Subcommands: `status`, `logs`, `chapters`, `scan`, `undo`, `repair`, `config`, `filler`, `break`, `search`, `lineup`, `export-fs42`, `filler-audit`, `filler-convert`, `livetv-channels`, `livetv-m3u`, `livetv-guide`, `capabilities`. Debug endpoints need an Emby admin user and `EnableDebugEndpoints = true`.

The rolling debug log is `<plugin data>/logs/rightback-debug.log`.

## FFmpeg

Break scans, filler jobs, and Live TV each start their own ffmpeg. The plugin does not need Emby Premiere for its own encodes.

- Blank `FfmpegPath` uses the server ffmpeg. Set a full path only if the server binary is missing or too old for a needed filter (`scdet`, `overlay_cuda`, and so on).
- Blank `FfprobePath` looks next to ffmpeg, then `/bin/ffprobe`, then `PATH`.
- Scan ffmpeg runs at below-normal priority with `-threads 1`. A per-item timeout is `PerItemTimeoutMinutes` (default 60, clamp 1–240).
- Live TV ffmpeg also runs below normal. MPEG-TS pacing is done by the plugin (`MpegTsPacer`), not ffmpeg `-re`, because Emby 4.10.3.0 ships ffmpeg 5.1.
- If a scan fails, the item is left unchanged. Read the debug log category `ffmpeg`.
- Self test `FfmpegFiltergraphDryRun` checks that the Live TV filter graph can be built.

## GPU fallback

`LiveTvHardwareAccelMode = Auto` (default) probes NVENC (`h264_nvenc`), then QSV (`h264_qsv`), then VAAPI (`h264_vaapi`), and falls back to CPU `libx264`. `GET /RightBack/LiveTv/HardwareAccel` reports configured mode, effective mode, detected encoders, device presence, and the fallback reason. `?Refresh=true` bypasses the probe cache.

- VAAPI / QSV device: `LiveTvVaapiDevicePath`, default `/dev/dri/renderD128`. A machine with only a BMC VGA node falls back to software.
- `LiveTvEnableHardwareDecode` defaults to true. Failed GPU decode falls back to software decode.
- If a hardware encoder produces no output, the stream falls back to `libx264`.
- GPU overlay compositing is a separate Emby switch (`EnableGpuOverlayCompositing`). A missing overlay filter falls back to the CPU `overlay` filter first; encoder fallback can still happen after that.
- The overnight filler converter (`FillerConvertUseHardwareAccel`, default true) uses the same probe order and falls back to `libx264`. It never upscales.

`LiveTvMaxConcurrentStreams` (1-16) caps simultaneous streams, including on-demand broadcast sessions. HTTP 503 means the cap is full. Stalled raw MPEG-TS readers, dead or idle HLS sessions, and idle on-demand sessions with no open reader can be evicted first. An open MPEG-TS connection is not. A dead HLS packager is also stopped on the next idle sweep.

## Emby 4.9 / 4.10 Linux

Native HLS on Emby 4.9 and 4.10 Linux packages failed when the HLS packager started ffmpeg with a working directory outside Emby's install folder. Those packages ship an ffmpeg whose loader path is relative to that folder (`No such file or directory`). Current 1.13.0 starts the packager from Emby's install folder.

Also on these servers:

- Plugin settings used to call `ApiClient.getUrl('')`. Emby 4.8, 4.9, and 4.10 throw "Url name cannot be empty". The settings page now builds the server address from `ApiClient.getUrl('RightBack')`.
- Emby strips `.json`, `.xml`, and similar endings before matching routes. Use `/RightBack/LiveTv/guide.xmltv`, and HDHomeRun clients can still request `/discover.json`.
- ffmpeg 5.1 (Emby 4.10.3.0) has `-readrate` but not `-readrate_initial_burst`. Live TV pacing does not depend on that flag.
- ffmpeg 5.1 `overlay_vaapi` / `overlay_vulkan` cannot hide a timed overlay; see [Live TV and channels](LIVE-TV-AND-CHANNELS.md).

Copy only `RightBack.Emby.dll` into `plugins/`. Delete a leftover `RightBack.Core.dll`.

## Reverse proxies

- Forward `X-Forwarded-Proto` and `X-Forwarded-Host` so logo, M3U, XMLTV, HDHomeRun, and Xtream URLs stay on the public HTTPS host.
- HDHomeRun emulation **must forward the client address** in `X-Forwarded-For` or `X-Real-IP`. A proxy that connects from LAN and sends neither header makes every request look local. Do not publish the tuner through such a proxy.
- If the proxy only forwards `/emby`, Xtream apps can use `http://host:port/emby` or `http://host:port/RightBack/xtream`. HDHomeRun clients can use `http://host:port/RightBack/hdhr`.
- Jellyfin 12 has no `/emby` prefix. Point clients at `/RightBack/...` on the Jellyfin port and use `ApiKey`.
- Do not cache live MPEG-TS or HLS playlists at the proxy.

## Common playback problems

| Symptom | Check |
| --- | --- |
| Settings page Live TV URLs blank | Hard-refresh the dashboard. The page must call `getUrl('RightBack')`, not an empty name |
| Guide empty in the official app | Add the plugin XMLTV URL as a guide provider. `LiveTvGuideAutoRefresh` needs that provider. Emby Live TV also needs Premiere |
| Channel 503 | Raise `LiveTvMaxConcurrentStreams` or stop another stream |
| CRT picture squeezed or cropped | Use `?profile=crt` or `?profile=hd-crt`, not `default`. See [CRT hardware guides](CRT-HARDWARE-GUIDES.md) |
| Xtream 403 | API off, Live TV off, or username / password not saved |
| Xtream 401 | Wrong username or password |
| HDHomeRun 403 | Client is outside LAN networks, or a forwarded header shows a public IP |
| HDHomeRun 404 | Emulation off, or Live TV off |
| Diagnostics 403 | `EnableDiagnosticsReporting` is still false |
| Self test 403 | `EnableDebugEndpoints` is false |
| Breaks missing on FieldStation42 | Rebuild the FieldStation42 schedule after `fs42-sync.py --apply` |
| Preview scan wrote nothing | `DryRunPreviewOnly` is still true |
| Break sharing wrote nothing | `EnableBreakMarkSharing` is off, a share folder is blank, the call was a dry run, or `DryRunPreviewOnly` is still on |

Jellyfin host limits (no filler converter, Library Optimizer, or baked-in bars; `ApiKey` spelling) are in [JELLYFIN-V2.md](JELLYFIN-V2.md).
