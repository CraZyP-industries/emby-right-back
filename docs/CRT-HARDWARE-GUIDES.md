# CRT hardware guides

We'll Be Right Back serves digital Live TV streams. A CRT still needs an analog picture. These guides cover the two analog paths the plugin is built for:

| Display | Analog input | Stream profile | Guide |
| --- | --- | --- | --- |
| SD CRT (NTSC 4:3) | Composite, or RF coax after a modulator | `?profile=crt` | [SD CRT setup](SD-CRT-SETUP.md) |
| HD CRT | Analog component (YPbPr) | `?profile=hd-crt` | [HD CRT setup](HD-CRT-SETUP.md) |

The plugin never outputs composite, RF, or component video itself. It encodes H.264 + AAC. A player, FieldStation42 box, or other decoder turns that stream into the analog signal the CRT expects.

## Pick the stream

Use the profile that matches the glass, not the source files.

- **SD CRT:** `GET /RightBack/LiveTv/stream/{channelId}?profile=crt` or the HLS playlist `GET /RightBack/LiveTv/hls/{channelId}/live.m3u8?profile=crt`. Aliases `crt-ntsc` and `ntsc` select the same profile.
- **HD CRT:** `GET /RightBack/LiveTv/stream/{channelId}?profile=hd-crt` or `GET /RightBack/LiveTv/hls/{channelId}/live.m3u8?profile=hd-crt`. Aliases: `crt-hd`, `hdcrt`, `hd_crt`, `crt_hd`.
- Blank or `default` is the normal Emby / RightBack TV stream. Do not send that to an analog CRT path.

`GET /RightBack/LiveTv/Channels` lists `CrtStreamPath` / `CrtStreamUrl` and `HdCrtStreamPath` / `HdCrtStreamUrl`. Those URLs do not include an API key. Add `?api_key=` (or `&api_key=` when `profile=` is already present) when the player cannot send Emby login headers.

Each profile has its own HLS session, so a CRT viewer and an Apple TV viewer never share one encode. Streams still count toward `LiveTvMaxConcurrentStreams` (default 2, range 1–16).

The Setup Wizard display profiles `sd-crt` and `hd-crt` recommend those stream names. They do not change the stream URLs by themselves. The player still has to request `?profile=crt` or `?profile=hd-crt`.

## Shared plugin settings

| Setting | Default | Why it matters on a CRT |
| --- | --- | --- |
| `EnableLiveTvChannels` | true | Virtual channels must be on. |
| `LiveTvMaxConcurrentStreams` | 2 | One watched channel uses one slot. Raise it if several CRTs or HD streams run at once. |
| `EnableClosedCaptions608` | false | Opt-in digital CEA-608/708 pass-through. Analog line-21 on composite still needs a VBI inserter. See the SD guide. |
| `HdCrtResolutionMode` | `1080i` | HD CRT only: `1080i`, `720p`, or `480p`. |
| `HdCrtAvoidUpscalingSd` | false | HD CRT only. Leave off to scale 4:3 SD to full height with pillarbox bars. Turn on to keep SD at its own size. |
| `EnableFillerLoudnessNormalization` | true | Levels commercials, bumpers, idents, and sign-offs. Show audio is unchanged. |
| `FillerVolumeDb` | `-2.0` | Extra filler trim, clamped `-12.0` to `+6.0`. |

The plugin does not apply CRT shaders, scanlines, or curvature. Leave those effects off in the player and in any client app so a real CRT is not processed twice.

## Troubleshooting checklist

Work through this list before changing hardware.

### Picture and overscan

- Confirm the player is using `?profile=crt` on an SD set, or `?profile=hd-crt` on an HD set. The default stream is not a 4:3 NTSC or HD CRT frame.
- SD CRTs hide the outer edge of the raster. Keep titles, bugs, and captions inside the visible area. FieldStation42's OSD notes the same overscan on a real CRT.
- If the picture is zoomed or cropped, turn off overscan compensation, zoom, and "fill screen" in the player. The plugin never center-crops: 16:9 is letterboxed on `?profile=crt`, and 4:3 is pillarboxed on `?profile=hd-crt`.
- Soft or smeared composite is usually the analog cable or the CRT's comb filter, not the H.264 encode. Use a short, shielded composite lead.

### Aspect ratio and bars

- On `?profile=crt` the frame is 720x480 with SAR 8:9, so the display aspect is 4:3. A 16:9 show should have bars above and below. If it looks squeezed, the player is ignoring SAR or stretching to fill.
- On `?profile=hd-crt` the frame is 16:9. A 4:3 show should have bars on the left and right. If it looks stretched, the player or the CRT is in a zoom / wide mode.
- `HdCrtAvoidUpscalingSd = true` leaves SD sources small in the middle of a 1080i or 720p frame. That is expected. Use `480p` if you want the HD CRT itself to scale.

### Audio levels

- CRT profile audio is AAC stereo 48 kHz at 128 kbps. HD CRT audio is AAC stereo 48 kHz at 192 kbps.
- If commercials jump in volume, leave `EnableFillerLoudnessNormalization` on. `FillerLevelingMode = cap` (default) only reduces jumps larger than `FillerMaxJumpDb` (default 6 dB). `FillerVolumeDb` trims filler further.
- Analog audio is a separate cable on composite and component. RF carries audio on the same coax as the picture. A silent CRT with a good picture is usually the audio lead, the DAC, or the TV input, not the stream profile.
- Raspberry Pi Zero 2 W has no analog audio jack. Composite from that board still needs a separate DAC, such as the PCM5102A named in the plugin's CRT profile notes.

### Closed captions

- Turn on `EnableClosedCaptions608` if you want digital CEA-608/708 kept in the MPEG-TS. It is off by default. The Setup Wizard leaves it off for `sd-crt` and turns it on for `hd-crt`.
- `-a53cc 1` is added only for `libx264` and NVENC. VAAPI and QSV skip that flag.
- A digital player or HD CRT path can show those captions. An SD CRT on composite or RF shows line-21 captions only if something in the analog chain inserts CEA-608 into the vertical blanking interval. The plugin does not drive a composite VBI inserter.
- `burnInSubtitles` paints captions into the picture. That is a different feature from line-21.

### Stream will not start

- The Live TV endpoints need an Emby login or `api_key`. FieldStation42 streaming export writes HLS URLs with `?profile=crt` (or the profile you asked for) and **no** API key.
- HTTP 503 means `LiveTvMaxConcurrentStreams` is full.
- `GET /RightBack/LiveTv/Channels` should list the channel and its `CrtStreamUrl` or `HdCrtStreamUrl`.

## Related plugin docs

- [Documentation hub](README.md)
- [Live TV and channels](LIVE-TV-AND-CHANNELS.md) — stream profiles, CEA-608, and FieldStation42 streaming export
- [Third-party clients](THIRD-PARTY-CLIENTS.md) — FieldStation42 break export, station configs, and Nostalgex
- [We'll Be Right Back](../README.md)
- [FieldStation42](https://github.com/shane-mason/FieldStation42) and its [station config reference](https://fieldstation42.com/docs/reference/station-config/)
