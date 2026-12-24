# Argosy, AYN Thor Max, and Nostalgex

We'll Be Right Back already exposes the HTTP contract these clients can use. This guide is the client policy for handhelds and for Nostalgex. Integration stays **API-based in this repository**. This repo does not ship Nostalgex code, and it does not open an upstream Nostalgex pull request.

Related: [Third-party clients](THIRD-PARTY-CLIENTS.md), [Jellyfin v2.0](JELLYFIN-V2.md), [Live TV and channels](LIVE-TV-AND-CHANNELS.md), [Getting started](GETTING-STARTED.md).

## Locked client rule: no commercial skip

**No commercial skip.** Commercial breaks are never skippable.

Jellyfin publishes each saved `WBRB Break` mark as a `Commercial` Media Segment. `BreakSegmentPlanner` turns that point into a near-zero-length 1 ms marker (`EndTicks = StartTicks + 10,000`), clamped to the item runtime. The source file still holds **show footage** around that mark. Live TV inserts filler at the mark. Library play of the original file stays seekable and does **not** insert filler.

On every library this plugin scans:

1. Keep Jellyfin **Commercial skip = None**.
2. Treat `WBRB Break` chapters as bookmarks only.
3. Play through each Commercial marker. Commercial breaks are never skippable.

Argosy, Nostalgex, Jellyfin Android TV, the stock Jellyfin app, and any helper stay on play-through for Commercial spans. Intro skip, when a client supports it, is a separate Intro segment. It does not apply to these Commercial spans.

## Argosy and AYN Thor Max (best-effort)

**Argosy** ([rommapp/argosy-launcher](https://github.com/rommapp/argosy-launcher)) is a gamepad-first Android launcher. Its optional Jellyfin media mode plays library items in Argosy's own player, with subtitles, chapters, resume, and intro skip when the server marked an Intro segment. Public Argosy docs describe library play. They do not describe Live TV, and Argosy does not call this plugin today.

**AYN Thor Max** is an Android handheld. Dual-screen playback is an Argosy device feature. This plugin does not need a Thor-specific encoder.

Argosy on a Thor-class device is a **best-effort handheld path**. Prefer **Jellyfin Android TV** or the **stock Jellyfin app** when you need a supported client. Use Argosy when that is the launcher already on the device.

### What Argosy can see on Jellyfin 2.0

| Surface | What Argosy gets today | Handheld note |
| --- | --- | --- |
| Library item + chapters | `WBRB Break` chapters on the item | Chapters show as markers. They do not insert filler. Playback stays seekable. |
| Media Segments | `RightBackMediaSegmentProvider` emits `MediaSegmentType.Commercial` | Keep Commercial skip = **None**. The 1 ms marker does not cover show footage. |
| Live TV | M3U `/RightBack/LiveTv/channels.m3u`, HLS `/RightBack/LiveTv/hls/{channelId}/live.m3u8`, MPEG-TS `/RightBack/LiveTv/stream/{channelId}` | Closest existing "TV with breaks" path. Treat Live TV as unverified on Argosy until a channel has been played on a Thor. Prefer the stock Jellyfin Android app or Jellyfin Android TV for Live TV. |
| Plugin JSON | `/RightBack/Client/Lineup`, `/Filler/Break`, `/RightBack/LiveTv/*` | Usable if Argosy or a thin helper calls them. Argosy does not call them today. |

### Handheld stream profile

Start with **default HLS**:

```
http://jellyfin:8096/RightBack/LiveTv/hls/{channelId}/live.m3u8?ApiKey=YOUR_KEY
```

If a Thor Max or similar handheld struggles with the default stream, add `?profile=low-power`:

```
http://jellyfin:8096/RightBack/LiveTv/hls/{channelId}/live.m3u8?profile=low-power&ApiKey=YOUR_KEY
```

`low-power` is the existing small-client ladder: 720x480 4:3, Constrained Baseline, about 1.5 Mbps, never upscales. Details: [Live TV and channels](LIVE-TV-AND-CHANNELS.md).

Jellyfin 12 uses `?ApiKey=`. Emby uses `?api_key=`.

### Safe Argosy paths with skip remaining None

1. Library play of a marked episode with Commercial skip = **None**. Confirm playback continues through the 1 ms Commercial marker. Confirm chapters appear as bookmarks.
2. Live TV on the handheld through Jellyfin Android TV or the stock Jellyfin app, using the plugin M3U / HLS URLs. Breaks and filler appear because `LiveTvMpegTsStream` inserts them. Seeking follows Live TV rules.
3. After the on-demand broadcast route exists, that session URL is the later "watch this movie like TV" path. It is not shipped yet.

## Nostalgex: API-based integration

**Nostalgex** ([chadMueller/Nostalgex](https://github.com/chadMueller/Nostalgex), MIT) is an HDTV client. Issue [#364](https://github.com/chadMueller/Nostalgex/issues/364) asked for FieldStation42-folder commercials, in-episode breaks, and ZIP lineups. The owner put those on an ideas list and has not scheduled them. Nostalgex `main` still plays library items on a daily seeded shuffle and does not call this plugin.

Until Nostalgex calls the plugin, the supported path is: Nostalgex plays the library; We'll Be Right Back Live TV plays the same library with breaks.

### HTTP contract

Auth: Emby `api_key` or user token; Jellyfin `ApiKey`. Nostalgex already connects to Emby and Jellyfin libraries, so it can send those credentials.

| Call | Role |
| --- | --- |
| `GET /Filler/Clips` | `Channel`, `Type`, `Decade`, `Market`, `MaxDuration`, `Refresh` |
| `GET /Filler/Break` | `Seconds` (plugin default `DefaultBreakSeconds` = 180), `Channel`, `Decade`, `Bumps`, `Market`, `Refresh` |
| `GET /RightBack/Client/Lineup` | Channel list, now/next, logos, picture fields |
| `GET /RightBack/LiveTv/hls/{channelId}/live.m3u8` | Native HLS when the client can send a login or API key |
| `GET /RightBack/LiveTv/stream/{channelId}` | MPEG-TS |
| `GET /RightBack/Lineup?Zip=` | Local stations |
| `GET /RightBack/Capabilities` | Detect the plugin, endpoints, and stream profiles |

Example break request a client can resolve:

```
GET /Filler/Break?Seconds=90&Channel=nbc&Decade=1980
```

Stable JSON examples (PascalCase, matching plugin JSON):

- [`examples/filler-break.example.json`](examples/filler-break.example.json) — `/Filler/Break` response with item ids, durations, and clip metadata Nostalgex can resolve as normal library items
- [`examples/filler-clips.example.json`](examples/filler-clips.example.json) — `/Filler/Clips` listing
- [`examples/capabilities-jellyfin.example.json`](examples/capabilities-jellyfin.example.json) — Jellyfin capabilities, including filler convert **off**

Each clip in those payloads is a normal Emby or Jellyfin library item. Play `ItemIds` in order. Channel alias matching and `CommercialCooldownMinutes` (default 60) apply.

### Recommended Nostalgex behavior (upstream, optional)

If Nostalgex later inserts breaks itself, keep the work on HTTP:

1. Read `WBRB Break` chapters from the Emby / Jellyfin item.
2. At each mark, `GET /Filler/Break` with the channel and decade, then play the returned clip URLs.
3. Optionally play a We'll Be Right Back Live TV HLS URL instead of building a client-side break engine.
4. Keep Commercial skip = **None**. Play through the 1 ms Commercial marker. Insert filler from `/Filler/Break` or Live TV.

This repository documents that contract. It does not add Nostalgex playback code.

Filler aimed at Nostalgex can already be converted on **Emby** with `NostalgexHd720` and `NostalgexHd1080`. The Jellyfin host cannot convert. `GET /RightBack/Capabilities` on Jellyfin reports `Features.FillerFormatConvert` as `false`.

## Manual checks

- Jellyfin: Media Segment scan publishes Commercial spans. Client setup keeps Commercial skip at **None**.
- Argosy on a Thor-class device: library play of a marked episode with Commercial skip set to None; playback continues through the 1 ms Commercial marker; chapters appear as bookmarks.
- Jellyfin Android TV or the stock Jellyfin app: play `/RightBack/LiveTv/hls/{channelId}/live.m3u8` with `ApiKey`. Retry with `?profile=low-power` if the handheld struggles.
- `GET /Filler/Break?Seconds=90&Channel=nbc&Decade=1980` returns clips with durations and item ids a client can resolve.
- Capabilities on Jellyfin still reports filler convert off.
