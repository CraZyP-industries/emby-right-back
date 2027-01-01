# Live TV and channels

Virtual channels play library episodes and movies. Saved `WBRB Break` marks become commercial breaks filled from the Filler library. A file tagged `wbrb-original-filler` already has its original commercials, so the channel plays that file as one piece. See [Getting started](GETTING-STARTED.md). Default channels are `101 WBRB Classic TV` (episodes) and `102 WBRB Movie Night` (movies) when `LiveTvChannelsJson` is blank. Library play of the original file stays seekable. On Jellyfin, keep **Commercial skip = None**. Commercial Media Segments are 1 ms markers, and commercial breaks are never skippable. Handheld notes: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).

The schedule is deterministic: each UTC day has its own program order, seeded by channel and date, so the M3U, guide, and stream agree. A program that starts before `00:00 UTC` finishes naturally, then the next day's order begins with no gap or overlap.

Branded local, PBS, and cable channels only schedule shows that fit that channel. Primetime stays on its original network, first-run syndication may air on commercial channels, cable and premium originals stay off local broadcast channels, PBS stays public-television only, and streaming originals stay on the owning brand. In New York, UPN originals air on 9.2 UPN 9 and WB originals air on 11.1 WB11. Old-branding and streaming sub-channels are offered without rewriting a number the owner typed. See [Old-branding and streaming channels](OLD-BRANDING-CHANNELS.md). A PBS channel with no fitting titles stays in the lineup and plays a stand-by screen until a fitting title is added. PBS breaks use station IDs, promos, or underwriting instead of regular commercials. See [Channel programming fit](CHANNEL-PROGRAMMING-FIT.md).

Related: [Getting started](GETTING-STARTED.md), [Third-party clients](THIRD-PARTY-CLIENTS.md), [CRT hardware guides](CRT-HARDWARE-GUIDES.md), [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).

## Turn channels on

| Setting | Default | Notes |
| --- | --- | --- |
| `EnableLiveTvChannels` | `true` | Master switch for virtual Live TV |
| `LiveTvChannelsJson` | blank | JSON array of channels; blank uses 101 / 102 |
| `LiveTvMaxConcurrentStreams` | `2` | Clamped 1–16. `LiveTvMaxConcurrentStreams` (1-16) |
| `LiveTvDefaultBreakSeconds` | `90` | Clamped 15–300 |
| `LiveTvContentCacheSeconds` | `60` | Clamped 0–600; `0` turns the cache off |
| `LiveTvGuideAutoRefresh` | `true` | Keep the host guide in step with the live schedule |
| `LiveTvTimeZoneId` | blank | Dayparts and sign-off windows; blank = server zone |
| `LiveTvHardwareAccelMode` | `Auto` | `Auto`, `Software`, `Vaapi`, `Nvenc`, `Qsv` |
| `LiveTvVaapiDevicePath` | `/dev/dri/renderD128` | VAAPI / QSV render node |
| `LiveTvEnableHardwareDecode` | `true` | GPU decode when the encoder is NVENC, QSV, or VAAPI |
| `LiveTvM3uStreamFormat` | `ts` | Emby default for M3U stream URLs: `ts` or `hls` |
| `EnableOnDemandBroadcast` | `false` | Opt-in finite live-style playback of one movie or episode |
| `EnableOnDemandClosingBumper` | `false` | Optional station ident after an on-demand broadcast |

Emby Live TV setup:

1. **Dashboard → Live TV → Tuner → M3U:** `http://<emby-host>:8096/RightBack/LiveTv/channels.m3u?api_key=<key>`
2. **TV Guide → XMLTV:** `http://<emby-host>:8096/RightBack/LiveTv/guide.xmltv?api_key=<key>`
3. Refresh the guide, then open Live TV.

Jellyfin 12: same paths at the server root, with `?ApiKey=` when the tuner cannot send a header. See [JELLYFIN-V2.md](JELLYFIN-V2.md).

## Endpoints

Any logged-in user, or the host API key, unless noted.

| Method | Path | Query |
| --- | --- | --- |
| GET | `/RightBack/LiveTv/Channels` | — |
| GET | `/RightBack/LiveTv/channels.m3u` | Emby: `IncludeToken`, `Format` (`hls`, `ts`, `mpegts`), `Profile`. Jellyfin: `IncludeToken` |
| GET | `/RightBack/LiveTv/guide.xmltv` or `/RightBack/LiveTv/guide` | — |
| GET | `/RightBack/LiveTv/stream/{channelId}` | `Profile` |
| GET | `/RightBack/LiveTv/hls/{channelId}/live.m3u8` | `Profile`, `RbViewer`, `RbRole`. `{channelId}` may be the channel slug or its number, including a decimal such as `9.1`. |
| GET | `/RightBack/LiveTv/hls/{channelId}/seg_NNNNN.ts` | same as the playlist |
| POST | `/RightBack/LiveTv/hls/{channelId}/role` | `RbViewer`, `RbRole`, `Profile` |
| GET | `/RightBack/LiveTv/HardwareAccel` | `Refresh` |
| GET | `/RightBack/LiveTv/Combined/channels.m3u` | `Sources`, `Dedupe`, `HideOffline`, `MaxChannels`; Emby also `IncludeToken`, `Format`, `Profile` |
| GET | `/RightBack/LiveTv/Combined/guide.xmltv` | `Sources`, `Hours` (1–72, default 48) |
| GET | `/RightBack/LiveTv/Combined/Preview` | Admin. `Sources`, `Dedupe`. Dry-run of combined-source merge. |
| GET | `/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/live.m3u8` | Opt-in MPEG-TS remux playlist. 404 while `EnableMpegTsHlsRemux` is off. |
| GET | `/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/seg_NNNNN.ts` | Remux segment |
| GET | `/RightBack/Client/Lineup` | `Sources`, `Dedupe`, `HideOffline`, `MaxChannels` |
| GET | `/RightBack/Client/TopShelf` | `Limit` |
| GET | `/RightBack/Client/Health` | `Source`, `OnlyOffline` |
| GET | `/RightBack/Capabilities` | — |
| GET | `/RightBack/Logos/{key}` | unauthenticated |

Emby strips a `.xml` ending before matching routes. Use `/RightBack/LiveTv/guide.xmltv` or `/RightBack/LiveTv/guide`.

`GET /RightBack/LiveTv/Channels` includes `CrtStreamPath` / `CrtStreamUrl`, `HdCrtStreamPath` / `HdCrtStreamUrl`, and on Emby `LowPowerStreamPath` / `LowPowerStreamUrl` / `LowPowerHlsPath` / `HlsPath`. Stream URLs in that JSON do not include an API key.

`GET /RightBack/Capabilities` lists `StreamProfiles`: `default`, `crt`, `hd-crt`, `low-power`. It also lists `OffAirLookQuery` (`offAirLook`) and `OffAirLookKeys`. `/RightBack/Client/Lineup` repeats those two fields. Emby and Jellyfin both report `Features.LiveTvTimeshift` and `Features.LiveTvTimeshiftWindowMinutes` (0 when timeshift is off). `Features.OnDemandBroadcast` is true only when that setting is on. Endpoint paths for the on-demand routes are always listed. It is available to any logged-in user and contains no server paths or secrets.

## Stand-by screen looks

An empty channel, or one still below its minimum, plays a cached stand-by screen. The screen is rendered once per channel, look, and stream profile, then reused. It does not take a normal live-stream slot. Audio is silent. The channel returns to real programming when enough fitting content arrives.

Every look shows the channel number, including decimal numbers such as `9.3`, and the channel name. The looks are:

| Key | Look |
| --- | --- |
| `test-card` | Monochrome test card with a center circle, corner circles, wedges, and gray-scale steps |
| `stand-by-slide` | Warm slide with concentric curves and chunky lettering |
| `color-bars` | Color bars with OFF AIR |
| `character-generator` | Bulletin rows of blocky lettering on solid blue |
| `digital-cable` | Gradient field with a light sweep and a lower-third channel bar |
| `present-day` | Navy technical-difficulties card |
| `listings-blue` | Listings grid with a header row and the channel in its own cell |
| `cable-navy` | Beveled banner with a gold bar and a channel-number box |
| `satellite-slate` | Yellow channel-number tile beside an information panel |
| `recorder-indigo` | Stacked rounded cards, with the channel card outlined in gold |

Which look is used, highest priority first:

1. A known `offAirLook` query value on `/RightBack/LiveTv/stream/{channelId}` or `/RightBack/LiveTv/hls/{channelId}/live.m3u8`. An unknown or missing value is ignored. The playlist copies the resolved look onto each segment URL.
2. The owner setting **Off-air screen style**. The default is Automatic. Any one look can be chosen for every channel.
3. Automatic. An old-branding channel uses the start year of its branding range. A regular channel uses the station year stored when a year is applied. Every other channel uses `present-day`.

Automatic year ranges: through 1969 `test-card` (including a branding start before 1950), 1970–1979 `stand-by-slide`, 1980–1989 `color-bars`, 1990–1999 `character-generator`, 2000–2009 `digital-cable`, 2010 and later `present-day`. If a branding range spans more than one of those periods, the start year decides the look for the whole range.

Host apps and plain M3U clients cannot send a look, so they use the owner setting or Automatic. Two viewers who request different looks on the same channel get separate cache entries.

## Opt-in on-demand live-style broadcast

Off by default (`EnableOnDemandBroadcast = false`). When off, `/RightBack/OnDemand/*` returns HTTP 404 and library play is unchanged. When on, any logged-in user or API key can start a finite live-style session for one movie or episode. Creating a session takes one `LiveTvMaxConcurrentStreams` slot. HTTP 503 means the cap is full.

The queue starts at the beginning, inserts era-matched filler at saved `WBRB Break` marks, and stops after the last content slice. It does not wrap to another title. Movies with no marks use the 900-second movie grid. Unscanned episodes use mid-roll fallback (`UnscannedFallbackBreakIntervalMinutes`, or 10 minutes when that Live TV setting is 0). Uniform 5-minute auto-chapters are ignored. `EnableOnDemandClosingBumper` is off by default.

Fast-forward and rewind stay unavailable on this route. Pause is allowed. Timeshift requests are ignored, including when `EnableLiveTvTimeshift` is on. Keep Commercial skip set to **None**. Library play of the original file stays seekable.

| Method | Path | Purpose |
| --- | --- | --- |
| POST | `/RightBack/OnDemand/Sessions` | `ItemId` required. Optional `Channel`, `Decade`, `Market`, `Profile`, `BreakSeconds`. |
| GET | `/RightBack/OnDemand/{SessionId}` | Status: item, position, current slice (`Content` / `Filler`), remaining seconds. |
| GET | `/RightBack/OnDemand/{SessionId}/stream` | Finite MPEG-TS of the queue. |
| GET | `/RightBack/OnDemand/{SessionId}/live.m3u8` | Native HLS playlist. Same 6-segment cold start as channel HLS. |
| GET | `/RightBack/OnDemand/{SessionId}/seg_NNNNN.ts` | HLS segment. |
| GET | `/RightBack/OnDemand/{SessionId}/channels.m3u` | One-item tuner playlist. Host Live TV treats it as an infinite stream (`IsInfiniteStream`). |
| POST | `/RightBack/OnDemand/{SessionId}/Stop` | Tear down ffmpeg and delete the work folder. |

While the queue is running, the HLS playlist stays live: no `#EXT-X-PLAYLIST-TYPE:EVENT`, and no `#EXT-X-ENDLIST`. When the finite queue ends, the playlist writes `#EXT-X-ENDLIST` so the client returns to the library page. Idle timeout is 30 seconds. On-demand sessions do not use the 90-second timeshift idle timeout.

The one-item M3U is a separate URL. It is not added to the 24-hour `channels.m3u` lineup. Android TV “force conversion of mpegts” can remux a live MPEG-TS into seekable HLS and is unsupported for this route.

### Channel logos

Leave `logoUrl` empty to use the built-in 320x180 PNG from `GET /RightBack/Logos/{key}`. A custom `logoUrl` always wins. Optional `CustomLogoDirectory` (blank by default) serves your own `.png` / `.webp` / `.jpg` files named by slug, lowercase callsign, or channel number before the generated badge. Path traversal, null bytes, and symlink escapes are rejected. The repository ships no copyrighted network logos. Logo GET is unauthenticated. Behind a reverse proxy, logo links honor `X-Forwarded-Proto` and `X-Forwarded-Host`. Holiday `holiday-*` keys drop the `holiday-` prefix on the badge (`CHRISTMAS`, `HALLOWEEN`, …) and shrink or wrap the title so it stays inside the pill. After upgrading from 1.13.2 / 2.0.2, clear the plugin `logos` disk cache so holiday badges redraw.

### Client lineup picture fields

`GET /RightBack/Client/Lineup` can include `AspectRatio`, `AspectRatioValue`, `IsInterlaced`, and `Decade`. `null` means unknown. Proxy channels leave the picture fields `null`.

## ZIP / market local TV lineups

`GET /RightBack/Lineup?Zip=...` returns local stations for a US ZIP. Optional `Dma` overrides a border ZIP. `Channels` is a comma-separated list of reserved numbers to avoid; collisions move to open channels. Optional `Year` returns historical call signs and affiliations for that calendar year. Omitting `Year` keeps the present-day lineup.

The plugin bundles a public-domain ZIP-to-market map for the 12 built-in markets, generated from US Census ZCTA-to-county data and a project-authored county map. `ZipDmaTablePath` remains an admin override in the same `zip_code`, `dma_code`, `dma_description` TSV/CSV format. `DefaultZipCode` is used when `Zip` is omitted. Decade channels keep their saved names until an admin calls `POST /RightBack/Lineup/ApplyYear` (`DryRun` defaults to true). See [Station history](STATION-HISTORY.md) and [data license](DATA-LICENSE.md).

Classic cable presets: `GET /RightBack/LiveTv/CablePresets?Zip=&Dma=&Mode=digital|classic-cable|crt-uhf&Provider=` (admin) and `POST /RightBack/LiveTv/CablePresets/Apply`. Numbering avoids home-market locals.

## Decade and holiday channels

A channel can set `decade` (for example `1980s`) and `minYear` / `maxYear` (for example 1985–1999). Decade also steers filler: clips from the break's decade are weighted by `FillerEraWeight` (1–10, default 2).

Old-branding and streaming channels: `GET /RightBack/LiveTv/EraChannels` and `POST /RightBack/LiveTv/EraChannels/Apply` (admin, dry run by default). See [Old-branding and streaming channels](OLD-BRANDING-CHANNELS.md).

Automatic channel matching: `GET /RightBack/LiveTv/ChannelMatches`, `POST /RightBack/LiveTv/ChannelMatches/Override`, and `POST /RightBack/LiveTv/ChannelMatches/Automatic`. See [Automatic channel matching](CHANNEL-MATCHING.md).

Holiday rules live in `HolidayOverridesJson` or per channel (`holidayOverrides`, `useHolidayOverrides`). `EnableHolidayOverrides` defaults to true; nothing changes until rules exist. `GET /RightBack/LiveTv/Holidays` lists rules, presets, and the active holiday. `POST /RightBack/LiveTv/Holidays/ApplyDefaults` (admin, optional `Overwrite`) adds Halloween, Thanksgiving, Christmas, New Year's, and Fourth of July. Year-wrapping ranges such as Dec 24 to Jan 2 work. If nothing matches, the normal library plays.

The setup wizard can also add dedicated holiday channels (`christmas`, `halloween`, `thanksgiving`, `valentines-day`, `new-years`, `easter`, and optional cultural entries). `defaultSelected` is the wizard checkbox default only. Wizard-created holiday channels set `includeKeywords`, `minimumItemCount` `8`, and `minimumRuntimeMinutes` `240`.

Optional themed holiday sub-channel presets (`xmas-movies`, `xmas-alt`, `xmas-sitcoms`, `creepmas`, `henson-xmas`, `rankin-bass`, `xmas-tv`) stay off by default. The wizard shows matched item count and runtime, leaves a thin preset unchecked, and can dry-run numbering, duplicate-cut selection, and optional seasonal ad-pool pairing. The global recommended minimum stays `8` items and `240` minutes; `xmas-alt` and `henson-xmas` use `minimumItemCount` `4` with the same runtime floor. `xmas-movies` stays movie-only. `henson-xmas` title keywords include `the christmas toy` and match that special whether the library stores it as a movie or an episode. `xmas-tv` is mixed so it can include broadcast-era holiday TV episodes and specials with seasonal ad-pool pairing. Halloween family / after-dark split presets stay staged and disabled. Preview: `GET /RightBack/HolidayPresets/Preview`. Apply: `POST /RightBack/HolidayPresets/Apply` (`DryRun` defaults to true).

Optional channel fields `minimumItemCount` and `minimumRuntimeMinutes` default to null. When either is greater than 0, a library/guide rebuild counts unique matching items and runtime. Below either set threshold, the channel stays in `channels.m3u`, `guide.xmltv`, `/RightBack/Client/Lineup`, and stream lookups, and it plays a stand-by screen with continuous `Off Air` guide entries. When enough media arrives, the channel returns to real programming. `Hide empty channels` hides those channels instead, and it is off by default. Manual `enabled: false` still wins. `GET /RightBack/LiveTv/Channels` reports `EffectivelyEnabled`, `AvailabilityReason` (`needs more media`, `no fitting programming`, or `manually disabled`), and the observed counts.

Dayparts use `LiveTvTimeZoneId`. `POST /RightBack/LiveTv/Dayparts/ApplyDefaults` (admin, optional `Overwrite`) adds classic blocks.

## Local Weather Channel and weather bumpers

Weather uses NOAA/NWS (`api.weather.gov`), no API key, US ZIP codes only.

| Setting | Default |
| --- | --- |
| `EnableLocalWeather` | `false` |
| `WeatherRefreshMinutes` | `30` (clamped 5–240) |
| `EnableWeatherChannel` | `false` |
| `WeatherChannelNumber` | `36` (shifted if taken) |
| `EnableWeatherBumpers` | `false` |
| `OsdTheme` | `90s-cable` (`80s-crt`, `90s-cable`, `2000s-digital`, `modern-hd`, `monochrome`) |
| `WeatherThemeMode` | `auto` (follows `OsdTheme`, or `weatherstar-3000`, `weatherstar-4000`, `intellistar`, `modern-hd`) |

`GET /RightBack/Weather/Current` accepts `Zip`, `Refresh`, `OsdTheme`, and `Theme`. The synthetic channel id is `weather-local`, display name `Local Weather`. Bumpers play only when both `EnableLocalWeather` and `EnableWeatherBumpers` are on.

## TV Guide channel

| Setting | Default |
| --- | --- |
| `EnableTvGuideChannel` | `false` |
| `TvGuideChannelNumber` | `99` (shifted if taken) |
| `TvGuideChannelName` | `TV Guide` |

Channel id `tv-guide`. It renders live Now & Next listings across enabled WBRB channels as MPEG-TS and HLS, including `?profile=crt`, `?profile=hd-crt`, and on Emby `?profile=low-power`.

## M3U channel groups and XMLTV genres

Both M3U playlists write a `group-title` for each virtual channel. `GET /RightBack/Client/Lineup` repeats the same value in `Group`. First match wins:

1. Channel `groupTitle` (settings page: **M3U group for IPTV apps**)
2. `tier` `local` → `Locals`
3. Built-in ids: TV Guide → `Guide`, Local Weather → `Weather`, 101 / TV Land → `Classic TV`, 102 / Classic Movies → `Movies`, MTV / VH1 → `Music`, Nickelodeon / Cartoon Network / Disney Channel → `Kids`, Comedy Central / TBS → `Comedy`, USA / TNT → `Drama`, Syfy → `Sci-Fi`, Discovery → `Documentary`, Classic Sports → `Sports`
4. `contentType` movies only → `Movies`
5. First known `includeGenres` value (for example `Animation` → `Kids`, `Sitcom` → `Comedy`)
6. No tier and number below 100 → `Locals`
7. `decade` or `maxYear` before 2000 → `Classic TV`
8. Otherwise `We'll Be Right Back`

Override with `"groupTitle": "Favorites"` in `LiveTvChannelsJson`. Proxy channels keep the group from their source playlist unless combined-source merge is on.

## Opt-in combined-source merge

Off by default (`EnableCombinedSourceMerge = false`). Blank `CombinedSourcePreferenceOrder` keeps the configured source list order. When merge is off, combined M3U, XMLTV, and `/RightBack/Client/Lineup` stay as they are today, including the existing `EnableCombinedChannelDeduplication` name match.

When merge is on:

- Several enabled M3U proxy sources and their XMLTV guides still combine into one lineup and one guide.
- Proxy `group-title` values map to a canonical set: News, Sports, Movies, Kids, Music, Entertainment, Local, Spanish, Documentary, Comedy, Drama, Weather, Guide, Classic TV, Public, Shopping, Religious, Other. WBRB virtual channel groups stay as they are.
- Sports channels are detected from group, name, and XMLTV categories. The combined M3U writes `tvg-type="sports"`. Matching XMLTV programmes get a `Sports` category. `/RightBack/Client/Lineup` adds `IsSports`.
- Per-source number ranges from the M3U proxy stay intact.
- If two kept channels share a tvg-id, the later source's id is rewritten to `{sourceId}.{tvgId}` on both the M3U and that source's XMLTV, so the guide channel id still matches.
- De-duplication stays opt-in (`EnableCombinedChannelDeduplication` or `?Dedupe=`). Merge uses a safer match: same normalized name, and the same tvg-id when both channels have one. Health, then guide data, then `CombinedSourcePreferenceOrder` decide the winner. WBRB virtual channels are never dropped.

`GET /RightBack/LiveTv/Combined/Preview` (admin) reports what would be merged, normalized, tagged, de-duplicated, and rewritten, even while the setting is still off.

XMLTV writes each program's library genres as `<category>` tags, after daypart, holiday, and marathon categories, with no duplicates. Episodes also get series genres.

## HLS vs MPEG-TS toggle

On Emby, `LiveTvM3uStreamFormat` defaults to `ts` so existing tuners keep MPEG-TS URLs (`/RightBack/LiveTv/stream/{channelId}`). Set it to `hls`, or pass `?format=hls` on `/RightBack/LiveTv/channels.m3u` or `/RightBack/LiveTv/Combined/channels.m3u`, to point WBRB channels at `/RightBack/LiveTv/hls/{channelId}/live.m3u8`. `?format=ts` or `?format=mpegts` forces MPEG-TS. Combined playlists leave upstream FAST / IPTV URLs unchanged. `profile` and, when `IncludeToken=true`, the API key are copied onto those URLs.

The Jellyfin 2.0 M3U endpoints currently take `IncludeToken` only. Native HLS playlists are still at `/RightBack/LiveTv/hls/{channelId}/live.m3u8`.

## Opt-in MPEG-TS to HLS remux

Off by default (`EnableMpegTsHlsRemux = false`). When the setting is off, proxy and combined playlists keep the upstream stream URLs.

When it is on:

- MPEG-TS proxy channels in the proxy M3U, combined M3U, and `/RightBack/Client/Lineup` point at `/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/live.m3u8`.
- On Emby, when remux is on and `AdvertiseRemuxDirectHls` is on (the default), `/RightBack/Client/Lineup` also sets `HlsPath` and `HlsUrl` to that same remux playlist so a native client can open it directly. Those cached fields stay token-free. Turn `AdvertiseRemuxDirectHls` off to keep remux without advertising the channels for client standby prewarming. The Jellyfin client lineup still leaves `HlsPath` and `HlsUrl` unset for proxy channels.
- Proxy and combined M3U remux URLs use the request's public base URL, including Emby's `/emby` prefix. When that playlist was fetched with `api_key`, the same caller key is copied onto each remux playlist URL so Emby, Jellyfin, and other M3U tuners can open the stream. The remux playlist then copies the key onto every segment URL, matching native HLS. `/RightBack/Client/Lineup` stays token-free because that JSON is cached; clients that read it send their own login or API key. A remux request without auth is still rejected. The remux routes use the same `[Authenticated]` check as native HLS, including `api_key` and `X-Emby-Token`.
- The remux looks up the upstream URL from that configured source only. A caller cannot pass a URL.
- ffmpeg copies the streams into 2-second HLS segments. If copy cannot start, the session encodes at the source size and does not upscale. HTTP inputs send a plugin User-Agent and a socket timeout.
- The first playlist waits for 6 segments, the same cold start as native WBRB HLS, with the same 20-second safety timeout. A slow start still answers HTTP 503 "still starting". An upstream 403, timeout, or other packager failure answers with a clear 502 or 504 instead of repeating 503.
- Each remux session takes one `LiveTvMaxConcurrentStreams` slot and stops after 30 seconds with no playlist or segment request.
- Upstream URLs that are already HLS (`.m3u8`) stay unchanged.
- WBRB virtual channels keep `/RightBack/LiveTv/stream/{channelId}` or native `/RightBack/LiveTv/hls/{channelId}/live.m3u8`.

HLS sessions use 2-second segments. A cold playlist waits until it lists at least 6 fully written segments, about 12 seconds of media, so Apple TV and other AVPlayer clients can start with the usual three-target-duration live hold-back. The safety timeout is 20 seconds; after that the host serves a shorter playlist whose listed segments are on disk, or HTTP 503 if nothing is readable yet. A second viewer joining a running session is not held for that wait. The live window stays 8 segments. Sessions count toward `LiveTvMaxConcurrentStreams`. Live playlists carry `#EXT-X-PROGRAM-DATE-TIME` in UTC. Off-air playlists keep their own media-sequence and discontinuity handling.

Standby players should send `rbviewer` (1–128 characters, no spaces) and `rbrole=standby` or `active` on `live.m3u8`. Both values are copied onto segment URLs. A stand-by playlist also copies the resolved `offAirLook` onto each segment URL. `POST /RightBack/LiveTv/hls/{channelId}/role` promotes or demotes a running player. When the stream cap is full, stalled raw MPEG-TS readers are closed first, then ended HLS sessions, then idle sessions (no request for 8 seconds), then a standby-only session. A raw reader counts as stalled only while a write or flush to that reader has been pending for 90 seconds. A response whose body never starts being written is released after the same 90 seconds. Waiting on ffmpeg or the channel source is not a reader stall, so a viewer who is ready to read stays connected while the source is silent. A session with a foreground viewer is never evicted. A request with no role is treated as foreground. A raw reader that is still taking data is never closed for being on the same channel as another viewer. An orphan connection that keeps draining looks like a viewer and is left alone. A dead HLS packager is stopped on the next sweep. If the cap is still full after stalled raw readers and idle HLS sessions, the oldest idle on-demand session with no open MPEG-TS reader is closed. An on-demand reader that is still connected, including a paused viewer, is left alone.

## Schedule cache and Emby guide refresh

`LiveTv/Channels`, `LiveTv/guide.xmltv` (also `guide.xml` and `guide`), and the combined guide reuse finished schedules for 5 minutes, then for up to 10 more minutes while one background build replaces them. Saving settings drops the cache. Library and break-mark changes replace it. Cached data holds no API key. `Channels` and the guide addresses, except the combined guide, send `X-Wbrb-Cache: HIT`, `STALE`, or `MISS`.

`LiveTvGuideAutoRefresh` (default true) compares the listings Emby imported with the live schedule and runs Emby's Refresh Guide task when they differ. Emby must use one of this plugin's XMLTV addresses as a TV guide provider, and Emby Live TV needs Premiere. Combined guide ids are `rightback.<id>`, with the older `wbrb.<id>` kept so existing mappings still work. Stream start logs channel ID, program title, item ID, and start offset. Missing files log a skip warning. `EmbyGuideSync` / `JellyfinGuideSync` log a live-schedule mismatch and still queue a single, rate-limited Refresh Guide on startup or when the imported listings drift.

## FAST / IPTV catalog and stream health

The 12 built-in FAST/IPTV catalog entries (`pluto`, `plex`, `xumo`, `tubi`, `tcl`, `localnow`, `pbs`, `lg`, `vizio`, `stirr`, `firetv`, `airy`) are optional and off by default (`EnabledCatalogSourceIds` is empty on a fresh install). They point to third-party community playlists. You can ignore them, or supply your own URLs with `M3uProxySourcesJson`. Enable catalog sources with `EnabledCatalogSourceIds`. Custom `M3uProxySourcesJson` entries win for the same id.

Each proxy source owns a channel-number range `[offset, offset + rangeSize - 1]`. `offset` defaults to 5000. `rangeSize` defaults to 10000 when the JSON omits it, which keeps older playlists that already numbered unnumbered channels past a 1000-wide block. When another enabled source has a higher offset, the range is clamped to that next offset minus 1, so catalog offsets 1000 apart (5000 and 6000) cannot share numbers. Channels the proxy assigns a number to stay inside that range:

- Unnumbered channels start at `offset + 900`. If that count reaches the range end, assignment wraps to the lowest free numbers from `offset` upward.
- Numbered channels that must move use `major + offset`. If that mapped number is past the range end, or collides, the proxy picks a free number inside the range.
- Reserved numbers, the broadcast or cable floor, and active WBRB virtual channel numbers are skipped.
- Numbered channels that already sit at or above the source minimum and do not collide keep their upstream numbers.
- If the playlist has more channels than the range can hold, the extras are left out of the rewritten playlist. The proxy preview reports `RangeDroppedCount` and a warning with that count. Raise `rangeSize`, or move the next source's offset, to keep those channels.

Example: a source at offset 15000 with 366 unnumbered channels still numbers them 15900-16265. Those numbers sit inside the default range 15000-24999, and inside 15000-16999 when the next enabled source starts at 17000.

- `GET /RightBack/LiveTv/Proxy/Catalog` — catalog with enabled / override status
- `GET /RightBack/LiveTv/Proxy/Sources` — effective proxy sources
- `GET /RightBack/LiveTv/Proxy/Channels` — proxy channels with detected language, detection source, and language-filter counts (admin)

Proxy channel language filtering is off by default (`ProxyLanguageEnglishOnly=false`, blank `ProxyLanguageAllowedLanguages`, `ProxyLanguageIncludeUnknown=true`). Language is detected in this order: user override, playlist tags (`tvg-language`, `tvg-lang`, `lang`, `language`, `group-language`), XMLTV/EPG, Unicode script plus conservative stopword scoring on channel names and recent EPG titles/descriptions, then conservative channel-name hints, otherwise Unknown. Live Roku-style playlists often omit language tags and use genre `group-title` values, so detection does not rely on `tvg-language` alone. Detected tags are stored in `ProxyChannelLanguageTagsJson` and never overwrite a user override or an upstream playlist tag. Generated proxy M3U emits `tvg-language` when the language is known. XMLTV channel entries cannot legally contain a `<language>` child, so RightBack sets `display-name lang` and inserts programme `<language>` in DTD order. Use **Detect & tag untagged channels** or the per-channel tag editor on the settings page. The setup wizard saves the same language settings and, by default, auto-tags channels missing language metadata. Unknown-language channels stay enabled unless you turn that option off. Per-channel enable/disable overrides always win. Commercial skip = None.

The stream health check (default every 6 hours) probes enabled proxy streams, tracks consecutive failures (`StreamHealthFailureThreshold`, default 2), and can hide offline streams when `AutoHideOfflineStreams` is on. Combined playlists leave upstream FAST / IPTV URLs unchanged.

## Stream profiles

Pass `?profile=` on the MPEG-TS stream, the HLS playlist, and on Emby the M3U playlists. Blank or `default` is the normal stream. Unknown values fall back to default.

| Query | Aliases | Picture | Typical use |
| --- | --- | --- | --- |
| `crt` | `crt-ntsc`, `ntsc` | 720x480, SAR 8:9, 29.97 fps, H.264 Main L3.1, AAC 48 kHz 128 kbps | SD CRT / analog RF |
| `hd-crt` | `crt-hd`, `hdcrt`, `hd_crt`, `crt_hd` | 16:9; size from `HdCrtResolutionMode` (`1080i` default, `720p`, `480p`); AAC 48 kHz 192 kbps | HD CRT component |
| `low-power` | `lowpower`, `low_power`, `lp` | 720x480 4:3, Constrained Baseline L3.1, about 1.5 Mbps, AAC 48 kHz 128 kbps; never upscales | Raspberry Pi Zero 2 W, older sticks, AYN Thor Max when default HLS is too heavy |

`HdCrtAvoidUpscalingSd` defaults to `false` (4:3 SD is scaled to full height with pillarbox bars). Each profile has its own HLS session. Hardware setup for real CRTs: [CRT hardware guides](CRT-HARDWARE-GUIDES.md).

The Jellyfin host accepts `Profile` on the MPEG-TS and HLS routes and parses it with the same Core helper. The Jellyfin M3U DTO does not currently copy `profile` onto playlist URLs.

## Opt-in Live TV HLS timeshift rewind

Emby and Jellyfin. Off by default.

| Setting | Default | Clamp |
| --- | --- | --- |
| `EnableLiveTvTimeshift` | `false` | — |
| `LiveTvTimeshiftWindowMinutes` | `30` | 5–120 |
| `LiveTvTimeshiftMaxDiskMb` | `512` | 32–4096 per HLS session |

When on, native HLS keeps older 2-second `.ts` segments so a viewer can pause and rewind. The playlist stays live: no `#EXT-X-ENDLIST`, rising `#EXT-X-MEDIA-SEQUENCE`, and `#EXT-X-START:TIME-OFFSET=-6.000` once the window is longer than the normal live list. Oldest segments drop first. Idle timeout is 90 seconds with timeshift on (otherwise 30). Session teardown deletes retained segments.

## Opt-in GPU-accelerated Live TV overlays

Emby only. Off by default. These overlays are burned into the Live TV picture. RightBack TV scanlines stay in the client.

| Setting | Default | Notes |
| --- | --- | --- |
| `EnableLiveTvBroadcastOverlays` | `false` | Master switch |
| `EnableNowNextLowerThird` | `false` | Now/Next banner at show start and when returning from a break |
| `NowNextOverlaySeconds` | `8` | Clamped 3–20 |
| `EnableWeatherTickerOverlay` | `false` | Needs `EnableLocalWeather` |
| `WeatherTickerOverlaySeconds` | `12` | Clamped 4–30 |
| `EnableGpuOverlayCompositing` | `false` | Use a GPU overlay filter when available |
| `LiveTvOverlayGpuBackend` | `Auto` | `Auto`, `Software`, `Vaapi`, `Cuda`, `Qsv`, `Vulkan` |

`Auto` matches the encoder, else Vulkan, else CPU. GPU compositing can use `overlay_vaapi`, `overlay_cuda`, `overlay_qsv`, or `overlay_vulkan`. A missing filter or device, an unread source size, or a GPU overlay that produces no output falls back to the CPU `overlay` filter. Encoder fallback to `libx264` still happens after that if needed.

Emby 4.10 ships ffmpeg 5.1. `overlay_vaapi` and `overlay_vulkan` cannot hide a timed overlay, so those backends split the segment at the banner end. A transparent channel bug stays on the CPU overlay when VAAPI is selected, because `overlay_vaapi` blends with global alpha only. CUDA and QSV hide a timed overlay with `eof_action=pass`.

The existing per-channel corner `bug` (`enabled`, `imagePath`, `corner`, `opacity`, `widthPercent`, `marginPx`, `hideAfterSeconds`, `hideDuringBreaks`) is unchanged.

## Other programming defaults

| Setting | Default |
| --- | --- |
| `KeepMultiPartEpisodesTogether` | `true` |
| `MarathonBlockSize` | `1` (1–6) |
| `ClockAlignMinutes` | `0` (off; also 15, 30, or 60) |
| `ClockAlignMaxPadMinutes` | `15` (1–60) |
| `FillerCooldownCount` | `5` (0–50) |
| `FillerCooldownMinutes` | `0` (0–720) |
| `UnscannedFallbackBreakIntervalMinutes` | `0` (off; otherwise 5–30) |
| `UnscannedFallbackMinDurationMinutes` | `12` (5–120) |
| `EnableFillerLoudnessNormalization` | `true` |
| `FillerLevelingMode` | `cap` |
| `FillerMaxJumpDb` | `6` (0–20) |
| `FillerTargetLufs` | `-16.0` (-30.0 to -10.0) |
| `FillerVolumeDb` | `-2.0` (-12.0 to +6.0) |
| `EnableClosedCaptions608` | `false` |

Channel Packs: `GET /RightBack/ChannelPack/Export`, `POST /RightBack/ChannelPack/Import` (`Mode` `merge` default or `replace`, `DryRun` default true).
