# We'll Be Right Back documentation

This folder is the documentation hub for **We'll Be Right Back**. Emby plugin **1.15.10** and Jellyfin plugin **2.2.10** share `RightBack.Core`. Feature notes that apply to only one host say so.

Start with [Getting started](GETTING-STARTED.md). The top-level [README](../README.md) is the short project overview.

## Guides

| Guide | What it covers |
| --- | --- |
| [Getting started](GETTING-STARTED.md) | Install on Emby 4.8–4.10 and Jellyfin 12, first settings, Filler library layout, overnight break scan, uniform 5-minute chapters, and no-upscale encoding |
| [Break sharing](BREAK-MARK-SHARING.md) | Opt-in sidecar export and import so Emby and Jellyfin can reuse the same `WBRB Break` marks |
| [Filler staging import](FILLER-STAGING.md) | `_inbox` drop folder, `MaxClipSeconds`, `_review` buckets, dry-run apply, and the read-only `/fieldstation42` policy |
| [Live TV and channels](LIVE-TV-AND-CHANNELS.md) | Virtual channels, ZIP / DMA lineups, decade and holiday channels, Local Weather, TV Guide, M3U groups, XMLTV genres, opt-in combined-source merge, HLS vs MPEG-TS, opt-in MPEG-TS to HLS remux, stream profiles, timeshift, GPU overlays, and opt-in on-demand broadcast playback |
| [Channel programming fit](CHANNEL-PROGRAMMING-FIT.md) | Network, PBS, cable, and streaming-original rules; PBS breaks; thin-channel reporting; unknown metadata |
| [Station history](STATION-HISTORY.md) | Historical call signs, optional lineup `Year`, and admin `ApplyYear` |
| [Station data license](DATA-LICENSE.md) | Census / FCC sources, generator script, and public-domain licensing |
| [Third-party clients](THIRD-PARTY-CLIENTS.md) | HDHomeRun tuner emulation, Xtream Codes API, FieldStation42 export / sync, and Nostalgex filler endpoints |
| [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md) | Best-effort Argosy / Thor Max handheld path, default HLS and `?profile=low-power`, API-based Nostalgex contract, and Commercial skip = None |
| [Moonfin and Steam Deck](MOONFIN-AND-STEAM-DECK.md) | Moonfin 3.2.0 for Emby and Jellyfin, Fire Stick stopgap, Live TV close, `moonfin://` links, Android TV controllers, and Steam Deck Flatpak setup |
| [Diagnostics and troubleshooting](DIAGNOSTICS-AND-TROUBLESHOOTING.md) | Opt-in redacted diagnostics, crash-report workflow, FFmpeg, GPU fallback, Emby 4.9 / 4.10 Linux HLS, and reverse proxies |
| [Emby library jobs](EMBY-LIBRARY-JOBS.md) | Optional Library Optimizer and baked-in bars jobs (Emby only) |
| [CRT hardware guides](CRT-HARDWARE-GUIDES.md) | Which stream profile to use on a real CRT, shared settings, and a troubleshooting checklist |
| [SD CRT setup](SD-CRT-SETUP.md) | SD CRT over composite or RF with `?profile=crt` |
| [HD CRT setup](HD-CRT-SETUP.md) | HD CRT over analog component with `?profile=hd-crt` |
| [Jellyfin v2.0](JELLYFIN-V2.md) | Jellyfin 12 host, Media Segments, repository install, and `ApiKey` authentication |
| [Emby Plugin Catalog](EMBY-CATALOG.md) | Catalog submission data sheet and self-hosted Emby installs |
| [Next roadmap](ROADMAP-NEXT.md) | Status of shipped phases 1–4 and the completed follow-ups |

Keep Jellyfin **Commercial skip = None** on libraries this plugin scans. Commercial Media Segments are 1 ms markers. Commercial breaks are never skippable. Client setup: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).

## Hosts and versions

| Host | Plugin version | Package | Plugin id |
| --- | --- | --- | --- |
| Emby Server 4.8, 4.9, 4.10 | 1.15.10 | `RightBack.Emby.dll` | `b7d484d4-4e2a-45b2-af81-be8376a07cee` |
| Jellyfin 12.x | 2.2.10 | `RightBack.Jellyfin.dll` + `RightBack.Core.dll` | `7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15` |

Source: [https://github.com/CraZyP-industries/emby-right-back](https://github.com/CraZyP-industries/emby-right-back)

Catalog data sheet: [`meta/emby-catalog-entry.json`](../meta/emby-catalog-entry.json). Jellyfin repository manifest: [`meta/jellyfin-manifest.json`](../meta/jellyfin-manifest.json).

## Authentication cheat sheet

- **Emby:** most plugin routes need a logged-in user or `?api_key=`. Channel logos at `/RightBack/Logos/{key}` are unauthenticated. HDHomeRun routes, when enabled, answer the local network with no API key.
- **Jellyfin 12:** use `?ApiKey=` or `Authorization: MediaBrowser Token="..."`. Legacy `?api_key=` is rejected once legacy authorization is off. The Jellyfin host rewrites playlist and guide URLs to `ApiKey`. See [Jellyfin v2.0](JELLYFIN-V2.md).

## Features that differ by host

The Jellyfin 2.0 host includes the overnight break scanner, Media Segments, virtual Live TV, filler breaks, logos, weather, TV Guide, cable presets, Channel Packs, FieldStation42 export, the self test, and opt-in HLS timeshift (`EnableLiveTvTimeshift`, default false). It does **not** include the filler converter, Library Optimizer, or baked-in bars jobs. HDHomeRun emulation, the Xtream Codes API, opt-in diagnostics reporting, the M3U `format` toggle, and GPU overlay compositing are implemented on the Emby 1.13.0 host.
