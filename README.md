# We'll Be Right Back

**We'll Be Right Back** is a pure managed C# plugin for Emby and Jellyfin (MIT license). It finds natural commercial-break points in classic TV episodes and movies and saves them as chapter marks in the server database. It never writes into media files during a break scan. It also serves channel- and decade-aware filler breaks, and connects the library with [FieldStation42](https://github.com/shane-mason/FieldStation42) (CRT / analog broadcast), Nostalgex (HDTV), and direct playback. Jellyfin Commercial skip stays **None** on libraries this plugin scans. Commercial Media Segments are 1 ms markers, and commercial breaks are never skippable. Argosy on AYN Thor Max is a best-effort handheld path behind Jellyfin Android TV and the stock Jellyfin app. Details: [docs/ARGOSY-AND-NOSTALGEX.md](docs/ARGOSY-AND-NOSTALGEX.md).

Emby plugin **1.15.10**. Jellyfin plugin **2.2.10**. Source: [CraZyP-industries/emby-right-back](https://github.com/CraZyP-industries/emby-right-back).

## Documentation

| Guide | Contents |
| --- | --- |
| [docs/README.md](docs/README.md) | Documentation hub and table of contents |
| [docs/GETTING-STARTED.md](docs/GETTING-STARTED.md) | Install on Emby 4.8–4.10 and Jellyfin 12, first settings, Filler library, overnight scan, uniform 5-minute chapters, no-upscale encoding |
| [docs/LIVE-TV-AND-CHANNELS.md](docs/LIVE-TV-AND-CHANNELS.md) | Virtual channels, ZIP / DMA lineups, decade and holiday channels, Local Weather, TV Guide, M3U groups, XMLTV genres, HLS vs MPEG-TS, `?profile=low-power` / `?profile=crt` / `?profile=hd-crt`, timeshift, GPU overlays, opt-in on-demand broadcast |
| [docs/CHANNEL-PROGRAMMING-FIT.md](docs/CHANNEL-PROGRAMMING-FIT.md) | What each branded channel may air, PBS breaks, thin-channel reporting, and unknown metadata |
| [docs/THIRD-PARTY-CLIENTS.md](docs/THIRD-PARTY-CLIENTS.md) | HDHomeRun tuner emulation, Xtream Codes API, FieldStation42, Nostalgex |
| [docs/ARGOSY-AND-NOSTALGEX.md](docs/ARGOSY-AND-NOSTALGEX.md) | Argosy / AYN Thor Max best-effort handheld path, Nostalgex API contract, Commercial skip = None |
| [docs/MOONFIN-AND-STEAM-DECK.md](docs/MOONFIN-AND-STEAM-DECK.md) | Moonfin 3.2.0 client notes, Fire Stick stopgap, and Steam Deck Flatpak setup |
| [docs/DIAGNOSTICS-AND-TROUBLESHOOTING.md](docs/DIAGNOSTICS-AND-TROUBLESHOOTING.md) | Opt-in redacted diagnostics, FFmpeg, GPU fallback, Emby 4.9 / 4.10 Linux, reverse proxies |
| [docs/EMBY-LIBRARY-JOBS.md](docs/EMBY-LIBRARY-JOBS.md) | Optional Emby Library Optimizer and baked-in bars jobs |
| [docs/CRT-HARDWARE-GUIDES.md](docs/CRT-HARDWARE-GUIDES.md) | CRT profile choice, shared settings, troubleshooting checklist |
| [docs/SD-CRT-SETUP.md](docs/SD-CRT-SETUP.md) | SD CRT composite or RF with `?profile=crt` |
| [docs/HD-CRT-SETUP.md](docs/HD-CRT-SETUP.md) | HD CRT component with `?profile=hd-crt` |
| [docs/JELLYFIN-V2.md](docs/JELLYFIN-V2.md) | Jellyfin 12 host, Media Segments, repository install, `ApiKey` |
| [docs/EMBY-CATALOG.md](docs/EMBY-CATALOG.md) | Emby Plugin Catalog data sheet and self-hosted installs |

## Architecture

- **Emby 1.15.10:** one self-contained `RightBack.Emby.dll`. `RightBack.Core` sources are compiled into it, because Emby 4.10+ did not load a separate companion `RightBack.Core.dll` from the plugins folder. Plugin id `b7d484d4-4e2a-45b2-af81-be8376a07cee`.
- **Jellyfin 2.2.10:** `RightBack.Jellyfin.dll` on .NET 10 for Jellyfin 12.x, plus `RightBack.Core.dll` in the same plugin folder. Plugin id `7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15`. See [docs/JELLYFIN-V2.md](docs/JELLYFIN-V2.md).
- **`RightBack.Core`:** host-free `netstandard2.0` logic with no Emby or Jellyfin references.

## What it does

- Overnight, low-priority break scan. ffmpeg runs below normal with `-threads 1`. Uniform 5-minute auto-chapters are ignored. Preview mode (`DryRunPreviewOnly`) is on by default.
- Filler library (default name `Filler`) with channel, decade, bumper, ident, and sign-off folders. `GET /Filler/Clips` and `GET /Filler/Break`. Staging import uses a sibling `_inbox`, `MaxClipSeconds` (default 120), and `_review` buckets. See [docs/FILLER-STAGING.md](docs/FILLER-STAGING.md).
- Virtual Live TV: M3U, XMLTV, MPEG-TS, and native HLS. Default channels `101 WBRB Classic TV` and `102 WBRB Movie Night`. `LiveTvMaxConcurrentStreams` (1-16), default 2.
- Opt-in on-demand live-style playback of one movie or episode (`EnableOnDemandBroadcast`, default false). Finite MPEG-TS, native HLS, and a one-item M3U. See [docs/LIVE-TV-AND-CHANNELS.md](docs/LIVE-TV-AND-CHANNELS.md).
- Stream profiles: default, `?profile=crt`, `?profile=hd-crt` (`HdCrtResolutionMode`), and `?profile=low-power`. Pictures are never upscaled.
- Hardware encode: `LiveTvHardwareAccelMode` `Auto` tries NVENC, QSV, VAAPI, then `libx264`. `LiveTvEnableHardwareDecode` and `FillerConvertUseHardwareAccel` default on and fall back to software.
- Optional Local Weather, weather bumpers, TV Guide channel, cable presets, dayparts, marathons, and holiday schedules.
- Opt-in HLS timeshift / live rewind (`EnableLiveTvTimeshift`, default false) on Emby and Jellyfin Live TV channels. On-demand broadcast sessions ignore timeshift.
- Emby extras, all off until enabled: HDHomeRun tuner emulation (LAN-only), Xtream Codes API, broadcast overlays with optional GPU compositing, and redacted diagnostics (`EnableDiagnosticsReporting`).

`GET /RightBack/Client/Lineup` can include `AspectRatio`, `AspectRatioValue`, `IsInterlaced`, and `Decade`.

A reverse proxy in front of the HDHomeRun tuner **must forward the client address** in `X-Forwarded-For` or `X-Real-IP`. Details: [docs/THIRD-PARTY-CLIENTS.md](docs/THIRD-PARTY-CLIENTS.md).

## Installation

### Emby 4.8–4.10

1. Stop Emby Server.
2. Copy **only** `RightBack.Emby.dll` into Emby's `plugins/` folder. If an older `RightBack.Core.dll` is there, delete it.
3. Start Emby Server and open Dashboard → Plugins.

Catalog minimum server version: `4.8.0.0`. Data sheet: [`meta/emby-catalog-entry.json`](meta/emby-catalog-entry.json).

### Jellyfin 12

Install from **Dashboard → Plugins → Repositories**, or copy `RightBack.Jellyfin.dll` and `RightBack.Core.dll` into the plugin folder. Use `?ApiKey=` on Jellyfin 12. Full notes: [docs/JELLYFIN-V2.md](docs/JELLYFIN-V2.md).

Walkthrough: [docs/GETTING-STARTED.md](docs/GETTING-STARTED.md).

## Live TV quick start

1. Turn on virtual channels (`EnableLiveTvChannels`, default true) and save.
2. Add an M3U tuner: Emby `http://<host>:8096/RightBack/LiveTv/channels.m3u?api_key=<key>`; Jellyfin the same path with `?ApiKey=`.
3. Add an XMLTV provider: `/RightBack/LiveTv/guide.xmltv`.
4. Refresh the guide and open Live TV.

On Emby, `LiveTvM3uStreamFormat` defaults to `ts`. Pass `?format=hls` or set the default to `hls` for native HLS URLs. CRT playback: [docs/CRT-HARDWARE-GUIDES.md](docs/CRT-HARDWARE-GUIDES.md).

## Hardware baseline

We'll Be Right Back encodes every live channel stream itself.

| Tier | Streams at once | Suggested hardware |
| --- | --- | --- |
| Minimum | 1–2 | Any modern CPU. Software `libx264` fallback. Default `LiveTvMaxConcurrentStreams = 2`. |
| Everyday | 2–4 | Intel QuickSync (N100 / N150, or 8th–14th Gen Core). |
| CRT + HD | 8 CRT channels + HD | Intel Arc A310 / A380, or Turing+ NVIDIA with a 12-stream cap or no cap. |
| Multi-room | 12–16 | Intel Arc or NVIDIA `RTX A2000`. Raise `LiveTvMaxConcurrentStreams` up to 16. |

VAAPI / QSV device: `LiveTvVaapiDevicePath`, default `/dev/dri/renderD128`.

NVIDIA encode session limits: 12 on Turing and newer GeForce cards, 8 on `T400/T600/T1000/RTX A400/A1000`, and unlimited on `RTX A2000`. TrueNAS SCALE 25.10+ needs Turing or newer NVIDIA cards. AMD GPUs work through VAAPI.

## Building and testing

Requires the .NET 10 SDK (Jellyfin host). The same SDK builds the Emby plugin, `RightBack.Core`, and the tests.

```bash
dotnet build RightBack.sln -c Release
dotnet test RightBack.sln -c Release
```

## License

MIT. See [LICENSE](LICENSE).

---

Built by [CraZyP Productions](https://crazypproductions.com), a division of [CraZyP Industries LLC](https://crazypindustries.com). We'll Be Right Back works with [RightBack TV](https://crazypproductions.com/rightbacktv) for Apple TV.
