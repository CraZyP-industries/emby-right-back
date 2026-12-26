# SD CRT setup (composite or RF coax)

This guide connects We'll Be Right Back Live TV to a standard-definition NTSC CRT. Use it for a set that takes composite video, or for a set that only has an RF antenna / cable input.

It covers two kinds of setup:

- **One TV:** a Raspberry Pi (or another player) sends composite straight to one CRT, or through one RF modulator. FieldStation42 is a common player for this.
- **Multi-channel coax:** each channel has its own Raspberry Pi Zero 2 W and its own analog NTSC modulator. The modulators are combined onto one coax, so the CRT changes channels with its own tuner.

The plugin's job stops at a digital stream. Composite or RF comes from the playback hardware after that stream is decoded. **The coax path does not use HDMI.** It uses the Pi Zero 2 W's native composite output.

See also: [documentation hub](README.md), [CRT hardware guides](CRT-HARDWARE-GUIDES.md), [HD CRT setup](HD-CRT-SETUP.md).

## 1. Pick the stream: `?profile=crt` or `?profile=low-power`

Both profiles send a 720x480 4:3 NTSC-shaped picture. Either one works for the composite and coax paths below.

Request a profile on the MPEG-TS stream or the HLS playlist:

```
http://<emby-host>:8096/RightBack/LiveTv/stream/<channelId>?profile=crt
http://<emby-host>:8096/RightBack/LiveTv/hls/<channelId>/live.m3u8?profile=crt

http://<emby-host>:8096/RightBack/LiveTv/stream/<channelId>?profile=low-power
http://<emby-host>:8096/RightBack/LiveTv/hls/<channelId>/live.m3u8?profile=low-power
```

Add `&api_key=<your Emby API key>` if the player cannot send login headers. `GET /RightBack/LiveTv/Channels` returns `CrtStreamPath` / `CrtStreamUrl` and `LowPowerStreamPath` / `LowPowerStreamUrl` for each virtual channel. Those values do not include a key.

Aliases: `crt-ntsc` and `ntsc` select `crt`. `lowpower`, `low_power`, and `lp` select `low-power`. Blank or `default` is the normal HD stream and is the wrong feed for this path.

### What each profile encodes

| Property | `?profile=crt` | `?profile=low-power` |
| --- | --- | --- |
| Frame | 720x480 | 720x480 |
| Pixel / display aspect | SAR 8:9, so the picture is 4:3 on screen | SAR 8:9, so the picture is 4:3 on screen |
| Rate | 29.97 fps (`30000/1001`) | 29.97 fps (`30000/1001`) |
| Scan of the encoded stream | Progressive H.264. Analog NTSC on the CRT is 480i; the Pi's composite output does that conversion. | Progressive H.264, same as `crt` |
| Video | H.264 Main, level 3.1, 2.5 Mbps, max 3 Mbps | H.264 Constrained Baseline, level 3.1, about 1.5 Mbps |
| Audio | AAC stereo, 48 kHz, 128 kbps | AAC stereo, 48 kHz, 128 kbps |
| Small sources | Fitted into the 4:3 canvas, which can scale a small source up | Never scaled above the source size |
| Container | Paced MPEG-TS (4-second start burst, then real-time PCR pacing). HLS copies that MPEG-TS into 2-second segments. | Same |

`?profile=crt` is the normal choice for an SD CRT. `?profile=low-power` is lighter to decode and is meant for a Raspberry Pi Zero 2 W and other small or lightweight analog players. It also never upscales a small source.

On `?profile=crt`, x264 runs with `ultrafast` and `zerolatency`, so it uses no B-frames or CABAC. ffprobe may label the stream Constrained Baseline. That still fits inside Main, which is what the encoder requests.

### Letterbox and pillarbox, never a center crop

Both filters fit the source inside a 640x480 square-pixel 4:3 box, then stretch the width by 9/8 into NTSC's 720 wide pixels, then pad to 720x480 and tag SAR 8:9.

- 16:9 sources are letterboxed (bars above and below).
- Sources narrower than 4:3 are pillarboxed.
- Nothing is cropped to fill the frame.
- A plain `scale=720:480` would squeeze 16:9 about 11% too narrow. The 9/8 step is there so 16:9 stays 16:9 on a 4:3 CRT.

Leave player zoom, stretch, and crop off. The CRT's own overscan will already hide the outer edge.

### A clean picture

The plugin sends a clean picture. It does not add scanlines, curvature, blur, or other CRT effects. On a real CRT those effects would be drawn twice, because the glass already has them. CRT visual filters belong in clients that show the picture on a modern screen, such as RightBack TV. Keep them off on the Pi or player that feeds the CRT.

## 2. One TV: composite from a Raspberry Pi Zero 2 W

This is the simple single-TV path: a Raspberry Pi Zero 2 W with a PCM5102A DAC, playing `?profile=crt` (or `?profile=low-power`) and sending composite straight to one CRT.

Official Raspberry Pi documentation lists composite video on the Zero 2 W **TV** and **GND** test pads on the underside of the board. A composite carrier board (sometimes sold as a TV-pad or RCA breakout) brings those pads out to a composite jack. Follow the pad labels on the board you actually have. This guide does not invent a pinout.

The Zero 2 W also has a mini-HDMI port. **HDMI is not needed on this composite path.** On Raspberry Pi OS, composite and HDMI are not used together: enabling composite turns HDMI off.

The Zero 2 W has no analog audio jack. HDMI can carry audio, but this path is not using HDMI, so analog audio needs a separate DAC. The plugin notes a PCM5102A I2S DAC for that job. Wire the DAC the way its own documentation describes, then take left, right, and ground to the CRT's audio inputs (or to the RF modulator in the next section).

### Raspberry Pi OS composite mode

Raspberry Pi's documentation for composite output:

1. In `/boot/firmware/config.txt`, use the KMS overlay with composite:

   ```
   dtoverlay=vc4-kms-v3d,composite
   ```

2. To force NTSC 720x480 and start the desktop on composite, append this to the single line in `/boot/firmware/cmdline.txt`:

   ```
   video=Composite-1:720x480@60ie,tv_mode=NTSC
   ```

   The trailing `e` forces the composite connector on. Composite connectors otherwise report as unknown, and the desktop may not start.

3. Connect composite video from the TV pad / carrier board to the CRT's composite input (usually a yellow RCA jack). Connect analog audio from the DAC to the CRT's audio inputs.

4. Play the `?profile=crt` (or `?profile=low-power`) HLS or MPEG-TS URL on that Pi. FieldStation42 is one player that is built for this kind of CRT setup; any player that can open the authenticated URL and send decoded video to composite will work.

Keep FieldStation42 (or the player) free of extra CRT shaders and scanline filters. The glass already draws scanlines.

## 3. Analog RF coax

Use RF when the CRT has no composite input, or when you want the set to tune like broadcast or cable TV.

NTSC System M RF carries composite video and FM audio on one 75-ohm coax, usually with F connectors. In the United States the analog channel numbers were VHF 2–13 and UHF 14–69 (47 CFR 73.603). Channel 37 is reserved for radio astronomy. A closed coax run inside the house is the usual hobby setup. Do not radiate a TV channel on an antenna unless you are licensed to do so.

### Signal chain

1. Decode `?profile=crt` or `?profile=low-power` to baseband composite video and analog stereo (or mono) audio. The Pi composite path in section 2 is one way to get that baseband.
2. Feed composite video and analog audio into an analog NTSC modulator.
3. Take the modulator's RF output on 75-ohm coax to the CRT's antenna / cable input.
4. Tune the CRT to the RF channel the modulator is using.

One example of a modulator IC used in VCRs and set-top boxes is the NXP MC44BS373CA. Its datasheet describes a PLL-tuned PAL/SECAM/NTSC audio/video modulator with a 4.5 MHz sound subcarrier for NTSC M/N, native UHF channels 21–69, and VHF possible through internal dividers (30–450 MHz). A finished modulator board may expose a different channel set than the bare IC. Use the channel list of the hardware in your hands.

Consumer RF modulators often offer VHF channel 3 or 4. Those two channels were commonly left unused for local broadcast, which is why many VCRs used them. Check your own market before picking a VHF channel.

### Single-channel RF (one TV)

One modulator puts one analog channel on the coax. FieldStation42 (or the player) still changes We'll Be Right Back channels in software. The CRT stays tuned to the modulator's RF channel, often 3 or 4. The plugin's channel numbers (`101`, `33`, `14`, and so on) are lineup numbers, not RF frequencies, unless you build a multi-channel plant that maps them.

The same Pi Zero 2 W composite and PCM5102A audio path from section 2 can feed this modulator. HDMI is not needed.

### Multi-channel coax (no HDMI)

This is the multi-channel analog broadcast path. It does not use HDMI at any step.

Each simultaneous channel gets its own set of hardware:

1. **Raspberry Pi Zero 2 W.** It pulls that channel's 720x480 4:3 stream, `?profile=crt` or `?profile=low-power`, and decodes it.
2. **Native NTSC composite from the TV pad.** The Pi outputs composite video from its `TV` pad, in NTSC mode (section 2). No HDMI adapter or HDMI-to-composite converter is used.
3. **PCM5102A I2S DAC.** The Pi has no analog audio jack, so a PCM5102A DAC turns the Pi's I2S audio into analog audio.
4. **MC44BS373CA analog NTSC RF modulator.** The composite video and the DAC's analog audio go into one MC44BS373CA modulator, set to that channel's RF channel.
5. **Coax.** The modulator outputs are combined onto one 75-ohm coax run to the CRT's antenna / cable input.

So the chain for each channel is:

```
Emby + We'll Be Right Back  --?profile=crt or ?profile=low-power-->  Pi Zero 2 W
Pi Zero 2 W  --composite from TV pad-->  MC44BS373CA modulator  --RF-->  coax combiner --> CRT
Pi Zero 2 W  --I2S-->  PCM5102A DAC  --analog audio-->  MC44BS373CA modulator
```

To make the CRT change channels with its own tuner:

1. Give each simultaneous channel its own Pi, DAC, and modulator.
2. Set each modulator to a different RF channel.
3. Combine the modulator outputs onto one 75-ohm coax.
4. Skip adjacent channels. Analog NTSC channels are 6 MHz wide, and neighbours interfere.

The plugin's `crt-uhf` numbering mode assigns cable presets to non-adjacent UHF numbers 14, 16, 18, … up to 69, and skips home-market UHF locals and their neighbours. That numbering is for a multi-channel RF plant. It does not program a modulator. After you apply `crt-uhf`, set each modulator to the same number the lineup uses, and only use numbers your modulators and the CRT can actually tune.

Each live encode uses one `LiveTvMaxConcurrentStreams` slot. A plant with eight RF channels needs the stream cap raised, and enough CPU or GPU on the Emby server. See the README hardware baseline.

This guide does not cover board layout, pinouts, or part values for a carrier board. Follow the documentation for the hardware you build or buy.

### VHF local channel numbering

Local stations in We'll Be Right Back keep their real market numbers (for example 4, 7, 11). Those numbers are the dial the guide and FieldStation42 use.

On a single-channel RF modulator the CRT does not tune those numbers. It stays on the modulator channel.

On a multi-channel plant, map each lineup number to an RF channel the hardware can emit:

- Prefer UHF, or a VHF channel that is unused in your market.
- Do not put a modulator on a VHF channel that a strong local analog or leftover carrier already occupies.
- If a lineup number is a VHF local (2–13) and that RF channel is a poor choice on your coax, keep the lineup number for the guide and put the modulator on a free UHF channel. The CRT then tunes the RF channel, and FieldStation42 can still show the lineup number on its OSD.

`classic-cable` and `digital` numbering modes are for Emby / software dials. They are not RF plans. Use `crt-uhf` when the CRT itself will tune UHF.

## 4. FieldStation42

[FieldStation42](https://github.com/shane-mason/FieldStation42) turns a Linux PC or Raspberry Pi into a channel-flipping TV simulator and is built with CRT composite playback in mind. We'll Be Right Back can feed it in two ways.

### Streaming stations (live WBRB channels)

Export FieldStation42 `network_type: "streaming"` configs that point at WBRB HLS playlists:

```
GET /RightBack/LiveTv/FieldStation42/Export?Mode=streaming&Profile=crt
```

`Profile` defaults to `crt`. Use `Profile=low-power` to point the stations at `?profile=low-power` instead. Each station file looks like FieldStation42's streaming recipe: `streams[].url` is the HLS playlist, `duration` is `StreamDurationMinutes` (default 30), and `title` is the channel name. Example URL shape written by the exporter:

```
http://<emby-host>:8096/RightBack/LiveTv/hls/<channelId>/live.m3u8?profile=crt
```

That URL has no API key. FieldStation42's player must be able to open it. If Emby rejects the request, append `&api_key=<your Emby API key>` to each stream URL. Do not commit that key.

Other ways to install the configs:

- `POST /RightBack/LiveTv/FieldStation42/Sync` writes files into `Fs42ConfDirectory` (dry run unless `DryRun=false`).
- `POST /RightBack/FieldStation42/Push` sends them to FieldStation42's Station Configuration API (default port 4242, optional `X-API-Key` from `Fs42ApiKey`). Set `Fs42ApiBaseUrl` first. The push is a dry run unless `DryRun=false`.

The settings page preview uses `Mode=streaming` and `Profile=crt`.

FieldStation42 streaming stations play each URL for the configured duration, then move on and loop. For a channel that should stay live, use a long duration, or retune before the duration ends.

### Standard stations (local files)

The older export (`Mode=standard`, the default) writes `network_type: "standard"` configs with content, commercial, and bump folders. That path is for media FieldStation42 plays from disk, not for the live `?profile=crt` stream. `GET /RightBack/Export/FieldStation42` and `tools/fs42-sync.py` write break marks into FieldStation42's database. `fs42-sync.py` is a dry run by default; `--apply` writes the marks and makes a timestamped `.bak` copy first. Rebuild the FieldStation42 schedule after a sync.

On the Pi, finish with the composite or RF wiring above. FieldStation42's own docs cover install, remotes, and OSD. Its OSD notes that a real CRT loses the outermost edges to overscan.

## 5. CEA-608 line-21 captions (opt-in)

NTSC analog captions ride on line 21 of the vertical blanking interval. The CRT's caption decoder reads that line from composite or RF.

We'll Be Right Back does not insert line 21. What it can do, when you opt in, is keep digital captions in the MPEG-TS that the player receives:

1. Set `EnableClosedCaptions608` to true. It is off by default. The Setup Wizard leaves it off for the `sd-crt` display profile.
2. On `libx264` or NVENC, the encoder gets `-a53cc 1` so ATSC A/53 CEA-608/708 SEI can pass through. VAAPI and QSV do not get that flag.
3. Caption or subtitle tracks can be copied into the MPEG-TS when they are present and subtitles are not being burned in.

A software player can show those digital captions. For the CRT's own CC button to work on composite or RF, a hardware VBI inserter or a composite driver that writes CEA-608 onto line 21 still has to sit in the analog chain after decode. Turning `EnableClosedCaptions608` on is necessary for the digital pass-through; it is not sufficient for analog line 21.

`burnInSubtitles` draws text into the picture. Use that only if you want open captions that every viewer sees, including after the analog conversion.

## 6. SD CRT troubleshooting

Start with the [shared checklist](CRT-HARDWARE-GUIDES.md#troubleshooting-checklist). Then check this path:

| Symptom | What to check |
| --- | --- |
| Black and white, or rolling picture | CRT and Pi both on NTSC, not PAL. Composite cable on the video jack, not audio. |
| HDMI works, composite does not | Composite overlay and `video=Composite-1:720x480@60ie,tv_mode=NTSC`. HDMI is disabled while composite is on. The coax path does not use HDMI. |
| Picture but no sound | Zero 2 W needs a DAC, such as the PCM5102A. Confirm analog audio leads, not HDMI audio. |
| RF snow | CRT tuned to the modulator channel. 75-ohm coax. Modulator set to NTSC M, 4.5 MHz sound. |
| RF herringbone or ghosting | Adjacent channel in use. Move to a non-adjacent channel. Lower modulator output if the tuner is overloaded. |
| 16:9 show looks too thin | Player ignoring SAR 8:9, or a `scale=720:480` step outside the plugin. Use `?profile=crt` or `?profile=low-power` and disable stretch. |
| Edges cut off | CRT overscan. Do not zoom further. Keep bugs and captions inset. |
| Scanlines look heavy or doubled | A CRT shader or scanline filter is on in the player. Turn it off. The plugin sends a clean picture. |
| CC button does nothing | Expected unless a VBI inserter is in the analog chain. Digital captions need `EnableClosedCaptions608` and a player that can read them. |
| FieldStation42 cannot open the stream | Add `api_key` to the HLS URL. Confirm `?profile=crt` (or `?profile=low-power`) is still on the URL. |
| Second CRT gets HTTP 503 | Raise `LiveTvMaxConcurrentStreams`. Default is 2. |
