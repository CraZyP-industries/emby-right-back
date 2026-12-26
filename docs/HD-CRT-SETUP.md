# HD CRT setup (component YPbPr, or DVI / HDMI)

This guide connects We'll Be Right Back Live TV to an HD CRT. Most HD CRTs take analog component video (YPbPr). Some also have a DVI or HDMI input. The plugin encodes a 16:9 digital stream either way. A player or scaler turns that stream into the signal the set accepts.

See also: [documentation hub](README.md), [CRT hardware guides](CRT-HARDWARE-GUIDES.md), [SD CRT setup](SD-CRT-SETUP.md).

## 1. Use `?profile=hd-crt`

Request the HD CRT profile on the MPEG-TS stream or the HLS playlist:

```
http://<emby-host>:8096/RightBack/LiveTv/stream/<channelId>?profile=hd-crt
http://<emby-host>:8096/RightBack/LiveTv/hls/<channelId>/live.m3u8?profile=hd-crt
```

Add `&api_key=<your Emby API key>` if the player cannot send login headers. `GET /RightBack/LiveTv/Channels` returns `HdCrtStreamPath` and `HdCrtStreamUrl`. Those values do not include a key.

Aliases: `crt-hd`, `hdcrt`, `hd_crt`, `crt_hd`. The SD profile `?profile=crt` is a different 4:3 NTSC feed. Do not send `?profile=crt` to an HD CRT component input.

Pick the output size with `HdCrtResolutionMode` on the plugin settings page (HD CRT stream profile). The size is a server setting, not a query parameter.

| `HdCrtResolutionMode` | Frame | Rate | H.264 | Video bitrate | Analog standard |
| --- | --- | --- | --- | --- | --- |
| `1080i` (default) | 1920x1080 16:9 interlaced | 29.97 fps | Main L4.0 | about 7 Mbps | CEA-770.3 HDTV component |
| `720p` | 1280x720 16:9 progressive | 59.94 fps | Main L3.2 | about 5 Mbps | CEA-770.3 HDTV component |
| `480p` | 720x480 progressive, 16:9 anamorphic (SAR 32:27) | 29.97 fps | Main L3.1 | about 3.5 Mbps | CEA-770.2 SD component (480p) |

The default `1080i` mode is 1920x1080 16:9. With the software encoder it is true interlaced 1080i, top field first (see [Progressive and interlaced handoff](#progressive-and-interlaced-handoff)).

Audio is AAC stereo, 48 kHz, 192 kbps on every HD CRT mode.

There is no 480i mode on `?profile=hd-crt`. The choices are `1080i`, `720p`, and `480p`.

CEA-770.2 is the Standard Definition TV Analog Component Video Interface (480i and 480p, 4:3 or 16:9). CEA-770.3 is the High Definition TV Analog Component Video Interface (720p and 1080i, 16:9, YPbPr). Match `HdCrtResolutionMode` to a mode the HD CRT and the component source both support. Many HD CRTs accept 480p, 720p, and 1080i on component; some accept only a subset. Use the set's own manual, not a guess.

### 4:3 pillarbox, never stretch or crop

The HD CRT filter fits the source inside a 16:9 canvas and pads with black. 4:3 pictures get pillarbox bars on the left and right. Wider than 16:9 is letterboxed. Nothing is cropped or stretched.

### A clean picture

The plugin sends a clean picture. It does not add scanlines, curvature, or other CRT effects. CRT visual filters belong in clients that show the picture on a modern screen, such as RightBack TV. Keep them off in the player that feeds the HD CRT.

## 2. SD sources and `HdCrtAvoidUpscalingSd`

`HdCrtAvoidUpscalingSd` controls what happens to standard-definition sources (576 lines or fewer) on the 1080i and 720p modes.

**It is off by default** (since v1.7.1). The settings page shows the box unchecked unless you turn it on.

| `HdCrtAvoidUpscalingSd` | What 4:3 SD looks like on 1080i / 720p |
| --- | --- |
| `false` (default) | The plugin scales SD up to full height, with pillarbox bars on the left and right. The picture fills the screen from top to bottom. |
| `true` | The plugin does not upscale SD. The picture stays at its own size, centered in the HD frame, with black borders on all sides (a windowbox). |

So the tradeoff is simple:

- **Want 4:3 SD to fill the vertical height?** Leave `HdCrtAvoidUpscalingSd` off (the default). The plugin scales once, cleanly.
- **Want the HD CRT itself to do the scaling?** Set `HdCrtResolutionMode` to `480p`. That mode outputs true 480p (CEA-770.2), and the CRT scales 480p to the glass. On 480p, SD is not blown up into a 1080-line frame by the plugin.
- **Want SD to stay small and untouched in the HD frame?** Turn `HdCrtAvoidUpscalingSd` on. Expect a small picture in the middle. The CRT then has to scale a small window, which usually looks worse.

If a 4:3 show looks tiny in the middle and you did not want that, check whether `HdCrtAvoidUpscalingSd` is on.

### Avoid unnecessary upscaling

Every extra scale softens an HD CRT.

- Use one scale only: either the plugin scales SD to fill 1080i / 720p, or the plugin sends 480p and the CRT scales.
- Do not decode `?profile=hd-crt` and then run a second upscaler, "HD CRT" shader, or scanline filter in the player. A real CRT should receive a clean progressive or interlaced picture.

`480p` stores 720x480 with SAR 32:27 so the display aspect is 16:9. The player and the component output must honor that SAR. If they treat the frame as 4:3, the picture will look too narrow.

## 3. Signal chain

### Component video (YPbPr)

A typical chain:

1. Emby server encodes `?profile=hd-crt` as H.264 + AAC MPEG-TS or HLS.
2. A player on the same LAN decodes that stream.
3. The player's component output (or a decoder / scaler with YPbPr outs) feeds the HD CRT.
4. Analog audio goes on separate left / right leads. Component video does not carry sound.

Use three 75-ohm video cables, usually green (Y), blue (Pb), and red (Pr). Keep the run short. Plug into the CRT input labeled component, YPbPr, or Y/Pb/Pr, not composite.

Component is the usual choice for 480p and 1080i on an HD CRT.

### DVI or HDMI

If the HD CRT has a DVI or HDMI input, the player can send the same `?profile=hd-crt` stream to that input instead. The plugin does not change. Pick a `HdCrtResolutionMode` that the set's DVI or HDMI input accepts, and check the set's manual.

- HDMI carries audio. DVI usually does not, so connect separate audio leads when you use DVI.
- Some HD CRTs treat a digital input differently from component, for example with extra scaling or overscan. Compare both inputs and keep the one that looks cleaner.
- Turn off any CRT shader or extra scaling in the player, just as on component.

### Progressive and interlaced handoff

Send the CRT the scan type it expects for that input.

- **`720p` and `480p`:** progressive. The player should output progressive video. Do not interlace a progressive mode on the way out.
- **`1080i`:** interlaced, top field first, when the plugin's software encoder is used. Only `libx264` writes true interlaced 1080i (`-flags +ilme+ildct -top 1`). NVENC, QSV, and VAAPI send 1080 at 29.97 fps progressive instead; the board or the display then interlaces. If the HD CRT needs true 1080i from the source, set `LiveTvHardwareAccelMode` to `Software`.

After decode, keep one conversion:

- Progressive in, progressive out for 720p and 480p.
- Interlaced in, interlaced out for 1080i when the source is true 1080i.
- If the player deinterlaces 1080i to 1080p, the CRT's 1080i input is the wrong match. Either keep interlaced output, or switch `HdCrtResolutionMode` to `720p` and use the CRT's 720p input.

Do not bob-deinterlace and then add fake scanlines. That is the double-processing this path is meant to avoid.

### FieldStation42 on an HD CRT

FieldStation42 streaming export defaults to `Profile=crt`. For an HD CRT, export with `Profile=hd-crt`:

```
GET /RightBack/LiveTv/FieldStation42/Export?Mode=streaming&Profile=hd-crt
```

The HLS URLs then carry `?profile=hd-crt`. They still have no API key. Add `&api_key=` if FieldStation42 cannot authenticate. `HdCrtResolutionMode` on the Emby server still chooses 1080i, 720p, or 480p.

The same Station API push (`POST /RightBack/FieldStation42/Push`) accepts `Profile=hd-crt`.

### Closed captions on HD CRT

`EnableClosedCaptions608` is opt-in and off by default. The Setup Wizard turns it on for the `hd-crt` display profile. When it is on, `libx264` and NVENC keep ATSC A/53 CEA-608/708 in the MPEG-TS. A player or HD CRT that can read those digital captions can show them. Analog component does not carry NTSC line 21; line 21 is an SD composite / RF feature. See the [SD CRT guide](SD-CRT-SETUP.md#5-cea-608-line-21-captions-opt-in).

## 4. HD CRT troubleshooting

Start with the [shared checklist](CRT-HARDWARE-GUIDES.md#troubleshooting-checklist). Then check this path:

| Symptom | What to check |
| --- | --- |
| No picture, or a green / purple picture | Cables on Y, Pb, Pr in the right order. Input set to component, not composite. |
| Picture rolls or will not lock | `HdCrtResolutionMode` is a mode the CRT accepts. 1080i vs 720p vs 480p mismatch is the usual cause. |
| 1080i looks like 1080p, or judders | GPU encoder is sending 1080p29.97. Use `LiveTvHardwareAccelMode = Software` for true interlaced 1080i, or switch the set to 720p. |
| 4:3 show stretched wide | Player or CRT zoom / wide mode. The plugin pillarboxes 4:3. |
| 4:3 show tiny in the middle | `HdCrtAvoidUpscalingSd` is on. Turn it off (the default) so SD fills the height, or use `480p` and let the CRT scale. |
| 480p looks too narrow | Player or scaler ignoring SAR 32:27. The 480p mode is 16:9 anamorphic. |
| Soft picture | Extra upscale or a shader in the player. One scale only. Short component cables. |
| Scanlines plus blur | Player CRT shader still on. Turn it off. |
| No sound | Component and usually DVI are video only. Connect analog audio. HDMI carries audio. |
| Captions missing | `EnableClosedCaptions608` on, and a decoder that reads digital CEA-608/708. Line 21 does not ride on YPbPr. |
| FieldStation42 plays the SD CRT feed | Export used `Profile=crt` (the default). Re-export with `Profile=hd-crt`. |
