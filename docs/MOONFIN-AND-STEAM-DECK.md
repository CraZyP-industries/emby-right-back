# Moonfin and Steam Deck

We'll Be Right Back already exposes Live TV that these clients can play. This guide is the client policy for Moonfin and for a Steam Deck. Integration stays **client-side**. This repository does not ship Moonfin or Jellyfin desktop code.

Related: [Third-party clients](THIRD-PARTY-CLIENTS.md), [Argosy, AYN Thor Max, and Nostalgex](ARGOSY-AND-NOSTALGEX.md), [Live TV and channels](LIVE-TV-AND-CHANNELS.md), [Jellyfin v2.0](JELLYFIN-V2.md), [Getting started](GETTING-STARTED.md).

## Locked client rule: no commercial skip

**No commercial skip.** Commercial breaks are never skippable.

Keep Jellyfin **Commercial skip = None** on libraries this plugin scans. Commercial Media Segments are 1 ms markers. Live TV inserts filler at saved `WBRB Break` marks. Playback follows RightBack's channel pacing. Intro skip, when a client supports it, is a separate Intro segment. It does not apply to these Commercial spans.

## Moonfin 3.2.0

**Moonfin** ([Moonfin-Client/Moonfin-Core](https://github.com/Moonfin-Client/Moonfin-Core) **v3.2.0**, GPL-3.0, Flutter) is a third-party client for **Emby** and **Jellyfin**. Emby 4.8.0.0 or later and Jellyfin 10.8 or later both work. Moonfin is not affiliated with Emby or Jellyfin.

Moonfin 3.2.0 covers Fire OS (Fire Stick), Android TV / Google TV, Android, iOS, Apple TV, macOS, Windows, Linux, and web.

### Fire OS Fire Sticks

Moonfin is a good **immediate stopgap** on Fire OS Fire Sticks **alongside stock Emby**. Install from the Amazon Appstore, or sideload `Moonfin_Android_v3.2.0.apk` from the [3.2.0 release](https://github.com/Moonfin-Client/Moonfin-Core/releases/tag/3.2.0). Fire TV runs the same native backend as Android TV. Moonfin 3.2.0 notes that Home, details pages, and libraries are faster on Fire TV sticks.

Keep stock Emby installed. Use Moonfin when you want its Live TV guide, D-pad layout, or `moonfin://` links on the same Fire Stick.

### Live TV

Moonfin plays Emby Live TV and Jellyfin Live TV, including We'll Be Right Back virtual channels after the host tuner and guide are set up. See [Live TV and channels](LIVE-TV-AND-CHANNELS.md).

Moonfin 3.2.0 **frees the channel on close**. Closing the app during Live TV releases the channel on the server, so the stream slot can be reused. `LiveTvMaxConcurrentStreams` (default 2) still caps how many channels can play at once.

On a TV, the Live TV guide, channel changer, and player are part of the same client. Playback follows RightBack's channel pacing. Commercial skip remains **None**.

### Deep links

Moonfin answers `moonfin://` links. A launcher, remote-button remapper, or shortcut can open a screen directly. Links work on Android, Android TV, Fire TV, iOS, macOS, Windows, and Linux. Apple TV and the web app do not support them.

Useful Live TV links:

| Link | Opens |
| --- | --- |
| `moonfin://live-tv` or `moonfin://live-tv/guide` | Live TV guide |
| `moonfin://live-tv/recordings` | Live TV recordings |

`moonfin://library`, `moonfin://favorites`, `moonfin://settings`, `moonfin://search`, and the plain `moonfin://live-tv` links are new in 3.2. The full list is on Moonfin's [Deep Links](https://github.com/Moonfin-Client/Moonfin-Core/wiki/Deep-Links) wiki page.

### Game controllers on Android TV

Moonfin 3.2.0 lets **game controllers move around the menus on Android TV**. Turn on Appearance > **Gamepad Navigation** if the menus do not already follow the controller. Fire TV uses the same Android TV interface.

### Connect Moonfin

1. Install Moonfin 3.2.0 for the device.
2. Add the Emby or Jellyfin server address and sign in.
3. Open Live TV and play a We'll Be Right Back channel.
4. Leave Commercial skip at **None**. Close the app when you stop watching so the channel is freed.

## Steam Deck

The Steam Deck is a desktop / handheld Linux client. Use the official Jellyfin desktop Flatpak. Jellyfin's download page still lists this client as **Jellyfin Media Player**. Flathub now publishes it as **Jellyfin Desktop** (`org.jellyfin.JellyfinDesktop`). The older `com.github.iwalton3.jellyfin-media-player` Flatpak was renamed in Jellyfin Desktop 2.0.0.

This path is for a **Jellyfin** server. The desktop client supports hardware decoding. The Deck's AMD GPU can decode common codecs. Steam Deck OLED has an HDR display. Game Mode can launch the Flatpak with a controller layout.

Keep Commercial skip = **None**. Live TV still follows RightBack's channel pacing.

### Install from Flathub

1. From the STEAM menu, choose **Power**, then **Switch to Desktop**.
2. Open **Discover** and install **Jellyfin Desktop**, or run:

```
flatpak install flathub org.jellyfin.JellyfinDesktop
```

3. Launch Jellyfin Desktop from the application menu.

Discover installs Flatpaks onto the writable portion of the Deck. That is the supported SteamOS path for this client.

### Add the Jellyfin server

1. Enter the Jellyfin server address, for example `http://jellyfin:8096`.
2. Sign in with a Jellyfin user.
3. Open Live TV and play a We'll Be Right Back channel.

Jellyfin 12 uses `?ApiKey=` on plugin URLs. The desktop client signs in as a user, so you do not paste an API key into the app.

### Launch from Game Mode

1. In Desktop Mode, open the Steam client.
2. Choose **Add a Game** → **Add a Non-Steam Game**.
3. Select Jellyfin Desktop (the launcher name may appear as **Jellyfin**).
4. Return to Game Mode. The shortcut is in the library under the non-Steam tab.
5. Open the shortcut's controller layout and pick a layout that can move through the desktop client. The Deck controls work in Game Mode once the app is added this way.

Leave launch options at the Flatpak defaults for a first setup.

## Manual checks

- Moonfin 3.2.0: connect to Emby or Jellyfin, open Live TV, play a We'll Be Right Back channel, then close the app. Confirm the channel is freed on the server.
- Moonfin on a Fire Stick: Live TV plays beside stock Emby. Commercial skip stays **None**. Playback follows channel pacing, including filler at `WBRB Break` marks.
- Moonfin on Android TV: a game controller can move around the menus.
- `moonfin://live-tv/guide` opens the Live TV guide on a platform that supports deep links.
- Steam Deck: Jellyfin Desktop installs from Flathub, signs in to the Jellyfin server, and plays Live TV. The Flatpak launches from Game Mode with a controller layout.
- Jellyfin: Commercial skip remains **None**. Commercial breaks are never skippable.
