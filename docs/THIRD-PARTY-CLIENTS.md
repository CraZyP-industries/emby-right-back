# Third-party clients

We'll Be Right Back can feed Emby Live TV, Jellyfin Live TV, RightBack TV, FieldStation42, Nostalgex, and several IPTV / DVR apps. This guide covers the optional tuners and APIs. HDHomeRun emulation and the Xtream Codes API are **Emby 1.13.0** features. FieldStation42 export and the Nostalgex filler contract exist on both hosts.

Keep Jellyfin **Commercial skip = None** on libraries this plugin scans. Commercial breaks are never skippable. Handheld and Nostalgex client policy: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md). Moonfin and Steam Deck notes: [Moonfin and Steam Deck](MOONFIN-AND-STEAM-DECK.md).

Related: [Live TV and channels](LIVE-TV-AND-CHANNELS.md), [Jellyfin v2.0](JELLYFIN-V2.md), [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md), [Moonfin and Steam Deck](MOONFIN-AND-STEAM-DECK.md).

## HDHomeRun tuner emulation (Emby)

Off by default (`EnableHdHomeRunEmulation = false`). Turn on **Share these channels as an HDHomeRun tuner** on the Emby settings page. Plex, Channels DVR, and Jellyfin can then add this Emby server as a network tuner.

Those clients cannot send an Emby login. While the setting is on, clients on the local network can list and watch the virtual channels with no API key. The normal Live TV addresses stay behind a login. Turning the setting off, or turning `EnableLiveTvChannels` off, makes every tuner address return 404.

### Addresses

There is no SSDP or UDP discovery. Enter the address yourself.

| Client | Address |
| --- | --- |
| Plex, Channels DVR | `host:port`, for example `192.168.1.10:8096`. If the root is already taken, use `http://host:port/RightBack/hdhr` |
| Jellyfin (as a client of this Emby server) | `http://host:port` or `http://host:port/RightBack/hdhr` |

Plex also needs a guide: XMLTV `http://host:port/RightBack/LiveTv/guide.xmltv?api_key=<your Emby API key>`. The guide address still needs the key.

The same files are served at the server root, under `/RightBack/hdhr/`, and under `/emby`. Emby removes a `.json` or `.xml` ending before it matches a route, so the plugin registers the names without that ending. `/discover.json` still works.

| Request | Role |
| --- | --- |
| `GET /discover.json` | Device discovery document |
| `GET /lineup_status.json` | Scan status (lineup already complete) |
| `GET /lineup.json` | Channel list |
| `GET /device.xml` | Device description |
| `POST /lineup.post` | Scan request, answered immediately |
| `GET /auto/v{channel}` | Live MPEG-TS, for example `/auto/v101` |

`lineup.json` stream addresses are `{base}/auto/v{channel}` and never include an API key. `{base}` is the folder the client asked for and follows `X-Forwarded-Proto` and `X-Forwarded-Host`.

Only virtual channels are listed, including TV Guide and Local Weather when those are on. FAST / IPTV proxy channels are left out. `TunerCount` is `LiveTvMaxConcurrentStreams`. The model string is `HDHR5-4US`. A channel is marked HD when most of its next programs with a known picture size are at least 1280 wide or 720 high.

When every stream slot is busy, the channel request returns 503 and `X-HDHomeRun-Error: 805 All Tuners In Use`. An unknown channel returns 404 and `801 Unknown Channel`.

### Local network only

A request is refused with 403 when the connection, or any address in `X-Forwarded-For` or `X-Real-IP`, is outside Emby's local networks. Emby trusts the first `X-Forwarded-For` address, so the plugin also checks the real connection. Add another network, such as a Docker bridge or Tailscale `100.64.0.0/10`, under **Dashboard → Network → LAN Networks**.

A reverse proxy **must forward the client address** in `X-Forwarded-For` or `X-Real-IP`. A proxy that connects from the local network and sends neither header hides the original client, and the tuner then treats that request as local. Do not publish the tuner through a proxy that does not forward the client address.

## Xtream Codes API (Emby)

Off by default (`EnableXtreamApi = false`). IPTV apps such as TiviMate, UHF, and Televizo connect with a server URL, a dedicated username, and a password. The login is not an Emby user, password, or API key. Settings store only a salted PBKDF2-SHA256 hash (`XtreamPasswordHash`). The settings page never shows the password again. Leave the password box blank to keep the current one.

Username: 3–64 characters. Password: 8–64 characters. Both may use letters, digits, and `. _ ~ -` only, and must start with a letter or digit, because those values sit in stream URLs.

The API also needs `EnableLiveTvChannels` and a saved username plus hash. `GET /RightBack/Capabilities` reports `Features.XtreamApi` when it is ready. The username and password are never reported.

### Status codes

While the API is off, or no username and password are saved, every Xtream call returns **HTTP 403**. A wrong username or password returns **HTTP 401**. `player_api.php` also sends `user_info.auth = 0`.

### Addresses

Use the plain server address (`http://host:8096`) in the app. If a reverse proxy only forwards Emby's usual paths, use `http://host:8096/RightBack/xtream` or `http://host:8096/emby`. The same routes work at the server root and under `/RightBack/xtream`, and both also work under `/emby`. There is no `/{user}/{pass}/{id}` catch-all.

| Route | Role |
| --- | --- |
| `player_api.php` | Login and catalog. `username` and `password` as query, form, or path values |
| `get.php` | M3U playlist. `type=m3u_plus` (default) adds guide and logo attributes. `output=ts` or `output=m3u8` |
| `xmltv.php` | Same cached XMLTV guide as `/RightBack/LiveTv/guide.xmltv` |
| `/live/{username}/{password}/{stream_id}.ts` | MPEG-TS |
| `/live/{username}/{password}/{stream_id}.m3u8` | HLS playlist |
| `/live/{username}/{password}/{stream_id}/seg_NNNNN.ts` | HLS segment; login is checked again |

`player_api.php` with no `action` returns `user_info` and `server_info`. `get_live_categories` returns Local, Cable, and We'll Be Right Back groups that have channels. `get_live_streams` returns `stream_id`, `num`, `name`, `stream_icon`, `epg_channel_id`, and `category_id`. `get_short_epg` (default 4 programs) and `get_simple_data_table` read the cached schedules. Titles and descriptions are Base64. Movie, series, and unknown actions return `[]`. `HEAD` checks the login and does not start ffmpeg.

Enabled virtual channels are listed, including TV Guide and Local Weather. FAST / IPTV proxy channels are not. `stream_id` stays the same when a channel is renamed or renumbered. Xtream `num` stays a whole number: `9.1`, or a second channel with the same number, gets the next free number after the highest one in use. The Xtream M3U playlist writes the decimal in `tvg-chno`.

Emby's request log records the full URL, including the password in query strings and stream paths. Use a password that is only for these apps.

M3U `group-title` and XMLTV `<category>` values are described in [Live TV and channels](LIVE-TV-AND-CHANNELS.md).

## FieldStation42

FieldStation42 turns a Linux PC or Raspberry Pi into a channel-flipping TV simulator, often with CRT composite playback.

### Break-mark export

`GET /RightBack/Export/FieldStation42` (admin) exports saved break marks as JSON. Optional `PathFrom` / `PathTo` remap library paths to FieldStation42 paths. `WriteFile=true` also writes `<plugin data>/exports/fs42-breaks.json`.

`tools/fs42-sync.py` (Python 3, standard library only) writes those breaks into FieldStation42's `runtime/fs42_fluid.db`. It is a dry run by default. `--apply` makes a timestamped `.bak` copy first. Rebuild the FieldStation42 schedule after a sync.

### Station configs

`GET /RightBack/LiveTv/FieldStation42/Export` previews `station_conf` JSON for each enabled channel. Query: `ChannelId`, `File`, `Mode` (`streaming` for HLS station configs), `Profile` (for example `crt` or, on Emby, `low-power`), `BaseUrl`. Nothing is written.

`POST /RightBack/LiveTv/FieldStation42/Sync` (admin) is a dry run unless `DryRun=false`. It writes only safe `name.json` files inside `Fs42ConfDirectory`, never creates that folder, and skips files it did not write unless `Overwrite=true` (a `.bak` copy is kept). Related settings: `Fs42ContentRoot` default `content`, `Fs42CommercialDir` default `commercials`, `Fs42BumpDir` default `bumps`, `Fs42ScheduleIncrement` `30` or `60`.

`POST /RightBack/FieldStation42/Push` (admin) talks to FieldStation42's Station Configuration API. Set `Fs42ApiBaseUrl` (for example `http://localhost:4242`) and optional `Fs42ApiKey` (sent as `X-API-Key`, never logged or exported). Dry run is the default.

Streaming export writes HLS URLs with the requested profile and **no** API key. Add a key on the FieldStation42 side if that player cannot send login headers.

CRT wiring: [SD CRT setup](SD-CRT-SETUP.md), [HD CRT setup](HD-CRT-SETUP.md).

## Nostalgex

Nostalgex is an HDTV client. Integration with this plugin stays **API-based**. This repository documents the HTTP contract. It does not ship Nostalgex code.

Nostalgex can read the filler contract:

- `GET /Filler/Clips` — `Channel`, `Type`, `Decade`, `Market`, `MaxDuration`, `Refresh`
- `GET /Filler/Break` — `Seconds` (plugin default `DefaultBreakSeconds` = 180), `Channel`, `Decade`, `Bumps` (default true), `Market`, `Refresh`

Both need a logged-in user or API key. Channel alias matching and the commercial cooldown (`CommercialCooldownMinutes`, default 60) apply. Example: `GET /Filler/Break?Seconds=90&Channel=nbc&Decade=1980`. JSON examples live in [`examples/filler-break.example.json`](examples/filler-break.example.json) and [`examples/filler-clips.example.json`](examples/filler-clips.example.json).

Filler clips aimed at Nostalgex can be audited and converted on Emby with profiles `NostalgexHd720` (max 1280x720) and `NostalgexHd1080` (max 1920x1080). Output is never upscaled. `DirectEmby` never re-encodes. See [Getting started](GETTING-STARTED.md). The Jellyfin host cannot convert; Capabilities reports filler convert off.

Nostalgex can also play the native HLS playlists at `/RightBack/LiveTv/hls/{channelId}/live.m3u8` when it can send a login or API key. Keep Commercial skip = **None**. Play through the 1 ms Commercial marker. Full client policy: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).

## Argosy and AYN Thor Max

Argosy on AYN Thor Max is a **best-effort** handheld path behind Jellyfin Android TV and the stock Jellyfin app. Argosy plays Jellyfin library items in its own player. `WBRB Break` chapters appear as bookmarks. Keep Commercial skip = **None**. Start Live TV with default HLS. If the handheld struggles, add `?profile=low-power`. Details: [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md).

## Moonfin and Steam Deck

Moonfin 3.2.0 plays Emby and Jellyfin, including Live TV. Closing the app frees the channel. `moonfin://` links can open the Live TV guide. Game controllers can move around the menus on Android TV. Moonfin is a good immediate stopgap on Fire OS Fire Sticks alongside stock Emby. Playback follows RightBack's channel pacing. Commercial skip remains **None**.

On a Steam Deck, install the Jellyfin desktop Flatpak from Flathub (Jellyfin Media Player / Jellyfin Desktop), add the Jellyfin server, and launch it from Game Mode with a controller layout. Details: [Moonfin and Steam Deck](MOONFIN-AND-STEAM-DECK.md).

## On-demand live-style broadcast

Off until `EnableOnDemandBroadcast` is true. After `POST /RightBack/OnDemand/Sessions`, clients can play `/RightBack/OnDemand/{SessionId}/stream`, `/RightBack/OnDemand/{SessionId}/live.m3u8`, or the one-item tuner playlist `/RightBack/OnDemand/{SessionId}/channels.m3u`. Keep Commercial skip set to **None**. Pause is allowed. Fast-forward and rewind are not part of this route. Details: [Live TV and channels](LIVE-TV-AND-CHANNELS.md).

## RightBack TV

RightBack TV for Apple TV uses `GET /RightBack/Client/Lineup` and `GET /RightBack/Client/TopShelf` with `X-Emby-Token` (Emby) or the Jellyfin token. Logo URLs stay token-free; `GET /RightBack/Logos/{key}.png` does not need a token. Standby HLS players should send `rbviewer` and `rbrole`.

When a player that sends `rbviewer` starts a new foreground stream, the plugin releases that same viewer's previous active stream. A stream another viewer is still watching stays up, including when two viewers share a channel. A standby stream can be closed before an active stream is refused.

To free the slot as soon as playback stops, send the same login or API key used by the other Live TV endpoints:

- `POST /RightBack/LiveTv/hls/{channelId}/release?RbViewer=<id>` stops that viewer's hold on one channel. Add `Profile` when the playlist used `?profile=`.
- `POST /RightBack/LiveTv/hls/release?RbViewer=<id>` releases every channel that viewer holds.

The call only drops the named viewer. If another viewer is still attached, the session keeps running. `rbviewer` is required. Clients that never send a viewer id keep the previous idle timeout and do not call release. Stop the player before or with the release call, otherwise the next playlist poll starts the channel again.
