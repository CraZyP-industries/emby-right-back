# Jellyfin v2.0 host

Back to the [documentation hub](README.md). Handheld and Nostalgex clients: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).

We'll Be Right Back 2.0 is a Jellyfin plugin for **Jellyfin 12.x**. It runs on **.NET 10** and uses the shared `RightBack.Core` library for channel scheduling, break scanning, filler selection, local lineups, logo generation, and the M3U and XMLTV builders.

The Emby plugin is unchanged. Emby keeps plugin id `b7d484d4-4e2a-45b2-af81-be8376a07cee`. The Jellyfin plugin id is `7c2e9b14-6a58-4d3f-9e71-2b8c0f4a6d15`.

## What this host includes

- Overnight break scanner and chapter marks stored in Jellyfin's database. Media files are not modified.
- Opt-in break-mark sharing with Emby (`EnableBreakMarkSharing`, default false). See [Break sharing](BREAK-MARK-SHARING.md).
- **Media Segments.** Saved `WBRB Break` chapters are published as `Commercial` segments. A break mark is a point in the file. The provider emits a near-zero-length 1 ms marker (`EndTicks = StartTicks + 10,000`), clamped to the item runtime. Jellyfin 12 stores a segment when `EndTicks` is greater than or equal to `StartTicks`; the marker stays strictly positive. The source file still holds show footage around that point; the segment marks where Live TV inserts filler. The provider reads chapters that are already saved. It does not run ffmpeg during a library scan. Keep Jellyfin **Commercial skip = None**. Commercial breaks are never skippable. Treat the chapters as bookmarks during library play. Client notes: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).
- Virtual Live TV: M3U playlist, XMLTV guide, MPEG-TS stream, and HLS.
- Opt-in Live TV HLS timeshift / live rewind (`EnableLiveTvTimeshift`, default **false**). `LiveTvTimeshiftWindowMinutes` defaults to 30 (clamped 5–120). `LiveTvTimeshiftMaxDiskMb` defaults to 512 (clamped 32–4096 per HLS session). When off, native HLS keeps the short live playlist. When on, older `.ts` segments stay so a viewer can pause and rewind; the playlist stays live and omits `#EXT-X-ENDLIST`. `GET /RightBack/Capabilities` reports `Features.LiveTvTimeshift` and `Features.LiveTvTimeshiftWindowMinutes` (0 when off).
- Opt-in on-demand live-style broadcast playback (`EnableOnDemandBroadcast`, default false): `/RightBack/OnDemand/*`. On-demand sessions ignore timeshift, keep a short live window while the queue is running, and write `#EXT-X-ENDLIST` when the item ends.
- `GET /RightBack/Capabilities`, `GET /RightBack/Lineup` (optional `Year`), `POST /RightBack/Lineup/ApplyYear`, `GET /RightBack/Logos/{key}`, `GET /Filler/Break`, `GET /Filler/Clips`, `GET /RightBack/Client/Lineup`, and `GET /RightBack/Client/TopShelf`.
- Settings page, overnight filler checks (Periscope card tags, show-promo tags, loudness measurement), and the stream health check.
- Filler staging scan and apply (`/RightBack/Filler/Staging/*`). Dry-run by default. See [Filler staging import](FILLER-STAGING.md).

The filler converter, Library Optimizer, and baked-in bars jobs rewrite media files. They are not part of this Jellyfin host. `GET /RightBack/Capabilities` reports those features as off. Staging can still copy or move files on a writable volume.

## Requirements

- Jellyfin **12.0** or later in the 12.x line. The package `targetAbi` is `12.0.0.0`.
- A server that already has ffmpeg, which Jellyfin uses for playback and which this plugin uses for break scans and Live TV streams.
- Build from source with the **.NET 10 SDK**. The Emby plugin and `RightBack.Core` still build with the same SDK.

Jellyfin 12.0 through 12.4 packages target `net10.0`. This plugin compiles against the Jellyfin 12.0.0 packages so the published ABI matches the manifest.

## Install from a plugin repository

1. Build or download `rightback-jellyfin_2.2.10.zip`. The zip contains `RightBack.Jellyfin.dll` and `RightBack.Core.dll`. Both files must stay in the plugin folder. Jellyfin loads `RightBack.Core.dll` from that folder.
2. Host a Jellyfin repository manifest. Start from [`meta/jellyfin-manifest.json`](../meta/jellyfin-manifest.json). Replace `checksum` with the MD5 of the zip and set `sourceUrl` to the zip download URL.
3. In Jellyfin, open **Dashboard → Plugins → Repositories**.
4. Add the repository name and the manifest URL, then save.
5. Open **Dashboard → Plugins → Catalog**, install **We'll Be Right Back**, and restart Jellyfin.
6. Open **Dashboard → Plugins → We'll Be Right Back** and set the filler library, scan options, and virtual channels.

JPRM can build the zip from [`build.yaml`](../build.yaml).

### Manual install

Copy `RightBack.Jellyfin.dll` and `RightBack.Core.dll` into a folder under the Jellyfin plugins directory, for example `plugins/We'll Be Right Back_2.2.10.0/`, then restart Jellyfin.

After upgrading from 2.0.2, clear the plugin `logos` disk cache so holiday channel badges redraw.

## Jellyfin 12 upgrade notes

- Jellyfin 12 removed the legacy `/emby/...` URL prefix. Call plugin routes at the server root, for example `http://jellyfin:8096/RightBack/LiveTv/channels.m3u`.
- Jellyfin 12 turns off legacy authorization by default. `?api_key=` and `X-Emby-Token` are rejected. Use `?ApiKey=` or `Authorization: MediaBrowser Token="..."`.
- Shared playlist and guide builders still write `api_key`, because the Emby host and the core tests depend on that spelling. The Jellyfin host rewrites those URLs to `ApiKey` before it sends the M3U, XMLTV, or HLS playlist. The host also accepts either query name when it reads the caller's token.
- Channel logos at `/RightBack/Logos/{key}` are anonymous, so image loaders can fetch them without a token.
- Plugin JSON uses Jellyfin's default PascalCase names.
- Scheduled task times are stored by Jellyfin when the task is first registered. Change a later schedule in **Dashboard → Scheduled Tasks**.

## Live TV setup

1. Turn on virtual Live TV channels on the settings page and save.
2. In **Dashboard → Live TV**, add an M3U tuner with the playlist URL `/RightBack/LiveTv/channels.m3u`. Add `?ApiKey=` plus an API key if the tuner cannot send an authorization header.
3. Add an XMLTV guide provider with `/RightBack/LiveTv/guide.xmltv`.
4. Enable the **We'll Be Right Back** Media Segment provider for the libraries you scan, under the library's segment provider settings, if Jellyfin does not enable new providers automatically.
5. Keep Commercial skip = **None** for those libraries. The 1 ms Commercial markers show Live TV break points. Commercial breaks are never skippable.
6. Leave **Enable Live TV timeshift / live rewind** off unless viewers need pause and rewind on a virtual channel. On-demand broadcast playback never uses that rewind window.

## Building and testing

```bash
dotnet build RightBack.sln -c Release
dotnet test RightBack.sln -c Release
```

`dotnet test` runs the existing Emby and Core tests and the Jellyfin host tests. The Emby project is not modified by this host.
